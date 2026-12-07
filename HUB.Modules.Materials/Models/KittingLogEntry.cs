using System.ComponentModel.DataAnnotations;

namespace MaterialsAlstar.Models;

/// <summary>
/// Outgoing Kitting Log entry mirroring ReceivingLogEntry in reverse.
/// Keyed by BOL Number (AOxx.BOLxxx) like a Packing Slip # and strictly scoped to a single Job #.
/// </summary>
public class KittingLogEntry
{
    public int Id { get; set; }

    public int BillOfLadingId { get; set; }

    [Required]
    public string BolNumber { get; set; } = string.Empty; // Packing Slip # equivalent (AO26.BOLxxx)

    public string ClientName { get; set; } = "CNRL";

    [Required]
    public string JobNumber { get; set; } = string.Empty; // Single-job invariant

    [Required]
    public string OriginYard { get; set; } = "Shep North";

    public string OrderSuffix { get; set; } = "C";

    public string? DestinationYard { get; set; }

    /// <summary>
    /// Where material goes upon exiting Materials Department custody:
    /// "Driver / External Client", "Driver / Inter-Yard", "Assembly", "Fabrication",
    /// "Hydro", "Structural", "Paint", "QA", "Subcontractor".
    /// </summary>
    public string DestinationDepartment { get; set; } = "Driver / External Client";

    public string ShipTo { get; set; } = string.Empty;

    public string Type { get; set; } = "Shiploose"; // "Shiploose", "Assembly", "Department Issue"

    public string Priorities { get; set; } = string.Empty;

    /// <summary>
    /// Workflow states:
    /// "Open - Pending Kitting" -> "In Progress - Kitting" -> "Staged - Pending Admin Review"
    /// -> "Approved - Ready for Driver" (if Driver) OR "Complete - Custody Transferred" (if Shop Dept)
    /// -> "Dispatched to Driver" (after Driver sign-off on Shipping).
    /// </summary>
    public string Status { get; set; } = "Open - Pending Kitting";

    public string? AssignedKitter { get; set; }
    public string? StartedByKitter { get; set; }
    public DateTime? StartedAt { get; set; }

    public string? SubmittedByKitter { get; set; }
    public DateTime? SubmittedAt { get; set; }

    public string? ApprovedByAdmin { get; set; }
    public DateTime? ApprovedAt { get; set; }

    public string? CustodyTransferredTo { get; set; }
    public string? CustodyPaperTrailJson { get; set; }

    public int AssemblyCartCount { get; set; } = 0;
    public int PalletCount { get; set; } = 0;
    public int CrateCount { get; set; } = 0;
    public int BoxCount { get; set; } = 0;

    public int RevisionVersion { get; set; } = 1;
    public DateTime? LastAdminEditedAt { get; set; }
    public string? LastAdminEditedBy { get; set; }
    public string? AdminChangeSummary { get; set; }

    public string? Notes { get; set; }
    public DateTime DateCreated { get; set; } = DateTime.UtcNow;
    public string CustomFieldsJson { get; set; } = string.Empty;

    public List<KittingLineItem> LineItems { get; set; } = new();
}
