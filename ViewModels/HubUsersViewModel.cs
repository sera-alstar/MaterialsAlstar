using HUB.Core.Models;

namespace MaterialsAlstar.ViewModels;

public class HubUsersViewModel
{
    public List<HubUserRecord> Users { get; set; } = new();
    public string? SearchQuery { get; set; }
    public string? DepartmentFilter { get; set; }
    public string? RoleFilter { get; set; }
    public string? YardFilter { get; set; }
    public bool ActiveOnly { get; set; }

    public int TotalUsers { get; set; }
    public int ActiveUsersCount { get; set; }
    public int AdminAndItCount { get; set; }
    public int YardStaffCount { get; set; }
    public int DepartmentPortalCount { get; set; }

    public string ActiveDatabaseMode { get; set; } = "Live";
    public IReadOnlyList<string> Yards { get; set; } = Array.Empty<string>();
    public IReadOnlyList<string> AvailableDepartments { get; set; } = Array.Empty<string>();
    public IReadOnlyList<string> AvailableRoles { get; } = new[]
    {
        "DevAdmin",
        "IT",
        "HR",
        "Payroll",
        "Estimating",
        "AccountsPayable",
        "Fabrication",
        "SCM",
        "PM",
        "Drafting",
        "QA",
        "Admin",
        "Unloader",
        "Receiver",
        "Kitter"
    };

    public IReadOnlyList<(string Id, string Label)> AvailableModules { get; } = new[]
    {
        ("materials", "Materials & Logistics"),
        ("ithelpdesk", "IT Help Desk"),
        ("administration", "Administration (HR & Payroll)"),
        ("estimating", "Estimating & AP"),
        ("fabrication", "Fabrication & QC")
    };
}

public class HubUserFormInput
{
    public int Id { get; set; }
    public string? UserKey { get; set; }
    public string? EmployeeCode { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? Initials { get; set; }
    public string? RoleTitle { get; set; }
    public string RoleCategory { get; set; } = "Unloader";
    public string? Department { get; set; }
    public string? AssignedYard { get; set; }
    public string[]? SelectedModules { get; set; }
    public string? AllowedModulesCsv { get; set; }
    public bool CanManageScmOrders { get; set; }
    public bool CanApproveDepartmentExit { get; set; }
    public bool CanApproveQaAudit { get; set; }
    public bool CanApproveMaterialsAdminAudit { get; set; }
    public bool IsActive { get; set; } = true;
    public string? AvatarBg { get; set; }
    public string? Notes { get; set; }
}
