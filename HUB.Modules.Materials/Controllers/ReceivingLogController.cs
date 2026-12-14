using System.Text.Json;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;
using MaterialsAlstar.ViewModels;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MaterialsAlstar.Controllers;

[Route("ReceivingLog")]
[Route("Materials/ReceivingLog")]
public class ReceivingLogController : Controller
{
    private readonly AppDbContext _context;
    private readonly IWebHostEnvironment _env;
    private readonly IUserPersonaService _personaService;

    public ReceivingLogController(AppDbContext context, IWebHostEnvironment env, IUserPersonaService? personaService = null)
    {
        _context = context;
        _env = env;
        _personaService = personaService ?? new UserPersonaService();
    }

    public bool IsDevAdmin => _personaService.CurrentPersona.IsDevAdmin;

    private static string ResolveYardName(string? yardName) =>
        string.IsNullOrWhiteSpace(yardName) ? "Shep North" : yardName.Trim();

    private bool MatchesActiveYardFilter(string? yardName, string? yardFilter)
    {
        if (!_personaService.CanAccessYard(yardName))
        {
            return false;
        }

        if (IsDevAdmin &&
            !string.IsNullOrWhiteSpace(yardFilter) &&
            !string.Equals(yardFilter, "all", StringComparison.OrdinalIgnoreCase))
        {
            return string.Equals(ResolveYardName(yardName), yardFilter.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private bool MatchesActiveScope(ReceivingLogEntry entry, string? yardFilter) =>
        MatchesActiveYardFilter(entry.YardName, yardFilter) &&
        _personaService.MatchesClientJobScope(entry.ClientName, entry.JobNumber);

    [HttpGet("")]
    [HttpGet("Index")]
    public async Task<IActionResult> Index(
        string GroupBy = "loadtype",
        string? SearchTerm = null,
        string? StagingFilter = null,
        string? LoadTypeFilter = null,
        string? EntryStatusFilter = null,
        string? StatusFilter = "active",
        string? YardFilter = null,
        string? SortBy = null,
        string SortDir = "asc")
    {
        var vm = new ReceivingLogViewModel(_personaService)
        {
            GroupBy = string.IsNullOrWhiteSpace(GroupBy) ? "loadtype" : GroupBy,
            SearchTerm = SearchTerm,
            StagingFilter = StagingFilter,
            LoadTypeFilter = LoadTypeFilter,
            EntryStatusFilter = EntryStatusFilter,
            StatusFilter = string.IsNullOrWhiteSpace(StatusFilter) ? "active" : StatusFilter,
            YardFilter = YardFilter,
            SortBy = SortBy,
            SortDir = string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "desc" : "asc"
        };

        // 1. Load Admin Check-In Verification Queue (entries that need Materials Admin PO/Job approval)
        vm.AdminPendingShipments = (await _context.ReceivingLogs
            .Where(r => !r.IsAdminVerified)
            .OrderByDescending(r => r.ArrivalDateTime)
            .ToListAsync())
            .Where(r => MatchesActiveScope(r, vm.YardFilter))
            .ToList();

        vm.TotalAdminPendingCount = vm.AdminPendingShipments.Count;

        // 2. Load Admin Inspection Review Queue (inspected shipments awaiting admin audit)
        vm.AdminInspectionApprovalQueue = (await _context.ReceivingLogs
            .Where(r => r.Status == "Pending Admin Approval")
            .OrderByDescending(r => r.ReceiveEndTime ?? r.ArrivalDateTime)
            .ToListAsync())
            .Where(r => MatchesActiveScope(r, vm.YardFilter))
            .ToList();

        vm.TotalAdminInspectionCount = vm.AdminInspectionApprovalQueue.Count;

        // 3. Load verified landed entries
        var query = _context.ReceivingLogs
            .Where(r => r.IsAdminVerified)
            .AsQueryable();

        // Status Filter
        if (vm.StatusFilter == "active")
        {
            query = query.Where(r => r.Status != "Complete" && r.Status != "Approved - Pending QA");
        }
        else if (vm.StatusFilter == "completed")
        {
            query = query.Where(r => r.Status == "Complete" || r.Status == "Approved - Pending QA");
        }

        var allVerified = (await query.ToListAsync())
            .Where(r => MatchesActiveScope(r, vm.YardFilter))
            .ToList();

        vm.TotalLandedCount = allVerified.Count;
        vm.TotalInInspectionCount = allVerified.Count(r => r.Status == "In Inspection" || r.Status == "Inspecting");
        vm.TotalPalletsCount = allVerified.Sum(r => r.PalletCount);
        vm.TotalBoxesCount = allVerified.Sum(r => r.BoxCount);

        // Filter Options
        vm.StagingLocationOptions = allVerified
            .Select(r => r.StagingLocation)
            .Where(s => !string.IsNullOrEmpty(s))
            .Distinct()
            .OrderBy(s => s)
            .ToList();

        vm.LoadTypeOptions = allVerified
            .SelectMany(r => LoadTypeTagHelper.SplitLoadTypes(r.LoadType))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t)
            .ToList();

        vm.StatusOptions = allVerified
            .Select(r => ReceivingLogViewModel.GetStatusDisplayName(r.Status))
            .Where(s => !string.IsNullOrEmpty(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s)
            .ToList();

        // Distinct jobs from scoped Receiving Log entries for Admin Verification & Approval Modal
        var rawJobs = (await _context.ReceivingLogs
            .Where(r => !string.IsNullOrWhiteSpace(r.JobNumber))
            .Select(r => new { Job = r.JobNumber!.Trim(), r.ClientName, r.YardName })
            .ToListAsync())
            .Where(r => MatchesActiveYardFilter(r.YardName, vm.YardFilter) && _personaService.MatchesClientJobScope(r.ClientName, r.Job));

        vm.AvailableJobs = rawJobs
            .GroupBy(r => r.Job, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ReceivingLogViewModel.JobLookupOption
            {
                JobNumber = g.Key,
                ClientName = g.Select(x => x.ClientName).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))
            })
            .OrderBy(j => j.JobNumber)
            .ToList();

        // Search & Filters
        IEnumerable<ReceivingLogEntry> filtered = allVerified;

        if (!string.IsNullOrWhiteSpace(vm.SearchTerm))
        {
            var term = vm.SearchTerm.Trim().ToLowerInvariant();
            var termClean = term.Replace("-", "").Replace(" ", "");

            filtered = filtered.Where(r =>
                r.InspectionId.ToLowerInvariant().Contains(term) ||
                r.OrderId.ToLowerInvariant().Contains(term) ||
                r.JpKey.ToLowerInvariant().Contains(termClean) ||
                (r.JobNumber != null && r.JobNumber.ToLowerInvariant().Contains(term)) ||
                r.PoNumber.ToLowerInvariant().Contains(term) ||
                r.VendorName.ToLowerInvariant().Contains(term) ||
                r.PackingSlipNumber.ToLowerInvariant().Contains(term) ||
                r.BolNumber.ToLowerInvariant().Contains(term) ||
                r.StagingLocation.ToLowerInvariant().Contains(term) ||
                r.LoadType.ToLowerInvariant().Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(vm.StagingFilter))
        {
            filtered = filtered.Where(r => r.StagingLocation.Equals(vm.StagingFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(vm.LoadTypeFilter))
        {
            filtered = filtered.Where(r => LoadTypeTagHelper.MatchesFilter(r.LoadType, vm.LoadTypeFilter));
        }

        if (!string.IsNullOrWhiteSpace(vm.EntryStatusFilter))
        {
            filtered = filtered.Where(r =>
                ReceivingLogViewModel.GetStatusDisplayName(r.Status).Equals(vm.EntryStatusFilter, StringComparison.OrdinalIgnoreCase) ||
                r.Status.Equals(vm.EntryStatusFilter, StringComparison.OrdinalIgnoreCase));
        }

        vm.Items = ApplySort(filtered, vm.SortBy, vm.SortDir).ToList();
        vm.Groups = BuildGroups(filtered, vm.GroupBy);

        return View(vm);
    }

    private static IEnumerable<ReceivingLogEntry> ApplySort(IEnumerable<ReceivingLogEntry> source, string? sortBy, string sortDir)
    {
        if (string.IsNullOrWhiteSpace(sortBy))
        {
            return source
                .OrderBy(i => i.JpKey)
                .ThenBy(i => i.JobNumber ?? "ZZZZZ")
                .ThenBy(i => i.StagingLocation);
        }

        bool desc = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var key = sortBy.Trim().ToLowerInvariant();

        return (key, desc) switch
        {
            ("jpkey", false) => source.OrderBy(i => i.JpKey, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Id),
            ("jpkey", true) => source.OrderByDescending(i => i.JpKey, StringComparer.OrdinalIgnoreCase).ThenByDescending(i => i.Id),
            ("job", false) => source.OrderBy(i => i.JobNumber ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            ("job", true) => source.OrderByDescending(i => i.JobNumber ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            ("po", false) => source.OrderBy(i => i.PoNumber, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            ("po", true) => source.OrderByDescending(i => i.PoNumber, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            ("vendor", false) => source.OrderBy(i => i.VendorName, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            ("vendor", true) => source.OrderByDescending(i => i.VendorName, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            ("slip", false) => source.OrderBy(i => i.PackingSlipNumber, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            ("slip", true) => source.OrderByDescending(i => i.PackingSlipNumber, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            ("bol", false) => source.OrderBy(i => i.BolNumber, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            ("bol", true) => source.OrderByDescending(i => i.BolNumber, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            ("packages", false) => source.OrderBy(i => i.PalletCount + i.CrateCount + i.BoxCount).ThenBy(i => i.PalletCount).ThenBy(i => i.JpKey),
            ("packages", true) => source.OrderByDescending(i => i.PalletCount + i.CrateCount + i.BoxCount).ThenByDescending(i => i.PalletCount).ThenBy(i => i.JpKey),
            ("loadtype", false) => source.OrderBy(i => i.LoadType, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            ("loadtype", true) => source.OrderByDescending(i => i.LoadType, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            ("staging", false) => source.OrderBy(i => i.StagingLocation, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            ("staging", true) => source.OrderByDescending(i => i.StagingLocation, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            ("arrival", false) => source.OrderBy(i => i.ArrivalDateTime).ThenBy(i => i.JpKey),
            ("arrival", true) => source.OrderByDescending(i => i.ArrivalDateTime).ThenBy(i => i.JpKey),
            ("photo", false) => source.OrderBy(i => string.IsNullOrEmpty(i.PhotoPath) ? 0 : 1).ThenBy(i => i.JpKey),
            ("photo", true) => source.OrderByDescending(i => string.IsNullOrEmpty(i.PhotoPath) ? 0 : 1).ThenBy(i => i.JpKey),
            ("status", false) => source.OrderBy(i => ReceivingLogViewModel.GetStatusDisplayName(i.Status), StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            ("status", true) => source.OrderByDescending(i => ReceivingLogViewModel.GetStatusDisplayName(i.Status), StringComparer.OrdinalIgnoreCase).ThenBy(i => i.JpKey),
            _ => source.OrderBy(i => i.JpKey).ThenBy(i => i.JobNumber ?? "ZZZZZ").ThenBy(i => i.StagingLocation)
        };
    }

    private static List<ReceivingLogViewModel.ReceivingGroupViewModel> BuildGroups(IEnumerable<ReceivingLogEntry> items, string groupBy)
    {
        var result = new List<ReceivingLogViewModel.ReceivingGroupViewModel>();

        switch (groupBy.ToLowerInvariant())
        {
            case "staging":
                var stagingGroups = items
                    .GroupBy(i => string.IsNullOrWhiteSpace(i.StagingLocation) ? "Unassigned Location" : i.StagingLocation)
                    .OrderBy(g => g.Key);

                foreach (var g in stagingGroups)
                {
                    result.Add(new ReceivingLogViewModel.ReceivingGroupViewModel
                    {
                        GroupTitle = g.Key,
                        GroupKey = g.Key,
                        IconClass = "bi-geo-alt-fill",
                        BadgeClass = "bg-success",
                        Items = g
                            .OrderBy(i => i.JpKey)
                            .ThenBy(i => i.JobNumber ?? "ZZZZZ")
                            .ThenBy(i => i.StagingLocation)
                            .ToList()
                    });
                }
                break;

            case "job":
                var jobGroups = items
                    .GroupBy(i => string.IsNullOrWhiteSpace(i.JobNumber) ? "Client Supplied (Job Pending)" : i.JobNumber)
                    .OrderBy(g => g.Key);

                foreach (var g in jobGroups)
                {
                    result.Add(new ReceivingLogViewModel.ReceivingGroupViewModel
                    {
                        GroupTitle = g.Key.StartsWith("Client") ? g.Key : $"Job {g.Key}",
                        GroupKey = g.Key,
                        IconClass = "bi-briefcase-fill",
                        BadgeClass = "bg-dark",
                        Items = g
                            .OrderBy(i => i.JpKey)
                            .ThenBy(i => i.LoadType)
                            .ThenBy(i => i.StagingLocation)
                            .ToList()
                    });
                }
                break;

            case "flat":
                result.Add(new ReceivingLogViewModel.ReceivingGroupViewModel
                {
                    GroupTitle = "All Landed Shipments (Sorted by JP Key)",
                    GroupKey = "all",
                    IconClass = "bi-list-ul",
                    BadgeClass = "bg-primary",
                    Items = items
                        .OrderBy(i => i.JpKey)
                        .ThenBy(i => i.JobNumber ?? "ZZZZZ")
                        .ThenBy(i => i.StagingLocation)
                        .ToList()
                });
                break;

            case "loadtype":
            default:
                var typeGroups = items
                    .GroupBy(i => NormalizeGroupCategory(i.LoadType))
                    .OrderBy(g => GetCategoryDisplayPriority(g.Key));

                foreach (var g in typeGroups)
                {
                    var catInfo = GetCategoryMeta(g.Key);
                    result.Add(new ReceivingLogViewModel.ReceivingGroupViewModel
                    {
                        GroupTitle = g.Key,
                        GroupKey = g.Key,
                        IconClass = catInfo.Icon,
                        BadgeClass = catInfo.Badge,
                        Items = g
                            .OrderBy(i => i.JpKey)
                            .ThenBy(i => i.JobNumber ?? "ZZZZZ")
                            .ThenBy(i => i.StagingLocation)
                            .ToList()
                    });
                }
                break;
        }

        return result;
    }

    private static string NormalizeGroupCategory(string loadType)
    {
        var lower = (loadType ?? "").ToLowerInvariant();

        if (lower.Contains("sng") || lower.Contains("bolt") || lower.Contains("stud") || lower.Contains("gasket") || lower.Contains("fastener"))
            return "Studs, Nuts, Gaskets (SNG / Bolt-Up)";

        if (lower.Contains("pipe") && !lower.Contains("fitting"))
            return "Pipe";

        if (lower.Contains("valve"))
            return "Valves";

        if (lower.Contains("flange") || lower.Contains("fitting"))
            return "Flanges & Fittings";

        if (lower.Contains("support"))
            return "Supports";

        if (lower.Contains("instrument") || lower.Contains("electrical"))
            return "Instrumentation & Electrical";

        if (lower.Contains("paint") || lower.Contains("consumable"))
            return "Paint & Consumables";

        return string.IsNullOrWhiteSpace(loadType) ? "General Materials / Misc" : loadType;
    }

    private static int GetCategoryDisplayPriority(string category)
    {
        return category switch
        {
            var c when c.Contains("SNG") => 1,
            var c when c.Equals("Pipe", StringComparison.OrdinalIgnoreCase) => 2,
            var c when c.Contains("Valve") => 3,
            var c when c.Contains("Flange") => 4,
            var c when c.Contains("Support") => 5,
            var c when c.Contains("Instrumentation") => 6,
            _ => 10
        };
    }

    private static (string Icon, string Badge) GetCategoryMeta(string category)
    {
        if (category.Contains("SNG")) return ("bi-gear-wide-connected", "bg-warning text-dark");
        if (category.Contains("Pipe")) return ("bi-symmetry-horizontal", "bg-primary text-white");
        if (category.Contains("Valve")) return ("bi-droplet-half", "bg-danger text-white");
        if (category.Contains("Flange")) return ("bi-record-circle", "bg-success text-white");
        if (category.Contains("Support")) return ("bi-bounding-box", "bg-info text-dark");
        if (category.Contains("Instrumentation")) return ("bi-cpu", "bg-secondary text-white");
        return ("bi-box-seam", "bg-dark text-white");
    }

    private IActionResult RedirectWithFilters(
        string GroupBy = "loadtype",
        string? StagingFilter = null,
        string? LoadTypeFilter = null,
        string? EntryStatusFilter = null,
        string? StatusFilter = "active",
        string? SearchTerm = null,
        string? YardFilter = null,
        string? SortBy = null,
        string SortDir = "asc") =>
        RedirectToAction(nameof(Index), new { GroupBy, StagingFilter, LoadTypeFilter, EntryStatusFilter, StatusFilter, SearchTerm, YardFilter, SortBy, SortDir });

    [HttpPost("ApproveQaMtr")]
    public async Task<IActionResult> ApproveQaMtr(
        int id,
        string? mrrNumber,
        string GroupBy = "loadtype",
        string? StagingFilter = null,
        string? LoadTypeFilter = null,
        string? EntryStatusFilter = null,
        string? StatusFilter = "active",
        string? SearchTerm = null,
        string? YardFilter = null,
        string? SortBy = null,
        string SortDir = "asc")
    {
        var entry = await _context.ReceivingLogs.FindAsync(id);
        if (entry == null) return NotFound();
        if (!_personaService.CanApproveDepartmentExit(entry.YardName)) return Forbid();

        if (!string.Equals(entry.Status, "Approved - Pending QA", StringComparison.OrdinalIgnoreCase))
        {
            if (TempData != null)
            {
                TempData["WarningMessage"] = $"Shipment {entry.JpKey} is '{entry.Status}' and cannot be QA MTR released (must be 'Approved - Pending QA').";
            }
            return RedirectWithFilters(GroupBy, StagingFilter, LoadTypeFilter, EntryStatusFilter, StatusFilter, SearchTerm, YardFilter, SortBy, SortDir);
        }

        entry.Status = "Complete";
        entry.QcMtrCheck = "Complete";
        entry.MaterialsMtrCheck = "Complete";
        if (!string.IsNullOrWhiteSpace(mrrNumber))
        {
            entry.MrrNumber = mrrNumber.Trim();
        }

        var entryYard = ResolveYardName(entry.YardName);
        var receiverId = !string.IsNullOrWhiteSpace(entry.RecId) ? entry.RecId : $"REC-{entry.Id:D4}";

        var candidates = await _context.Materials
            .Where(m => m.Status == "Received - Pending QA" &&
                        (m.ReceivingLogEntryId == entry.Id ||
                         (m.PoNumber == entry.PoNumber &&
                          ((!string.IsNullOrWhiteSpace(entry.PackingSlipNumber) && m.FormNumber == entry.PackingSlipNumber) ||
                           m.ReceiverId == receiverId))))
            .ToListAsync();

        int releasedCount = 0;
        foreach (var mat in candidates.Where(m => string.Equals(ResolveYardName(m.YardName), entryYard, StringComparison.OrdinalIgnoreCase)))
        {
            mat.Status = "Received";
            mat.IsQaApproved = true;
            releasedCount++;
        }

        await _context.SaveChangesAsync();

        if (TempData != null)
        {
            TempData["SuccessMessage"] = $"QA MTR Release complete for {entry.JpKey} (Status -> Complete, {releasedCount} inventory row(s) upgraded to Received).";
        }

        return RedirectWithFilters(GroupBy, StagingFilter, LoadTypeFilter, EntryStatusFilter, StatusFilter, SearchTerm, YardFilter, SortBy, SortDir);
    }

    [HttpPost("ApproveShipment")]
    public async Task<IActionResult> ApproveShipment(
        int entryId,
        string? jobNumber,
        string? assignedLoadType,
        string? stagingLocation,
        string? adminNotes,
        string? stagingLocationDetail = null,
        string GroupBy = "loadtype",
        string? StagingFilter = null,
        string? LoadTypeFilter = null,
        string? EntryStatusFilter = null,
        string? StatusFilter = "active",
        string? SearchTerm = null,
        string? YardFilter = null,
        string? SortBy = null,
        string SortDir = "asc")
    {
        var entry = await _context.ReceivingLogs.FindAsync(entryId);
        if (entry == null) return NotFound();
        if (!_personaService.CanApproveDepartmentExit(entry.YardName)) return Forbid();

        if (!string.IsNullOrWhiteSpace(stagingLocation))
        {
            if (!YardLocationsCatalog.TryFormatLocation(stagingLocation, stagingLocationDetail, out var formattedStaging, out var locError, allowQuarantine: false))
            {
                if (TempData != null)
                {
                    TempData["WarningMessage"] = locError;
                }
                return RedirectWithFilters(GroupBy, StagingFilter, LoadTypeFilter, EntryStatusFilter, StatusFilter, SearchTerm, YardFilter, SortBy, SortDir);
            }
            entry.StagingLocation = formattedStaging;
        }
        else if (string.IsNullOrWhiteSpace(entry.StagingLocation))
        {
            entry.StagingLocation = "Walkway";
        }

        entry.IsAdminVerified = true;
        entry.AdminVerifiedBy = "Materials Admin";
        entry.AdminVerifiedAt = DateTime.Now;
        entry.Status = "Landed - Pending Inspection";

        if (!string.IsNullOrWhiteSpace(jobNumber))
        {
            var jNorm = HUB.Core.Services.JobNumberNormalizer.NormalizeSixDigitJob(jobNumber);
            HUB.Core.Services.JobNumberNormalizer.TryParseJobAndSuffix(jobNumber, out _, out var jSuf);
            entry.JobNumber = jNorm;
            if (!string.IsNullOrWhiteSpace(jSuf)) entry.OrderSuffix = jSuf;
            else if (string.IsNullOrWhiteSpace(entry.OrderSuffix)) entry.OrderSuffix = HUB.Core.Services.JobNumberNormalizer.ResolveYardOrderSuffix(entry.YardName);
            entry.JpKey = HUB.Core.Services.JobNumberNormalizer.BuildJpKey(entry.JobNumber, entry.OrderSuffix, entry.PoNumber);
            if (string.IsNullOrWhiteSpace(entry.ClientName))
            {
                entry.ClientName = ActiveJobsCatalog.FindByJob(entry.JobNumber)?.ClientName
                    ?? UserPersonaService.InferClientForJob(entry.JobNumber);
            }
        }

        bool isIy = entry.SourceBolId.HasValue || !string.IsNullOrWhiteSpace(entry.OriginYard);
        entry.PurchaserType = UniqueIdService.ToPurchaserCode(
            string.Equals(entry.FreeIssue, "Y", StringComparison.OrdinalIgnoreCase) ? "CS" : entry.PurchaserType,
            isIy);
        if (string.IsNullOrWhiteSpace(entry.InspectionId) ||
            (entry.InspectionId.Contains("-UNKN-", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(entry.JobNumber)))
        {
            var existingInsIds = await _context.ReceivingLogs
                .Where(r => r.Id != entry.Id && !string.IsNullOrEmpty(r.InspectionId))
                .Select(r => r.InspectionId)
                .ToListAsync();
            entry.InspectionId = UniqueIdService.GenerateInspectionId(
                existingInsIds, entry.JobNumber, entry.PurchaserType, entry.YardName, isIy);
            entry.RecId = entry.InspectionId;
        }

        if (!string.IsNullOrWhiteSpace(assignedLoadType))
        {
            entry.LoadType = assignedLoadType;
        }

        if (!string.IsNullOrWhiteSpace(adminNotes))
        {
            entry.Notes = string.IsNullOrWhiteSpace(entry.Notes)
                ? $"[Admin Verified]: {adminNotes}"
                : $"{entry.Notes} | [Admin Verified]: {adminNotes}";
        }

        await _context.SaveChangesAsync();

        if (!entry.SourceBolId.HasValue &&
            !string.IsNullOrWhiteSpace(entry.JobNumber) &&
            !string.IsNullOrWhiteSpace(entry.PoNumber) &&
            !await _context.InspectionLines.AnyAsync(l => l.ReceivingLogEntryId == entry.Id))
        {
            var vistaLines = new ShipmentImportService().LoadVistaBomForJobAndPo(
                entry.JobNumber, entry.PoNumber, entry.JpKey, entry.Id, includeFallback: false);
            if (vistaLines.Count > 0)
            {
                for (int i = 0; i < vistaLines.Count; i++)
                {
                    var vl = vistaLines[i];
                    _context.InspectionLines.Add(new InspectionLineItem
                    {
                        ReceivingLogEntryId = entry.Id,
                        InspectionId = entry.InspectionId,
                        OrderId = entry.OrderId,
                        JpKey = entry.JpKey,
                        PoNumber = entry.PoNumber,
                        PoLineNumber = string.IsNullOrWhiteSpace(vl.PoLineNumber) ? $"{i + 1}.00" : vl.PoLineNumber,
                        ItemDescription = vl.ItemDescription,
                        BomId = vl.BomId,
                        Category = vl.Category,
                        IsPressurized = vl.IsPressurized,
                        QuantityOrdered = vl.QuantityOrdered,
                        QuantityPreviouslyReceived = vl.QuantityPreviouslyReceived,
                        QuantityDue = vl.QuantityDue,
                        UnitOfMeasure = string.IsNullOrWhiteSpace(vl.UnitOfMeasure) ? "EA" : vl.UnitOfMeasure,
                        QuantityReceivedThisShipment = vl.QuantityDue > 0 ? vl.QuantityDue : vl.QuantityOrdered,
                        StorageLocation = entry.StagingLocation,
                        Notes = vl.Notes ?? string.Empty,
                        HasError = false
                    });
                }
                await _context.SaveChangesAsync();
            }
        }

        if (TempData != null)
        {
            TempData["SuccessMessage"] = $"Shipment {entry.JpKey} (PO {entry.PoNumber} - {entry.VendorName}) verified and approved into Receiving Queue at {entry.StagingLocation}.";
        }

        return RedirectWithFilters(GroupBy, StagingFilter, LoadTypeFilter, EntryStatusFilter, StatusFilter, SearchTerm, YardFilter, SortBy, SortDir);
    }

    [HttpPost("StartInspection")]
    public async Task<IActionResult> StartInspection(
        int entryId,
        string receiverName,
        string GroupBy = "loadtype",
        string? StagingFilter = null,
        string? LoadTypeFilter = null,
        string? EntryStatusFilter = null,
        string? StatusFilter = "active",
        string? SearchTerm = null,
        string? YardFilter = null,
        string? SortBy = null,
        string SortDir = "asc")
    {
        var entry = await _context.ReceivingLogs.FindAsync(entryId);
        if (entry == null) return NotFound();
        if (!_personaService.CanPerformFloorOps(entry.YardName)) return Forbid();

        entry.Status = "In Inspection";
        entry.ReceiverName = string.IsNullOrWhiteSpace(receiverName) ? "Receiver" : receiverName.Trim();

        await _context.SaveChangesAsync();

        if (TempData != null)
        {
            TempData["SuccessMessage"] = $"Physical receiving started for {entry.JpKey} by {entry.ReceiverName}.";
        }

        return RedirectWithFilters(GroupBy, StagingFilter, LoadTypeFilter, EntryStatusFilter, StatusFilter, SearchTerm, YardFilter, SortBy, SortDir);
    }

    [HttpPost("UpdateStaging")]
    public async Task<IActionResult> UpdateStaging(
        int entryId,
        string newStagingLocation,
        string? stagingLocationDetail = null,
        string GroupBy = "loadtype",
        string? StagingFilter = null,
        string? LoadTypeFilter = null,
        string? EntryStatusFilter = null,
        string? StatusFilter = "active",
        string? SearchTerm = null,
        string? YardFilter = null,
        string? SortBy = null,
        string SortDir = "asc")
    {
        var entry = await _context.ReceivingLogs.FindAsync(entryId);
        if (entry == null) return NotFound();
        if (!_personaService.CanPerformFloorOps(entry.YardName)) return Forbid();

        if (!YardLocationsCatalog.TryFormatLocation(newStagingLocation, stagingLocationDetail, out var formattedStaging, out var locError, allowQuarantine: false))
        {
            if (TempData != null)
            {
                TempData["WarningMessage"] = locError;
            }
            return RedirectWithFilters(GroupBy, StagingFilter, LoadTypeFilter, EntryStatusFilter, StatusFilter, SearchTerm, YardFilter, SortBy, SortDir);
        }

        entry.StagingLocation = formattedStaging;
        await _context.SaveChangesAsync();

        if (TempData != null)
        {
            TempData["SuccessMessage"] = $"Shipment {entry.JpKey} relocated to {formattedStaging}.";
        }

        return RedirectWithFilters(GroupBy, StagingFilter, LoadTypeFilter, EntryStatusFilter, StatusFilter, SearchTerm, YardFilter, SortBy, SortDir);
    }

    // -------------------------------------------------------------
    // Inspection Modal API & Workflow Handlers
    // -------------------------------------------------------------

    [HttpGet("InspectionData")]
    public async Task<IActionResult> InspectionData(int entryId, string? receiverName)
    {
        var entry = await _context.ReceivingLogs.FindAsync(entryId);
        if (entry == null) return NotFound(new { error = "Shipment not found" });
        if (!_personaService.CanPerformFloorOps(entry.YardName)) return Forbid();

        // Read-only GET: do not mutate entry.Status or SaveChangesAsync here.

        // 1. Resolve Lines: DB table -> Draft JSON -> Source BOL lines (inter-yard) -> Upstream ExpectedOrder -> VISTA BOM CSV
        List<ReceivingLogViewModel.InspectionLineDto> lines = new();

        var dbLines = await _context.InspectionLines
            .Where(l => l.ReceivingLogEntryId == entryId)
            .OrderBy(l => l.Id)
            .ToListAsync();

        if (dbLines.Count > 0)
        {
            lines = dbLines.Select(l => new ReceivingLogViewModel.InspectionLineDto
            {
                Id = l.Id,
                ReceivingLogEntryId = l.ReceivingLogEntryId,
                JpKey = l.JpKey,
                PoNumber = l.PoNumber,
                PoLineNumber = l.PoLineNumber,
                BomId = l.BomId,
                ItemDescription = l.ItemDescription,
                QuantityOrdered = l.QuantityOrdered,
                QuantityPreviouslyReceived = l.QuantityPreviouslyReceived,
                QuantityDue = l.QuantityDue,
                QuantityReceivedThisShipment = l.QuantityReceivedThisShipment,
                UnitOfMeasure = l.UnitOfMeasure,
                IsDescriptionMatched = l.IsDescriptionMatched,
                HeatNumber = l.HeatNumber,
                SerialNumber = l.SerialNumber,
                StorageLocation = l.StorageLocation,
                Notes = l.Notes,
                IsAdHoc = false,
                HasError = l.HasError,
                SourceBolLineItemId = l.SourceBolLineItemId,
                Category = l.Category,
                IsPressurized = l.IsPressurized
            }).ToList();
        }
        else if (!string.IsNullOrWhiteSpace(entry.InspectionDraftJson))
        {
            try
            {
                var draft = JsonSerializer.Deserialize<List<ReceivingLogViewModel.InspectionLineDto>>(entry.InspectionDraftJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (draft != null && draft.Count > 0)
                {
                    lines = draft;
                }
            }
            catch { }
        }

        if (lines.Count == 0)
        {
            var defaultStaging = string.IsNullOrWhiteSpace(entry.StagingLocation) ? "Walkway" : entry.StagingLocation;
            if (entry.SourceBolId.HasValue)
            {
                var bolLines = await _context.BolLineItems
                    .Where(li => li.BillOfLadingId == entry.SourceBolId.Value)
                    .OrderBy(li => li.Id)
                    .ToListAsync();

                lines = bolLines.Select((li, idx) => new ReceivingLogViewModel.InspectionLineDto
                {
                    ReceivingLogEntryId = entry.Id,
                    JpKey = entry.JpKey,
                    PoNumber = entry.PoNumber,
                    PoLineNumber = (idx + 1).ToString("0.00"),
                    BomId = li.BomId,
                    ItemDescription = li.Description,
                    QuantityOrdered = li.Quantity,
                    QuantityPreviouslyReceived = 0,
                    QuantityDue = li.Quantity,
                    QuantityReceivedThisShipment = li.Quantity,
                    UnitOfMeasure = string.IsNullOrWhiteSpace(li.Unit) ? "EA" : li.Unit,
                    IsDescriptionMatched = true,
                    HeatNumber = li.HeatNumber ?? "",
                    SerialNumber = li.SerialOrTagNumber ?? "",
                    StorageLocation = defaultStaging,
                    Notes = li.Notes ?? "",
                    IsAdHoc = false,
                    HasError = false,
                    SourceBolLineItemId = li.Id
                }).ToList();
            }
            else
            {
                List<ReceivingLogViewModel.InspectionLineDto>? orderHydrated = null;
                if (entry.ExpectedOrderId.HasValue)
                {
                    var parentOrder = await _context.ExpectedOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == entry.ExpectedOrderId.Value);
                    if (parentOrder != null && !string.IsNullOrWhiteSpace(parentOrder.OrderLineItemsJson))
                    {
                        var ordLines = ExpectedOrder.ParseLineItems(parentOrder.OrderLineItemsJson);
                        if (ordLines.Count > 0)
                        {
                            orderHydrated = new List<ReceivingLogViewModel.InspectionLineDto>();
                            for (int i = 0; i < ordLines.Count; i++)
                            {
                                var ol = ordLines[i];
                                orderHydrated.Add(new ReceivingLogViewModel.InspectionLineDto
                                {
                                    ReceivingLogEntryId = entry.Id,
                                    JpKey = entry.JpKey,
                                    PoNumber = entry.PoNumber,
                                    PoLineNumber = string.IsNullOrWhiteSpace(ol.LineNumber) ? $"{i + 1}.00" : ol.LineNumber,
                                    BomId = ol.BomId,
                                    ItemDescription = ol.Description,
                                    QuantityOrdered = ol.QuantityOrdered,
                                    QuantityPreviouslyReceived = 0m,
                                    QuantityDue = ol.QuantityOrdered,
                                    QuantityReceivedThisShipment = ol.QuantityOrdered,
                                    UnitOfMeasure = string.IsNullOrWhiteSpace(ol.Unit) ? "EA" : ol.Unit,
                                    IsDescriptionMatched = true,
                                    StorageLocation = defaultStaging,
                                    Notes = ol.Notes ?? string.Empty
                                });
                            }
                        }
                    }
                }

                if (orderHydrated != null && orderHydrated.Count > 0)
                {
                    lines = orderHydrated;
                }
                else
                {
                    var importService = new ShipmentImportService();
                    var bomLines = importService.LoadVistaBomForJobAndPo(
                        entry.JobNumber, entry.PoNumber, entry.JpKey, entry.Id, includeFallback: true);
                    lines = bomLines.Select(l => new ReceivingLogViewModel.InspectionLineDto
                    {
                        Id = l.Id,
                        ReceivingLogEntryId = l.ReceivingLogEntryId,
                        JpKey = l.JpKey,
                        PoNumber = l.PoNumber,
                        PoLineNumber = l.PoLineNumber,
                        BomId = l.BomId,
                        ItemDescription = l.ItemDescription,
                        QuantityOrdered = l.QuantityOrdered,
                        QuantityPreviouslyReceived = l.QuantityPreviouslyReceived,
                        QuantityDue = l.QuantityDue,
                        QuantityReceivedThisShipment = l.QuantityReceivedThisShipment,
                        UnitOfMeasure = l.UnitOfMeasure,
                        IsDescriptionMatched = l.IsDescriptionMatched,
                        HeatNumber = l.HeatNumber,
                        SerialNumber = l.SerialNumber,
                        StorageLocation = string.IsNullOrWhiteSpace(l.StorageLocation) ? defaultStaging : l.StorageLocation,
                        Notes = l.Notes,
                        IsAdHoc = false,
                        HasError = l.HasError
                    }).ToList();
                }
            }
        }

        // 2. Load Autocomplete Suggestions from Job 251078 Inventory (yard-scoped bin locations)
        var entryYard = ResolveYardName(entry.YardName);
        var materials = await _context.Materials
            .Where(m => (!string.IsNullOrEmpty(m.JobNumber) && m.JobNumber.StartsWith("251078")) ||
                        string.IsNullOrEmpty(m.JobNumber) ||
                        m.JobNumber == entry.JobNumber)
            .ToListAsync();

        var yardMaterials = materials
            .Where(m => string.Equals(ResolveYardName(m.YardName), entryYard, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var heatNumbers = materials
            .Select(m => m.HeatNumber)
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .SelectMany(h => h.Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            .Select(h => h.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(h => h)
            .ToList();

        var serialNumbers = materials
            .Select(m => m.SerialNumber)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .SelectMany(s => s.Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s)
            .ToList();

        var binLocations = yardMaterials
            .Select(m => m.BinLocation)
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Select(b => b.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(b => b)
            .ToList();

        foreach (var def in YardLocationsCatalog.AllLocations)
        {
            if (!binLocations.Contains(def, StringComparer.OrdinalIgnoreCase))
                binLocations.Add(def);
        }
        if (!binLocations.Contains(YardLocationsCatalog.Quarantine, StringComparer.OrdinalIgnoreCase))
            binLocations.Add(YardLocationsCatalog.Quarantine);

        var catalog = materials
            .GroupBy(m => (m.BomId ?? "").Trim().ToLowerInvariant())
            .Where(g => !string.IsNullOrEmpty(g.Key))
            .ToDictionary(
                g => g.Key,
                g => new
                {
                    heatNumbers = g.Select(x => x.HeatNumber).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList(),
                    serialNumbers = g.Select(x => x.SerialNumber).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList(),
                    binLocations = g.Where(x => string.Equals(ResolveYardName(x.YardName), entryYard, StringComparison.OrdinalIgnoreCase))
                                    .Select(x => x.BinLocation)
                                    .Where(x => !string.IsNullOrWhiteSpace(x))
                                    .Distinct()
                                    .ToList()
                }
            );

        return new JsonResult(new
        {
            id = entry.Id,
            jpKey = entry.JpKey,
            jobNumber = entry.JobNumber ?? "251078",
            clientName = entry.ClientName ?? ActiveJobsCatalog.FindByJob(entry.JobNumber)?.ClientName ?? string.Empty,
            poNumber = entry.PoNumber,
            vendorName = entry.VendorName,
            packingSlipNumber = entry.PackingSlipNumber,
            bolNumber = entry.BolNumber,
            packageSummary = entry.PackageSummary,
            stagingLocation = entry.StagingLocation,
            loadType = entry.LoadType,
            yardName = entryYard,
            originYard = entry.OriginYard,
            arrivalDateTime = entry.ArrivalDateTime.ToString("MMM d, yyyy h:mm tt"),
            receiveStartTime = entry.ReceiveStartTime?.ToString("MMM d, yyyy h:mm tt") ?? DateTime.Now.ToString("MMM d, yyyy h:mm tt"),
            receiveEndTime = entry.ReceiveEndTime?.ToString("MMM d, yyyy h:mm tt") ?? "",
            receiverName = entry.ReceiverName ?? "Receiver",
            status = entry.Status,
            inspectionNotes = entry.InspectionNotes ?? "",
            lines,
            autocomplete = new
            {
                heatNumbers,
                serialNumbers,
                binLocations,
                catalog
            }
        });
    }

    private void SyncInspectionLinesAndErrors(ReceivingLogEntry entry, List<ReceivingLogViewModel.InspectionLineDto> lines, string? receiverName)
    {
        entry.InspectionDraftJson = JsonSerializer.Serialize(lines);

        var existingLines = _context.InspectionLines.Where(l => l.ReceivingLogEntryId == entry.Id).ToList();
        if (existingLines.Count > 0)
        {
            _context.InspectionLines.RemoveRange(existingLines);
        }

        var existingErrors = _context.InspectionErrors.Where(e => e.ReceivingLogEntryId == entry.Id).ToList();
        var activeErrorLineNumbers = new HashSet<int>();

        int lineIdx = 1;
        foreach (var l in lines)
        {
            int currentLineIdx = lineIdx;
            string lineNum = !string.IsNullOrWhiteSpace(l.PoLineNumber) ? l.PoLineNumber.Trim() : currentLineIdx.ToString("0.00");
            int parsedLineNum = InspectionError.ParseLineNumber(lineNum) ?? currentLineIdx;
            lineIdx++;

            bool isLinePressurized = PressureClassificationService.IsPressurized(l.Category, l.ItemDescription, entry.LoadType);

            _context.InspectionLines.Add(new InspectionLineItem
            {
                ReceivingLogEntryId = entry.Id,
                InspectionId = entry.InspectionId,
                OrderId = entry.OrderId,
                JpKey = entry.JpKey,
                PoNumber = entry.PoNumber,
                PoLineNumber = lineNum,
                BomId = l.BomId ?? "",
                ItemDescription = l.ItemDescription ?? "",
                Category = !string.IsNullOrWhiteSpace(l.Category) ? l.Category : entry.LoadType,
                IsPressurized = isLinePressurized,
                QuantityOrdered = l.QuantityOrdered,
                QuantityPreviouslyReceived = l.QuantityPreviouslyReceived,
                QuantityDue = l.QuantityDue,
                UnitOfMeasure = string.IsNullOrWhiteSpace(l.UnitOfMeasure) ? "EA" : l.UnitOfMeasure,
                IsDescriptionMatched = l.IsDescriptionMatched,
                QuantityReceivedThisShipment = l.QuantityReceivedThisShipment,
                HeatNumber = l.HeatNumber ?? "",
                SerialNumber = l.SerialNumber ?? "",
                StorageLocation = l.StorageLocation ?? "",
                Notes = l.Notes ?? "",
                HasError = l.HasError,
                SourceBolLineItemId = l.SourceBolLineItemId
            });

            if (l.HasError)
            {
                activeErrorLineNumbers.Add(parsedLineNum);

                bool hasQtyShortage = l.QuantityReceivedThisShipment < l.QuantityDue && l.QuantityDue > 0;
                bool hasQtyOverage = l.QuantityReceivedThisShipment > l.QuantityDue;
                bool hasDescMismatch = !l.IsDescriptionMatched && l.QuantityReceivedThisShipment > 0;
                bool hasDamageOrNote = !string.IsNullOrWhiteSpace(l.Notes) &&
                    (l.Notes.Contains("damage", StringComparison.OrdinalIgnoreCase) ||
                     l.Notes.Contains("defect", StringComparison.OrdinalIgnoreCase) ||
                     l.Notes.Contains("reject", StringComparison.OrdinalIgnoreCase) ||
                     l.Notes.Contains("wrong", StringComparison.OrdinalIgnoreCase) ||
                     l.Notes.Contains("quarantine", StringComparison.OrdinalIgnoreCase) ||
                     l.Notes.Contains("scratch", StringComparison.OrdinalIgnoreCase) ||
                     l.Notes.Contains("broken", StringComparison.OrdinalIgnoreCase) ||
                     l.Notes.Contains("chem", StringComparison.OrdinalIgnoreCase) ||
                     l.Notes.Contains("aml", StringComparison.OrdinalIgnoreCase));

                string errType = hasDamageOrNote ? "Damaged Goods" :
                                 hasDescMismatch ? "Description Mismatch" :
                                 hasQtyShortage ? "Quantity Shortage" :
                                 hasQtyOverage ? "Quantity Overage" :
                                 (!string.IsNullOrWhiteSpace(l.Notes) && l.Notes.Contains("short", StringComparison.OrdinalIgnoreCase)) ? "Quantity Shortage" :
                                 "Inspection Error";

                string desc = hasDamageOrNote ? $"{l.Notes}" :
                              hasDescMismatch ? $"Description mismatch on Line {lineNum} ({l.ItemDescription})." :
                              hasQtyShortage ? $"Quantity shortage on ({l.QuantityDue - l.QuantityReceivedThisShipment} short)." :
                              hasQtyOverage ? $"Quantity overage on ({l.QuantityReceivedThisShipment - l.QuantityDue} over)." :
                              (!string.IsNullOrWhiteSpace(l.Notes) ? $"Error: {l.Notes}" : 
                              $"Error flagged on Line {lineNum} ({l.ItemDescription}) during receiving inspection.");

                string severity = hasDamageOrNote || hasDescMismatch || hasQtyShortage ? "High" : "Medium";

                var existingErr = existingErrors
                    .FirstOrDefault(e => e.AffectedLineNumber == parsedLineNum);

                var entryYard = ResolveYardName(entry.YardName);

                if (existingErr == null)
                {
                    var existingErrIds = _context.InspectionErrors
                        .Where(e => !string.IsNullOrEmpty(e.ErrorId))
                        .Select(e => e.ErrorId)
                        .ToList();
                    bool isIy = entry.SourceBolId.HasValue || !string.IsNullOrWhiteSpace(entry.OriginYard);
                    string errPurch = UniqueIdService.ToPurchaserCode(
                        string.Equals(entry.FreeIssue, "Y", StringComparison.OrdinalIgnoreCase) ? "CS" : entry.PurchaserType,
                        isIy);
                    string newErrId = UniqueIdService.GenerateErrorId(existingErrIds, entry.JobNumber, errPurch, entryYard, isIy);

                    _context.InspectionErrors.Add(new InspectionError
                    {
                        ReceivingLogEntryId = entry.Id,
                        ExpectedOrderId = entry.ExpectedOrderId,
                        ErrorId = newErrId,
                        InspectionId = entry.InspectionId,
                        OrderId = entry.OrderId,
                        PurchaserType = errPurch,
                        JpKey = entry.JpKey,
                        JobNumber = entry.JobNumber,
                        PoNumber = entry.PoNumber,
                        VendorName = entry.VendorName,
                        PackingSlipNumber = entry.PackingSlipNumber,
                        InspectorName = entry.ReceiverName ?? receiverName,
                        ArrivalDate = entry.ArrivalDateTime,
                        DateInspected = entry.ReceiveEndTime ?? entry.ReceiveStartTime ?? DateTime.Now,
                        IsQcChecked = entry.QcMtrCheck == "Complete",
                        QcNotes = entry.QcMtrComments,
                        IsSubmittedToScm = entry.IsSubmittedToScm,
                        ScmSubmittedAt = entry.ScmSubmittedAt,
                        ErrorType = errType,
                        ErrorDescription = desc,
                        Severity = severity,
                        AffectedLineNumber = parsedLineNum,
                        BomId = l.BomId,
                        QuantityOrdered = l.QuantityOrdered,
                        QuantityDue = l.QuantityDue,
                        QuantityReceived = l.QuantityReceivedThisShipment,
                        Status = "Open",
                        IsResolved = false,
                        CreatedAt = DateTime.Now,
                        BallInCourt = "Materials / QA Admin",
                        ItemDescription = l.ItemDescription,
                        HeatNumber = l.HeatNumber,
                        YardName = entryYard,
                        OriginYard = entry.OriginYard,
                        SourceBolId = entry.SourceBolId
                    });
                }
                else
                {
                    existingErr.JpKey = entry.JpKey;
                    existingErr.JobNumber = entry.JobNumber;
                    existingErr.PoNumber = entry.PoNumber;
                    existingErr.VendorName = entry.VendorName;
                    existingErr.PackingSlipNumber = entry.PackingSlipNumber;
                    existingErr.InspectorName = entry.ReceiverName ?? receiverName ?? existingErr.InspectorName;
                    existingErr.ArrivalDate = entry.ArrivalDateTime;
                    existingErr.DateInspected = entry.ReceiveEndTime ?? entry.ReceiveStartTime ?? existingErr.DateInspected ?? DateTime.Now;
                    existingErr.IsQcChecked = entry.QcMtrCheck == "Complete" || existingErr.IsQcChecked;
                    existingErr.ErrorType = errType;
                    existingErr.ErrorDescription = desc;
                    existingErr.Severity = severity;
                    existingErr.BomId = l.BomId;
                    existingErr.QuantityOrdered = l.QuantityOrdered;
                    existingErr.QuantityDue = l.QuantityDue;
                    existingErr.QuantityReceived = l.QuantityReceivedThisShipment;
                    existingErr.ItemDescription = l.ItemDescription;
                    existingErr.HeatNumber = l.HeatNumber;
                    existingErr.YardName = entryYard;
                    existingErr.OriginYard = entry.OriginYard;
                    existingErr.SourceBolId = entry.SourceBolId;
                }
            }
        }

        var removedErrorIds = new List<int>();
        foreach (var err in existingErrors)
        {
            if (!err.AffectedLineNumber.HasValue || !activeErrorLineNumbers.Contains(err.AffectedLineNumber.Value))
            {
                removedErrorIds.Add(err.Id);
                _context.InspectionErrors.Remove(err);
            }
        }

        if (removedErrorIds.Count > 0)
        {
            var orphanQuarantines = _context.Materials
                .Where(m => m.LinkedErrorId.HasValue &&
                            removedErrorIds.Contains(m.LinkedErrorId.Value) &&
                            m.TransactionType == "Quarantine")
                .ToList();
            if (orphanQuarantines.Count > 0)
            {
                _context.Materials.RemoveRange(orphanQuarantines);
            }
        }
    }

    private static bool TryNormalizeInspectionLineLocation(
        string? rawLocation,
        string? detail,
        bool allowQuarantine,
        decimal quantityReceived,
        string defaultStaging,
        out string formattedLocation,
        out string? errorMessage)
    {
        formattedLocation = string.Empty;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(rawLocation))
        {
            if (quantityReceived <= 0 && string.IsNullOrWhiteSpace(detail))
            {
                return true;
            }

            var fallback = string.IsNullOrWhiteSpace(defaultStaging) ? "Walkway" : defaultStaging;
            return YardLocationsCatalog.TryFormatLocation(fallback, detail, out formattedLocation, out errorMessage, allowQuarantine: false);
        }

        return YardLocationsCatalog.TryFormatLocation(rawLocation, detail, out formattedLocation, out errorMessage, allowQuarantine);
    }

    [HttpPost("SaveInspectionDraft")]
    public async Task<IActionResult> SaveInspectionDraft([FromBody] ReceivingLogViewModel.InspectionDraftRequest request)
    {
        if (request == null || request.EntryId <= 0) return BadRequest();

        var entry = await _context.ReceivingLogs.FindAsync(request.EntryId);
        if (entry == null) return NotFound();
        if (!_personaService.CanPerformFloorOps(entry.YardName)) return Forbid();

        if (entry.Status == "Landed - Pending Inspection" || entry.Status == "In Yard")
        {
            entry.Status = "Inspecting";
            entry.ReceiveStartTime ??= DateTime.Now;
        }

        if (!string.IsNullOrWhiteSpace(request.ReceiverName))
        {
            entry.ReceiverName = request.ReceiverName.Trim();
        }

        var lines = request.Lines ?? new List<ReceivingLogViewModel.InspectionLineDto>();
        foreach (var l in lines)
        {
            if (!string.IsNullOrWhiteSpace(l.StorageLocation) &&
                !string.IsNullOrWhiteSpace(l.StorageLocationDetail) &&
                YardLocationsCatalog.TryFormatLocation(l.StorageLocation, l.StorageLocationDetail, out var combinedLoc, out _, allowQuarantine: l.HasError))
            {
                l.StorageLocation = combinedLoc;
            }
        }

        entry.InspectionNotes = request.InspectionNotes;
        SyncInspectionLinesAndErrors(entry, lines, request.ReceiverName);

        await _context.SaveChangesAsync();

        return new JsonResult(new
        {
            success = true,
            savedAt = DateTime.Now.ToString("h:mm:ss tt")
        });
    }

    [HttpPost("SubmitInspection")]
    public async Task<IActionResult> SubmitInspection([FromBody] ReceivingLogViewModel.InspectionSubmitRequest request, string? YardFilter = null)
    {
        if (request == null || request.EntryId <= 0) return BadRequest();

        var entry = await _context.ReceivingLogs.FindAsync(request.EntryId);
        if (entry == null) return NotFound();
        if (!_personaService.CanPerformFloorOps(entry.YardName)) return Forbid();

        var lines = request.Lines ?? new List<ReceivingLogViewModel.InspectionLineDto>();
        var defaultStaging = !string.IsNullOrWhiteSpace(entry.StagingLocation) ? entry.StagingLocation.Trim() : "Walkway";
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (!TryNormalizeInspectionLineLocation(
                    l.StorageLocation,
                    l.StorageLocationDetail,
                    allowQuarantine: l.HasError,
                    l.QuantityReceivedThisShipment,
                    defaultStaging,
                    out var formattedLoc,
                    out var locErr))
            {
                var lineLabel = !string.IsNullOrWhiteSpace(l.PoLineNumber) ? l.PoLineNumber : (i + 1).ToString();
                return BadRequest(new { success = false, error = $"Line {lineLabel}: {locErr}" });
            }
            l.StorageLocation = formattedLoc;
        }

        entry.Status = "Pending Admin Approval";
        entry.ReceiveStartTime ??= DateTime.Now;
        entry.ReceiveEndTime = DateTime.Now;

        if (!string.IsNullOrWhiteSpace(request.ReceiverName))
        {
            entry.ReceiverName = request.ReceiverName.Trim();
        }

        entry.InspectionNotes = request.InspectionNotes;
        SyncInspectionLinesAndErrors(entry, lines, request.ReceiverName);
        await _context.SaveChangesAsync();

        // Determine if any line in this shipment contains pressurized material
        bool hasPressurized = lines.Any(l => l.QuantityReceivedThisShipment > 0 &&
            PressureClassificationService.IsPressurized(l.Category, l.ItemDescription, entry.LoadType));

        entry.HasPressurizedMaterial = hasPressurized;
        entry.AuditStatus = "Pending Audit";

        var entryYard = ResolveYardName(entry.YardName);
        bool isInterYardTransfer = entry.SourceBolId.HasValue;

        var existingInvIds = await _context.Materials
            .Where(m => !string.IsNullOrEmpty(m.InventoryId))
            .Select(m => m.InventoryId)
            .ToListAsync();

        var receiverId = !string.IsNullOrWhiteSpace(entry.RecId) ? entry.RecId : $"REC-{entry.Id:D4}";

        var existingMats = await _context.Materials
            .Where(m => m.ReceivingLogEntryId == entry.Id || (m.ReceiverId == receiverId && m.YardName == entryYard))
            .ToListAsync();

        var createdLines = _context.InspectionLines.Local
            .Where(l => l.ReceivingLogEntryId == entry.Id)
            .ToList();
        if (createdLines.Count == 0)
        {
            createdLines = await _context.InspectionLines
                .Where(l => l.ReceivingLogEntryId == entry.Id)
                .ToListAsync();
        }

        var existingErrors = _context.InspectionErrors.Local
            .Where(e => e.ReceivingLogEntryId == entry.Id)
            .ToList();
        if (existingErrors.Count == 0)
        {
            existingErrors = await _context.InspectionErrors
                .Where(e => e.ReceivingLogEntryId == entry.Id)
                .ToListAsync();
        }

        if (existingMats.Count == 0)
        {
            foreach (var line in createdLines.Where(l => l.QuantityReceivedThisShipment > 0))
            {
                bool linePressurized = PressureClassificationService.IsPressurized(line.Category, line.ItemDescription, entry.LoadType);
                line.IsPressurized = linePressurized;

                bool routeToQuarantine = line.HasError && !IsPureQuantityShortage(line);
                if (!routeToQuarantine)
                {
                    var cleanTransactionType = isInterYardTransfer ? "Transfer In" : "Rec";
                    var cleanStatus = linePressurized ? "Received - Pending QA" : "Received";
                    var cleanItem = CreateMaterialItemForLine(
                        entry,
                        line,
                        entryYard,
                        cleanTransactionType,
                        cleanStatus,
                        line.StorageLocation,
                        existingInventoryIds: existingInvIds);
                    cleanItem.IsPressurized = linePressurized;
                    cleanItem.IsQaApproved = !linePressurized;
                    _context.Materials.Add(cleanItem);
                }
                else
                {
                    var parsedPoLine = InspectionError.ParseLineNumber(line.PoLineNumber);
                    var err = existingErrors.FirstOrDefault(e =>
                        parsedPoLine.HasValue && e.AffectedLineNumber == parsedPoLine.Value);

                    var quarantineMat = CreateMaterialItemForLine(
                        entry,
                        line,
                        entryYard,
                        "Quarantine",
                        "Quarantine",
                        YardLocationsCatalog.Quarantine,
                        err?.Id,
                        existingInvIds);
                    quarantineMat.IsPressurized = linePressurized;
                    quarantineMat.IsQaApproved = false;
                    _context.Materials.Add(quarantineMat);

                    if (err != null)
                    {
                        err.IsQuarantinedInInventory = true;
                    }
                }

                line.QuantityPreviouslyReceived += line.QuantityReceivedThisShipment;
                line.QuantityDue = Math.Max(0, line.QuantityOrdered - line.QuantityPreviouslyReceived);
            }
        }

        if (entry.ExpectedOrderId.HasValue)
        {
            var expectedOrder = await _context.ExpectedOrders.FindAsync(entry.ExpectedOrderId.Value);
            if (expectedOrder != null)
            {
                bool hasErrorsRemaining = createdLines.Any(l => l.HasError);
                bool allFullyReceived = createdLines.Count > 0 && createdLines.All(l => l.QuantityDue <= 0);

                if (hasErrorsRemaining)
                {
                    expectedOrder.ReceivingStatus = "OS&D / Backorder";
                }
                else if (allFullyReceived)
                {
                    expectedOrder.ReceivingStatus = "Received";
                }
                else
                {
                    expectedOrder.ReceivingStatus = "Partially Received";
                }
            }
        }

        await _context.SaveChangesAsync();

        var pathBase = Request?.PathBase.HasValue == true ? Request.PathBase.Value!.TrimEnd('/') : string.Empty;
        var fallbackRedirect = string.IsNullOrWhiteSpace(YardFilter)
            ? $"{pathBase}/ReceivingLog"
            : $"{pathBase}/ReceivingLog?YardFilter={Uri.EscapeDataString(YardFilter)}";

        string targetApprover = hasPressurized ? "QA Team (Pressurized Material)" : "Materials Admin (Non-Pressurized)";
        return new JsonResult(new
        {
            success = true,
            message = $"Shipment {entry.JpKey} submitted to Audit Log for {targetApprover} approval.",
            redirectUrl = Url?.Action(nameof(Index), "ReceivingLog", new { YardFilter }) ?? fallbackRedirect
        });
    }

    [HttpPost("ApproveInspection")]
    public async Task<IActionResult> ApproveInspection(
        int entryId,
        string? adminNotes,
        string GroupBy = "loadtype",
        string? StagingFilter = null,
        string? LoadTypeFilter = null,
        string? EntryStatusFilter = null,
        string? StatusFilter = "active",
        string? SearchTerm = null,
        string? YardFilter = null,
        string? SortBy = null,
        string SortDir = "asc")
    {
        var entry = await _context.ReceivingLogs.FindAsync(entryId);
        if (entry == null) return NotFound();

        if (!_personaService.CanApproveDepartmentExit(entry.YardName)) return Forbid();

        if (string.Equals(entry.Status, "Approved - Pending QA", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(entry.Status, "Complete", StringComparison.OrdinalIgnoreCase))
        {
            if (TempData != null)
            {
                TempData["WarningMessage"] = $"Shipment {entry.JpKey} has already been approved ({entry.Status}).";
            }
            return RedirectWithFilters(GroupBy, StagingFilter, LoadTypeFilter, EntryStatusFilter, StatusFilter, SearchTerm, YardFilter, SortBy, SortDir);
        }

        var lines = await _context.InspectionLines
            .Where(l => l.ReceivingLogEntryId == entryId)
            .ToListAsync();

        if (lines.Count == 0 && !string.IsNullOrWhiteSpace(entry.InspectionDraftJson))
        {
            try
            {
                var dtoList = JsonSerializer.Deserialize<List<ReceivingLogViewModel.InspectionLineDto>>(entry.InspectionDraftJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (dtoList != null)
                {
                    lines = dtoList.Select((d, idx) => new InspectionLineItem
                    {
                        ReceivingLogEntryId = entryId,
                        JpKey = entry.JpKey,
                        PoNumber = entry.PoNumber,
                        PoLineNumber = !string.IsNullOrWhiteSpace(d.PoLineNumber) ? d.PoLineNumber.Trim() : (idx + 1).ToString("0.00"),
                        BomId = d.BomId,
                        ItemDescription = d.ItemDescription,
                        QuantityOrdered = d.QuantityOrdered,
                        QuantityPreviouslyReceived = d.QuantityPreviouslyReceived,
                        QuantityDue = d.QuantityDue,
                        UnitOfMeasure = d.UnitOfMeasure,
                        IsDescriptionMatched = d.IsDescriptionMatched,
                        QuantityReceivedThisShipment = d.QuantityReceivedThisShipment,
                        HeatNumber = d.HeatNumber ?? "",
                        SerialNumber = d.SerialNumber ?? "",
                        StorageLocation = d.StorageLocation ?? "",
                        Notes = d.Notes ?? "",
                        HasError = d.HasError,
                        SourceBolLineItemId = d.SourceBolLineItemId,
                        Category = d.Category ?? "",
                        IsPressurized = d.IsPressurized
                    }).ToList();
                }
            }
            catch { }
        }

        var defaultStaging = !string.IsNullOrWhiteSpace(entry.StagingLocation) ? entry.StagingLocation.Trim() : "Walkway";

        var resolvedLineBins = new Dictionary<InspectionLineItem, string>();
        foreach (var line in lines.Where(l => l.QuantityReceivedThisShipment > 0))
        {
            bool routeToQuarantine = line.HasError && !IsPureQuantityShortage(line);
            if (routeToQuarantine)
            {
                resolvedLineBins[line] = YardLocationsCatalog.Quarantine;
                continue;
            }

            if (!TryNormalizeInspectionLineLocation(
                    line.StorageLocation,
                    detail: null,
                    allowQuarantine: false,
                    line.QuantityReceivedThisShipment,
                    defaultStaging,
                    out var formattedBin,
                    out var locErr))
            {
                if (TempData != null)
                {
                    TempData["WarningMessage"] = $"Line {line.PoLineNumber}: {locErr}";
                }
                return RedirectWithFilters(GroupBy, StagingFilter, LoadTypeFilter, EntryStatusFilter, StatusFilter, SearchTerm, YardFilter, SortBy, SortDir);
            }

            line.StorageLocation = formattedBin;
            resolvedLineBins[line] = formattedBin;
        }

        var entryYard = ResolveYardName(entry.YardName);
        bool isInterYardTransfer = entry.SourceBolId.HasValue;
        bool hasPressurizedLines = entry.HasPressurizedMaterial ||
            lines.Any(l => l.QuantityReceivedThisShipment > 0 &&
                (l.IsPressurized || PressureClassificationService.IsPressurized(l.Category, l.ItemDescription, entry.LoadType)));

        entry.HasPressurizedMaterial = hasPressurizedLines;
        entry.Status = (hasPressurizedLines && !isInterYardTransfer) ? "Approved - Pending QA" : "Complete";
        entry.AuditStatus = "Pending Audit";
        entry.ReceivingCompletedAt = DateTime.Now;

        if (!string.IsNullOrWhiteSpace(adminNotes))
        {
            entry.Notes = string.IsNullOrWhiteSpace(entry.Notes)
                ? $"[Yard Inspection Approved]: {adminNotes}"
                : $"{entry.Notes} | [Yard Inspection Approved]: {adminNotes}";
        }

        var receiverId = !string.IsNullOrWhiteSpace(entry.RecId) ? entry.RecId : $"REC-{entry.Id:D4}";

        var existingMats = await _context.Materials
            .Where(m => m.ReceivingLogEntryId == entry.Id ||
                        (m.ReceiverId == receiverId && m.YardName == entryYard) ||
                        (!string.IsNullOrWhiteSpace(entry.PackingSlipNumber) && m.FormNumber == entry.PackingSlipNumber && m.PoNumber == entry.PoNumber))
            .ToListAsync();

        if (existingMats.Count > 0)
        {
            foreach (var mat in existingMats)
            {
                if (isInterYardTransfer || !mat.IsPressurized)
                {
                    mat.Status = "Received";
                    mat.IsQaApproved = true;
                }
            }
        }

        var existingErrors = await _context.InspectionErrors
            .Where(e => e.ReceivingLogEntryId == entryId)
            .ToListAsync();

        var errorIds = existingErrors.Select(e => e.Id).ToHashSet();
        var existingQuarantineMaterials = errorIds.Count > 0
            ? await _context.Materials
                .Where(m => m.TransactionType == "Quarantine" && m.LinkedErrorId != null && errorIds.Contains(m.LinkedErrorId.Value))
                .ToListAsync()
            : new List<MaterialItem>();

        var quarantineMaterialsToLink = new List<(MaterialItem Mat, InspectionError Err)>();

        var existingInvIds = await _context.Materials
            .Where(m => !string.IsNullOrEmpty(m.InventoryId))
            .Select(m => m.InventoryId)
            .ToListAsync();

        int addedCount = 0;
        if (existingMats.Count == 0)
        {
            foreach (var line in lines.Where(l => l.QuantityReceivedThisShipment > 0))
            {
                var effectiveBin = resolvedLineBins[line];

                bool routeToQuarantine = line.HasError && !IsPureQuantityShortage(line);

                if (!routeToQuarantine)
                {
                    bool linePressurized = line.IsPressurized || PressureClassificationService.IsPressurized(line.Category, line.ItemDescription, entry.LoadType);
                    var cleanTransactionType = isInterYardTransfer ? "Transfer In" : "Rec";
                    var cleanStatus = (linePressurized && !isInterYardTransfer) ? "Received - Pending QA" : "Received";
                    var cleanItem = CreateMaterialItemForLine(
                        entry,
                        line,
                        entryYard,
                        cleanTransactionType,
                        cleanStatus,
                        effectiveBin,
                        existingInventoryIds: existingInvIds);
                    cleanItem.IsPressurized = linePressurized;
                    cleanItem.IsQaApproved = !linePressurized || isInterYardTransfer;
                    _context.Materials.Add(cleanItem);
                    addedCount++;
                }
                else
                {
                    var parsedPoLine = InspectionError.ParseLineNumber(line.PoLineNumber);
                    var err = existingErrors.FirstOrDefault(e =>
                        parsedPoLine.HasValue && e.AffectedLineNumber == parsedPoLine.Value);

                    bool alreadyQuarantined = false;
                    if (err != null)
                    {
                        if (err.IsQuarantinedInInventory || err.QuarantineMaterialItemId.HasValue || existingQuarantineMaterials.Any(m => m.LinkedErrorId == err.Id))
                        {
                            alreadyQuarantined = true;
                        }
                    }
                    else
                    {
                        alreadyQuarantined = await _context.Materials.AnyAsync(m =>
                            m.TransactionType == "Quarantine" &&
                            m.YardName == entryYard &&
                            m.ReceiverId == receiverId &&
                            m.PoNumber == entry.PoNumber &&
                            m.Description == line.ItemDescription);
                    }

                    if (!alreadyQuarantined)
                    {
                        var quarantineMat = CreateMaterialItemForLine(
                            entry,
                            line,
                            entryYard,
                            "Quarantine",
                            "Quarantine",
                            "Quarantine",
                            err?.Id,
                            existingInvIds);

                        quarantineMat.IsQaApproved = false;
                        _context.Materials.Add(quarantineMat);
                        addedCount++;

                        if (err != null)
                        {
                            err.IsQuarantinedInInventory = true;
                            quarantineMaterialsToLink.Add((quarantineMat, err));
                        }
                    }
                }

                line.QuantityPreviouslyReceived += line.QuantityReceivedThisShipment;
                line.QuantityDue = Math.Max(0, line.QuantityOrdered - line.QuantityPreviouslyReceived);
            }
        }

        if (entry.SourceBolId.HasValue)
        {
            var outboundRows = await _context.Materials
                .Where(m => m.LinkedBolId == entry.SourceBolId.Value &&
                            m.TransactionType == "Outbound" &&
                            !m.IsOutboundCleared)
                .ToListAsync();

            ClearOutboundRowsProportionally(outboundRows, lines, entryYard, entry.SourceBolId.Value);
        }

        if (entry.ExpectedOrderId.HasValue)
        {
            var expectedOrder = await _context.ExpectedOrders.FindAsync(entry.ExpectedOrderId.Value);
            if (expectedOrder != null)
            {
                bool hasErrorsRemaining = lines.Any(l => l.HasError);
                bool allFullyReceived = lines.Count > 0 && lines.All(l => l.QuantityDue <= 0);

                if (hasErrorsRemaining)
                {
                    expectedOrder.ReceivingStatus = "OS&D / Backorder";
                }
                else if (allFullyReceived)
                {
                    expectedOrder.ReceivingStatus = "Received";
                }
                else
                {
                    expectedOrder.ReceivingStatus = "Partially Received";
                }
            }
        }

        await _context.SaveChangesAsync();

        if (quarantineMaterialsToLink.Count > 0)
        {
            bool needSecondSave = false;
            foreach (var (mat, err) in quarantineMaterialsToLink)
            {
                if (mat.Id > 0 && err.QuarantineMaterialItemId != mat.Id)
                {
                    err.QuarantineMaterialItemId = mat.Id;
                    needSecondSave = true;
                }
            }
            if (needSecondSave)
            {
                await _context.SaveChangesAsync();
            }
        }

        if (TempData != null)
        {
            TempData["SuccessMessage"] = $"Shipment {entry.JpKey} (PO {entry.PoNumber} - {entry.VendorName}) approved by Materials Admin! {addedCount} line items posted to {entryYard} Materials Inventory.";
        }

        return RedirectWithFilters(GroupBy, StagingFilter, LoadTypeFilter, EntryStatusFilter, StatusFilter, SearchTerm, YardFilter, SortBy, SortDir);
    }

    private void ClearOutboundRowsProportionally(
        List<MaterialItem> outboundRows,
        List<InspectionLineItem> approvedLines,
        string entryYard,
        int sourceBolId)
    {
        var receiptNote = $"Received at {entryYard} on {DateTime.Now:yyyy-MM-dd}";

        foreach (var line in approvedLines.Where(l => l.QuantityReceivedThisShipment > 0))
        {
            decimal remainingToClear = line.QuantityReceivedThisShipment;

            var candidates = outboundRows
                .Where(m => !m.IsOutboundCleared && m.QuantityReceived > 0)
                .Where(m =>
                    (line.SourceBolLineItemId.HasValue && m.SourceBolLineItemId == line.SourceBolLineItemId.Value) ||
                    (!line.SourceBolLineItemId.HasValue && !string.IsNullOrWhiteSpace(line.BomId) &&
                     string.Equals(m.BomId?.Trim(), line.BomId.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                    (!line.SourceBolLineItemId.HasValue && string.IsNullOrWhiteSpace(line.BomId) &&
                     string.Equals(m.Description?.Trim(), line.ItemDescription?.Trim(), StringComparison.OrdinalIgnoreCase)))
                .ToList();

            if (candidates.Count == 0 && line.SourceBolLineItemId.HasValue && !string.IsNullOrWhiteSpace(line.BomId))
            {
                candidates = outboundRows
                    .Where(m => !m.IsOutboundCleared && m.QuantityReceived > 0 &&
                                string.Equals(m.BomId?.Trim(), line.BomId.Trim(), StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            foreach (var outboundRow in candidates)
            {
                if (remainingToClear <= 0) break;

                if (remainingToClear >= outboundRow.QuantityReceived)
                {
                    remainingToClear -= outboundRow.QuantityReceived;
                    outboundRow.IsOutboundCleared = true;
                    outboundRow.Status = $"Delivered to {entryYard}";
                    outboundRow.Notes = string.IsNullOrWhiteSpace(outboundRow.Notes)
                        ? receiptNote
                        : $"{outboundRow.Notes} | {receiptNote}";
                }
                else
                {
                    decimal clearedQty = remainingToClear;
                    decimal unreceivedDelta = outboundRow.QuantityReceived - clearedQty;
                    remainingToClear = 0;

                    outboundRow.QuantityReceived = unreceivedDelta;
                    outboundRow.QuantityShipped = unreceivedDelta;
                    outboundRow.IsOutboundCleared = false;
                    outboundRow.Status = "Outbound - Partially Delivered";

                    var invPool = _context.Materials.Where(m => !string.IsNullOrEmpty(m.InventoryId)).Select(m => m.InventoryId).ToList();
                    string splitInvId = UniqueIdService.GenerateInventoryId(invPool, outboundRow.JobNumber, "IY", outboundRow.YardName, true);

                    _context.Materials.Add(new MaterialItem
                    {
                        InventoryId = splitInvId,
                        OrderId = outboundRow.OrderId,
                        InspectionId = outboundRow.InspectionId,
                        PurchaserType = "IY",
                        JobNumber = outboundRow.JobNumber,
                        PoNumber = outboundRow.PoNumber,
                        ReceiverId = outboundRow.ReceiverId,
                        VendorName = outboundRow.VendorName,
                        Description = outboundRow.Description,
                        BomId = outboundRow.BomId,
                        QuantityShipped = clearedQty,
                        QuantityReceived = clearedQty,
                        Unit = outboundRow.Unit,
                        HeatNumber = outboundRow.HeatNumber,
                        SerialNumber = outboundRow.SerialNumber,
                        BinLocation = outboundRow.BinLocation,
                        PreviousBinLocation = outboundRow.PreviousBinLocation,
                        ReceivedBy = outboundRow.ReceivedBy,
                        ReceivedDate = outboundRow.ReceivedDate,
                        Status = $"Delivered to {entryYard}",
                        TransactionType = "Outbound",
                        FormNumber = outboundRow.FormNumber,
                        Category = outboundRow.Category,
                        Subcategory = outboundRow.Subcategory,
                        Dimensions = outboundRow.Dimensions,
                        Notes = string.IsNullOrWhiteSpace(outboundRow.Notes) ? receiptNote : $"{outboundRow.Notes} | {receiptNote}",
                        LinkedBolId = sourceBolId,
                        SourceBolLineItemId = outboundRow.SourceBolLineItemId,
                        YardName = outboundRow.YardName,
                        OriginYard = outboundRow.OriginYard,
                        DestinationYard = outboundRow.DestinationYard,
                        IsOutboundCleared = true,
                        KittingType = outboundRow.KittingType,
                        ControlNumber = outboundRow.ControlNumber,
                        Priority = outboundRow.Priority
                    });
                }
            }
        }
    }

    private static bool IsPureQuantityShortage(InspectionLineItem line)
    {
        if (!line.HasError) return false;
        if (!line.IsDescriptionMatched) return false;
        if (!(line.QuantityReceivedThisShipment < line.QuantityDue)) return false;

        if (!string.IsNullOrWhiteSpace(line.Notes))
        {
            string[] quarantineKeywords =
            {
                "damage", "defect", "reject", "wrong", "quarantine",
                "scratch", "broken", "chem", "aml", "fail", "crack",
                "dent", "rust", "corro", "mtr", "spec", "quality", "mismatch"
            };
            if (quarantineKeywords.Any(k => line.Notes.Contains(k, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
        }

        return true;
    }

    private static MaterialItem CreateMaterialItemForLine(
        ReceivingLogEntry entry,
        InspectionLineItem line,
        string entryYard,
        string transactionType,
        string status,
        string binLocation,
        int? linkedErrorId = null,
        IList<string>? existingInventoryIds = null)
    {
        bool isIy = entry.SourceBolId.HasValue || !string.IsNullOrWhiteSpace(entry.OriginYard);
        string job = !string.IsNullOrWhiteSpace(entry.JobNumber) ? entry.JobNumber : "251078";
        string purch = UniqueIdService.ToPurchaserCode(
            string.Equals(entry.FreeIssue, "Y", StringComparison.OrdinalIgnoreCase) ? "CS" : entry.PurchaserType,
            isIy);
        string invId = UniqueIdService.GenerateInventoryId(
            existingInventoryIds ?? Array.Empty<string>(), job, purch, entryYard, isIy);
        existingInventoryIds?.Add(invId);

        return new MaterialItem
        {
            InventoryId = invId,
            OrderId = !string.IsNullOrWhiteSpace(line.OrderId) ? line.OrderId : entry.OrderId,
            InspectionId = !string.IsNullOrWhiteSpace(line.InspectionId) ? line.InspectionId : entry.InspectionId,
            PurchaserType = purch,
            JobNumber = job,
            PoNumber = entry.PoNumber,
            ReceiverId = !string.IsNullOrWhiteSpace(entry.RecId) ? entry.RecId : $"REC-{entry.Id:D4}",
            VendorName = entry.VendorName,
            Description = line.ItemDescription,
            BomId = line.BomId,
            QuantityShipped = line.QuantityOrdered,
            QuantityReceived = line.QuantityReceivedThisShipment,
            Unit = string.IsNullOrWhiteSpace(line.UnitOfMeasure) ? "EA" : line.UnitOfMeasure,
            HeatNumber = line.HeatNumber ?? "",
            SerialNumber = line.SerialNumber ?? "",
            BinLocation = binLocation,
            ReceivedBy = entry.ReceiverName ?? "Receiver",
            ReceivedDate = DateTime.Now,
            Status = status,
            TransactionType = transactionType,
            FormNumber = entry.PackingSlipNumber,
            Category = entry.LoadType,
            LinkedErrorId = linkedErrorId,
            LinkedBolId = entry.SourceBolId,
            SourceBolLineItemId = line.SourceBolLineItemId,
            YardName = entryYard,
            OriginYard = entry.OriginYard,
            IsPressurized = PressureClassificationService.IsPressurized(line.Category, line.ItemDescription, entry.LoadType),
            IsQaApproved = !PressureClassificationService.IsPressurized(line.Category, line.ItemDescription, entry.LoadType),
            ExpectedOrderId = entry.ExpectedOrderId,
            ReceivingLogEntryId = entry.Id > 0 ? entry.Id : null,
            InspectionLineItemId = line.Id > 0 ? line.Id : null
        };
    }

    [HttpPost("ReturnInspection")]
    public async Task<IActionResult> ReturnInspection(
        int entryId,
        string returnReason,
        string GroupBy = "loadtype",
        string? StagingFilter = null,
        string? LoadTypeFilter = null,
        string? EntryStatusFilter = null,
        string? StatusFilter = "active",
        string? SearchTerm = null,
        string? YardFilter = null,
        string? SortBy = null,
        string SortDir = "asc")
    {
        var entry = await _context.ReceivingLogs.FindAsync(entryId);
        if (entry == null) return NotFound();
        if (!_personaService.CanApproveDepartmentExit(entry.YardName)) return Forbid();

        entry.Status = "Inspecting";
        entry.InspectionNotes = $"[Returned by Admin]: {returnReason} | Previous: {entry.InspectionNotes}";

        var existingErrIds = await _context.InspectionErrors
            .Where(e => !string.IsNullOrEmpty(e.ErrorId))
            .Select(e => e.ErrorId)
            .ToListAsync();
        var yardName = ResolveYardName(entry.YardName);
        bool isIy = entry.SourceBolId.HasValue || !string.IsNullOrWhiteSpace(entry.OriginYard);
        string errPurch = UniqueIdService.ToPurchaserCode(
            string.Equals(entry.FreeIssue, "Y", StringComparison.OrdinalIgnoreCase) ? "CS" : entry.PurchaserType,
            isIy);
        string errId = UniqueIdService.GenerateErrorId(existingErrIds, entry.JobNumber, errPurch, yardName, isIy);

        _context.InspectionErrors.Add(new InspectionError
        {
            ReceivingLogEntryId = entry.Id,
            ExpectedOrderId = entry.ExpectedOrderId,
            ErrorId = errId,
            InspectionId = entry.InspectionId,
            OrderId = entry.OrderId,
            PurchaserType = errPurch,
            JpKey = entry.JpKey,
            JobNumber = entry.JobNumber,
            PoNumber = entry.PoNumber,
            VendorName = entry.VendorName,
            PackingSlipNumber = entry.PackingSlipNumber,
            InspectorName = entry.ReceiverName,
            ArrivalDate = entry.ArrivalDateTime,
            DateInspected = entry.ReceiveEndTime ?? DateTime.Now,
            IsQcChecked = entry.QcMtrCheck == "Complete",
            QcNotes = entry.QcMtrComments,
            IsSubmittedToScm = entry.IsSubmittedToScm,
            ScmSubmittedAt = entry.ScmSubmittedAt,
            ErrorType = "Admin Audit Return",
            ErrorDescription = $"Returned by Materials Admin: {returnReason}",
            Severity = "Medium",
            Status = "Open",
            IsResolved = false,
            CreatedAt = DateTime.Now,
            BallInCourt = "Materials / QA Admin",
            YardName = yardName,
            OriginYard = entry.OriginYard,
            SourceBolId = entry.SourceBolId
        });

        await _context.SaveChangesAsync();

        if (TempData != null)
        {
            TempData["SuccessMessage"] = $"Shipment {entry.JpKey} returned to inspector ({entry.ReceiverName}) for revision: {returnReason}";
        }

        return RedirectWithFilters(GroupBy, StagingFilter, LoadTypeFilter, EntryStatusFilter, StatusFilter, SearchTerm, YardFilter, SortBy, SortDir);
    }
}
