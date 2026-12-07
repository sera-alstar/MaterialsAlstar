using System.ComponentModel.DataAnnotations;

namespace HUB.Core.Models;

/// <summary>
/// Global AlstarHUB Employee / User directory & RBAC record shared across all modules (hub_users).
/// Managed in the Global User Log by HR, IT, and DevAdmin.
/// </summary>
public class HubUserRecord
{
    public int Id { get; set; }

    [Required]
    [MaxLength(64)]
    public string UserKey { get; set; } = string.Empty;

    [MaxLength(32)]
    public string EmployeeCode { get; set; } = string.Empty;

    [Required]
    [MaxLength(120)]
    public string DisplayName { get; set; } = string.Empty;

    [Required]
    [MaxLength(180)]
    public string Email { get; set; } = string.Empty;

    [MaxLength(8)]
    public string Initials { get; set; } = string.Empty;

    [MaxLength(120)]
    public string RoleTitle { get; set; } = string.Empty;

    [Required]
    [MaxLength(40)]
    public string RoleCategory { get; set; } = "Unloader"; // DevAdmin, IT, HR, Payroll, Estimating, AccountsPayable, Fabrication, SCM, PM, Drafting, QA, Admin, Unloader, Receiver, Kitter

    [MaxLength(80)]
    public string Department { get; set; } = "Materials & Logistics";

    [MaxLength(64)]
    public string? AssignedYard { get; set; }

    /// <summary>
    /// Comma-separated module IDs granted to this employee (e.g. "materials" or "materials,ithelpdesk,administration,estimating,fabrication").
    /// </summary>
    [MaxLength(240)]
    public string AllowedModulesCsv { get; set; } = "materials";

    public bool CanManageScmOrders { get; set; }
    public bool CanApproveDepartmentExit { get; set; }
    public bool CanApproveQaAudit { get; set; }
    public bool CanApproveMaterialsAdminAudit { get; set; }
    public bool IsActive { get; set; } = true;

    [MaxLength(16)]
    public string AvatarBg { get; set; } = "#0d6efd";

    [MaxLength(500)]
    public string Notes { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public string CustomFieldsJson { get; set; } = string.Empty;
}
