using System.Text.Json;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;
using MaterialsAlstar.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MaterialsAlstar.Controllers;

[Route("KittingLog")]
[Route("Materials/KittingLog")]
public class KittingLogController : Controller
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly AppDbContext _context;
    private readonly KittingSyncService _kittingSyncService;
    private readonly ShippingService _shippingService;
    private readonly IUserPersonaService _personaService;

    public KittingLogController(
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

    public UserPersona CurrentPersona => _personaService.CurrentPersona;

    public string? StatusMessage
    {
        get => TempData?["StatusMessage"] as string;
        set { if (TempData != null) TempData["StatusMessage"] = value; }
    }

    public string? ErrorMessage
    {
        get => TempData?["ErrorMessage"] as string;
        set { if (TempData != null) TempData["ErrorMessage"] = value; }
    }

    [HttpGet("")]
    [HttpGet("Index")]
    public async Task<IActionResult> Index(
        string? SearchTerm = null,
        string StatusFilter = "All",
        string SortBy = "DateCreated",
        string SortDir = "desc",
        int? OpenId = null,
        string YardFilter = "all")
    {
        var vm = new KittingLogViewModel(_personaService)
        {
            SearchTerm = SearchTerm,
            StatusFilter = string.IsNullOrWhiteSpace(StatusFilter) ? "All" : StatusFilter,
            SortBy = string.IsNullOrWhiteSpace(SortBy) ? "DateCreated" : SortBy,
            SortDir = string.IsNullOrWhiteSpace(SortDir) ? "desc" : SortDir,
            OpenId = OpenId,
            YardFilter = string.IsNullOrWhiteSpace(YardFilter) ? "all" : YardFilter,
            StatusMessage = StatusMessage,
            ErrorMessage = ErrorMessage
        };

        var allScoped = (await _context.KittingLogs
            .Include(k => k.LineItems)
            .AsNoTracking()
            .ToListAsync())
            .Where(k => _personaService.CanAccessYard(k.OriginYard) &&
                        _personaService.MatchesClientJobScope(k.ClientName, k.JobNumber))
            .ToList();

        if (CurrentPersona.IsDevAdmin &&
            !string.IsNullOrWhiteSpace(vm.YardFilter) &&
            !string.Equals(vm.YardFilter, "all", StringComparison.OrdinalIgnoreCase))
        {
            var normalizedYard = UserPersonaService.NormalizeYardName(vm.YardFilter) ?? vm.YardFilter.Trim();
            allScoped = allScoped
                .Where(k => string.Equals(k.OriginYard, normalizedYard, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        vm.OpenCount = allScoped.Count(k => IsStatus(k.Status, "Open - Pending Kitting"));
        vm.InProgressCount = allScoped.Count(k => IsStatus(k.Status, "In Progress - Kitting"));
        vm.PendingReviewCount = allScoped.Count(k => IsStatus(k.Status, "Staged - Pending Admin Review"));
        vm.ApprovedCompleteCount = allScoped.Count(k => IsApprovedOrCompleteStatus(k.Status));
        vm.ConflictCount = allScoped.Count(k => k.LineItems.Any(l => l.HasPickedConflict));

        IEnumerable<KittingLogEntry> filtered = allScoped;

        filtered = NormalizeStatusFilter(vm.StatusFilter) switch
        {
            "Open" => filtered.Where(k => IsStatus(k.Status, "Open - Pending Kitting")),
            "InProgress" => filtered.Where(k => IsStatus(k.Status, "In Progress - Kitting")),
            "PendingReview" => filtered.Where(k => IsStatus(k.Status, "Staged - Pending Admin Review")),
            "ApprovedComplete" => filtered.Where(k => IsApprovedOrCompleteStatus(k.Status)),
            _ => filtered
        };

        if (!string.IsNullOrWhiteSpace(vm.SearchTerm))
        {
            var term = vm.SearchTerm.Trim();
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

        vm.Entries = ApplySort(filtered, vm.SortBy, vm.SortDir).ToList();

        if (vm.OpenId.HasValue)
        {
            vm.ActiveEntry = allScoped.FirstOrDefault(k => k.Id == vm.OpenId.Value);
            if (vm.ActiveEntry != null)
            {
                var payload = await BuildWorkbenchPayloadAsync(vm.ActiveEntry);
                vm.ActiveEntryJson = JsonSerializer.Serialize(payload, JsonOpts);
            }
            else if (string.IsNullOrWhiteSpace(vm.ErrorMessage))
            {
                vm.ErrorMessage = $"Pick List #{vm.OpenId.Value} was not found in your active yard/job scope.";
            }
        }

        return View(vm);
    }

    [HttpGet("Workbench")]
    public async Task<IActionResult> Workbench(int id)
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

    [HttpGet("CheckRevision")]
    public async Task<IActionResult> CheckRevision(int id, int rev)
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

    [HttpPost("StartKitting")]
    public async Task<IActionResult> StartKitting(
        int id,
        string? SearchTerm = null,
        string StatusFilter = "All",
        string SortBy = "DateCreated",
        string SortDir = "desc")
    {
        var existing = await _context.KittingLogs
            .AsNoTracking()
            .FirstOrDefaultAsync(k => k.Id == id);

        if (existing == null)
        {
            return NotFoundOrRedirect("Kitting Pick List not found.", SearchTerm, StatusFilter, SortBy, SortDir);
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
            StatusMessage = $"Started kitting on {existing.BolNumber}.";
        else
            ErrorMessage = err;

        return RedirectToCurrentState(id, SearchTerm, StatusFilter, SortBy, SortDir);
    }

    [HttpPost("SavePickProgress")]
    public async Task<IActionResult> SavePickProgress(
        int id,
        List<KittingPickLineUpdate>? lines = null,
        string? SearchTerm = null,
        string StatusFilter = "All",
        string SortBy = "DateCreated",
        string SortDir = "desc")
    {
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
            return NotFoundOrRedirect("Kitting Pick List not found.", SearchTerm, StatusFilter, SortBy, SortDir);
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
            StatusMessage = $"Saved live kitting progress on {existing.BolNumber} ({totalPicked:0.##} total picked & staged in Inventory).";
        else
            ErrorMessage = err;

        return RedirectToCurrentState(id, SearchTerm, StatusFilter, SortBy, SortDir);
    }

    [HttpPost("SubmitStaged")]
    public async Task<IActionResult> SubmitStaged(
        int id,
        string? SearchTerm = null,
        string StatusFilter = "All",
        string SortBy = "DateCreated",
        string SortDir = "desc")
    {
        var existing = await _context.KittingLogs
            .AsNoTracking()
            .FirstOrDefaultAsync(k => k.Id == id);

        if (existing == null)
        {
            return NotFoundOrRedirect("Kitting Pick List not found.", SearchTerm, StatusFilter, SortBy, SortDir);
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
            StatusMessage = $"Submitted {existing.BolNumber} as Staged — Pending Materials Admin Review.";
        else
            ErrorMessage = err;

        return RedirectToCurrentState(id, SearchTerm, StatusFilter, SortBy, SortDir);
    }

    [HttpPost("ApproveExit")]
    public async Task<IActionResult> ApproveExit(
        int id,
        string? destinationDepartment = null,
        string? custodyRecipient = null,
        string? approvalNotes = null,
        string? SearchTerm = null,
        string StatusFilter = "All",
        string SortBy = "DateCreated",
        string SortDir = "desc")
    {
        var existing = await _context.KittingLogs
            .AsNoTracking()
            .FirstOrDefaultAsync(k => k.Id == id);

        if (existing == null)
        {
            return NotFoundOrRedirect("Kitting Pick List not found.", SearchTerm, StatusFilter, SortBy, SortDir);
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

        return RedirectToCurrentState(id, SearchTerm, StatusFilter, SortBy, SortDir);
    }

    [HttpPost("ReturnToKitter")]
    public async Task<IActionResult> ReturnToKitter(
        int id,
        string? returnReason = null,
        string? SearchTerm = null,
        string StatusFilter = "All",
        string SortBy = "DateCreated",
        string SortDir = "desc")
    {
        var existing = await _context.KittingLogs
            .AsNoTracking()
            .FirstOrDefaultAsync(k => k.Id == id);

        if (existing == null)
        {
            return NotFoundOrRedirect("Kitting Pick List not found.", SearchTerm, StatusFilter, SortBy, SortDir);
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
            StatusMessage = $"Returned {existing.BolNumber} to Kitter for adjustments.";
        else
            ErrorMessage = err;

        return RedirectToCurrentState(id, SearchTerm, StatusFilter, SortBy, SortDir);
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

    private IActionResult NotFoundOrRedirect(string message, string? SearchTerm, string StatusFilter, string SortBy, string SortDir)
    {
        if (IsAjaxRequest())
        {
            return NotFound(new { success = false, error = message });
        }
        ErrorMessage = message;
        return RedirectToAction(nameof(Index), new { SearchTerm, StatusFilter, SortBy, SortDir });
    }

    private IActionResult RedirectToCurrentState(int? openId, string? SearchTerm, string StatusFilter, string SortBy, string SortDir) =>
        RedirectToAction(nameof(Index), new { OpenId = openId, SearchTerm, StatusFilter, SortBy, SortDir });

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

    private static bool IsStatus(string? actual, string expected) =>
        string.Equals(actual?.Trim(), expected, StringComparison.OrdinalIgnoreCase);

    private static bool IsApprovedOrCompleteStatus(string? status) =>
        IsStatus(status, "Approved - Ready for Driver") ||
        IsStatus(status, "Complete - Custody Transferred") ||
        IsStatus(status, "Dispatched to Driver");

    private static bool ContainsIgnoreCase(string? source, string term) =>
        !string.IsNullOrWhiteSpace(source) && source.Contains(term, StringComparison.OrdinalIgnoreCase);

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
}
