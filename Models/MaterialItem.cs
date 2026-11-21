namespace MaterialsAlstar.Models;

public class MaterialItem
{
    public int Id { get; set; }
    public string JobNumber { get; set; } = string.Empty;
    public string PoNumber { get; set; } = string.Empty;
    public string ReceiverId { get; set; } = string.Empty;
    public string VendorName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string BomId { get; set; } = string.Empty;
    public decimal QuantityShipped { get; set; }
    public decimal QuantityReceived { get; set; }
    public string Unit { get; set; } = "EA";
    public string HeatNumber { get; set; } = string.Empty;
    public string SerialNumber { get; set; } = string.Empty;
    public string BinLocation { get; set; } = string.Empty;
    public string ReceivedBy { get; set; } = string.Empty;
    public DateTime? ReceivedDate { get; set; }
    public string Status { get; set; } = "Received";

    // Extended Inventory Ledger fields (CNRL - Inventory - 251078.csv & cross-log sync)
    public string TransactionType { get; set; } = "Rec"; // "Rec", "Kitted // Issued", "Transfer Out", "Transfer In", "Surplus", "Quarantine", "Shipped"
    public string FormNumber { get; set; } = string.Empty; // Packing Slip / Form #
    public string Category { get; set; } = string.Empty;
    public string Subcategory { get; set; } = string.Empty;
    public string Dimensions { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public int? LinkedErrorId { get; set; }
    public int? LinkedBolId { get; set; }

    // Multi-yard location, inter-yard transit loop, and kitting exit fields
    public string YardName { get; set; } = "Shep North";
    public string? OriginYard { get; set; }
    public string? DestinationYard { get; set; }
    public string? PreviousBinLocation { get; set; }
    public bool IsOutboundCleared { get; set; } = false;
    public string? KittingType { get; set; } // "Fabrication", "Assembly", "Shiploose"
    public string? ControlNumber { get; set; } // e.g., "10101A"
    public string? Priority { get; set; } // e.g., "101"
    public int? SourceBolLineItemId { get; set; } // Links Staged/Outbound/Transfer In rows to exact BolLineItem for partial-receipt tracking
}
