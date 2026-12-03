namespace MaterialsAlstar.Models;

public class BolLineItem
{
    public int Id { get; set; }
    public int BillOfLadingId { get; set; }
    public string BolNumber { get; set; } = string.Empty;
    public string BomId { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public string Unit { get; set; } = "EA";
    public string HeatNumber { get; set; } = string.Empty;
    public string SerialOrTagNumber { get; set; } = string.Empty;
    public string SourceLocation { get; set; } = string.Empty;
    public string KittedLocation { get; set; } = string.Empty; // e.g., "Assembly Cart 1", "Pallet 1", "Crate 1", "Box 1"
    public string SpoolBreakdown { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public int? SourceMaterialItemId { get; set; }

    // Additive Pick List & Live Kitting Sync Contracts
    public bool IsCustomLine { get; set; } = false;
    public decimal QuantityPicked { get; set; } = 0m;
    public string KitContainerType { get; set; } = string.Empty; // "Assembly Cart", "Pallet", "Crate", "Box"
    public string StageLocation { get; set; } = string.Empty;
    public decimal? PreviousOrderedQuantity { get; set; } = null;
    public bool WasModifiedByAdmin { get; set; } = false;
    public bool WasRemovedByAdmin { get; set; } = false;
    public bool WasAddedByAdmin { get; set; } = false;
    public bool HasPickedConflict { get; set; } = false;
    public string? AdminEditNote { get; set; } = null;
    public string InventoryId { get; set; } = string.Empty;
    public string OrderId { get; set; } = string.Empty;
    public string CustomFieldsJson { get; set; } = string.Empty;
}
