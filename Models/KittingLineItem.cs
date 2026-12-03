namespace MaterialsAlstar.Models;

/// <summary>
/// Individual pick line on a KittingLogEntry, tracking requested qty, live kitted qty,
/// kit container location (Assembly Cart / Pallet / Crate / Box), canonical staging location,
/// custom lines, and live Admin edit conflict highlighting.
/// </summary>
public class KittingLineItem
{
    public int Id { get; set; }
    public int KittingLogEntryId { get; set; }
    public int BolLineItemId { get; set; }
    public int? SourceMaterialItemId { get; set; }

    public string BomId { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;

    public decimal QuantityOrdered { get; set; }
    public decimal QuantityPicked { get; set; } = 0m;
    public string Unit { get; set; } = "EA";

    public string SourceBinLocation { get; set; } = string.Empty;
    public string AvailableHeatNumbers { get; set; } = string.Empty;
    public string SelectedHeatNumber { get; set; } = string.Empty;

    public string KitContainerType { get; set; } = "Pallet"; // "Assembly Cart", "Pallet", "Crate", "Box"
    public string KitLocation { get; set; } = string.Empty; // e.g., "Assembly Cart 1", "Pallet 2", "Crate 1", "Box 3"
    public string StageLocation { get; set; } = string.Empty; // Canonical 23 locations + conditional detail

    public bool IsCustomLine { get; set; } = false;

    // Live Admin Edit Diff & Conflict Highlighting
    public decimal? PreviousOrderedQuantity { get; set; }
    public bool WasModifiedByAdmin { get; set; } = false;
    public bool WasRemovedByAdmin { get; set; } = false;
    public bool WasAddedByAdmin { get; set; } = false;
    public bool HasPickedConflict { get; set; } = false;
    public string? AdminEditNote { get; set; }

    public string? LastPickedBy { get; set; }
    public DateTime? LastPickedAt { get; set; }
    public string? Notes { get; set; }
    public string InventoryId { get; set; } = string.Empty;
    public string OrderId { get; set; } = string.Empty;
    public string CustomFieldsJson { get; set; } = string.Empty;
}
