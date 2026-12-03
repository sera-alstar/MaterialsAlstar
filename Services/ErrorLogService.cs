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
    Task<(bool Success, string? ErrorMessage)> ResolveErrorAsync(
        InspectionError error,
        string resolutionAction,
        string resolutionNotes,
        string resolvedBy,
        bool markQcChecked,
        string? qcNotes,
        bool markScmSubmitted,
        DateTime? scmSubmittedAt,
        string? scmNotes,
        string? releaseBin = null,
        string? releaseBinDetail = null);
    bool ShouldQuarantine(InspectionError error);
    Task SyncQuarantineInventoryAsync(InspectionError error, string? releaseBin = null);
    Task ReconcileErrorsWithInspectionLinesAsync();
}

public class ErrorLogService : IErrorLogService
{
    private readonly AppDbContext _context;

    private static readonly HashSet<string> UnapprovedReceivingStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Pending Admin Verification",
        "Landed - Pending Inspection",
        "In Yard",
        "In Inspection",
        "Inspecting",
        "Pending Admin Approval"
    };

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

    public async Task<(bool Success, string? ErrorMessage)> ResolveErrorAsync(
        InspectionError error,
        string resolutionAction,
        string resolutionNotes,
        string resolvedBy,
        bool markQcChecked,
        string? qcNotes,
        bool markScmSubmitted,
        DateTime? scmSubmittedAt,
        string? scmNotes,
        string? releaseBin = null,
        string? releaseBinDetail = null)
    {
        var effectiveAction = string.IsNullOrWhiteSpace(resolutionAction) ? "Approved for Use" : resolutionAction.Trim();
        string? formattedReleaseBin = null;

        if (IsReleaseResolution(effectiveAction))
        {
            var rawBase = string.IsNullOrWhiteSpace(releaseBin) ? "Walkway" : releaseBin.Trim();
            if (!YardLocationsCatalog.TryFormatLocation(rawBase, releaseBinDetail, out var formatted, out var locError))
            {
                return (false, locError ?? "Please choose a valid storage location from the 23 standard yard options.");
            }
            formattedReleaseBin = formatted;
        }

        var prevStage = string.IsNullOrWhiteSpace(error.BallInCourt) ? "Materials / QA Admin" : error.BallInCourt;

        error.IsResolved = true;
        error.Status = "Resolved";
        error.BallInCourt = "Resolved";
        error.ResolvedAt = DateTime.Now;
        error.ResolvedBy = string.IsNullOrWhiteSpace(resolvedBy) ? "Aaron Victoria" : resolvedBy.Trim();
        error.ResolutionAction = effectiveAction;
        error.ResolutionNotes = resolutionNotes?.Trim();

        AppendRoutingHistory(
            error,
            prevStage,
            "Resolved",
            error.ResolvedBy,
            $"{error.ResolutionAction}: {error.ResolutionNotes}");

        if (markQcChecked)
        {
            error.IsQcChecked = true;
            error.QcCheckedAt ??= DateTime.Now;
            if (!string.IsNullOrWhiteSpace(qcNotes))
            {
                error.QcNotes = qcNotes.Trim();
            }
        }

        if (markScmSubmitted)
        {
            error.IsSubmittedToScm = true;
            error.ScmSubmittedAt = scmSubmittedAt ?? DateTime.Now;
            if (!string.IsNullOrWhiteSpace(scmNotes))
            {
                error.ScmNotes = scmNotes.Trim();
            }
        }

        // Automatic Yard-Scoped Quarantine Release / Disposal Sync
        await SyncQuarantineInventoryAsync(error, formattedReleaseBin);

        // Sync with linked ReceivingLogEntry if present
        if (error.ReceivingLogEntryId > 0)
        {
            var entry = await _context.ReceivingLogs.FindAsync(error.ReceivingLogEntryId);
            if (entry != null)
            {
                if (markQcChecked)
                {
                    entry.QcMtrCheck = "Complete";
                    if (!string.IsNullOrWhiteSpace(qcNotes))
                    {
                        entry.QcMtrComments = qcNotes.Trim();
                    }
                }

                if (markScmSubmitted)
                {
                    entry.IsSubmittedToScm = true;
                    entry.ScmSubmittedAt = error.ScmSubmittedAt;
                    if (!string.IsNullOrWhiteSpace(scmNotes))
                    {
                        entry.ScmNotes = scmNotes.Trim();
                    }
                }

                entry.Notes = string.IsNullOrWhiteSpace(entry.Notes)
                    ? $"[Inspection Error Resolved]: {error.ResolutionAction} - {error.ResolutionNotes}"
                    : $"{entry.Notes} | [Inspection Error Resolved]: {error.ResolutionAction}";
            }
        }

        await _context.SaveChangesAsync();
        return (true, null);
    }

    public bool ShouldQuarantine(InspectionError error)
    {
        // Pure Quantity Shortages never lock received good units into Quarantine
        if (string.Equals(error.ErrorType, "Quantity Shortage", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    public static bool IsReleaseResolution(string? resolutionAction)
    {
        if (string.IsNullOrWhiteSpace(resolutionAction)) return false;

        return string.Equals(resolutionAction, "Approved for Use", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(resolutionAction, "Approved on Deviation", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(resolutionAction, "Engineering Deviation Waiver Approved", StringComparison.OrdinalIgnoreCase) ||
               resolutionAction.Contains("Accepted As-Is", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTerminalDisposalResolution(string? resolutionAction)
    {
        if (string.IsNullOrWhiteSpace(resolutionAction)) return false;

        return string.Equals(resolutionAction, "Return to Vendor (RMA)", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(resolutionAction, "Scrapped / Reordered", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(resolutionAction, "Vendor Credit / SCM Adjusted", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(resolutionAction, "Sent for Repair", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(resolutionAction, "Replacements Shipped", StringComparison.OrdinalIgnoreCase);
    }

    public async Task SyncQuarantineInventoryAsync(InspectionError error, string? releaseBin = null)
    {
        var effectiveYard = string.IsNullOrWhiteSpace(error.YardName) ? "Shep North" : error.YardName.Trim();
        var effectiveOriginYard = string.IsNullOrWhiteSpace(error.OriginYard) ? null : error.OriginYard.Trim();

        // 1. If resolved with Approved for Use / Approved on Deviation / Accepted As-Is, release linked Quarantine MaterialItem into Rec
        if (error.IsResolved && IsReleaseResolution(error.ResolutionAction))
        {
            var linkedMat = await FindLinkedMaterialAsync(error, effectiveYard);
            if (linkedMat != null)
            {
                linkedMat.YardName = effectiveYard;
                linkedMat.OriginYard ??= effectiveOriginYard;
                linkedMat.TransactionType = "Rec";
                linkedMat.Status = "Released from Quarantine";
                linkedMat.IsQaApproved = true;
                linkedMat.PreviousBinLocation = linkedMat.BinLocation;
                linkedMat.BinLocation = !string.IsNullOrWhiteSpace(releaseBin)
                    ? releaseBin.Trim()
                    : (!string.IsNullOrWhiteSpace(linkedMat.BinLocation) &&
                       !string.Equals(linkedMat.BinLocation, "Quarantine", StringComparison.OrdinalIgnoreCase)
                        ? linkedMat.BinLocation
                        : "Walkway");

                linkedMat.Notes = string.IsNullOrWhiteSpace(linkedMat.Notes)
                    ? $"[Released from Quarantine]: {error.ResolutionAction}"
                    : $"{linkedMat.Notes} | [Released from Quarantine]: {error.ResolutionAction}";

                error.QuarantineMaterialItemId = linkedMat.Id;
                error.IsQuarantinedInInventory = false;
                await _context.SaveChangesAsync();
            }
            return;
        }

        // 2. If resolved with a terminal disposal disposition (RMA, Scrapped, Credit, Repair, Replacements), retire Quarantine row to Transfer Out
        if (error.IsResolved && IsTerminalDisposalResolution(error.ResolutionAction))
        {
            var linkedMat = await FindLinkedMaterialAsync(error, effectiveYard);
            if (linkedMat != null && string.Equals(linkedMat.TransactionType, "Quarantine", StringComparison.OrdinalIgnoreCase))
            {
                linkedMat.YardName = effectiveYard;
                linkedMat.OriginYard ??= effectiveOriginYard;
                linkedMat.TransactionType = "Transfer Out";
                linkedMat.Status = error.ResolutionAction!;
                linkedMat.PreviousBinLocation = linkedMat.BinLocation;
                linkedMat.Notes = string.IsNullOrWhiteSpace(linkedMat.Notes)
                    ? $"[Quarantine Retired]: {error.ResolutionAction}"
                    : $"{linkedMat.Notes} | [Quarantine Retired]: {error.ResolutionAction}";

                error.QuarantineMaterialItemId = linkedMat.Id;
                error.IsQuarantinedInInventory = false;
                await _context.SaveChangesAsync();
            }
            else if (error.IsQuarantinedInInventory)
            {
                error.IsQuarantinedInInventory = false;
                await _context.SaveChangesAsync();
            }
            return;
        }

        // 3. If not resolved, ensure physical discrepancy is quarantined inside the error's yard
        if (!error.IsResolved && ShouldQuarantine(error))
        {
            var existingMat = await FindLinkedMaterialAsync(error, effectiveYard);

            if (existingMat != null)
            {
                existingMat.LinkedErrorId = error.Id;
                existingMat.YardName = effectiveYard;
                existingMat.OriginYard ??= effectiveOriginYard;

                if (!string.IsNullOrWhiteSpace(error.HeatNumber) && string.IsNullOrWhiteSpace(existingMat.HeatNumber))
                {
                    existingMat.HeatNumber = error.HeatNumber.Trim();
                }
                if (!string.IsNullOrWhiteSpace(error.ItemDescription) && string.IsNullOrWhiteSpace(existingMat.Description))
                {
                    existingMat.Description = error.ItemDescription.Trim();
                }

                if (string.Equals(existingMat.TransactionType, "Rec", StringComparison.OrdinalIgnoreCase))
                {
                    // Guard against driving AvailableOnHand negative if released stock was already kitted/shipped
                    var linkedQty = existingMat.QuantityReceived > 0 ? existingMat.QuantityReceived : existingMat.QuantityShipped;
                    var available = await ComputeAvailableOnHandAsync(existingMat);

                    if (available < linkedQty)
                    {
                        var consumedNote = $"Stock already consumed (Available: {available} < {linkedQty}); cannot re-quarantine.";
                        error.ResolutionNotes = string.IsNullOrWhiteSpace(error.ResolutionNotes)
                            ? consumedNote
                            : (error.ResolutionNotes.Contains("cannot re-quarantine", StringComparison.OrdinalIgnoreCase)
                                ? error.ResolutionNotes
                                : $"{error.ResolutionNotes} | {consumedNote}");
                        error.QuarantineMaterialItemId = existingMat.Id;
                        error.IsQuarantinedInInventory = false;
                        await _context.SaveChangesAsync();
                        return;
                    }

                    existingMat.PreviousBinLocation = existingMat.BinLocation;
                    existingMat.TransactionType = "Quarantine";
                    existingMat.Status = "Quarantine";
                    existingMat.BinLocation = "Quarantine";
                }
                else if (!string.Equals(existingMat.TransactionType, "Quarantine", StringComparison.OrdinalIgnoreCase))
                {
                    existingMat.PreviousBinLocation = existingMat.BinLocation;
                    existingMat.TransactionType = "Quarantine";
                    existingMat.Status = "Quarantine";
                    existingMat.BinLocation = "Quarantine";
                }

                error.QuarantineMaterialItemId = existingMat.Id;
                error.IsQuarantinedInInventory = true;
                await _context.SaveChangesAsync();
            }
            else
            {
                var invIds = await _context.Materials
                    .Select(m => m.InventoryId)
                    .Where(id => !string.IsNullOrEmpty(id))
                    .ToListAsync();
                bool isIy = error.SourceBolId.HasValue || !string.IsNullOrWhiteSpace(error.OriginYard);
                string qJob = !string.IsNullOrWhiteSpace(error.JobNumber) ? error.JobNumber.Trim() : "251078";
                string qPurch = UniqueIdService.ToPurchaserCode(error.PurchaserType, isIy);
                string qInvId = UniqueIdService.GenerateInventoryId(invIds, qJob, qPurch, effectiveYard, isIy);

                var mat = new MaterialItem
                {
                    InventoryId = qInvId,
                    OrderId = error.OrderId,
                    InspectionId = error.InspectionId,
                    PurchaserType = qPurch,
                    JobNumber = qJob,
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
                    LinkedErrorId = error.Id,
                    YardName = effectiveYard,
                    OriginYard = effectiveOriginYard
                };

                _context.Materials.Add(mat);
                await _context.SaveChangesAsync();

                error.QuarantineMaterialItemId = mat.Id;
                error.IsQuarantinedInInventory = true;
                await _context.SaveChangesAsync();
            }
        }
    }

    private async Task<decimal> ComputeAvailableOnHandAsync(MaterialItem targetMat)
    {
        var targetYard = string.IsNullOrWhiteSpace(targetMat.YardName) ? "Shep North" : targetMat.YardName.Trim();
        var targetGroupKey = GetMaterialGroupKey(targetMat);

        var yardItems = await _context.Materials
            .Where(m => m.YardName == targetYard || (targetYard == "Shep North" && string.IsNullOrEmpty(m.YardName)))
            .ToListAsync();

        decimal net = 0m;
        foreach (var m in yardItems)
        {
            if (!string.Equals(GetMaterialGroupKey(m), targetGroupKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var qty = m.QuantityReceived > 0 ? m.QuantityReceived : m.QuantityShipped;
            var tx = (m.TransactionType ?? string.Empty).Trim();

            if (tx.Equals("Rec", StringComparison.OrdinalIgnoreCase) ||
                tx.Equals("Transfer In", StringComparison.OrdinalIgnoreCase) ||
                tx.Equals("Received", StringComparison.OrdinalIgnoreCase) ||
                tx.Length == 0)
            {
                net += qty;
            }
            else if (tx.Equals("Kitted // Issued", StringComparison.OrdinalIgnoreCase) ||
                     tx.Equals("Transfer Out", StringComparison.OrdinalIgnoreCase) ||
                     tx.Equals("Surplus", StringComparison.OrdinalIgnoreCase) ||
                     tx.Equals("Shipped", StringComparison.OrdinalIgnoreCase) ||
                     tx.Equals("Staged", StringComparison.OrdinalIgnoreCase) ||
                     tx.Equals("Outbound", StringComparison.OrdinalIgnoreCase))
            {
                net -= qty;
            }
        }

        return net;
    }

    private static string GetMaterialGroupKey(MaterialItem m)
    {
        var jobBase = UserPersonaService.NormalizeJobBase(m.JobNumber);
        var jobPrefix = string.IsNullOrEmpty(jobBase) ? string.Empty : $"JOB:{jobBase}|";

        if (!string.IsNullOrWhiteSpace(m.BomId) &&
            !string.Equals(m.BomId.Trim(), "N/A", StringComparison.OrdinalIgnoreCase))
        {
            return jobPrefix + "BOM:" + m.BomId.Trim().ToUpperInvariant();
        }

        return jobPrefix + "DESC:" + (m.Description ?? string.Empty).Trim().ToUpperInvariant();
    }

    private async Task<MaterialItem?> FindLinkedMaterialAsync(InspectionError error, string effectiveYard)
    {
        if (error.QuarantineMaterialItemId.HasValue)
        {
            var byId = await _context.Materials.FindAsync(error.QuarantineMaterialItemId.Value);
            if (byId != null) return byId;
        }

        var byErrorId = await _context.Materials.FirstOrDefaultAsync(m => m.LinkedErrorId == error.Id);
        if (byErrorId != null) return byErrorId;

        // Cross-log lookup with ReceivingLogEntry scoped by YardName so overlapping bins/slips across yards never collide
        if (error.ReceivingLogEntryId > 0)
        {
            var slip = error.PackingSlipNumber?.Trim() ?? string.Empty;
            var po = error.PoNumber?.Trim() ?? string.Empty;
            var heat = error.HeatNumber?.Trim() ?? string.Empty;

            return await _context.Materials.FirstOrDefaultAsync(m =>
                m.TransactionType == "Quarantine" &&
                m.YardName == effectiveYard &&
                m.FormNumber == slip &&
                m.PoNumber == po &&
                (string.IsNullOrEmpty(heat) || m.HeatNumber == heat));
        }

        return null;
    }

    public async Task ReconcileErrorsWithInspectionLinesAsync()
    {
        var allLines = await _context.InspectionLines.ToListAsync();
        var allErrors = await _context.InspectionErrors.ToListAsync();
        var recLogs = await _context.ReceivingLogs.ToDictionaryAsync(r => r.Id);

        bool changed = false;

        // 1. Remove unresolved auto-reconciled errors when their corresponding inspection line(s) exist and are cleared (HasError == false),
        //    and also delete any linked Quarantine MaterialItem so no orphaned Quarantine rows remain.
        foreach (var err in allErrors.Where(e => e.ReceivingLogEntryId > 0 && !e.IsResolved).ToList())
        {
            var entryLines = allLines.Where(l => l.ReceivingLogEntryId == err.ReceivingLogEntryId).ToList();
            if (entryLines.Count == 0)
            {
                continue;
            }

            bool shouldRemove = false;
            if (!string.IsNullOrWhiteSpace(err.AffectedLineNumber))
            {
                var matchingLine = entryLines.FirstOrDefault(l =>
                    string.Equals(l.PoLineNumber?.Trim(), err.AffectedLineNumber.Trim(), StringComparison.OrdinalIgnoreCase));

                if (matchingLine != null && !matchingLine.HasError)
                {
                    shouldRemove = true;
                }
            }
            else if (!entryLines.Any(l => l.HasError))
            {
                shouldRemove = true;
            }

            if (shouldRemove)
            {
                var orphanQuarantine = await _context.Materials
                    .Where(m => m.LinkedErrorId == err.Id && m.TransactionType == "Quarantine")
                    .ToListAsync();
                if (orphanQuarantine.Count > 0)
                {
                    _context.Materials.RemoveRange(orphanQuarantine);
                }

                _context.InspectionErrors.Remove(err);
                changed = true;
            }
        }

        if (changed)
        {
            await _context.SaveChangesAsync();
            changed = false;
            allErrors = await _context.InspectionErrors.ToListAsync();
        }

        // 2. Ensure every InspectionLineItem with HasError == true has an entry in InspectionErrors
        foreach (var l in allLines.Where(x => x.HasError))
        {
            string lineNum = !string.IsNullOrWhiteSpace(l.PoLineNumber) ? l.PoLineNumber.Trim() : "1.00";
            var existingErr = allErrors.FirstOrDefault(e =>
                e.ReceivingLogEntryId == l.ReceivingLogEntryId &&
                string.Equals(e.AffectedLineNumber?.Trim(), lineNum, StringComparison.OrdinalIgnoreCase));

            recLogs.TryGetValue(l.ReceivingLogEntryId, out var entry);
            bool isEntryApproved = entry != null && !UnapprovedReceivingStatuses.Contains(entry.Status);

            if (existingErr != null)
            {
                // Preserve existing BallInCourt, RoutingHistoryJson, and resolution state; fill missing metadata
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
                if (entry != null)
                {
                    if (string.IsNullOrWhiteSpace(existingErr.YardName) && !string.IsNullOrWhiteSpace(entry.YardName))
                    {
                        existingErr.YardName = entry.YardName.Trim();
                        updated = true;
                    }
                    if (string.IsNullOrWhiteSpace(existingErr.OriginYard) && !string.IsNullOrWhiteSpace(entry.OriginYard))
                    {
                        existingErr.OriginYard = entry.OriginYard.Trim();
                        updated = true;
                    }
                    if (!existingErr.SourceBolId.HasValue && entry.SourceBolId.HasValue)
                    {
                        existingErr.SourceBolId = entry.SourceBolId;
                        updated = true;
                    }
                }
                if (updated)
                {
                    changed = true;
                }

                // Do NOT create Quarantine MaterialItems while the ReceivingLogEntry is still unapproved
                if (isEntryApproved && !existingErr.IsResolved && !existingErr.IsQuarantinedInInventory && ShouldQuarantine(existingErr))
                {
                    await SyncQuarantineInventoryAsync(existingErr);
                }
            }
            else if (entry != null)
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

                var existingErrIds = await _context.InspectionErrors
                    .Select(e => e.ErrorId)
                    .Where(id => !string.IsNullOrEmpty(id))
                    .ToListAsync();
                bool isIy = entry.SourceBolId.HasValue || !string.IsNullOrWhiteSpace(entry.OriginYard);
                string errYard = string.IsNullOrWhiteSpace(entry.YardName) ? "Shep North" : entry.YardName.Trim();
                string errPurch = UniqueIdService.ToPurchaserCode(entry.PurchaserType, isIy);
                string newErrId = UniqueIdService.GenerateErrorId(existingErrIds, entry.JobNumber ?? "251078", errPurch, errYard, isIy);

                var newErr = new InspectionError
                {
                    ReceivingLogEntryId = entry.Id,
                    ErrorId = newErrId,
                    InspectionId = entry.InspectionId,
                    OrderId = entry.OrderId,
                    PurchaserType = errPurch,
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
                    YardName = string.IsNullOrWhiteSpace(entry.YardName) ? "Shep North" : entry.YardName.Trim(),
                    OriginYard = string.IsNullOrWhiteSpace(entry.OriginYard) ? null : entry.OriginYard.Trim(),
                    SourceBolId = entry.SourceBolId,
                    CreatedAt = DateTime.Now
                };

                AppendRoutingHistory(newErr, "Recognized", "Materials / QA Admin", entry.ReceiverName ?? "Receiver", "Error flagged during receiving inspection.");

                _context.InspectionErrors.Add(newErr);
                await _context.SaveChangesAsync();

                // Only create Quarantine MaterialItem once ReceivingLogEntry is approved
                if (isEntryApproved)
                {
                    await SyncQuarantineInventoryAsync(newErr);
                }
            }
        }

        if (changed)
        {
            await _context.SaveChangesAsync();
        }
    }
}
