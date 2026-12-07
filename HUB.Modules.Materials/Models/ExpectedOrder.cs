using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using HUB.Core.Services;

namespace MaterialsAlstar.Models;

public sealed class OrderRequestedLineDto
{
    public string LineNumber { get; set; } = string.Empty;
    public string BomId { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public decimal QuantityOrdered { get; set; }
    public string Unit { get; set; } = "EA";
    public string Notes { get; set; } = string.Empty;
}

public class ExpectedOrder
{
    public int Id { get; set; }
    public string OrderId { get; set; } = string.Empty; // Canonical ID e.g. ORD-251078-AS-SN-0001
    public string PurchaserType { get; set; } = "AS"; // "AS" (Alstar Supplied) or "CS" (Client Supplied)
    public string OrderingYard { get; set; } = "SN"; // SN, SS, L, F, S
    public string OrderStage { get; set; } = "Ordered"; // "Requested", "Quoting", "Ordered", "Direct to Site", "Cancelled"
    public string OrderLineItemsJson { get; set; } = string.Empty; // JSON array of OrderRequestedLineDto
    public string RequestedBy { get; set; } = string.Empty; // PC/PM, Drafting requester
    public string QuoteNumber { get; set; } = string.Empty; // SCM Quote reference
    public DateTime? NextExpectedReceivingDate { get; set; }
    public DateTime? ExpectedFulfillmentDate { get; set; }
    public string JobNumber { get; set; } = string.Empty;
    public string PoNumber { get; set; } = string.Empty;
    public string VendorName { get; set; } = string.Empty;
    public string PackingSlipNumber { get; set; } = string.Empty;
    public string LoadType { get; set; } = string.Empty;
    public DateTime? OrderDate { get; set; }
    public DateTime? ExpectedDate { get; set; }
    public bool HasLandedInYard { get; set; }
    public DateTime? ActualArrivalDate { get; set; }
    public string YardStatus { get; set; } = "In Transit"; // "In Transit", "Landed in Yard", "Past Due"
    public string ReceivingStatus { get; set; } = "Not Received"; // "Not Received", "Partially Received", "OS&D / Backorder", "Received"
    public string ClientName { get; set; } = string.Empty;
    public string ProjectManager { get; set; } = string.Empty;
    public string ShipmentNature { get; set; } = string.Empty;
    public bool IsLongLead { get; set; }
    public string Notes { get; set; } = string.Empty;
    public string Unloader { get; set; } = string.Empty;
    public string Receiver { get; set; } = string.Empty;
    public string RecId { get; set; } = string.Empty;
    public string DriveLink { get; set; } = string.Empty;
    public bool IsStructural { get; set; }
    public string OrderSuffix { get; set; } = "C"; // Yard billing/region suffix: C (SN/SS/F), L (Leduc), A/B/S/U (Site)
    public string JpKey => JobNumberNormalizer.BuildJpKey(JobNumber, OrderSuffix, PoNumber);
    public string? BolNumber { get; set; }
    public string? StagingLocation { get; set; }
    public int? PalletCount { get; set; }
    public int? CrateCount { get; set; }
    public int? BoxCount { get; set; }
    public string? PhotoPath { get; set; }

    // Multi-yard & inter-yard transfer fields
    public string DestinationYard { get; set; } = "Shep North";
    public string? OriginYard { get; set; }
    public int? SourceBolId { get; set; }
    public bool IsInterYardTransfer => !string.IsNullOrWhiteSpace(OriginYard) || SourceBolId.HasValue;
    public string CustomFieldsJson { get; set; } = string.Empty;

    [NotMapped]
    public DateTime? EffectiveExpectedDate => NextExpectedReceivingDate ?? ExpectedFulfillmentDate ?? ExpectedDate;

    [NotMapped]
    public string DisplayTrackingId => IsInterYardTransfer && !string.IsNullOrWhiteSpace(BolNumber)
        ? BolNumber!
        : (!string.IsNullOrWhiteSpace(OrderId) ? OrderId : JpKey);

    public static List<OrderRequestedLineDto> ParseLineItems(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new List<OrderRequestedLineDto>();
        try
        {
            return JsonSerializer.Deserialize<List<OrderRequestedLineDto>>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? new List<OrderRequestedLineDto>();
        }
        catch
        {
            return new List<OrderRequestedLineDto>();
        }
    }

    public static string SerializeLineItems(IEnumerable<OrderRequestedLineDto>? lines)
    {
        var list = (lines ?? Array.Empty<OrderRequestedLineDto>())
            .Where(l => !string.IsNullOrWhiteSpace(l.Description) || !string.IsNullOrWhiteSpace(l.BomId))
            .ToList();
        return list.Count == 0 ? string.Empty : JsonSerializer.Serialize(list);
    }
}


