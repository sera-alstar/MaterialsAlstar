using HUB.Core.Data;
using HUB.Core.Models;
using HUB.Core.Services;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Data;

/// <summary>
/// Seeds the AlstarHUB Global Core tables (hub_jobs and hub_users) for Test DB mode and initial setups.
/// Strictly zero SQLite; works identically against MySQL (hub_jobs / hub_users) and EF Core InMemory.
/// </summary>
public static class HubDbInitializer
{
    public static void Initialize(HubDbContext hubDb)
    {
        hubDb.Database.EnsureCreated();

        if (!hubDb.HubJobs.Any())
        {
            var jobs = ActiveJobsCatalog.LoadAllJobBoardRecords(includeClosed: false);
            if (jobs.Count > 0)
            {
                foreach (var j in jobs)
                {
                    j.Id = 0;
                    j.JobNumber = JobNumberNormalizer.NormalizeSixDigitJob(j.JobNumber);
                }
                hubDb.HubJobs.AddRange(jobs);
                hubDb.SaveChanges();
            }
        }

        if (!hubDb.HubUsers.Any())
        {
            var defaultPersonaSvc = new UserPersonaService();
            var users = BuildSeedUsersFromPersonas(defaultPersonaSvc.AvailablePersonas);
            if (users.Count > 0)
            {
                hubDb.HubUsers.AddRange(users);
                hubDb.SaveChanges();
            }
        }
    }

    public static List<HubUserRecord> BuildSeedUsersFromPersonas(IEnumerable<UserPersona> personas)
    {
        var list = new List<HubUserRecord>();
        int empSeq = 1001;

        foreach (var p in personas)
        {
            var emailHandle = p.DisplayName.Trim().ToLowerInvariant()
                .Replace(" ", ".")
                .Replace("'", "");
            var allowedModules = p.IsDevAdmin || string.Equals(p.RoleCategory, "IT", StringComparison.OrdinalIgnoreCase)
                ? "materials,ithelpdesk,administration,estimating,fabrication"
                : p.RoleCategory.ToUpperInvariant() switch
                {
                    "HR" or "PAYROLL" => "administration",
                    "ESTIMATING" or "ACCOUNTSPAYABLE" => "estimating",
                    "FABRICATION" => "fabrication",
                    _ => "materials"
                };

            bool isYardAdmin = string.Equals(p.RoleCategory, "Admin", StringComparison.OrdinalIgnoreCase);
            bool isScm = p.IsDevAdmin || isYardAdmin || string.Equals(p.RoleCategory, "SCM", StringComparison.OrdinalIgnoreCase);
            bool isQa = p.IsDevAdmin || string.Equals(p.RoleCategory, "QA", StringComparison.OrdinalIgnoreCase);

            list.Add(new HubUserRecord
            {
                UserKey = p.Id,
                EmployeeCode = $"ALS-{empSeq++}",
                DisplayName = p.DisplayName,
                Email = $"{emailHandle}@alstargroup.ca",
                Initials = p.Initials,
                RoleTitle = p.RoleTitle,
                RoleCategory = p.RoleCategory,
                Department = p.HubDepartmentBadge,
                AssignedYard = p.AssignedYard,
                AllowedModulesCsv = allowedModules,
                CanManageScmOrders = isScm,
                CanApproveDepartmentExit = p.IsDevAdmin || isYardAdmin,
                CanApproveQaAudit = isQa,
                CanApproveMaterialsAdminAudit = p.IsDevAdmin || isYardAdmin,
                IsActive = true,
                AvatarBg = p.AvatarBg,
                Notes = "Seeded AlstarHUB enterprise persona account."
            });
        }

        return list;
    }
}
