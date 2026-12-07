using System.Text;
using System.Text.RegularExpressions;
using HUB.Core.Data;
using HUB.Core.Models;
using HUB.Core.Services;
using MaterialsAlstar.Data;
using MaterialsAlstar.Services;
using MaterialsAlstar.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MaterialsAlstar.Controllers;

[Route("HubUsers")]
public class HubUsersController : Controller
{
    private static readonly Regex NonSlugRegex = new(@"[^a-z0-9\-]+", RegexOptions.Compiled);

    private readonly HubDbContext _hubContext;
    private readonly IUserPersonaService _personaService;
    private readonly IDatabaseModeService _modeService;

    public HubUsersController(
        HubDbContext hubContext,
        IUserPersonaService personaService,
        IDatabaseModeService modeService)
    {
        _hubContext = hubContext;
        _personaService = personaService;
        _modeService = modeService;
    }

    [HttpGet("")]
    [HttpGet("/Users")]
    public async Task<IActionResult> Index(
        string? search = null,
        string? department = null,
        string? role = null,
        string? yard = null,
        bool activeOnly = false)
    {
        if (!_personaService.CanManageHubUsers)
        {
            return Forbid();
        }

        var allUsers = await _hubContext.HubUsers
            .AsNoTracking()
            .OrderByDescending(u => u.IsActive)
            .ThenBy(u => u.RoleCategory)
            .ThenBy(u => u.DisplayName)
            .ToListAsync();

        var filtered = FilterUsers(allUsers, search, department, role, yard, activeOnly).ToList();

        var departments = allUsers
            .Select(u => u.Department)
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var vm = new HubUsersViewModel
        {
            Users = filtered,
            SearchQuery = search,
            DepartmentFilter = department,
            RoleFilter = role,
            YardFilter = yard,
            ActiveOnly = activeOnly,
            TotalUsers = allUsers.Count,
            ActiveUsersCount = allUsers.Count(u => u.IsActive),
            AdminAndItCount = allUsers.Count(u =>
                string.Equals(u.RoleCategory, "DevAdmin", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(u.RoleCategory, "IT", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(u.RoleCategory, "Admin", StringComparison.OrdinalIgnoreCase)),
            YardStaffCount = allUsers.Count(u =>
                string.Equals(u.RoleCategory, "Unloader", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(u.RoleCategory, "Receiver", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(u.RoleCategory, "Kitter", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(u.RoleCategory, "Admin", StringComparison.OrdinalIgnoreCase)),
            DepartmentPortalCount = allUsers.Count(u =>
                string.Equals(u.RoleCategory, "HR", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(u.RoleCategory, "Payroll", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(u.RoleCategory, "Estimating", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(u.RoleCategory, "AccountsPayable", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(u.RoleCategory, "Fabrication", StringComparison.OrdinalIgnoreCase)),
            ActiveDatabaseMode = _modeService.IsLiveMode ? "Live" : "Test",
            Yards = _personaService.Yards,
            AvailableDepartments = departments
        };

        return View(vm);
    }

    [HttpPost("Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(HubUserFormInput input)
    {
        if (!_personaService.CanManageHubUsers)
        {
            return Forbid();
        }

        var displayName = JobNumberNormalizer.CleanOptionalText(input.DisplayName);
        var email = JobNumberNormalizer.CleanOptionalText(input.Email).ToLowerInvariant();
        var roleCategory = JobNumberNormalizer.CleanOptionalText(input.RoleCategory);

        if (string.IsNullOrWhiteSpace(displayName) ||
            string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrWhiteSpace(roleCategory))
        {
            TempData["HubUsersError"] = "Display Name, Email, and Role Category are required.";
            return RedirectToAction(nameof(Index));
        }

        string userKey = BuildUserKey(input.UserKey, displayName);
        bool exists = await _hubContext.HubUsers.AnyAsync(u =>
            u.UserKey.ToLower() == userKey.ToLower() ||
            u.Email.ToLower() == email);
        if (exists)
        {
            TempData["HubUsersError"] = $"A user with UserKey '{userKey}' or email '{email}' already exists.";
            return RedirectToAction(nameof(Index));
        }

        string modulesCsv = NormalizeAllowedModulesCsv(input.SelectedModules, input.AllowedModulesCsv, roleCategory);
        string? assignedYard = string.IsNullOrWhiteSpace(input.AssignedYard)
            ? null
            : UserPersonaService.NormalizeYardName(input.AssignedYard) ?? input.AssignedYard.Trim();

        var record = new HubUserRecord
        {
            UserKey = userKey,
            EmployeeCode = string.IsNullOrWhiteSpace(input.EmployeeCode)
                ? $"EMP-{DateTime.UtcNow:yyMMddHHmm}"
                : input.EmployeeCode.Trim().ToUpperInvariant(),
            DisplayName = displayName,
            Email = email,
            Initials = DeriveInitials(input.Initials, displayName),
            RoleTitle = string.IsNullOrWhiteSpace(input.RoleTitle) ? roleCategory : input.RoleTitle.Trim(),
            RoleCategory = roleCategory,
            Department = string.IsNullOrWhiteSpace(input.Department)
                ? DeriveDefaultDepartment(roleCategory)
                : input.Department.Trim(),
            AssignedYard = assignedYard,
            AllowedModulesCsv = modulesCsv,
            CanManageScmOrders = input.CanManageScmOrders,
            CanApproveDepartmentExit = input.CanApproveDepartmentExit,
            CanApproveQaAudit = input.CanApproveQaAudit,
            CanApproveMaterialsAdminAudit = input.CanApproveMaterialsAdminAudit,
            IsActive = input.IsActive,
            AvatarBg = NormalizeAvatarColor(input.AvatarBg),
            Notes = JobNumberNormalizer.CleanOptionalText(input.Notes),
            CreatedAtUtc = DateTime.UtcNow
        };

        _hubContext.HubUsers.Add(record);
        await _hubContext.SaveChangesAsync();

        TempData["HubUsersSuccess"] = $"Added Global User {record.DisplayName} ({record.RoleCategory}).";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Update")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(HubUserFormInput input)
    {
        if (!_personaService.CanManageHubUsers)
        {
            return Forbid();
        }

        var existing = await _hubContext.HubUsers.FirstOrDefaultAsync(u => u.Id == input.Id);
        if (existing == null)
        {
            TempData["HubUsersError"] = "Global User record not found.";
            return RedirectToAction(nameof(Index));
        }

        var displayName = JobNumberNormalizer.CleanOptionalText(input.DisplayName);
        var email = JobNumberNormalizer.CleanOptionalText(input.Email).ToLowerInvariant();
        var roleCategory = JobNumberNormalizer.CleanOptionalText(input.RoleCategory);

        if (string.IsNullOrWhiteSpace(displayName) ||
            string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrWhiteSpace(roleCategory))
        {
            TempData["HubUsersError"] = "Display Name, Email, and Role Category are required.";
            return RedirectToAction(nameof(Index));
        }

        string userKey = HubDbInitializer.IsProtectedDevUser(existing)
            ? existing.UserKey
            : (string.IsNullOrWhiteSpace(input.UserKey)
                ? existing.UserKey
                : BuildUserKey(input.UserKey, displayName));

        if (HubDbInitializer.IsProtectedDevUser(existing))
        {
            roleCategory = "DevAdmin";
        }

        bool conflict = await _hubContext.HubUsers.AnyAsync(u =>
            u.Id != existing.Id &&
            (u.UserKey.ToLower() == userKey.ToLower() || u.Email.ToLower() == email));
        if (conflict)
        {
            TempData["HubUsersError"] = $"Another user already uses key '{userKey}' or email '{email}'.";
            return RedirectToAction(nameof(Index));
        }

        existing.UserKey = userKey;
        if (!string.IsNullOrWhiteSpace(input.EmployeeCode))
        {
            existing.EmployeeCode = input.EmployeeCode.Trim().ToUpperInvariant();
        }
        existing.DisplayName = displayName;
        existing.Email = email;
        existing.Initials = DeriveInitials(input.Initials, displayName);
        existing.RoleTitle = string.IsNullOrWhiteSpace(input.RoleTitle) ? roleCategory : input.RoleTitle.Trim();
        existing.RoleCategory = roleCategory;
        existing.Department = string.IsNullOrWhiteSpace(input.Department)
            ? DeriveDefaultDepartment(roleCategory)
            : input.Department.Trim();
        existing.AssignedYard = string.IsNullOrWhiteSpace(input.AssignedYard)
            ? null
            : UserPersonaService.NormalizeYardName(input.AssignedYard) ?? input.AssignedYard.Trim();
        existing.AllowedModulesCsv = NormalizeAllowedModulesCsv(input.SelectedModules, input.AllowedModulesCsv, roleCategory);
        existing.CanManageScmOrders = HubDbInitializer.IsProtectedDevUser(existing) || input.CanManageScmOrders;
        existing.CanApproveDepartmentExit = HubDbInitializer.IsProtectedDevUser(existing) || input.CanApproveDepartmentExit;
        existing.CanApproveQaAudit = HubDbInitializer.IsProtectedDevUser(existing) || input.CanApproveQaAudit;
        existing.CanApproveMaterialsAdminAudit = HubDbInitializer.IsProtectedDevUser(existing) || input.CanApproveMaterialsAdminAudit;
        existing.IsActive = HubDbInitializer.IsProtectedDevUser(existing) || input.IsActive;
        existing.AvatarBg = NormalizeAvatarColor(input.AvatarBg);
        existing.Notes = JobNumberNormalizer.CleanOptionalText(input.Notes);

        await _hubContext.SaveChangesAsync();

        TempData["HubUsersSuccess"] = $"Updated permissions and profile for {existing.DisplayName}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("ToggleActive")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(int id)
    {
        if (!_personaService.CanManageHubUsers)
        {
            return Forbid();
        }

        var user = await _hubContext.HubUsers.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null)
        {
            TempData["HubUsersError"] = "Global User record not found.";
            return RedirectToAction(nameof(Index));
        }

        if (HubDbInitializer.IsProtectedDevUser(user))
        {
            TempData["HubUsersError"] = "The primary Dev Admin account (Aaron Victoria) is protected and cannot be disabled.";
            return RedirectToAction(nameof(Index));
        }

        user.IsActive = !user.IsActive;
        await _hubContext.SaveChangesAsync();

        TempData["HubUsersSuccess"] = $"{user.DisplayName} is now {(user.IsActive ? "Active" : "Inactive")}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("ExportCsv")]
    public async Task<IActionResult> ExportCsv(
        string? search = null,
        string? department = null,
        string? role = null,
        string? yard = null,
        bool activeOnly = false)
    {
        if (!_personaService.CanManageHubUsers)
        {
            return Forbid();
        }

        var allUsers = await _hubContext.HubUsers
            .AsNoTracking()
            .OrderBy(u => u.EmployeeCode)
            .ThenBy(u => u.DisplayName)
            .ToListAsync();

        var filtered = FilterUsers(allUsers, search, department, role, yard, activeOnly);

        var sb = new StringBuilder();
        sb.AppendLine("UserKey,EmployeeCode,DisplayName,Email,Initials,RoleTitle,RoleCategory,Department,AssignedYard,AllowedModulesCsv,CanManageScmOrders,CanApproveDepartmentExit,CanApproveQaAudit,CanApproveMaterialsAdminAudit,IsActive,Notes");

        foreach (var u in filtered)
        {
            sb.AppendLine(string.Join(",",
                UrlSafetyHelper.SanitizeCsvCell(u.UserKey),
                UrlSafetyHelper.SanitizeCsvCell(u.EmployeeCode),
                UrlSafetyHelper.SanitizeCsvCell(u.DisplayName),
                UrlSafetyHelper.SanitizeCsvCell(u.Email),
                UrlSafetyHelper.SanitizeCsvCell(u.Initials),
                UrlSafetyHelper.SanitizeCsvCell(u.RoleTitle),
                UrlSafetyHelper.SanitizeCsvCell(u.RoleCategory),
                UrlSafetyHelper.SanitizeCsvCell(u.Department),
                UrlSafetyHelper.SanitizeCsvCell(u.AssignedYard ?? "All Yards"),
                UrlSafetyHelper.SanitizeCsvCell(u.AllowedModulesCsv),
                u.CanManageScmOrders ? "true" : "false",
                u.CanApproveDepartmentExit ? "true" : "false",
                u.CanApproveQaAudit ? "true" : "false",
                u.CanApproveMaterialsAdminAudit ? "true" : "false",
                u.IsActive ? "true" : "false",
                UrlSafetyHelper.SanitizeCsvCell(u.Notes)));
        }

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return File(bytes, "text/csv", $"alstar_global_user_log_{DateTime.UtcNow:yyyyMMdd_HHmm}.csv");
    }

    private static IEnumerable<HubUserRecord> FilterUsers(
        IEnumerable<HubUserRecord> users,
        string? search,
        string? department,
        string? role,
        string? yard,
        bool activeOnly)
    {
        var query = users;

        if (activeOnly)
        {
            query = query.Where(u => u.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(u =>
                u.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                u.Email.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                u.EmployeeCode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                u.UserKey.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                u.RoleTitle.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(department))
        {
            query = query.Where(u => string.Equals(u.Department, department.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(role))
        {
            query = query.Where(u => string.Equals(u.RoleCategory, role.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(yard))
        {
            if (string.Equals(yard, "Global", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(u => string.IsNullOrWhiteSpace(u.AssignedYard));
            }
            else
            {
                var normYard = UserPersonaService.NormalizeYardName(yard) ?? yard.Trim();
                query = query.Where(u => string.Equals(u.AssignedYard, normYard, StringComparison.OrdinalIgnoreCase));
            }
        }

        return query;
    }

    private static string BuildUserKey(string? rawKey, string displayName)
    {
        var seed = string.IsNullOrWhiteSpace(rawKey) ? displayName : rawKey;
        var slug = NonSlugRegex.Replace(seed.Trim().ToLowerInvariant().Replace(' ', '-'), "-").Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? $"user-{Guid.NewGuid():N}"[..12] : slug;
    }

    private static string DeriveInitials(string? rawInitials, string displayName)
    {
        if (!string.IsNullOrWhiteSpace(rawInitials))
        {
            var clean = rawInitials.Trim().ToUpperInvariant();
            return clean.Length > 4 ? clean[..4] : clean;
        }

        var parts = displayName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length >= 2)
        {
            return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
        }
        return parts.Length == 1 && parts[0].Length >= 2
            ? parts[0][..2].ToUpperInvariant()
            : "AL";
    }

    private static string NormalizeAllowedModulesCsv(string[]? selectedModules, string? rawCsv, string roleCategory)
    {
        var list = new List<string>();
        if (selectedModules != null && selectedModules.Length > 0)
        {
            foreach (var m in selectedModules)
            {
                var clean = m.Trim().ToLowerInvariant();
                if (!string.IsNullOrWhiteSpace(clean) && !list.Contains(clean, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(clean);
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(rawCsv))
        {
            foreach (var part in rawCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var clean = part.ToLowerInvariant();
                if (!list.Contains(clean, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(clean);
                }
            }
        }

        if (list.Count == 0)
        {
            return roleCategory.ToUpperInvariant() switch
            {
                "DEVADMIN" or "IT" => "materials,ithelpdesk,administration,estimating,fabrication",
                "HR" or "PAYROLL" => "administration",
                "ESTIMATING" or "ACCOUNTSPAYABLE" => "estimating",
                "FABRICATION" => "fabrication",
                _ => "materials"
            };
        }

        return string.Join(",", list);
    }

    private static string DeriveDefaultDepartment(string roleCategory) => roleCategory.ToUpperInvariant() switch
    {
        "DEVADMIN" or "IT" => "IT & Systems",
        "HR" or "PAYROLL" => "HR & Administration",
        "ESTIMATING" or "ACCOUNTSPAYABLE" => "Estimating & Finance",
        "FABRICATION" => "Shop Fabrication",
        "QA" => "Quality Assurance",
        "SCM" or "PM" or "DRAFTING" => "Project Controls & SCM",
        _ => "Materials & Logistics"
    };

    private static string NormalizeAvatarColor(string? color)
    {
        if (!string.IsNullOrWhiteSpace(color) && Regex.IsMatch(color.Trim(), @"^#[0-9A-Fa-f]{6}$"))
        {
            return color.Trim();
        }
        return "#0d6efd";
    }
}
