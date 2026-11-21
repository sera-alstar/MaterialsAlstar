using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;

namespace MaterialsAlstar.Services;

public class RoutingHistoryEntry
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string FromStage { get; set; } = string.Empty;
    public string ToStage { get; set; } = string.Empty;
    public string Actor { get; set; } = string.Empty;
    public string? Note { get; set; }
}

public interface IErrorLogService
{
    List<RoutingHistoryEntry> GetRoutingHistory(InspectionError error);
    void AppendRoutingHistory(InspectionError error, string fromStage, string toStage, string actor, string? note);
    Task RouteErrorAsync(InspectionError error, string toStage, string actor, string? note);
    bool ShouldQuarantine(InspectionError error);
    Task SyncQuarantineInventoryAsync(InspectionError error, string? releaseBin = null);
    Task ReconcileErrorsWithInspectionLinesAsync();
}

public class ErrorLogService : IErrorLogService
{
    private readonly AppDbContext _context;

    public ErrorLogService(AppDbContext context)
    {
        _context = context;
    }

    public List<RoutingHistoryEntry> GetRoutingHistory(InspectionError error)
    {
        if (string.IsNullOrWhiteSpace(error.RoutingHistoryJson))
        {
            return new List<RoutingHistoryEntry>();
        }

        try
        {
            return JsonSerializer.Deserialize<List<RoutingHistoryEntry>>(error.RoutingHistoryJson)
                   ?? new List<RoutingHistoryEntry>();
        }
        catch
        {
            return new List<RoutingHistoryEntry>();
        }
    }

    public void AppendRoutingHistory(InspectionError error, string fromStage, string toStage, string actor, string? note)
    {
        var history = GetRoutingHistory(error);
        history.Add(new RoutingHistoryEntry
        {
            Timestamp = DateTime.Now,
            FromStage = fromStage,
            ToStage = toStage,
            Actor = string.IsNullOrWhiteSpace(actor) ? "Aaron Victoria" : actor.Trim(),
            Note = note?.Trim()
        });

        error.RoutingHistoryJson = JsonSerializer.Serialize(history);
    }

    public async Task RouteErrorAsync(InspectionError error, string toStage, string actor, string? note)
    {
        var currentStage = string.IsNullOrWhiteSpace(error.BallInCourt) ? "Materials / QA Admin" : error.BallInCourt;
        error.BallInCourt = toStage.Trim();
        AppendRoutingHistory(error, currentStage, error.BallInCourt, actor, note);
        await _context.SaveChangesAsync();
    }

    public bool ShouldQuarantine(InspectionError error)
    {
        // Avoid creating a Quarantine stock row for pure 0-received shortages where 0 physical pieces landed unless explicitly damaged/flagged
        if (string.Equals(error.ErrorType, "Quantity Shortage", StringComparison.OrdinalIgnoreCase) &&
            (error.QuantityReceived == null || error.QuantityReceived <= 0) &&
            !error.ErrorType.Contains("Damage", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    public async Task SyncQuarantineInventoryAsync(InspectionError error, string? releaseBin = null)
    {
        // 1. If resolved with Approved for Use or Approved on Deviation, release linked Quarantine MaterialItem
        if (error.IsResolved &&
            (string.Equals(error.ResolutionAction, "Approved for Use", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(error.ResolutionAction, "Approved on Deviation", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(error.ResolutionAction, "Engineering Deviation Waiver Approved", StringComparison.OrdinalIgnoreCase)))
        {
            MaterialItem? linkedMat = null;
            if (error.QuarantineMaterialItemId.HasValue)
            {
                linkedMat = await _context.Materials.FindAsync(error.QuarantineMaterialItemId.Value);
            }

            if (linkedMat == null)
            {
                linkedMat = await _context.Materials.FirstOrDefaultAsync(m => m.LinkedErrorId == error.Id);
            }

            if (linkedMat != null)
            {
                linkedMat.TransactionType = "Rec";
                linkedMat.Status = "Released from Quarantine";
                linkedMat.BinLocation = !string.IsNullOrWhiteSpace(releaseBin)
                    ? releaseBin.Trim()
                    : (!string.IsNullOrWhiteSpace(linkedMat.BinLocation) && linkedMat.BinLocation != "Quarantine"
                        ? linkedMat.BinLocation
                        : "Walkway");

                linkedMat.Notes = string.IsNullOrWhiteSpace(linkedMat.Notes)
                    ? $"[Released from Quarantine]: {error.ResolutionAction}"
                    : $"{linkedMat.Notes} | [Released from Quarantine]: {error.ResolutionAction}";

                error.IsQuarantinedInInventory = false;
                await _context.SaveChangesAsync();
            }
            return;
        }

        // 2. If not resolved (or resolved with non-release action), ensure physical discrepancy is quarantined
        if (!error.IsResolved && ShouldQuarantine(error))
        {
            MaterialItem? existingMat = null;

            if (error.QuarantineMaterialItemId.HasValue)
            {
                existingMat = await _context.Materials.FindAsync(error.QuarantineMaterialItemId.Value);
            }

            if (existingMat == null)
            {
                existingMat = await _context.Materials.FirstOrDefaultAsync(m => m.LinkedErrorId == error.Id);
            }

            // Cross-log check with ReceivingLogEntry: avoid duplicate if receiving log created quarantine row
            if (existingMat == null && error.ReceivingLogEntryId > 0)
            {
                var slip = error.PackingSlipNumber?.Trim() ?? string.Empty;
                var po = error.PoNumber?.Trim() ?? string.Empty;
                var heat = error.HeatNumber?.Trim() ?? string.Empty;

                existingMat = await _context.Materials.FirstOrDefaultAsync(m =>
                    m.TransactionType == "Quarantine" &&
                    m.FormNumber == slip &&
                    m.PoNumber == po &&
                    (string.IsNullOrEmpty(heat) || m.HeatNumber == heat));
            }

            if (existingMat != null)
            {
                // Link and update safely without creating duplicate
                existingMat.LinkedErrorId = error.Id;
                if (!string.IsNullOrWhiteSpace(error.HeatNumber) && string.IsNullOrWhiteSpace(existingMat.HeatNumber))
                {
                    existingMat.HeatNumber = error.HeatNumber.Trim();
                }
                if (!string.IsNullOrWhiteSpace(error.ItemDescription) && string.IsNullOrWhiteSpace(existingMat.Description))
                {
                    existingMat.Description = error.ItemDescription.Trim();
                }
                error.QuarantineMaterialItemId = existingMat.Id;
                error.IsQuarantinedInInventory = (existingMat.TransactionType == "Quarantine");
                await _context.SaveChangesAsync();
            }
            else
            {
                // Create new Quarantine MaterialItem
                var mat = new MaterialItem
                {
                    JobNumber = !string.IsNullOrWhiteSpace(error.JobNumber) ? error.JobNumber.Trim() : "251078",
                    PoNumber = error.PoNumber?.Trim() ?? string.Empty,
                    ReceiverId = error.InspectorName ?? "Receiver",
                    VendorName = error.VendorName?.Trim() ?? string.Empty,
                    Description = !string.IsNullOrWhiteSpace(error.ItemDescription)
                        ? error.ItemDescription.Trim()
                        : (!string.IsNullOrWhiteSpace(error.ErrorDescription) ? error.ErrorDescription.Trim() : "Quarantined Material"),
                    BomId = error.BomId?.Trim() ?? string.Empty,
                    QuantityShipped = error.QuantityOrdered ?? 0,
                    QuantityReceived = error.QuantityReceived ?? (error.QuantityDue ?? 1),
                    Unit = "EA",
                    HeatNumber = error.HeatNumber?.Trim() ?? string.Empty,
                    BinLocation = "Quarantine",
                    ReceivedBy = error.InspectorName ?? "Receiver",
                    ReceivedDate = error.ArrivalDate,
                    Status = "Quarantine",
                    TransactionType = "Quarantine",
                    FormNumber = error.PackingSlipNumber?.Trim() ?? string.Empty,
                    Category = "Quarantine",
                    Notes = $"Quarantined via Inspection Error #{error.Id}: {error.ErrorType} - {error.ErrorDescription}",
                    LinkedErrorId = error.Id
                };

                _context.Materials.Add(mat);
                await _context.SaveChangesAsync();

                error.QuarantineMaterialItemId = mat.Id;
                error.IsQuarantinedInInventory = true;
                await _context.SaveChangesAsync();
            }
        }
    }

    public async Task ReconcileErrorsWithInspectionLinesAsync()
    {
        var allLines = await _context.InspectionLines.ToListAsync();
        var allErrors = await _context.InspectionErrors.ToListAsync();
        var recLogs = await _context.ReceivingLogs.ToDictionaryAsync(r => r.Id);

        bool changed = false;

        // 1. Remove any error tied to a ReceivingLogEntry where no corresponding InspectionLineItem has HasError == true
        foreach (var err in allErrors.Where(e => e.ReceivingLogEntryId > 0).ToList())
        {
            var matchingErrorLine = allLines.FirstOrDefault(l =>
                l.ReceivingLogEntryId == err.ReceivingLogEntryId &&
                l.HasError &&
                (string.IsNullOrWhiteSpace(err.AffectedLineNumber) ||
                 string.Equals(l.PoLineNumber?.Trim(), err.AffectedLineNumber.Trim(), StringComparison.OrdinalIgnoreCase)));

            if (matchingErrorLine == null)
            {
                _context.InspectionErrors.Remove(err);
                changed = true;
            }
        }

        if (changed)
        {
            await _context.SaveChangesAsync();
            changed = false;
        }

        // Reload error list after removals
        allErrors = await _context.InspectionErrors.ToListAsync();

        // 2. Ensure every InspectionLineItem with HasError == true has an entry in InspectionErrors
        foreach (var l in allLines.Where(x => x.HasError))
        {
            string lineNum = !string.IsNullOrWhiteSpace(l.PoLineNumber) ? l.PoLineNumber.Trim() : "1.00";
            var existingErr = allErrors.FirstOrDefault(e =>
                e.ReceivingLogEntryId == l.ReceivingLogEntryId &&
                string.Equals(e.AffectedLineNumber?.Trim(), lineNum, StringComparison.OrdinalIgnoreCase));

            if (existingErr != null)
            {
                // Update HeatNumber and ItemDescription if missing, preserving existing BallInCourt and RoutingHistoryJson
                bool updated = false;
                if (string.IsNullOrWhiteSpace(existingErr.HeatNumber) && !string.IsNullOrWhiteSpace(l.HeatNumber))
                {
                    existingErr.HeatNumber = l.HeatNumber.Trim();
                    updated = true;
                }
                if (string.IsNullOrWhiteSpace(existingErr.ItemDescription) && !string.IsNullOrWhiteSpace(l.ItemDescription))
                {
                    existingErr.ItemDescription = l.ItemDescription.Trim();
                    updated = true;
                }
                if (updated)
                {
                    changed = true;
                }

                // If not yet quarantined in inventory, sync idempotently
                if (!existingErr.IsResolved && !existingErr.IsQuarantinedInInventory && ShouldQuarantine(existingErr))
                {
                    await SyncQuarantineInventoryAsync(existingErr);
                }
            }
            else if (recLogs.TryGetValue(l.ReceivingLogEntryId, out var entry))
            {
                bool hasQtyShortage = l.QuantityReceivedThisShipment < l.QuantityDue && l.QuantityDue > 0;
                bool hasQtyOverage = l.QuantityReceivedThisShipment > l.QuantityDue;
                bool hasDescMismatch = !l.IsDescriptionMatched && l.QuantityReceivedThisShipment > 0;

                string errType = hasDescMismatch ? "Description Mismatch" :
                                 hasQtyShortage ? "Quantity Shortage" :
                                 hasQtyOverage ? "Quantity Overage" : "Spec / Quality Issue";

                string desc = hasQtyShortage
                    ? $"Quantity shortage on Line {lineNum} ({l.ItemDescription}): expected {l.QuantityDue} {l.UnitOfMeasure}, received {l.QuantityReceivedThisShipment} {l.UnitOfMeasure} ({l.QuantityDue - l.QuantityReceivedThisShipment} short)."
                    : (!string.IsNullOrWhiteSpace(l.Notes)
                        ? $"Error on Line {lineNum} ({l.ItemDescription}): {l.Notes}"
                        : $"Error flagged on Line {lineNum} ({l.ItemDescription}) during receiving inspection.");

                var newErr = new InspectionError
                {
                    ReceivingLogEntryId = entry.Id,
                    JpKey = entry.JpKey,
                    JobNumber = entry.JobNumber ?? "251078",
                    PoNumber = entry.PoNumber,
                    VendorName = entry.VendorName,
                    PackingSlipNumber = entry.PackingSlipNumber,
                    InspectorName = entry.ReceiverName ?? "Receiver",
                    ArrivalDate = entry.ArrivalDateTime,
                    DateInspected = entry.ReceiveEndTime ?? entry.ReceiveStartTime ?? DateTime.Now,
                    IsQcChecked = entry.QcMtrCheck == "Complete",
                    QcNotes = entry.QcMtrComments,
                    IsSubmittedToScm = entry.IsSubmittedToScm,
                    ScmSubmittedAt = entry.ScmSubmittedAt,
                    ErrorType = errType,
                    ErrorDescription = desc,
                    Severity = hasQtyShortage || hasDescMismatch ? "High" : "Medium",
                    AffectedLineNumber = lineNum,
                    BomId = l.BomId,
                    QuantityOrdered = l.QuantityOrdered,
                    QuantityDue = l.QuantityDue,
                    QuantityReceived = l.QuantityReceivedThisShipment,
                    ItemDescription = l.ItemDescription,
                    HeatNumber = l.HeatNumber,
                    BallInCourt = "Materials / QA Admin",
                    Status = "Open",
                    IsResolved = false,
                    CreatedAt = DateTime.Now
                };

                AppendRoutingHistory(newErr, "Recognized", "Materials / QA Admin", entry.ReceiverName ?? "Receiver", "Error flagged during receiving inspection.");

                _context.InspectionErrors.Add(newErr);
                await _context.SaveChangesAsync();

                // Idempotently create quarantine entry if applicable
                await SyncQuarantineInventoryAsync(newErr);
            }
        }

        if (changed)
        {
            await _context.SaveChangesAsync();
        }
    }
}
