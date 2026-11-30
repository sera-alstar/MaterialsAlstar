using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Pages;

public class KittingLogModel : PageModel
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly AppDbContext _context;
    private readonly KittingSyncService _kittingSyncService;
    private readonly ShippingService _shippingService;
    private readonly IUserPersonaService _personaService;

    public KittingLogModel(
        AppDbContext context,
        KittingSyncService kittingSyncService,
        ShippingService shippingService,
        IUserPersonaService? personaService = null)
    {
        _context = context;
        _kittingSyncService = kittingSyncService;
        _shippingService = shippingService;
        _personaService = personaService ?? new UserPersonaService();
    }

    [BindProperty(SupportsGet = true)]
    public string? SearchTerm { get; set; }

    [BindProperty(SupportsGet = true)]
    public string StatusFilter { get; set; } = "All";

    [BindProperty(SupportsGet = true)]
    public string SortBy { get; set; } = "DateCreated";

    [BindProperty(SupportsGet = true)]
    public string SortDir { get; set; } = "desc";

    [BindProperty(SupportsGet = true)]
    public int? OpenId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string YardFilter { get; set; } = "all";

    public IReadOnlyList<string> YardOptions => _personaService.Yards;

    [TempData]
    public string? StatusMessage { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public string? ActiveClient => _personaService.ActiveClient;
    public string? ActiveJob => _personaService.ActiveJob;

    public List<KittingLogEntry> Entries { get; set; } = new();
    public KittingLogEntry? ActiveEntry { get; set; }
    public string? ActiveEntryJson { get; set; }

    public int OpenCount { get; set; }
    public int InProgressCount { get; set; }
    public int PendingReviewCount { get; set; }
    public int ApprovedCompleteCount { get; set; }
    public int ConflictCount { get; set; }

    public bool CanPerformFloorOps(string? yard) => _personaService.CanPerformFloorOps(yard);
    public bool CanApproveDepartmentExit(string? yard) => _personaService.CanApproveDepartmentExit(yard);

    public async Task OnGetAsync()
    {
        var allScoped = (await _context.KittingLogs
            .Include(k => k.LineItems)
            .AsNoTracking()
            .ToListAsync())
            .Where(k => _personaService.CanAccessYard(k.OriginYard) &&
                        _personaService.MatchesClientJobScope(k.ClientName, k.JobNumber))
            .ToList();

        if (CurrentPersona.IsDevAdmin &&
            !string.IsNullOrWhiteSpace(YardFilter) &&
            !string.Equals(YardFilter, "all", StringComparison.OrdinalIgnoreCase))
        {
            var normalizedYard = UserPersonaService.NormalizeYardName(YardFilter) ?? YardFilter.Trim();
            allScoped = allScoped
                .Where(k => string.Equals(k.OriginYard, normalizedYard, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        OpenCount = allScoped.Count(k => IsStatus(k.Status, "Open - Pending Kitting"));
        InProgressCount = allScoped.Count(k => IsStatus(k.Status, "In Progress - Kitting"));
        PendingReviewCount = allScoped.Count(k => IsStatus(k.Status, "Staged - Pending Admin Review"));
        ApprovedCompleteCount = allScoped.Count(k => IsApprovedOrCompleteStatus(k.Status));
        ConflictCount = allScoped.Count(k => k.LineItems.Any(l => l.HasPickedConflict));

        IEnumerable<KittingLogEntry> filtered = allScoped;

        filtered = NormalizeStatusFilter(StatusFilter) switch
        {
            "Open" => filtered.Where(k => IsStatus(k.Status, "Open - Pending Kitting")),
            "InProgress" => filtered.Where(k => IsStatus(k.Status, "In Progress - Kitting")),
            "PendingReview" => filtered.Where(k => IsStatus(k.Status, "Staged - Pending Admin Review")),
            "ApprovedComplete" => filtered.Where(k => IsApprovedOrCompleteStatus(k.Status)),
            _ => filtered
        };

        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            var term = SearchTerm.Trim();
            filtered = filtered.Where(k =>
                ContainsIgnoreCase(k.BolNumber, term) ||
                ContainsIgnoreCase(k.JobNumber, term) ||
                ContainsIgnoreCase(k.OriginYard, term) ||
                ContainsIgnoreCase(k.DestinationDepartment, term) ||
                ContainsIgnoreCase(k.ShipTo, term) ||
                ContainsIgnoreCase(k.CustodyTransferredTo, term) ||
                ContainsIgnoreCase(k.Priorities, term) ||
                ContainsIgnoreCase(k.AssignedKitter, term) ||
                k.LineItems.Any(l =>
                    ContainsIgnoreCase(l.BomId, term) ||
                    ContainsIgnoreCase(l.Description, term) ||
                    ContainsIgnoreCase(l.SourceBinLocation, term) ||
                    ContainsIgnoreCase(l.SelectedHeatNumber, term) ||
                    ContainsIgnoreCase(l.AvailableHeatNumbers, term) ||
                    ContainsIgnoreCase(l.KitLocation, term) ||
                    ContainsIgnoreCase(l.StageLocation, term)));
        }

        Entries = ApplySort(filtered, SortBy, SortDir).ToList();

        if (OpenId.HasValue)
        {
            ActiveEntry = allScoped.FirstOrDefault(k => k.Id == OpenId.Value);
            if (ActiveEntry != null)
            {
                var payload = await BuildWorkbenchPayloadAsync(ActiveEntry);
                ActiveEntryJson = JsonSerializer.Serialize(payload, JsonOpts);
            }
            else if (string.IsNullOrWhiteSpace(ErrorMessage))
            {
                ErrorMessage = $"Pick List #{OpenId.Value} was not found in your active yard/job scope.";
            }
        }
    }

    public async Task<IActionResult> OnGetWorkbenchAsync(int id)
    {
        var entry = await _context.KittingLogs
            .Include(k => k.LineItems)
            .AsNoTracking()
            .FirstOrDefaultAsync(k => k.Id == id);

        if (entry == null)
        {
            return NotFound(new { success = false, error = "Pick List not found." });
        }

        if (!_personaService.CanAccessYard(entry.OriginYard))
        {
            return Forbid();
        }

        var payload = await BuildWorkbenchPayloadAsync(entry);
        return new JsonResult(payload, JsonOpts);
    }

    public async Task<IActionResult> OnGetCheckRevisionAsync(int id, int rev)
    {
        var entry = await _context.KittingLogs
            .AsNoTracking()
            .FirstOrDefaultAsync(k => k.Id == id);

        if (entry == null)
        {
            return NotFound(new { error = "Pick List not found." });
        }

        if (!_personaService.CanAccessYard(entry.OriginYard))
        {
            return Forbid();
        }

        return new JsonResult(new
        {
            revisionVersion = entry.RevisionVersion,
            changed = entry.RevisionVersion != rev,
            status = entry.Status,
            lastEditedBy = entry.LastAdminEditedBy,
            lastEditedAt = entry.LastAdminEditedAt,
            changeSummary = entry.AdminChangeSummary
        }, JsonOpts);
    }

    public async Task<IActionResult> OnPostStartKittingAsync(int id)
    {
        var existing = await _context.KittingLogs
            .AsNoTracking()
            .FirstOrDefaultAsync(k => k.Id == id);

        if (existing == null)
        {
            return NotFoundOrRedirect("Kitting Pick List not found.");
        }

        if (!_personaService.CanPerformFloorOps(existing.OriginYard))
        {
            return Forbid();
        }

        var (ok, err) = await _kittingSyncService.StartKittingAsync(id, _personaService);
        var updated = await _context.KittingLogs
            .Include(k => k.LineItems)
            .AsNoTracking()
            .FirstOrDefaultAsync(k => k.Id == id);

        if (IsAjaxRequest())
        {
            if (!ok || updated == null)
            {
                return BadRequest(new { success = false, error = err ?? "Could not start kitting." });
            }

            var availMap = await BuildAvailableOnHandMapAsync(updated);
            return new JsonResult(new
            {
                success = true,
                id = updated.Id,
                status = updated.Status,
                totalPicked = updated.LineItems.Sum(l => l.QuantityPicked),
                availableOnHand = availMap,
                containerCounts = BuildContainerCountsPayload(updated),
                workbench = await BuildWorkbenchPayloadAsync(updated)
            }, JsonOpts);
        }

        if (ok)
        {
            StatusMessage = $"Started kitting on {existing.BolNumber}.";
        }
        else
        {
            ErrorMessage = err;
        }

        return RedirectToCurrentState(id);
    }

    public async Task<IActionResult> OnPostSavePickProgressAsync(
        int id,
        List<KittingPickLineUpdate>? lines = null)
    {
        // Support application/json AJAX payloads as well as form-encoded & direct unit test calls
        if ((lines == null || lines.Count == 0) &&
            Request?.ContentType != null &&
            Request.ContentType.Contains("application/json", StringComparison.OrdinalIgnoreCase))
        {
            var jsonReq = await TryReadJsonSaveRequestAsync();
            if (jsonReq != null)
            {
                if (id <= 0 && jsonReq.Id > 0) id = jsonReq.Id;
                lines = jsonReq.Lines;
            }
        }

        var existing = await _context.KittingLogs
            .AsNoTracking()
            .FirstOrDefaultAsync(k => k.Id == id);

        if (existing == null)
        {
            return NotFoundOrRedirect("Kitting Pick List not found.");
        }

        if (!_personaService.CanPerformFloorOps(existing.OriginYard))
        {
            return Forbid();
        }

        var updateList = lines ?? new List<KittingPickLineUpdate>();
        var (ok, err, totalPicked) = await _kittingSyncService.UpdatePickProgressAsync(id, updateList, _personaService);

        if (IsAjaxRequest())
        {
            if (!ok)
            {
                return BadRequest(new { success = false, error = err });
            }

            var updated = await _context.KittingLogs
                .Include(k => k.LineItems)
                .AsNoTracking()
                .FirstAsync(k => k.Id == id);
            var availMap = await BuildAvailableOnHandMapAsync(updated);

            return new JsonResult(new
            {
                success = true,
                id = updated.Id,
                status = updated.Status,
                totalPicked,
                availableOnHand = availMap,
                containerCounts = BuildContainerCountsPayload(updated),
                revisionVersion = updated.RevisionVersion,
                workbench = await BuildWorkbenchPayloadAsync(updated)
            }, JsonOpts);
        }

        if (ok)
        {
            StatusMessage = $"Saved live kitting progress on {existing.BolNumber} ({totalPicked:0.##} total picked & staged in Inventory).";
        }
        else
        {
            ErrorMessage = err;
        }

        return RedirectToCurrentState(id);
    }

    public async Task<IActionResult> OnPostSubmitStagedAsync(int id)
    {
        var existing = await _context.KittingLogs
            .AsNoTracking()
            .FirstOrDefaultAsync(k => k.Id == id);

        if (existing == null)
        {
            return NotFoundOrRedirect("Kitting Pick List not found.");
        }

        if (!_personaService.CanPerformFloorOps(existing.OriginYard))
        {
            return Forbid();
        }

        var (ok, err) = await _kittingSyncService.SubmitStagedKittingAsync(id, _personaService);

        if (IsAjaxRequest())
        {
            if (!ok)
            {
                return BadRequest(new { success = false, error = err });
            }

            var updated = await _context.KittingLogs
                .Include(k => k.LineItems)
                .AsNoTracking()
                .FirstAsync(k => k.Id == id);
            return new JsonResult(new
            {
                success = true,
                id = updated.Id,
                status = updated.Status,
                workbench = await BuildWorkbenchPayloadAsync(updated)
            }, JsonOpts);
        }

        if (ok)
        {
            StatusMessage = $"Submitted {existing.BolNumber} as Staged — Pending Materials Admin Review.";
        }
        else
        {
            ErrorMessage = err;
        }

        return RedirectToCurrentState(id);
    }

    public async Task<IActionResult> OnPostApproveExitAsync(
        int id,
        string? destinationDepartment = null,
        string? custodyRecipient = null,
        string? approvalNotes = null)
    {
        var existing = await _context.KittingLogs
            .AsNoTracking()
            .FirstOrDefaultAsync(k => k.Id == id);

        if (existing == null)
        {
            return NotFoundOrRedirect("Kitting Pick List not found.");
        }

        if (!_personaService.CanApproveDepartmentExit(existing.OriginYard))
        {
            return Forbid();
        }

        var (ok, err) = await _kittingSyncService.ApproveDepartmentExitAsync(
            id,
            destinationDepartment,
            custodyRecipient,
            approvalNotes,
            _personaService);

        if (IsAjaxRequest())
        {
            if (!ok)
            {
                return BadRequest(new { success = false, error = err });
            }

            var updated = await _context.KittingLogs
                .Include(k => k.LineItems)
                .AsNoTracking()
                .FirstAsync(k => k.Id == id);
            return new JsonResult(new
            {
                success = true,
                id = updated.Id,
                status = updated.Status,
                custodyTransferredTo = updated.CustodyTransferredTo,
                workbench = await BuildWorkbenchPayloadAsync(updated)
            }, JsonOpts);
        }

        if (ok)
        {
            var refreshed = await _context.KittingLogs.AsNoTracking().FirstOrDefaultAsync(k => k.Id == id);
            StatusMessage = $"Approved custody exit for {existing.BolNumber}: {refreshed?.Status} ({refreshed?.CustodyTransferredTo}).";
        }
        else
        {
            ErrorMessage = err;
        }

        return RedirectToCurrentState(id);
    }

    public async Task<IActionResult> OnPostReturnToKitterAsync(int id, string? returnReason = null)
    {
        var existing = await _context.KittingLogs
            .AsNoTracking()
            .FirstOrDefaultAsync(k => k.Id == id);

        if (existing == null)
        {
            return NotFoundOrRedirect("Kitting Pick List not found.");
        }

        if (!_personaService.CanApproveDepartmentExit(existing.OriginYard))
        {
            return Forbid();
        }

        var (ok, err) = await _kittingSyncService.ReturnStagedToKitterAsync(id, returnReason, _personaService);

        if (IsAjaxRequest())
        {
            if (!ok)
            {
                return BadRequest(new { success = false, error = err });
            }

            var updated = await _context.KittingLogs
                .Include(k => k.LineItems)
                .AsNoTracking()
                .FirstAsync(k => k.Id == id);
            return new JsonResult(new
            {
                success = true,
                id = updated.Id,
                status = updated.Status,
                workbench = await BuildWorkbenchPayloadAsync(updated)
            }, JsonOpts);
        }

        if (ok)
        {
            StatusMessage = $"Returned {existing.BolNumber} to Kitter for adjustments.";
        }
        else
        {
            ErrorMessage = err;
        }

        return RedirectToCurrentState(id);
    }

    private async Task<object> BuildWorkbenchPayloadAsync(KittingLogEntry entry)
    {
        var availByLineId = await BuildAvailableOnHandMapAsync(entry);
        var paperTrail = KittingSyncService.ParsePaperTrail(entry.CustodyPaperTrailJson);
        var isLocked = KittingSyncService.IsPickListLockedForAdminEdit(entry.Status);

        var lineDtos = entry.LineItems
            .OrderBy(l => l.WasRemovedByAdmin)
            .ThenBy(l => l.Id)
            .Select(l =>
            {
                var (stageBase, stageDetail) = YardLocationsCatalog.ParseLocation(l.StageLocation);
                var heatChoices = (l.AvailableHeatNumbers ?? string.Empty)
                    .Split(new[] { ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                return new
                {
                    id = l.Id,
                    bolLineItemId = l.BolLineItemId,
                    bomId = l.BomId,
                    description = l.Description,
                    category = l.Category,
                    quantityOrdered = l.QuantityOrdered,
                    quantityPicked = l.QuantityPicked,
                    unit = l.Unit,
                    sourceBinLocation = l.SourceBinLocation,
                    availableHeatNumbers = l.AvailableHeatNumbers,
                    heatChoices,
                    selectedHeatNumber = l.SelectedHeatNumber,
                    kitContainerType = string.IsNullOrWhiteSpace(l.KitContainerType) ? "Pallet" : l.KitContainerType,
                    kitLocation = l.KitLocation,
                    stageLocation = l.StageLocation,
                    stageBaseLocation = stageBase,
                    stageLocationDetail = stageDetail,
                    isCustomLine = l.IsCustomLine,
                    previousOrderedQuantity = l.PreviousOrderedQuantity,
                    wasModifiedByAdmin = l.WasModifiedByAdmin,
                    wasRemovedByAdmin = l.WasRemovedByAdmin,
                    wasAddedByAdmin = l.WasAddedByAdmin,
                    hasPickedConflict = l.HasPickedConflict,
                    adminEditNote = l.AdminEditNote,
                    lastPickedBy = l.LastPickedBy,
                    lastPickedAt = l.LastPickedAt,
                    notes = l.Notes,
                    availableOnHand = availByLineId.TryGetValue(l.Id, out var avail) ? avail : 0m
                };
            })
            .ToList();

        return new
        {
            id = entry.Id,
            billOfLadingId = entry.BillOfLadingId,
            bolNumber = entry.BolNumber,
            clientName = entry.ClientName,
            jobNumber = entry.JobNumber,
            originYard = entry.OriginYard,
            destinationYard = entry.DestinationYard,
            destinationDepartment = entry.DestinationDepartment,
            shipTo = entry.ShipTo,
            type = entry.Type,
            priorities = entry.Priorities,
            status = entry.Status,
            isLockedForPicking = isLocked,
            isPendingAdminReview = IsStatus(entry.Status, "Staged - Pending Admin Review"),
            assignedKitter = entry.AssignedKitter,
            startedByKitter = entry.StartedByKitter,
            startedAt = entry.StartedAt,
            submittedByKitter = entry.SubmittedByKitter,
            submittedAt = entry.SubmittedAt,
            approvedByAdmin = entry.ApprovedByAdmin,
            approvedAt = entry.ApprovedAt,
            custodyTransferredTo = entry.CustodyTransferredTo,
            revisionVersion = entry.RevisionVersion,
            lastAdminEditedAt = entry.LastAdminEditedAt,
            lastAdminEditedBy = entry.LastAdminEditedBy,
            adminChangeSummary = entry.AdminChangeSummary,
            notes = entry.Notes,
            totalOrdered = entry.LineItems.Where(l => !l.WasRemovedByAdmin).Sum(l => l.QuantityOrdered),
            totalPicked = entry.LineItems.Sum(l => l.QuantityPicked),
            hasAnyConflict = entry.LineItems.Any(l => l.HasPickedConflict),
            containerCounts = BuildContainerCountsPayload(entry),
            canPerformFloorOps = _personaService.CanPerformFloorOps(entry.OriginYard),
            canApproveDepartmentExit = _personaService.CanApproveDepartmentExit(entry.OriginYard),
            paperTrail,
            lines = lineDtos
        };
    }

    private async Task<Dictionary<int, decimal>> BuildAvailableOnHandMapAsync(KittingLogEntry entry)
    {
        var stockList = await _shippingService.GetAvailableShiplooseStockAsync(
            originYard: entry.OriginYard,
            matchesJobScope: j => string.Equals(
                UserPersonaService.NormalizeJobBase(j),
                UserPersonaService.NormalizeJobBase(entry.JobNumber),
                StringComparison.OrdinalIgnoreCase));

        var stockLookup = stockList.ToDictionary(
            s => ShippingService.GetMaterialGroupKey(s.BomId, s.Description, entry.JobNumber),
            s => s.AvailableOnHand,
            StringComparer.OrdinalIgnoreCase);

        var result = new Dictionary<int, decimal>();
        foreach (var line in entry.LineItems)
        {
            if (line.IsCustomLine)
            {
                result[line.Id] = 0m;
                continue;
            }
            var key = ShippingService.GetMaterialGroupKey(line.BomId, line.Description, entry.JobNumber);
            result[line.Id] = stockLookup.TryGetValue(key, out var avail) ? avail : 0m;
        }
        return result;
    }

    private static object BuildContainerCountsPayload(KittingLogEntry entry) => new
    {
        assemblyCarts = entry.AssemblyCartCount,
        pallets = entry.PalletCount,
        crates = entry.CrateCount,
        boxes = entry.BoxCount
    };

    private bool IsAjaxRequest()
    {
        var headers = HttpContext?.Request?.Headers;
        if (headers == null) return false;
        if (string.Equals(headers["X-Requested-With"], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return headers.Accept.Any(a => a != null && a.Contains("application/json", StringComparison.OrdinalIgnoreCase));
    }

    private IActionResult NotFoundOrRedirect(string message)
    {
        if (IsAjaxRequest())
        {
            return NotFound(new { success = false, error = message });
        }
        ErrorMessage = message;
        return RedirectToPage(new { SearchTerm, StatusFilter, SortBy, SortDir });
    }

    private IActionResult RedirectToCurrentState(int? openId)
    {
        return RedirectToPage(new
        {
            openId,
            SearchTerm,
            StatusFilter,
            SortBy,
            SortDir
        });
    }

    private sealed class JsonSavePickRequest
    {
        public int Id { get; set; }
        public List<KittingPickLineUpdate>? Lines { get; set; }
    }

    private async Task<JsonSavePickRequest?> TryReadJsonSaveRequestAsync()
    {
        try
        {
            Request.EnableBuffering();
            Request.Body.Position = 0;
            using var reader = new StreamReader(Request.Body, leaveOpen: true);
            var body = await reader.ReadToEndAsync();
            Request.Body.Position = 0;
            if (string.IsNullOrWhiteSpace(body)) return null;
            return JsonSerializer.Deserialize<JsonSavePickRequest>(body, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
        }
        catch
        {
            return null;
        }
    }

    private static string NormalizeStatusFilter(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return "All";
        var f = filter.Trim();
        if (f.Equals("Open", StringComparison.OrdinalIgnoreCase) || f.Equals("Open - Pending Kitting", StringComparison.OrdinalIgnoreCase))
            return "Open";
        if (f.Equals("InProgress", StringComparison.OrdinalIgnoreCase) || f.Equals("In Progress - Kitting", StringComparison.OrdinalIgnoreCase))
            return "InProgress";
        if (f.Equals("PendingReview", StringComparison.OrdinalIgnoreCase) || f.Equals("Staged - Pending Admin Review", StringComparison.OrdinalIgnoreCase))
            return "PendingReview";
        if (f.Equals("ApprovedComplete", StringComparison.OrdinalIgnoreCase) ||
            f.Equals("Approved", StringComparison.OrdinalIgnoreCase) ||
            f.Equals("Complete", StringComparison.OrdinalIgnoreCase) ||
            f.Equals("Approved / Complete", StringComparison.OrdinalIgnoreCase))
            return "ApprovedComplete";
        return "All";
    }

    private static bool IsStatus(string? actual, string expected)
        => string.Equals(actual?.Trim(), expected, StringComparison.OrdinalIgnoreCase);

    private static bool IsApprovedOrCompleteStatus(string? status)
        => IsStatus(status, "Approved - Ready for Driver") ||
           IsStatus(status, "Complete - Custody Transferred") ||
           IsStatus(status, "Dispatched to Driver");

    private static bool ContainsIgnoreCase(string? source, string term)
        => !string.IsNullOrWhiteSpace(source) && source.Contains(term, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<KittingLogEntry> ApplySort(IEnumerable<KittingLogEntry> source, string? sortBy, string? sortDir)
    {
        bool asc = string.Equals(sortDir, "asc", StringComparison.OrdinalIgnoreCase);
        var key = (sortBy ?? "DateCreated").Trim();

        Func<KittingLogEntry, object> selector = key.ToLowerInvariant() switch
        {
            "bolnumber" => k => k.BolNumber,
            "jobnumber" => k => k.JobNumber,
            "originyard" => k => k.OriginYard,
            "destinationdepartment" => k => k.DestinationDepartment,
            "shipto" => k => k.ShipTo,
            "priorities" => k => k.Priorities,
            "containers" => k => k.AssemblyCartCount + k.PalletCount + k.CrateCount + k.BoxCount,
            "status" => k => k.Status,
            "revisionversion" => k => k.RevisionVersion,
            "pickedprogress" => k => k.LineItems.Sum(l => l.QuantityPicked),
            _ => k => k.DateCreated
        };

        return asc ? source.OrderBy(selector).ThenBy(k => k.Id) : source.OrderByDescending(selector).ThenByDescending(k => k.Id);
    }

    public static string GetStatusBadgeClass(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return "kit-badge-open";
        if (status.StartsWith("Open", StringComparison.OrdinalIgnoreCase)) return "kit-badge-open";
        if (status.StartsWith("In Progress", StringComparison.OrdinalIgnoreCase)) return "kit-badge-progress";
        if (status.StartsWith("Staged", StringComparison.OrdinalIgnoreCase)) return "kit-badge-review";
        if (status.StartsWith("Approved", StringComparison.OrdinalIgnoreCase)) return "kit-badge-approved";
        return "kit-badge-complete";
    }
}
