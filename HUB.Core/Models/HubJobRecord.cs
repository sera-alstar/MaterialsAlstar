using System.ComponentModel.DataAnnotations;

namespace HUB.Core.Models;

/// <summary>
/// Global AlstarHUB Active Job directory record shared across all modules (hub_jobs).
/// Enforces strictly 6-digit JobNumber ("251078") decoupled from billing/region/internal suffix codes.
/// </summary>
public class HubJobRecord
{
    public int Id { get; set; }

    [Required]
    [MaxLength(16)]
    public string JobNumber { get; set; } = string.Empty;

    /// <summary>
    /// Comma-separated billing/order suffix letters observed on the Job Board for this 6-digit contract
    /// (e.g. "C", "L", "C, A", "B", "S", "U", "Z").
    /// </summary>
    [MaxLength(32)]
    public string ActiveSuffixes { get; set; } = "C";

    [Required]
    [MaxLength(120)]
    public string ClientName { get; set; } = string.Empty;

    [MaxLength(200)]
    public string ClientLegalName { get; set; } = string.Empty;

    [MaxLength(240)]
    public string ProjectName { get; set; } = string.Empty;

    [MaxLength(120)]
    public string ProjectManager { get; set; } = string.Empty;

    [MaxLength(160)]
    public string ProjectController { get; set; } = string.Empty;

    /// <summary>
    /// Project build province/country: "Alberta", "BC", "Saskatchewan", or "United States".
    /// </summary>
    [MaxLength(80)]
    public string ProvinceOrCountry { get; set; } = "Alberta";

    /// <summary>
    /// Site ordering/billing suffix letter tied to ProvinceOrCountry:
    /// A = Alberta, B = BC, S = Saskatchewan, U = United States.
    /// (Alstar shop/yard orders use C for Shep North/Shep South/Fulton, L for Leduc, Z for Alstar internal.)
    /// </summary>
    [MaxLength(4)]
    public string RegionSuffix { get; set; } = "A";

    [MaxLength(120)]
    public string PrimaryYard { get; set; } = "Shep North";

    [MaxLength(80)]
    public string ProjectLocation { get; set; } = "Shop Calgary";

    [MaxLength(120)]
    public string ProjectWorkType { get; set; } = string.Empty;

    [MaxLength(60)]
    public string JobBoardType { get; set; } = string.Empty;

    [MaxLength(120)]
    public string LsdLocation { get; set; } = string.Empty;

    [MaxLength(120)]
    public string SiteSupervisor { get; set; } = string.Empty;

    [MaxLength(60)]
    public string EstimateNumber { get; set; } = string.Empty;

    [MaxLength(40)]
    public string ContractNumber { get; set; } = string.Empty;

    [MaxLength(80)]
    public string ShopChargeType { get; set; } = string.Empty;

    [MaxLength(80)]
    public string FieldChargeType { get; set; } = string.Empty;

    [MaxLength(160)]
    public string SiteName { get; set; } = string.Empty;

    [MaxLength(40)]
    public string Status { get; set; } = "Active"; // "New", "Active", "Soft Closed", "Hard Closed", "On Hold"

    [MaxLength(160)]
    public string ProjectGroupEmail { get; set; } = string.Empty;

    [MaxLength(120)]
    public string ClientContactName { get; set; } = string.Empty;

    public DateTime? ActiveDate { get; set; }

    [MaxLength(120)]
    public string GsidMmtId { get; set; } = string.Empty;

    [MaxLength(120)]
    public string GsidQcprId { get; set; } = string.Empty;

    [MaxLength(120)]
    public string GsidQcpr2Id { get; set; } = string.Empty;

    [MaxLength(120)]
    public string GsidInvId { get; set; } = string.Empty;

    [MaxLength(500)]
    public string Notes { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public string CustomFieldsJson { get; set; } = string.Empty;
}
