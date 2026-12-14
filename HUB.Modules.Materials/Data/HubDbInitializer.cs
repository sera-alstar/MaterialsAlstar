using HUB.Core.Data;
using HUB.Core.Models;
using HUB.Core.Services;
using MaterialsAlstar.Services;
using Microsoft.EntityFrameworkCore;

namespace MaterialsAlstar.Data;

/// <summary>
/// Seeds the AlstarHUB Global Core tables (hub_jobs and hub_users) for Test DB mode and initial setups,
/// and protects the primary Dev Admin account (dev-admin / Aaron Victoria) inside Live DB mode.
/// Strictly zero SQLite; works identically against MySQL (hub_jobs / hub_users) and EF Core InMemory.
/// </summary>
public static class HubDbInitializer
{
    public const string ProtectedDevUserKey = "dev-admin";

    public static bool IsProtectedDevUser(HubUserRecord? user)
        => user != null && string.Equals(user.UserKey?.Trim(), ProtectedDevUserKey, StringComparison.OrdinalIgnoreCase);

    public static bool IsProtectedDevUserKey(string? userKey)
        => string.Equals(userKey?.Trim(), ProtectedDevUserKey, StringComparison.OrdinalIgnoreCase);

    public static HubUserRecord BuildProtectedDevAdminUser() => new()
    {
        UserKey = ProtectedDevUserKey,
        EmployeeCode = "ALS-1001",
        DisplayName = "Aaron Victoria",
        Email = "aaron.victoria@alstargroup.ca",
        Initials = "AV",
        RoleTitle = "Dev Admin — Global Overview",
        RoleCategory = "DevAdmin",
        Department = "Dev & IT (All Modules)",
        AssignedYard = null,
        AllowedModulesCsv = "materials,ithelpdesk,administration,estimating,fabrication",
        CanManageScmOrders = true,
        CanApproveDepartmentExit = true,
        CanApproveQaAudit = true,
        CanApproveMaterialsAdminAudit = true,
        IsActive = true,
        AvatarBg = "#ff7a59",
        Notes = "Protected System Dev Admin account (retained when clearing Live DB).",
        CreatedAtUtc = DateTime.UtcNow
    };

    public static bool EnsureProtectedDevUser(HubDbContext hubDb)
    {
        hubDb.Database.EnsureCreated();

        var existing = hubDb.HubUsers.FirstOrDefault(u => u.UserKey.ToLower() == ProtectedDevUserKey);
        if (existing == null)
        {
            hubDb.HubUsers.Add(BuildProtectedDevAdminUser());
            hubDb.SaveChanges();
            return true;
        }

        if (!existing.IsActive ||
            !string.Equals(existing.RoleCategory, "DevAdmin", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(existing.DisplayName, "Aaron Victoria", StringComparison.Ordinal) ||
            !existing.CanManageScmOrders ||
            !existing.CanApproveDepartmentExit ||
            !existing.CanApproveQaAudit ||
            !existing.CanApproveMaterialsAdminAudit)
        {
            existing.DisplayName = "Aaron Victoria";
            existing.Initials = "AV";
            existing.IsActive = true;
            existing.RoleCategory = "DevAdmin";
            existing.CanManageScmOrders = true;
            existing.CanApproveDepartmentExit = true;
            existing.CanApproveQaAudit = true;
            existing.CanApproveMaterialsAdminAudit = true;
            hubDb.SaveChanges();
            return true;
        }

        return false;
    }

    public static async Task<bool> EnsureProtectedDevUserAsync(HubDbContext hubDb)
    {
        hubDb.Database.EnsureCreated();

        var existing = await hubDb.HubUsers.FirstOrDefaultAsync(u => u.UserKey.ToLower() == ProtectedDevUserKey);
        if (existing == null)
        {
            hubDb.HubUsers.Add(BuildProtectedDevAdminUser());
            await hubDb.SaveChangesAsync();
            return true;
        }

        if (!existing.IsActive ||
            !string.Equals(existing.RoleCategory, "DevAdmin", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(existing.DisplayName, "Aaron Victoria", StringComparison.Ordinal) ||
            !existing.CanManageScmOrders ||
            !existing.CanApproveDepartmentExit ||
            !existing.CanApproveQaAudit ||
            !existing.CanApproveMaterialsAdminAudit)
        {
            existing.DisplayName = "Aaron Victoria";
            existing.Initials = "AV";
            existing.IsActive = true;
            existing.RoleCategory = "DevAdmin";
            existing.CanManageScmOrders = true;
            existing.CanApproveDepartmentExit = true;
            existing.CanApproveQaAudit = true;
            existing.CanApproveMaterialsAdminAudit = true;
            await hubDb.SaveChangesAsync();
            return true;
        }

        return false;
    }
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
