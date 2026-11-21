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
    public string KittedLocation { get; set; } = string.Empty; // e.g., "Pallet 1", "Crate 1"
    public string SpoolBreakdown { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public int? SourceMaterialItemId { get; set; }
}
