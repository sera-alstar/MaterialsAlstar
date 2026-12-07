using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;

namespace MaterialsAlstar.Services;

public class PickListLineInput
{
    public int? ExistingKittingLineId { get; set; }
    public int? SourceMaterialItemId { get; set; }
    public string? BomId { get; set; }
    public string? Description { get; set; }
    public string? Category { get; set; }
    public decimal Quantity { get; set; }
    public string? Unit { get; set; }
    public string? HeatNumber { get; set; }
    public string? SourceLocation { get; set; }
    public string? JobNumber { get; set; }
    public bool IsCustomLine { get; set; }
    public string? Notes { get; set; }
}

public class PickListCreateRequest
{
    public string JobNumber { get; set; } = string.Empty;
    public string OriginYard { get; set; } = "Shep North";
    public string? DestinationYard { get; set; }
    public string DestinationDepartment { get; set; } = "Driver / External Client";
    public string ShipTo { get; set; } = string.Empty;
    public string Type { get; set; } = "Shiploose";
    public string? Priorities { get; set; }
    public string? ControlNumber { get; set; }
    public string? Notes { get; set; }
    public List<PickListLineInput> Lines { get; set; } = new();
}

public class KittingPickLineUpdate
{
    public int KittingLineItemId { get; set; }
    public decimal QuantityPicked { get; set; }
    public string? SelectedHeatNumber { get; set; }
    public string? KitContainerType { get; set; }
    public string? KitLocation { get; set; }
    public string? StageBaseLocation { get; set; }
    public string? StageLocationDetail { get; set; }
    public string? Notes { get; set; }
}

public class CustodyPaperTrailEvent
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string ActorName { get; set; } = string.Empty;
    public string ActorRole { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
}

/// <summary>
/// Shared synchronization engine linking Amazon Cart / Shipping Pick Lists -> Kitting Log ->
/// Live Inventory Staging -> Admin Department-Exit Custody Finalization.
/// </summary>
public class KittingSyncService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };

    private static readonly HashSet<string> LockedPickListStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Staged - Pending Admin Review",
        "Approved - Ready for Driver",
        "Complete - Custody Transferred",
        "Dispatched to Driver"
    };

    private static readonly HashSet<string> ValidContainerTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Assembly Cart",
        "Pallet",
        "Crate",
        "Box"
    };

    private readonly AppDbContext _context;
    private readonly ShippingService _shippingService;

    public KittingSyncService(AppDbContext context, ShippingService shippingService)
    {
        _context = context;
        _shippingService = shippingService;
    }

    public static (bool IsValid, string? ErrorMessage) ValidateSingleJobRule(
        string? headerJob,
        IEnumerable<string?> nonCustomItemJobs)
    {
        string normalizedHeader = UserPersonaService.NormalizeJobBase(headerJob);
        var distinctItemBases = nonCustomItemJobs
            .Where(j => !string.IsNullOrWhiteSpace(j))
            .Select(UserPersonaService.NormalizeJobBase)
            .Where(b => !string.IsNullOrEmpty(b))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (distinctItemBases.Count > 1)
        {
            return (false, $"Pick Lists can only belong to a single Job # (found {string.Join(", ", distinctItemBases)}). Remove cross-job inventory items or add rare exceptions as Custom Lines.");
        }

        if (!string.IsNullOrEmpty(normalizedHeader) &&
            distinctItemBases.Count == 1 &&
            !string.Equals(normalizedHeader, distinctItemBases[0], StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"Pick List Job # '{headerJob}' does not match inventory item Job # '{distinctItemBases[0]}'. Pick Lists are single-job only; use Custom Lines for rare exceptions.");
        }

        if (string.IsNullOrEmpty(normalizedHeader) && distinctItemBases.Count == 0)
        {
            return (false, "A single Job # is required to create a Pick List.");
        }

        return (true, null);
    }

    public static bool IsPickListLockedForAdminEdit(string? status)
        => !string.IsNullOrWhiteSpace(status) && LockedPickListStatuses.Contains(status.Trim());

    public static List<CustodyPaperTrailEvent> ParsePaperTrail(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new List<CustodyPaperTrailEvent>();
        try
        {
            return JsonSerializer.Deserialize<List<CustodyPaperTrailEvent>>(json, JsonOpts) ?? new List<CustodyPaperTrailEvent>();
        }
        catch
        {
            return new List<CustodyPaperTrailEvent>();
        }
    }

    private static string AppendPaperTrail(
        string? existingJson,
        UserPersona actor,
        string action,
        string details)
    {
        var events = ParsePaperTrail(existingJson);
        events.Add(new CustodyPaperTrailEvent
        {
            TimestampUtc = DateTime.UtcNow,
            ActorName = actor.DisplayName,
            ActorRole = $"{actor.RoleCategory}{(string.IsNullOrWhiteSpace(actor.AssignedYard) ? "" : $" ({actor.AssignedYard})")}",
            Action = action,
            Details = details
        });
        return JsonSerializer.Serialize(events, JsonOpts);
    }

    /// <summary>
    /// Creates a new Pick List (BillOfLading in "Pick List" status + linked KittingLogEntry).
    /// Leaves AvailableOnHand untouched until the Kitter actually picks/kits items live in Kitting Log.
    /// </summary>
    public async Task<(bool Success, string? ErrorMessage, BillOfLading? Bol, KittingLogEntry? KittingEntry)> CreatePickListAsync(
        PickListCreateRequest request,
        IUserPersonaService personaService)
    {
        if (request == null) return (false, "Invalid pick list request.", null, null);

        string originYard = UserPersonaService.NormalizeYardName(request.OriginYard)
                            ?? (string.IsNullOrWhiteSpace(request.OriginYard) ? "Shep North" : request.OriginYard.Trim());

        if (!personaService.CanPerformFloorOps(originYard))
        {
            return (false, $"Persona '{personaService.CurrentPersona.DisplayName}' cannot create a Pick List for {originYard}.", null, null);
        }

        var validLines = (request.Lines ?? new List<PickListLineInput>())
            .Where(l => l.Quantity > 0 && (!string.IsNullOrWhiteSpace(l.Description) || !string.IsNullOrWhiteSpace(l.BomId)))
            .ToList();

        if (validLines.Count == 0)
        {
            return (false, "Pick List must contain at least one item or custom line with quantity > 0.", null, null);
        }

        // Hydrate JobNumber/BomId/Description from DB Materials for non-custom lines referencing SourceMaterialItemId
        var srcIds = validLines
            .Where(l => !l.IsCustomLine && l.SourceMaterialItemId.HasValue)
            .Select(l => l.SourceMaterialItemId!.Value)
            .Distinct()
            .ToList();
        if (srcIds.Count > 0)
        {
            var srcMap = await _context.Materials.AsNoTracking()
                .Where(m => srcIds.Contains(m.Id))
                .ToDictionaryAsync(m => m.Id);
            foreach (var line in validLines.Where(l => !l.IsCustomLine && l.SourceMaterialItemId.HasValue))
            {
                if (srcMap.TryGetValue(line.SourceMaterialItemId!.Value, out var mat))
                {
                    if (!string.IsNullOrWhiteSpace(mat.YardName) &&
                        !string.Equals(mat.YardName.Trim(), originYard, StringComparison.OrdinalIgnoreCase))
                    {
                        return (false, $"Inventory item '{mat.BomId}' belongs to {mat.YardName}, not {originYard}.", null, null);
                    }
                    line.JobNumber = mat.JobNumber;
                    if (string.IsNullOrWhiteSpace(line.BomId)) line.BomId = mat.BomId;
                    if (string.IsNullOrWhiteSpace(line.Description)) line.Description = mat.Description;
                }
            }
        }

        var (singleJobOk, jobErr) = ValidateSingleJobRule(
            request.JobNumber,
            validLines.Where(l => !l.IsCustomLine).Select(l => l.JobNumber));
        if (!singleJobOk)
        {
            return (false, jobErr, null, null);
        }

        string rawResolvedJob = !string.IsNullOrWhiteSpace(request.JobNumber)
            ? request.JobNumber.Trim()
            : validLines.Where(l => !l.IsCustomLine && !string.IsNullOrWhiteSpace(l.JobNumber))
                .Select(l => l.JobNumber!.Trim())
                .FirstOrDefault()
              ?? validLines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l.JobNumber))?.JobNumber?.Trim()
              ?? "251078";
        string resolvedJob = HUB.Core.Services.JobNumberNormalizer.NormalizeSixDigitJob(rawResolvedJob);
        string resolvedSuffix = HUB.Core.Services.JobNumberNormalizer.ResolveYardOrderSuffix(originYard);

        string clientName = UserPersonaService.InferClientForJob(resolvedJob) ?? "CNRL";
        string destDept = string.IsNullOrWhiteSpace(request.DestinationDepartment)
            ? "Driver / External Client"
            : request.DestinationDepartment.Trim();

        string? destYard = null;
        if (string.Equals(destDept, "Driver / Inter-Yard", StringComparison.OrdinalIgnoreCase) ||
            UserPersonaService.IsKnownYard(request.DestinationYard))
        {
            destYard = UserPersonaService.NormalizeYardName(request.DestinationYard) ?? request.DestinationYard?.Trim();
            if (string.Equals(destYard, originYard, StringComparison.OrdinalIgnoreCase))
            {
                return (false, "Origin Yard and Destination Yard cannot be the same for an Inter-Yard transfer.", null, null);
            }
            if (!string.IsNullOrWhiteSpace(destYard))
            {
                destDept = "Driver / Inter-Yard";
            }
        }

        string shipTo = !string.IsNullOrWhiteSpace(request.ShipTo)
            ? request.ShipTo.Trim()
            : (!string.IsNullOrWhiteSpace(destYard) ? $"Alstar {destYard} Yard" : $"{clientName} — {destDept}");

        // Validate non-custom inventory stock against AvailableOnHand at originYard + resolvedJob
        var stockList = await _shippingService.GetAvailableShiplooseStockAsync(
            originYard: originYard,
            matchesJobScope: j => string.Equals(UserPersonaService.NormalizeJobBase(j), UserPersonaService.NormalizeJobBase(resolvedJob), StringComparison.OrdinalIgnoreCase));

        var bolLinesToValidate = new List<BolLineItem>();
        foreach (var line in validLines.Where(l => !l.IsCustomLine))
        {
            var matchedStock = FindBestStockMatch(stockList, line);
            bolLinesToValidate.Add(new BolLineItem
            {
                BomId = (line.BomId ?? matchedStock?.BomId ?? string.Empty).Trim(),
                Description = (line.Description ?? matchedStock?.Description ?? string.Empty).Trim(),
                Quantity = line.Quantity,
                IsCustomLine = false
            });
        }

        if (bolLinesToValidate.Count > 0)
        {
            var (stockOk, stockErr) = await _shippingService.ValidateStockForLineItemsAsync(originYard, bolLinesToValidate, null, resolvedJob);
            if (!stockOk)
            {
                return (false, stockErr, null, null);
            }
        }

        var existingBolNums = await _context.BillsOfLading.Select(b => b.BolNumber).ToListAsync();
        string bolNumber = BillOfLading.GenerateNextBolNumber(existingBolNums, resolvedJob, originYard, destDept, destYard);
        var actor = personaService.CurrentPersona;

        string paperTrailJson = AppendPaperTrail(
            null,
            actor,
            "Pick List Created",
            $"Created Pick List {bolNumber} for Job {resolvedJob} ({originYard} -> {destDept}) with {validLines.Count} line(s) ({validLines.Count(l => l.IsCustomLine)} custom).");

        var bol = new BillOfLading
        {
            BolNumber = bolNumber,
            JobNumber = resolvedJob,
            OrderSuffix = resolvedSuffix,
            OriginYard = originYard,
            DestinationYard = destYard,
            DestinationDepartment = destDept,
            ShipFrom = $"Alstar Group - {originYard}",
            ShipTo = shipTo,
            Priorities = string.IsNullOrWhiteSpace(request.Priorities) ? string.Empty : ShippingService.NormalizePriorities(request.Priorities),
            Type = string.IsNullOrWhiteSpace(request.Type) ? "Shiploose" : request.Type.Trim(),
            Kitter = actor.DisplayName,
            Status = "Pick List",
            PickListStatus = "Open - Pending Kitting",
            InventoryStaged = false,
            InventoryDeducted = false,
            ControlNumber = string.IsNullOrWhiteSpace(request.ControlNumber) ? null : request.ControlNumber.Trim(),
            Notes = request.Notes?.Trim(),
            RevisionVersion = 1,
            CustodyPaperTrailJson = paperTrailJson,
            DateCreated = DateTime.Now
        };

        _context.BillsOfLading.Add(bol);
        await _context.SaveChangesAsync();

        var bolLineEntities = new List<BolLineItem>();
        var srcMatIds = validLines.Where(l => !l.IsCustomLine && l.SourceMaterialItemId.HasValue)
            .Select(l => l.SourceMaterialItemId!.Value).Distinct().ToList();
        var srcMatsById = srcMatIds.Count > 0
            ? await _context.Materials.AsNoTracking().Where(m => srcMatIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id)
            : new Dictionary<int, MaterialItem>();

        foreach (var input in validLines)
        {
            var matched = input.IsCustomLine ? null : FindBestStockMatch(stockList, input);
            int? effSrcId = input.IsCustomLine ? null : (input.SourceMaterialItemId ?? matched?.SourceMaterialItemId);
            MaterialItem? srcMat = (effSrcId.HasValue && srcMatsById.TryGetValue(effSrcId.Value, out var sm)) ? sm : null;

            var bolLine = new BolLineItem
            {
                BillOfLadingId = bol.Id,
                BolNumber = bol.BolNumber,
                InventoryId = srcMat?.InventoryId ?? string.Empty,
                OrderId = srcMat?.OrderId ?? string.Empty,
                BomId = string.IsNullOrWhiteSpace(input.BomId)
                    ? (input.IsCustomLine ? "CUSTOM" : matched?.BomId ?? string.Empty)
                    : input.BomId.Trim(),
                Description = !string.IsNullOrWhiteSpace(input.Description)
                    ? input.Description.Trim()
                    : matched?.Description ?? "Custom Line Item",
                Category = !string.IsNullOrWhiteSpace(input.Category)
                    ? input.Category.Trim()
                    : (input.IsCustomLine ? "Custom / Spool" : matched?.Category ?? bol.Type),
                Quantity = input.Quantity,
                QuantityPicked = 0m,
                Unit = !string.IsNullOrWhiteSpace(input.Unit)
                    ? input.Unit.Trim()
                    : matched?.Unit ?? "EA",
                HeatNumber = !string.IsNullOrWhiteSpace(input.HeatNumber)
                    ? input.HeatNumber.Trim()
                    : matched?.HeatNumber ?? string.Empty,
                SourceLocation = !string.IsNullOrWhiteSpace(input.SourceLocation)
                    ? input.SourceLocation.Trim()
                    : (input.IsCustomLine ? "Custom Entry" : matched?.BinLocation ?? string.Empty),
                SourceMaterialItemId = effSrcId,
                IsCustomLine = input.IsCustomLine,
                Notes = input.Notes?.Trim() ?? string.Empty
            };
            bolLineEntities.Add(bolLine);
            _context.BolLineItems.Add(bolLine);
        }

        await _context.SaveChangesAsync();

        var kittingEntry = new KittingLogEntry
        {
            BillOfLadingId = bol.Id,
            BolNumber = bol.BolNumber,
            ClientName = clientName,
            JobNumber = resolvedJob,
            OrderSuffix = resolvedSuffix,
            OriginYard = originYard,
            DestinationYard = destYard,
            DestinationDepartment = destDept,
            ShipTo = shipTo,
            Type = bol.Type,
            Priorities = bol.Priorities,
            Status = "Open - Pending Kitting",
            RevisionVersion = 1,
            Notes = bol.Notes,
            CustodyPaperTrailJson = paperTrailJson,
            DateCreated = DateTime.UtcNow
        };
        _context.KittingLogs.Add(kittingEntry);
        await _context.SaveChangesAsync();

        for (int i = 0; i < bolLineEntities.Count; i++)
        {
            var bl = bolLineEntities[i];
            var input = validLines[i];
            var matched = input.IsCustomLine ? null : FindBestStockMatch(stockList, input);
            string heats = matched?.HeatNumber ?? bl.HeatNumber;
            string firstHeat = heats.Split(new[] { ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? bl.HeatNumber;

            var kLine = new KittingLineItem
            {
                KittingLogEntryId = kittingEntry.Id,
                BolLineItemId = bl.Id,
                SourceMaterialItemId = bl.SourceMaterialItemId,
                InventoryId = bl.InventoryId,
                OrderId = bl.OrderId,
                BomId = bl.BomId,
                Description = bl.Description,
                Category = bl.Category,
                QuantityOrdered = bl.Quantity,
                QuantityPicked = 0m,
                Unit = bl.Unit,
                SourceBinLocation = bl.SourceLocation,
                AvailableHeatNumbers = heats,
                SelectedHeatNumber = firstHeat,
                KitContainerType = "Pallet",
                KitLocation = string.Empty,
                StageLocation = string.Empty,
                IsCustomLine = bl.IsCustomLine,
                Notes = bl.Notes
            };
            _context.KittingLines.Add(kLine);
        }

        bol.KittingLogEntryId = kittingEntry.Id;
        await _context.SaveChangesAsync();

        return (true, null, bol, kittingEntry);
    }

    /// <summary>
    /// Allows Floor Roles (Unloader/Receiver/Kitter/Admin in yard) to begin picking an Open Pick List.
    /// </summary>
    public async Task<(bool Success, string? ErrorMessage)> StartKittingAsync(int kittingLogId, IUserPersonaService personaService)
    {
        var entry = await _context.KittingLogs.Include(k => k.LineItems).FirstOrDefaultAsync(k => k.Id == kittingLogId);
        if (entry == null) return (false, "Kitting entry not found.");
        if (!personaService.CanPerformFloorOps(entry.OriginYard))
        {
            return (false, $"Persona '{personaService.CurrentPersona.DisplayName}' does not have access to {entry.OriginYard}.");
        }

        if (IsPickListLockedForAdminEdit(entry.Status))
        {
            return (false, $"Kitting {entry.BolNumber} is already in status '{entry.Status}'.");
        }

        var actor = personaService.CurrentPersona;
        entry.Status = "In Progress - Kitting";
        entry.StartedByKitter ??= actor.DisplayName;
        entry.StartedAt ??= DateTime.UtcNow;
        entry.AssignedKitter = actor.DisplayName;
        entry.CustodyPaperTrailJson = AppendPaperTrail(entry.CustodyPaperTrailJson, actor, "Kitting Started", $"Opened Pick List {entry.BolNumber} for kitting.");

        var bol = await _context.BillsOfLading.FirstOrDefaultAsync(b => b.Id == entry.BillOfLadingId);
        if (bol != null)
        {
            bol.PickListStatus = entry.Status;
            bol.Kitter = actor.DisplayName;
            bol.CustodyPaperTrailJson = entry.CustodyPaperTrailJson;
        }

        await _context.SaveChangesAsync();
        return (true, null);
    }

    /// <summary>
    /// Live inventory adjustment per kitted line: updates QuantityPicked, KitLocation, StageLocation,
    /// container counts, and immediately adds/updates/removes Staged MaterialItem rows in Inventory Log.
    /// </summary>
    public async Task<(bool Success, string? ErrorMessage, decimal TotalPickedQty)> UpdatePickProgressAsync(
        int kittingLogId,
        IReadOnlyList<KittingPickLineUpdate> updates,
        IUserPersonaService personaService)
    {
        var entry = await _context.KittingLogs
            .Include(k => k.LineItems)
            .FirstOrDefaultAsync(k => k.Id == kittingLogId);
        if (entry == null) return (false, "Kitting Pick List not found.", 0m);

        if (!personaService.CanPerformFloorOps(entry.OriginYard))
        {
            return (false, $"Persona '{personaService.CurrentPersona.DisplayName}' cannot update kitting for {entry.OriginYard}.", 0m);
        }

        if (IsPickListLockedForAdminEdit(entry.Status))
        {
            return (false, $"Pick List {entry.BolNumber} is '{entry.Status}' and cannot be modified until returned by an Admin.", 0m);
        }

        var bol = await _context.BillsOfLading
            .Include(b => b.LineItems)
            .FirstOrDefaultAsync(b => b.Id == entry.BillOfLadingId);
        if (bol == null) return (false, "Linked Bill of Lading not found.", 0m);

        var actor = personaService.CurrentPersona;
        var updateById = updates.ToDictionary(u => u.KittingLineItemId);

        // First validate all line inputs and stage locations
        var formattedStages = new Dictionary<int, string>();
        var normalizedKitLocations = new Dictionary<int, (string ContainerType, string KitLocation)>();
        var proposedBolLinesForStockCheck = new List<BolLineItem>();

        foreach (var kLine in entry.LineItems)
        {
            decimal qtyPicked = kLine.QuantityPicked;
            string? containerType = kLine.KitContainerType;
            string? kitLoc = kLine.KitLocation;
            string? stageBase = kLine.StageLocation;
            string? stageDetail = null;

            if (updateById.TryGetValue(kLine.Id, out var upd))
            {
                qtyPicked = upd.QuantityPicked;
                containerType = upd.KitContainerType;
                kitLoc = upd.KitLocation;
                stageBase = upd.StageBaseLocation;
                stageDetail = upd.StageLocationDetail;
            }

            if (qtyPicked < 0)
            {
                return (false, $"Picked quantity cannot be negative on line '{kLine.Description}'.", 0m);
            }

            // Enforce removal/over-pick validation ONLY on lines actively updated in this request
            // so single-line AJAX saves can resolve multi-line Admin conflicts without deadlocking.
            bool isUpdatedInThisCall = updateById.ContainsKey(kLine.Id);
            if (isUpdatedInThisCall)
            {
                if (kLine.WasRemovedByAdmin && qtyPicked > 0)
                {
                    return (false, $"Line '{kLine.Description}' was removed by Admin ({entry.LastAdminEditedBy}). Set picked quantity back to 0 to unstage before continuing.", 0m);
                }

                if (!kLine.WasRemovedByAdmin && qtyPicked > kLine.QuantityOrdered)
                {
                    return (false, $"Picked quantity ({qtyPicked:0.##}) exceeds ordered quantity ({kLine.QuantityOrdered:0.##}) for '{kLine.Description}'.", 0m);
                }
            }

            string effectiveContainer = string.IsNullOrWhiteSpace(containerType) ? "Pallet" : containerType.Trim();
            if (!ValidContainerTypes.Contains(effectiveContainer))
            {
                effectiveContainer = "Pallet";
            }

            string effectiveKitLoc = string.IsNullOrWhiteSpace(kitLoc)
                ? (qtyPicked > 0 ? $"{effectiveContainer} 1" : string.Empty)
                : kitLoc.Trim();

            string formattedStage = string.Empty;
            if (qtyPicked > 0 || !string.IsNullOrWhiteSpace(stageBase))
            {
                if (!YardLocationsCatalog.TryFormatLocation(stageBase, stageDetail, out formattedStage, out var locErr))
                {
                    return (false, $"Line '{kLine.Description}': {locErr}", 0m);
                }
            }

            formattedStages[kLine.Id] = formattedStage;
            normalizedKitLocations[kLine.Id] = (effectiveContainer, effectiveKitLoc);

            if (qtyPicked > 0 && !kLine.IsCustomLine && !kLine.WasRemovedByAdmin)
            {
                proposedBolLinesForStockCheck.Add(new BolLineItem
                {
                    BomId = kLine.BomId,
                    Description = kLine.Description,
                    Quantity = qtyPicked,
                    IsCustomLine = false
                });
            }
        }

        // Validate live AvailableOnHand in OriginYard + JobNumber (excluding this BOL's own existing Staged rows)
        if (proposedBolLinesForStockCheck.Count > 0)
        {
            var (stockOk, stockErr) = await _shippingService.ValidateStockForLineItemsAsync(
                entry.OriginYard,
                proposedBolLinesForStockCheck,
                excludeStagedBolId: bol.Id,
                bolJobNumber: entry.JobNumber);
            if (!stockOk)
            {
                return (false, stockErr, 0m);
            }
        }

        // Load existing Staged MaterialItem rows linked to this BOL + source stock references
        var existingStagedRows = await _context.Materials
            .Where(m => m.LinkedBolId == bol.Id && m.TransactionType == "Staged")
            .ToListAsync();

        var srcIds = entry.LineItems
            .Where(l => l.SourceMaterialItemId.HasValue)
            .Select(l => l.SourceMaterialItemId!.Value)
            .Distinct()
            .ToList();
        var srcMatsById = srcIds.Count > 0
            ? await _context.Materials.AsNoTracking().Where(m => srcIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id)
            : new Dictionary<int, MaterialItem>();

        foreach (var kLine in entry.LineItems)
        {
            var bolLine = bol.LineItems.FirstOrDefault(bl => bl.Id == kLine.BolLineItemId);
            if (updateById.TryGetValue(kLine.Id, out var upd))
            {
                kLine.QuantityPicked = upd.QuantityPicked;
                if (upd.SelectedHeatNumber != null)
                {
                    kLine.SelectedHeatNumber = upd.SelectedHeatNumber.Trim();
                }
                if (upd.Notes != null)
                {
                    kLine.Notes = upd.Notes.Trim();
                }
                kLine.LastPickedBy = actor.DisplayName;
                kLine.LastPickedAt = DateTime.UtcNow;
            }

            var (containerType, kitLoc) = normalizedKitLocations[kLine.Id];
            var formattedStage = formattedStages[kLine.Id];

            kLine.KitContainerType = containerType;
            kLine.KitLocation = kitLoc;
            kLine.StageLocation = formattedStage;

            // Resolve conflict flag if Kitter has brought picked quantity within the updated Admin rule
            if (kLine.WasRemovedByAdmin)
            {
                kLine.HasPickedConflict = kLine.QuantityPicked > 0;
            }
            else if (kLine.WasModifiedByAdmin)
            {
                kLine.HasPickedConflict = kLine.QuantityPicked > kLine.QuantityOrdered;
            }
            else
            {
                kLine.HasPickedConflict = false;
            }

            if (bolLine != null)
            {
                bolLine.QuantityPicked = kLine.QuantityPicked;
                bolLine.KitContainerType = kLine.KitContainerType;
                bolLine.KittedLocation = kLine.KitLocation;
                bolLine.StageLocation = kLine.StageLocation;
                if (!string.IsNullOrWhiteSpace(kLine.SelectedHeatNumber))
                {
                    bolLine.HeatNumber = kLine.SelectedHeatNumber;
                }
                bolLine.HasPickedConflict = kLine.HasPickedConflict;
            }

            // Live Staged Inventory Row sync for non-custom items
            var matchingStaged = existingStagedRows
                .Where(m => (bolLine != null && m.SourceBolLineItemId == bolLine.Id) ||
                            (m.SourceBolLineItemId == null && string.Equals(m.BomId, kLine.BomId, StringComparison.OrdinalIgnoreCase) && string.Equals(m.Description, kLine.Description, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            if (kLine.IsCustomLine || kLine.WasRemovedByAdmin || kLine.QuantityPicked <= 0)
            {
                if (matchingStaged.Count > 0)
                {
                    _context.Materials.RemoveRange(matchingStaged);
                    existingStagedRows.RemoveAll(r => matchingStaged.Contains(r));
                }
            }
            else
            {
                if (matchingStaged.Count > 1)
                {
                    _context.Materials.RemoveRange(matchingStaged.Skip(1));
                }

                var targetRow = matchingStaged.FirstOrDefault();
                if (targetRow == null)
                {
                    var invPool = await _context.Materials.Select(m => m.InventoryId).Where(id => !string.IsNullOrEmpty(id)).ToListAsync();
                    bool isIy = !string.IsNullOrWhiteSpace(entry.DestinationYard);
                    string purch = isIy ? "IY" : "AS";
                    srcMatsById.TryGetValue(kLine.SourceMaterialItemId ?? 0, out var srcMat);
                    targetRow = new MaterialItem
                    {
                        InventoryId = UniqueIdService.GenerateInventoryId(invPool, entry.JobNumber, purch, entry.OriginYard, isIy),
                        OrderId = !string.IsNullOrWhiteSpace(kLine.OrderId) ? kLine.OrderId : (srcMat?.OrderId ?? string.Empty),
                        InspectionId = srcMat?.InspectionId ?? string.Empty,
                        ExpectedOrderId = srcMat?.ExpectedOrderId,
                        ReceivingLogEntryId = srcMat?.ReceivingLogEntryId,
                        InspectionLineItemId = srcMat?.InspectionLineItemId,
                        SourceMaterialItemId = kLine.SourceMaterialItemId,
                        PurchaserType = purch,
                        JobNumber = entry.JobNumber,
                        PoNumber = $"BOL-{bol.BolNumber}",
                        Description = kLine.Description,
                        BomId = kLine.BomId,
                        Category = string.IsNullOrWhiteSpace(kLine.Category) ? entry.Type : kLine.Category,
                        Unit = string.IsNullOrWhiteSpace(kLine.Unit) ? "EA" : kLine.Unit,
                        YardName = entry.OriginYard,
                        OriginYard = entry.OriginYard,
                        DestinationYard = entry.DestinationYard,
                        PreviousBinLocation = string.IsNullOrWhiteSpace(kLine.SourceBinLocation) ? "Shop Stock" : kLine.SourceBinLocation,
                        TransactionType = "Staged",
                        FormNumber = bol.BolNumber,
                        LinkedBolId = bol.Id,
                        SourceBolLineItemId = bolLine?.Id,
                        KittingType = entry.DestinationDepartment,
                        ControlNumber = bol.ControlNumber,
                        Priority = entry.Priorities
                    };
                    _context.Materials.Add(targetRow);
                }

                targetRow.QuantityReceived = kLine.QuantityPicked;
                targetRow.QuantityShipped = kLine.QuantityPicked;
                targetRow.HeatNumber = string.IsNullOrWhiteSpace(kLine.SelectedHeatNumber) ? kLine.AvailableHeatNumbers : kLine.SelectedHeatNumber;
                targetRow.BinLocation = formattedStage;
                targetRow.ReceivedBy = actor.DisplayName;
                targetRow.ReceivedDate = DateTime.Now;
                targetRow.Status = "Staged in Kitting";
                targetRow.Notes = $"Live kitted to {kLine.KitLocation} staged at {formattedStage} for {bol.BolNumber} ({entry.DestinationDepartment})";
            }
        }

        // Update container counts across all 4 kit container types
        var activePickedLines = entry.LineItems
            .Where(l => !l.WasRemovedByAdmin && l.QuantityPicked > 0)
            .Select(l => ((string?)l.KitContainerType, (string?)l.KitLocation))
            .ToList();

        var (carts, pallets, crates, boxes) = ShippingService.ComputeAllContainerCounts(activePickedLines);
        entry.AssemblyCartCount = carts;
        entry.PalletCount = pallets;
        entry.CrateCount = crates;
        entry.BoxCount = boxes;

        bol.AssemblyCartCount = carts;
        bol.PalletCount = pallets;
        bol.CrateCount = crates;
        bol.BoxCount = boxes;

        decimal totalPicked = entry.LineItems.Sum(l => l.QuantityPicked);
        entry.Status = totalPicked > 0 ? "In Progress - Kitting" : "Open - Pending Kitting";
        entry.StartedByKitter ??= actor.DisplayName;
        entry.StartedAt ??= DateTime.UtcNow;
        entry.AssignedKitter = actor.DisplayName;

        bol.PickListStatus = entry.Status;
        bol.InventoryStaged = totalPicked > 0 && entry.LineItems.Any(l => !l.IsCustomLine && l.QuantityPicked > 0);
        bol.Kitter = actor.DisplayName;

        await _context.SaveChangesAsync();
        return (true, null, totalPicked);
    }

    /// <summary>
    /// Admin-only live edit of a Pick List PRIOR to Kitter submitting it as staged.
    /// Increments RevisionVersion and flags modified/removed/added lines (with HasPickedConflict if already kitted!).
    /// </summary>
    public async Task<(bool Success, string? ErrorMessage)> AdminEditPickListAsync(
        int bolId,
        PickListCreateRequest editRequest,
        IUserPersonaService personaService)
    {
        var bol = await _context.BillsOfLading
            .Include(b => b.LineItems)
            .FirstOrDefaultAsync(b => b.Id == bolId);
        if (bol == null) return (false, "Pick List BOL not found.");

        if (!personaService.CanEditActivePickList(bol.OriginYard))
        {
            return (false, $"Only a Materials Admin for {bol.OriginYard} or Dev Admin can edit an active Pick List.");
        }

        var entry = await _context.KittingLogs
            .Include(k => k.LineItems)
            .FirstOrDefaultAsync(k => k.BillOfLadingId == bol.Id);

        if (entry == null || !string.Equals(bol.Status, "Pick List", StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"BOL {bol.BolNumber} is not an active editable Pick List.");
        }

        string currentStatus = entry.Status;
        if (IsPickListLockedForAdminEdit(currentStatus) || bol.InventoryDeducted)
        {
            return (false, $"Pick List {bol.BolNumber} is already '{currentStatus}' (submitted/locked by kitting) and can no longer be edited by Admin unless returned to kitter.");
        }

        var incomingLines = (editRequest.Lines ?? new List<PickListLineInput>())
            .Where(l => l.Quantity > 0 && (!string.IsNullOrWhiteSpace(l.Description) || !string.IsNullOrWhiteSpace(l.BomId)))
            .ToList();

        if (incomingLines.Count == 0)
        {
            return (false, "Pick List must have at least one active line item.");
        }

        var editSrcIds = incomingLines
            .Where(l => !l.IsCustomLine && l.SourceMaterialItemId.HasValue)
            .Select(l => l.SourceMaterialItemId!.Value)
            .Distinct()
            .ToList();
        if (editSrcIds.Count > 0)
        {
            var srcMap = await _context.Materials.AsNoTracking()
                .Where(m => editSrcIds.Contains(m.Id))
                .ToDictionaryAsync(m => m.Id);
            foreach (var line in incomingLines.Where(l => !l.IsCustomLine && l.SourceMaterialItemId.HasValue))
            {
                if (srcMap.TryGetValue(line.SourceMaterialItemId!.Value, out var mat))
                {
                    line.JobNumber = mat.JobNumber;
                    if (string.IsNullOrWhiteSpace(line.BomId)) line.BomId = mat.BomId;
                    if (string.IsNullOrWhiteSpace(line.Description)) line.Description = mat.Description;
                }
            }
        }

        var (singleJobOk, jobErr) = ValidateSingleJobRule(
            string.IsNullOrWhiteSpace(editRequest.JobNumber) ? bol.JobNumber : editRequest.JobNumber,
            incomingLines.Where(l => !l.IsCustomLine).Select(l => l.JobNumber));
        if (!singleJobOk)
        {
            return (false, jobErr);
        }

        // Validate stock for incoming non-custom quantities against OriginYard (excluding current BOL's Staged rows)
        var stockList = await _shippingService.GetAvailableShiplooseStockAsync(
            originYard: bol.OriginYard,
            matchesJobScope: j => string.Equals(UserPersonaService.NormalizeJobBase(j), UserPersonaService.NormalizeJobBase(bol.JobNumber), StringComparison.OrdinalIgnoreCase));

        var stockCheckLines = new List<BolLineItem>();
        foreach (var l in incomingLines.Where(x => !x.IsCustomLine))
        {
            var stockMatch = FindBestStockMatch(stockList, l);
            stockCheckLines.Add(new BolLineItem
            {
                BomId = string.IsNullOrWhiteSpace(l.BomId) ? (stockMatch?.BomId ?? string.Empty) : l.BomId.Trim(),
                Description = string.IsNullOrWhiteSpace(l.Description) ? (stockMatch?.Description ?? string.Empty) : l.Description.Trim(),
                Quantity = l.Quantity,
                IsCustomLine = false
            });
        }

        if (stockCheckLines.Count > 0)
        {
            var (stockOk, stockErr) = await _shippingService.ValidateStockForLineItemsAsync(bol.OriginYard, stockCheckLines, bol.Id, bol.JobNumber);
            if (!stockOk)
            {
                return (false, stockErr);
            }
        }

        var admin = personaService.CurrentPersona;
        bol.ShipTo = string.IsNullOrWhiteSpace(editRequest.ShipTo) ? bol.ShipTo : editRequest.ShipTo.Trim();
        bol.Priorities = string.IsNullOrWhiteSpace(editRequest.Priorities) ? bol.Priorities : ShippingService.NormalizePriorities(editRequest.Priorities);
        bol.Type = string.IsNullOrWhiteSpace(editRequest.Type) ? bol.Type : editRequest.Type.Trim();
        if (!string.IsNullOrWhiteSpace(editRequest.ControlNumber))
        {
            bol.ControlNumber = editRequest.ControlNumber.Trim();
        }
        bol.DestinationDepartment = string.IsNullOrWhiteSpace(editRequest.DestinationDepartment)
            ? bol.DestinationDepartment
            : editRequest.DestinationDepartment.Trim();
        if (string.Equals(bol.DestinationDepartment, "Driver / Inter-Yard", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(editRequest.DestinationYard))
        {
            string? normalizedDest = UserPersonaService.NormalizeYardName(editRequest.DestinationYard) ?? editRequest.DestinationYard.Trim();
            if (string.Equals(normalizedDest, bol.OriginYard, StringComparison.OrdinalIgnoreCase))
            {
                return (false, "Origin Yard and Destination Yard cannot be the same for an Inter-Yard transfer.");
            }
            bol.DestinationYard = normalizedDest;
        }
        else if (!string.Equals(bol.DestinationDepartment, "Driver / Inter-Yard", StringComparison.OrdinalIgnoreCase))
        {
            bol.DestinationYard = null;
        }
        bol.Notes = editRequest.Notes?.Trim() ?? bol.Notes;

        var changeNotes = new List<string>();
        if (entry != null)
        {
            entry.ShipTo = bol.ShipTo;
            entry.Priorities = bol.Priorities;
            entry.Type = bol.Type;
            entry.DestinationDepartment = bol.DestinationDepartment;
            entry.DestinationYard = bol.DestinationYard;
            entry.Notes = bol.Notes;

            var matchedExistingIds = new HashSet<int>();
            var preEditLines = entry.LineItems.ToList();

            foreach (var input in incomingLines)
            {
                KittingLineItem? existing = null;
                if (input.ExistingKittingLineId.HasValue && input.ExistingKittingLineId.Value > 0)
                {
                    existing = preEditLines.FirstOrDefault(k => k.Id == input.ExistingKittingLineId.Value);
                }
                existing ??= preEditLines.FirstOrDefault(k =>
                    !matchedExistingIds.Contains(k.Id) &&
                    !k.WasRemovedByAdmin &&
                    k.IsCustomLine == input.IsCustomLine &&
                    string.Equals(k.BomId, (input.BomId ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(k.Description, (input.Description ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase));

                if (existing != null)
                {
                    matchedExistingIds.Add(existing.Id);
                    var bLine = bol.LineItems.FirstOrDefault(bl => bl.Id == existing.BolLineItemId);

                    if (existing.QuantityOrdered != input.Quantity || existing.WasRemovedByAdmin)
                    {
                        decimal prev = existing.QuantityOrdered;
                        existing.PreviousOrderedQuantity = prev;
                        existing.QuantityOrdered = input.Quantity;
                        existing.WasModifiedByAdmin = true;
                        existing.WasRemovedByAdmin = false;
                        existing.HasPickedConflict = existing.QuantityPicked > input.Quantity;
                        existing.AdminEditNote = existing.QuantityPicked > 0
                            ? $"Admin {admin.DisplayName} changed qty {prev:0.##} -> {input.Quantity:0.##} (already kitted {existing.QuantityPicked:0.##})"
                            : $"Admin {admin.DisplayName} changed qty {prev:0.##} -> {input.Quantity:0.##}";
                        changeNotes.Add($"{existing.BomId}: {prev:0.##} -> {input.Quantity:0.##}");

                        if (bLine != null)
                        {
                            bLine.PreviousOrderedQuantity = prev;
                            bLine.Quantity = input.Quantity;
                            bLine.WasModifiedByAdmin = true;
                            bLine.WasRemovedByAdmin = false;
                            bLine.HasPickedConflict = existing.HasPickedConflict;
                            bLine.AdminEditNote = existing.AdminEditNote;
                        }
                    }
                    else
                    {
                        if (input.Description != null) existing.Description = input.Description.Trim();
                        if (input.Notes != null) existing.Notes = input.Notes.Trim();
                    }
                }
                else
                {
                    // Newly added line by Admin
                    var stockMatch = input.IsCustomLine ? null : FindBestStockMatch(stockList, input);
                    var newBolLine = new BolLineItem
                    {
                        BillOfLadingId = bol.Id,
                        BolNumber = bol.BolNumber,
                        BomId = string.IsNullOrWhiteSpace(input.BomId) ? (input.IsCustomLine ? "CUSTOM" : stockMatch?.BomId ?? string.Empty) : input.BomId.Trim(),
                        Description = string.IsNullOrWhiteSpace(input.Description) ? stockMatch?.Description ?? "Custom Line" : input.Description.Trim(),
                        Category = string.IsNullOrWhiteSpace(input.Category) ? (input.IsCustomLine ? "Custom / Spool" : stockMatch?.Category ?? bol.Type) : input.Category.Trim(),
                        Quantity = input.Quantity,
                        Unit = string.IsNullOrWhiteSpace(input.Unit) ? stockMatch?.Unit ?? "EA" : input.Unit.Trim(),
                        HeatNumber = string.IsNullOrWhiteSpace(input.HeatNumber) ? stockMatch?.HeatNumber ?? string.Empty : input.HeatNumber.Trim(),
                        SourceLocation = string.IsNullOrWhiteSpace(input.SourceLocation) ? (input.IsCustomLine ? "Custom Entry" : stockMatch?.BinLocation ?? string.Empty) : input.SourceLocation.Trim(),
                        SourceMaterialItemId = input.IsCustomLine ? null : (input.SourceMaterialItemId ?? stockMatch?.SourceMaterialItemId),
                        IsCustomLine = input.IsCustomLine,
                        WasAddedByAdmin = true,
                        AdminEditNote = $"Added by Admin {admin.DisplayName}",
                        Notes = input.Notes?.Trim() ?? string.Empty
                    };
                    _context.BolLineItems.Add(newBolLine);
                    await _context.SaveChangesAsync();

                    string heats = stockMatch?.HeatNumber ?? newBolLine.HeatNumber;
                    string firstHeat = heats.Split(new[] { ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? newBolLine.HeatNumber;

                    var newKLine = new KittingLineItem
                    {
                        KittingLogEntryId = entry.Id,
                        BolLineItemId = newBolLine.Id,
                        SourceMaterialItemId = newBolLine.SourceMaterialItemId,
                        BomId = newBolLine.BomId,
                        Description = newBolLine.Description,
                        Category = newBolLine.Category,
                        QuantityOrdered = newBolLine.Quantity,
                        QuantityPicked = 0m,
                        Unit = newBolLine.Unit,
                        SourceBinLocation = newBolLine.SourceLocation,
                        AvailableHeatNumbers = heats,
                        SelectedHeatNumber = firstHeat,
                        KitContainerType = "Pallet",
                        IsCustomLine = newBolLine.IsCustomLine,
                        WasAddedByAdmin = true,
                        AdminEditNote = $"Added by Admin {admin.DisplayName}",
                        Notes = newBolLine.Notes
                    };
                    _context.KittingLines.Add(newKLine);
                    changeNotes.Add($"Added {newKLine.BomId} ({newKLine.QuantityOrdered:0.##} {newKLine.Unit})");
                }
            }

            // Mark pre-existing lines removed by Admin (excluding newly added lines in this edit)
            foreach (var existing in preEditLines.Where(k => !matchedExistingIds.Contains(k.Id) && !k.WasRemovedByAdmin))
            {
                existing.PreviousOrderedQuantity = existing.QuantityOrdered;
                existing.QuantityOrdered = 0m;
                existing.WasRemovedByAdmin = true;
                existing.HasPickedConflict = existing.QuantityPicked > 0;
                existing.AdminEditNote = existing.QuantityPicked > 0
                    ? $"REMOVED by Admin {admin.DisplayName} — unstage {existing.QuantityPicked:0.##} already kitted!"
                    : $"Removed by Admin {admin.DisplayName}";
                changeNotes.Add($"Removed {existing.BomId}");

                var bLine = bol.LineItems.FirstOrDefault(bl => bl.Id == existing.BolLineItemId);
                if (bLine != null)
                {
                    bLine.PreviousOrderedQuantity = existing.PreviousOrderedQuantity;
                    bLine.Quantity = 0m;
                    bLine.WasRemovedByAdmin = true;
                    bLine.HasPickedConflict = existing.HasPickedConflict;
                    bLine.AdminEditNote = existing.AdminEditNote;
                }
            }

            entry.RevisionVersion += 1;
            entry.LastAdminEditedAt = DateTime.UtcNow;
            entry.LastAdminEditedBy = admin.DisplayName;
            entry.AdminChangeSummary = changeNotes.Count > 0 ? string.Join(" | ", changeNotes) : "Header updated by Admin";
            entry.CustodyPaperTrailJson = AppendPaperTrail(
                entry.CustodyPaperTrailJson,
                admin,
                "Admin Edited Active Pick List",
                $"Rev v{entry.RevisionVersion}: {entry.AdminChangeSummary}");
            bol.CustodyPaperTrailJson = entry.CustodyPaperTrailJson;
        }

        bol.RevisionVersion += 1;
        bol.LastAdminEditedAt = DateTime.UtcNow;
        bol.LastAdminEditedBy = admin.DisplayName;

        await _context.SaveChangesAsync();
        return (true, null);
    }

    /// <summary>
    /// Floor role (Unloader/Receiver/Kitter/Admin in yard) submits completed staging for Materials Admin custody review.
    /// </summary>
    public async Task<(bool Success, string? ErrorMessage)> SubmitStagedKittingAsync(
        int kittingLogId,
        IUserPersonaService personaService)
    {
        var entry = await _context.KittingLogs
            .Include(k => k.LineItems)
            .FirstOrDefaultAsync(k => k.Id == kittingLogId);
        if (entry == null) return (false, "Kitting entry not found.");

        if (!personaService.CanPerformFloorOps(entry.OriginYard))
        {
            return (false, $"Persona '{personaService.CurrentPersona.DisplayName}' cannot submit kitting for {entry.OriginYard}.");
        }

        if (IsPickListLockedForAdminEdit(entry.Status))
        {
            return (false, $"Pick List {entry.BolNumber} is already '{entry.Status}'.");
        }

        foreach (var line in entry.LineItems)
        {
            if (line.WasRemovedByAdmin && line.QuantityPicked > 0)
            {
                return (false, $"Resolve Admin removal conflict on '{line.Description}' first (reset picked qty to 0 so staged stock returns to bin).");
            }
            if (!line.WasRemovedByAdmin)
            {
                if (line.QuantityPicked <= 0)
                {
                    return (false, $"Line '{line.Description}' has 0 picked. Enter picked quantity and stage location before submitting.");
                }
                if (line.QuantityPicked > line.QuantityOrdered)
                {
                    return (false, $"Line '{line.Description}' picked qty ({line.QuantityPicked:0.##}) exceeds ordered qty ({line.QuantityOrdered:0.##}).");
                }
                if (!YardLocationsCatalog.TryFormatLocation(line.StageLocation, null, out _, out var locErr))
                {
                    return (false, $"Line '{line.Description}': {locErr}");
                }
                if (string.IsNullOrWhiteSpace(line.KitLocation))
                {
                    line.KitLocation = $"{(string.IsNullOrWhiteSpace(line.KitContainerType) ? "Pallet" : line.KitContainerType)} 1";
                }
            }
            line.HasPickedConflict = false;
        }

        var actor = personaService.CurrentPersona;
        entry.Status = "Staged - Pending Admin Review";
        entry.SubmittedByKitter = actor.DisplayName;
        entry.SubmittedAt = DateTime.UtcNow;
        entry.CustodyPaperTrailJson = AppendPaperTrail(
            entry.CustodyPaperTrailJson,
            actor,
            "Submitted as Staged",
            $"All active lines kitted & staged. Awaiting {entry.OriginYard} Materials Admin approval before custody leaves Materials Department.");

        var bol = await _context.BillsOfLading.Include(b => b.LineItems).FirstOrDefaultAsync(b => b.Id == entry.BillOfLadingId);
        if (bol != null)
        {
            bol.PickListStatus = entry.Status;
            bol.InventoryStaged = entry.LineItems.Any(l => !l.IsCustomLine && !l.WasRemovedByAdmin && l.QuantityPicked > 0);
            bol.CustodyPaperTrailJson = entry.CustodyPaperTrailJson;
            foreach (var kLine in entry.LineItems)
            {
                var bl = bol.LineItems.FirstOrDefault(x => x.Id == kLine.BolLineItemId);
                if (bl != null)
                {
                    bl.HasPickedConflict = false;
                    bl.QuantityPicked = kLine.QuantityPicked;
                    bl.KittedLocation = kLine.KitLocation;
                    bl.StageLocation = kLine.StageLocation;
                }
            }
        }

        await _context.SaveChangesAsync();
        return (true, null);
    }

    /// <summary>
    /// Admin-only return of a Staged submission back to the Kitter for floor adjustments.
    /// </summary>
    public async Task<(bool Success, string? ErrorMessage)> ReturnStagedToKitterAsync(
        int kittingLogId,
        string? returnReason,
        IUserPersonaService personaService)
    {
        var entry = await _context.KittingLogs.Include(k => k.LineItems).FirstOrDefaultAsync(k => k.Id == kittingLogId);
        if (entry == null) return (false, "Kitting entry not found.");

        if (!personaService.CanApproveDepartmentExit(entry.OriginYard))
        {
            return (false, $"Only a Materials Admin for {entry.OriginYard} or Dev Admin can return a staged Pick List to kitting.");
        }

        if (!string.Equals(entry.Status, "Staged - Pending Admin Review", StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"Pick List {entry.BolNumber} is '{entry.Status}', not pending review.");
        }

        var admin = personaService.CurrentPersona;
        string reason = string.IsNullOrWhiteSpace(returnReason) ? "Returned for recount / restaging" : returnReason.Trim();
        entry.Status = "In Progress - Kitting";
        entry.CustodyPaperTrailJson = AppendPaperTrail(entry.CustodyPaperTrailJson, admin, "Returned to Kitter", reason);

        var bol = await _context.BillsOfLading.FirstOrDefaultAsync(b => b.Id == entry.BillOfLadingId);
        if (bol != null)
        {
            bol.PickListStatus = entry.Status;
            bol.CustodyPaperTrailJson = entry.CustodyPaperTrailJson;
        }

        await _context.SaveChangesAsync();
        return (true, null);
    }

    /// <summary>
    /// Admin-only custody exit approval.
    /// Records permanent custody handoff paper trail whenever material leaves Materials Department care
    /// to a Driver, Assembly, Fabrication, Hydro, Structural, Paint, QA, or Subcontractor.
    /// </summary>
    public async Task<(bool Success, string? ErrorMessage)> ApproveDepartmentExitAsync(
        int kittingLogId,
        string? destinationDepartment,
        string? custodyRecipient,
        string? approvalNotes,
        IUserPersonaService personaService)
    {
        var entry = await _context.KittingLogs
            .Include(k => k.LineItems)
            .FirstOrDefaultAsync(k => k.Id == kittingLogId);
        if (entry == null) return (false, "Kitting entry not found.");

        if (!personaService.CanApproveDepartmentExit(entry.OriginYard))
        {
            return (false, $"Custody exit denied: only Materials Admin ({entry.OriginYard}) or Dev Admin can approve transfers leaving the Materials Department.");
        }

        if (!string.Equals(entry.Status, "Staged - Pending Admin Review", StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"Pick List {entry.BolNumber} must be submitted as 'Staged - Pending Admin Review' before Admin custody sign-off.");
        }

        var bol = await _context.BillsOfLading
            .Include(b => b.LineItems)
            .FirstOrDefaultAsync(b => b.Id == entry.BillOfLadingId);
        if (bol == null) return (false, "Linked Bill of Lading not found.");

        string effectiveDept = string.IsNullOrWhiteSpace(destinationDepartment)
            ? entry.DestinationDepartment
            : destinationDepartment.Trim();
        bool isDriver = YardLocationsCatalog.IsDriverDestination(effectiveDept);
        string cleanRecipient = (custodyRecipient ?? string.Empty).Trim();

        if (!isDriver && string.IsNullOrWhiteSpace(cleanRecipient))
        {
            return (false, $"Please enter the receiving person/lead name when releasing custody to {effectiveDept}.");
        }

        var admin = personaService.CurrentPersona;
        entry.DestinationDepartment = effectiveDept;
        bol.DestinationDepartment = effectiveDept;

        // Clean up removed lines with 0 picked and lock final BOL line quantities to QuantityPicked
        var removedBolLines = new List<BolLineItem>();
        foreach (var kLine in entry.LineItems.ToList())
        {
            var bl = bol.LineItems.FirstOrDefault(x => x.Id == kLine.BolLineItemId);
            if (kLine.WasRemovedByAdmin && kLine.QuantityPicked <= 0)
            {
                if (bl != null) removedBolLines.Add(bl);
                continue;
            }
            if (bl != null)
            {
                bl.Quantity = kLine.QuantityPicked;
                bl.QuantityPicked = kLine.QuantityPicked;
                bl.KittedLocation = kLine.KitLocation;
                bl.StageLocation = kLine.StageLocation;
            }
        }
        if (removedBolLines.Count > 0)
        {
            _context.BolLineItems.RemoveRange(removedBolLines);
        }

        entry.ApprovedByAdmin = admin.DisplayName;
        entry.ApprovedAt = DateTime.UtcNow;
        bol.AdminApprovedBy = admin.DisplayName;
        bol.AdminApprovedAt = DateTime.UtcNow;

        if (isDriver)
        {
            if (!string.Equals(effectiveDept, "Driver / Inter-Yard", StringComparison.OrdinalIgnoreCase))
            {
                bol.DestinationYard = null;
                entry.DestinationYard = null;
            }
            string recipientLabel = string.IsNullOrWhiteSpace(cleanRecipient) ? bol.ShipTo : cleanRecipient;
            entry.Status = "Approved - Ready for Driver";
            entry.CustodyTransferredTo = $"Staged for Driver Dispatch ({recipientLabel})";
            bol.PickListStatus = entry.Status;
            bol.Status = "Ready for Driver";
            bol.CustodyTransferredTo = entry.CustodyTransferredTo;
            entry.CustodyPaperTrailJson = AppendPaperTrail(
                entry.CustodyPaperTrailJson,
                admin,
                "Admin Approved for Driver",
                $"Approved {bol.BolNumber} for driver pickup ({recipientLabel}).{(string.IsNullOrWhiteSpace(approvalNotes) ? "" : " " + approvalNotes.Trim())}");
        }
        else
        {
            string transferLabel = $"{effectiveDept}: {cleanRecipient}";
            entry.Status = "Complete - Custody Transferred";
            entry.CustodyTransferredTo = transferLabel;
            bol.PickListStatus = entry.Status;
            bol.Status = $"Released to {effectiveDept}";
            bol.InventoryDeducted = true;
            bol.CustodyTransferredTo = transferLabel;
            bol.DestinationYard = null;

            // Convert live Staged rows -> Kitted // Issued permanently
            var stagedRows = await _context.Materials
                .Where(m => m.LinkedBolId == bol.Id && m.TransactionType == "Staged")
                .ToListAsync();

            foreach (var row in stagedRows)
            {
                row.TransactionType = "Kitted // Issued";
                row.Status = $"Issued to {effectiveDept}";
                row.KittingType = effectiveDept;
                row.ReceivedBy = cleanRecipient;
                row.Notes = $"Custody transferred out of Materials to {transferLabel} via {bol.BolNumber} (Approved by {admin.DisplayName}).";
            }

            entry.CustodyPaperTrailJson = AppendPaperTrail(
                entry.CustodyPaperTrailJson,
                admin,
                "Custody Transferred Outside Department",
                $"Finalized handoff to {transferLabel}.{(string.IsNullOrWhiteSpace(approvalNotes) ? "" : " " + approvalNotes.Trim())}");
        }

        bol.CustodyPaperTrailJson = entry.CustodyPaperTrailJson;
        await _context.SaveChangesAsync();
        return (true, null);
    }

    /// <summary>
    /// Called by ShippingService.SignAndDispatchAsync when the Driver physically signs for freight.
    /// Synchronizes the linked KittingLogEntry status + paper trail.
    /// </summary>
    public async Task SyncDriverDispatchAsync(BillOfLading bol, string actorName)
    {
        var entry = await _context.KittingLogs.FirstOrDefaultAsync(k => k.BillOfLadingId == bol.Id);
        if (entry == null) return;

        var actor = new UserPersona
        {
            DisplayName = string.IsNullOrWhiteSpace(actorName) ? (bol.ShipperSignedBy ?? "Materials Admin") : actorName,
            RoleCategory = "Admin",
            AssignedYard = bol.OriginYard
        };

        string driverSummary = $"Driver: {bol.DriverName} ({bol.CarrierName} / Truck {bol.TruckNumber})";
        entry.Status = "Dispatched to Driver";
        entry.ApprovedByAdmin ??= actor.DisplayName;
        entry.ApprovedAt ??= DateTime.UtcNow;
        entry.CustodyTransferredTo = driverSummary;
        entry.CustodyPaperTrailJson = AppendPaperTrail(
            entry.CustodyPaperTrailJson,
            actor,
            "Signed & Dispatched to Driver",
            $"Freight signed by {driverSummary} on BOL {bol.BolNumber}.");

        bol.PickListStatus = entry.Status;
        bol.CustodyTransferredTo = driverSummary;
        bol.CustodyPaperTrailJson = entry.CustodyPaperTrailJson;
        await _context.SaveChangesAsync();
    }

    private static AvailableStockItem? FindBestStockMatch(List<AvailableStockItem> stockList, PickListLineInput line)
    {
        if (line.SourceMaterialItemId.HasValue)
        {
            var byId = stockList.FirstOrDefault(s => s.SourceMaterialItemId == line.SourceMaterialItemId.Value);
            if (byId != null) return byId;
        }
        if (!string.IsNullOrWhiteSpace(line.BomId))
        {
            var byBom = stockList.FirstOrDefault(s => string.Equals(s.BomId, line.BomId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (byBom != null) return byBom;
        }
        if (!string.IsNullOrWhiteSpace(line.Description))
        {
            return stockList.FirstOrDefault(s => string.Equals(s.Description, line.Description.Trim(), StringComparison.OrdinalIgnoreCase));
        }
        return null;
    }
}
