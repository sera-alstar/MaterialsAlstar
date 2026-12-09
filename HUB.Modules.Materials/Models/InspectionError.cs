using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaterialsAlstar.Models;

public class InspectionError
{
    public int Id { get; set; }
    public int ReceivingLogEntryId { get; set; }
    public string ErrorId { get; set; } = string.Empty; // Canonical ID e.g. ERR-251078-AS-SN-0001
    public string InspectionId { get; set; } = string.Empty;
    public string OrderId { get; set; } = string.Empty;
    public string PurchaserType { get; set; } = "AS"; // AS, CS, IY

    // Core Shipment Information
    public string JpKey { get; set; } = string.Empty;
    public string? JobNumber { get; set; }
    public string PoNumber { get; set; } = string.Empty;
    public string VendorName { get; set; } = string.Empty;
    public string PackingSlipNumber { get; set; } = string.Empty;
    public string? InspectorName { get; set; }
    public DateTime ArrivalDate { get; set; } = DateTime.Now;
    public DateTime? DateInspected { get; set; }

    // QC Check Status: If QC has checked the shipment
    public bool IsQcChecked { get; set; } = false;
    public DateTime? QcCheckedAt { get; set; }
    public string? QcNotes { get; set; }

    // SCM Submission Status: If/when the shipment has been submitted to SCM
    public bool IsSubmittedToScm { get; set; } = false;
    public DateTime? ScmSubmittedAt { get; set; }
    public string? ScmNotes { get; set; }

    // Error & Discrepancy Details
    public string ErrorType { get; set; } = "Discrepancy"; // e.g. "Quantity Shortage", "Quantity Overage", "Damaged Goods", "Description Mismatch", "Missing MTR / Paperwork", "Spec / Quality Issue"
    public string ErrorDescription { get; set; } = string.Empty;
    public string Severity { get; set; } = "Medium"; // "High", "Medium", "Low"
    [JsonConverter(typeof(FlexibleNullableIntJsonConverter))]
    public int? AffectedLineNumber { get; set; }
    public string? BomId { get; set; }
    public decimal? QuantityOrdered { get; set; }
    public decimal? QuantityDue { get; set; }
    public decimal? QuantityReceived { get; set; }

    // Resolution Details
    public string Status { get; set; } = "Open"; // "Open", "In Review", "Resolved"
    public bool IsResolved { get; set; } = false;
    public DateTime? ResolvedAt { get; set; }
    public string? ResolvedBy { get; set; }
    public string? ResolutionAction { get; set; } // e.g. "Vendor Credit Requested", "Replacement PO Issued", "Accepted on Deviation Waiver", "Quarantined", "SCM Adjusted"
    public string? ResolutionNotes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    // Multi-stage horizontal routing & Quarantine tracking
    public string BallInCourt { get; set; } = "Materials / QA Admin"; // "Recognized", "Materials / QA Admin", "Project Manager", "Vendor", "Client", "Resolved"
    public string? ItemDescription { get; set; }
    public string? HeatNumber { get; set; }
    public string? RoutingHistoryJson { get; set; }
    public bool IsQuarantinedInInventory { get; set; } = false;
    public int? QuarantineMaterialItemId { get; set; }

    // Multi-yard & inter-yard transfer error visibility
    public string OrderSuffix { get; set; } = "C";
    public string YardName { get; set; } = "Shep North";
    public string? OriginYard { get; set; }
    public int? SourceBolId { get; set; }
    public int? ExpectedOrderId { get; set; }
    public string CustomFieldsJson { get; set; } = string.Empty;

    /// <summary>
    /// Parses a PO line number string (e.g. "1", "1.00", "2.00") into a positive integer line number,
    /// returning null when blank, non-numeric, or non-positive (representing a whole-shipment discrepancy).
    /// </summary>
    public static int? ParseLineNumber(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intVal))
        {
            return intVal > 0 ? intVal : null;
        }

        if (decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out var decVal))
        {
            var truncated = (int)Math.Truncate(decVal);
            return truncated > 0 ? truncated : null;
        }

        return null;
    }
}

/// <summary>
/// Deserializes nullable integer line numbers from JSON numbers, null, or legacy string values (e.g. "1.00")
/// while always serializing standard JSON integers or null.
/// </summary>
public sealed class FlexibleNullableIntJsonConverter : JsonConverter<int?>
{
    public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => null,
            JsonTokenType.Number => reader.TryGetInt32(out var intVal)
                ? intVal
                : (reader.TryGetDecimal(out var decVal) ? (int)Math.Truncate(decVal) : null),
            JsonTokenType.String => InspectionError.ParseLineNumber(reader.GetString()),
            _ => throw new JsonException($"Unexpected token {reader.TokenType} when parsing nullable integer.")
        };
    }

    public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
    {
        if (value.HasValue)
        {
            writer.WriteNumberValue(value.Value);
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}

