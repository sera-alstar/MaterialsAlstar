using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;
using MaterialsAlstar.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MaterialsAlstar.Controllers;

[Route("OrderingDashboard")]
[Route("Materials/OrderingDashboard")]
public class OrderingDashboardController : Controller
{
    private readonly AppDbContext _context;
    private readonly IUserPersonaService _personaService;
    private readonly IDatabaseModeService? _dbModeService;

    public OrderingDashboardController(
        AppDbContext context,
        IUserPersonaService? personaService = null,
        IDatabaseModeService? dbModeService = null)
    {
        _context = context;
        _personaService = personaService ?? new UserPersonaService();
        _dbModeService = dbModeService;
    }

    private bool CanManageScm => _personaService.CanManageScmOrders;

    [HttpGet("")]
    [HttpGet("Index")]
    public async Task<IActionResult> Index(
        string Tab = "all",
        string? SearchTerm = null,
        string? PurchaserFilter = null,
        string? YardCodeFilter = null,
        string? SortBy = null,
        string SortDir = "desc",
        string? LoadTypeFilter = null)
    {
        var vm = new OrderingDashboardViewModel(_personaService, _dbModeService)
        {
            Tab = string.IsNullOrWhiteSpace(Tab) ? "all" : Tab,
            SearchTerm = SearchTerm,
            PurchaserFilter = PurchaserFilter,
            YardCodeFilter = YardCodeFilter,
            LoadTypeFilter = LoadTypeFilter,
            SortBy = SortBy,
            SortDir = string.Equals(SortDir, "asc", StringComparison.OrdinalIgnoreCase) ? "asc" : "desc"
        };

        var allNonTransferOrders = (await _context.ExpectedOrders
            .AsNoTracking()
            .Where(o => !o.IsStructural)
            .ToListAsync())
            .Where(o => !o.IsInterYardTransfer)
            .Where(o => _personaService.CanAccessYard(o.DestinationYard) || string.Equals(o.OrderingYard, "S", StringComparison.OrdinalIgnoreCase))
            .Where(o => _personaService.MatchesClientJobScope(o.ClientName, o.JobNumber))
            .ToList();

        // Populate auto-suggest lists
        vm.VendorSuggestions = allNonTransferOrders
            .Select(o => o.VendorName)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v)
            .ToList();

        vm.JobSuggestions = ActiveJobsCatalog.Jobs
            .Select(j => j.JobNumber)
            .Concat(allNonTransferOrders.Select(o => o.JobNumber))
            .Where(j => !string.IsNullOrWhiteSpace(j))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(j => j)
            .ToList();

        vm.PmSuggestions = ActiveJobsCatalog.Jobs
            .Select(j => j.ProjectManager)
            .Concat(allNonTransferOrders.Select(o => o.ProjectManager))
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p)
            .ToList();

        vm.LoadTypeOptions = OrderingDashboardViewModel.LoadTypeChoices
            .Concat(allNonTransferOrders.SelectMany(o => LoadTypeTagHelper.SplitLoadTypes(o.LoadType)))
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t)
            .ToList();

        // Load linked shipments for 1:Many display
        var recEntries = await _context.ReceivingLogs.AsNoTracking().ToListAsync();
        vm.ShipmentsByOrderId = new Dictionary<int, List<ReceivingLogEntry>>();
        foreach (var order in allNonTransferOrders)
        {
            var matched = recEntries
                .Where(r => (r.ExpectedOrderId.HasValue && r.ExpectedOrderId.Value == order.Id) ||
                            (!string.IsNullOrWhiteSpace(order.OrderId) && string.Equals(r.OrderId, order.OrderId, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(r => r.ArrivalDateTime)
                .ToList();
            vm.ShipmentsByOrderId[order.Id] = matched;
        }

        // KPI Counts (excluding Cancelled from "Active" totals unless filtered)
        var nonCancelled = allNonTransferOrders
            .Where(o => !string.Equals(o.OrderStage, "Cancelled", StringComparison.OrdinalIgnoreCase))
            .ToList();

        vm.TotalOrdersCount = nonCancelled.Count;
        vm.RequestsAndQuotingCount = nonCancelled.Count(o =>
            string.Equals(o.OrderStage, "Requested", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(o.OrderStage, "Quoting", StringComparison.OrdinalIgnoreCase));
        vm.OrderedOpenCount = nonCancelled.Count(o =>
            (string.IsNullOrWhiteSpace(o.OrderStage) || string.Equals(o.OrderStage, "Ordered", StringComparison.OrdinalIgnoreCase)) &&
            !string.Equals(o.ReceivingStatus, "Received", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(o.OrderingYard, "S", StringComparison.OrdinalIgnoreCase));
        vm.PartialOrOsdCount = nonCancelled.Count(o =>
            string.Equals(o.ReceivingStatus, "Partially Received", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(o.ReceivingStatus, "OS&D / Backorder", StringComparison.OrdinalIgnoreCase));
        vm.DirectToSiteCount = nonCancelled.Count(o =>
            string.Equals(o.OrderingYard, "S", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(o.OrderStage, "Direct to Site", StringComparison.OrdinalIgnoreCase));
        vm.FulfilledCount = nonCancelled.Count(o =>
            string.Equals(o.ReceivingStatus, "Received", StringComparison.OrdinalIgnoreCase));

        // Tab filtering
        IEnumerable<ExpectedOrder> filtered = vm.Tab.Trim().ToLowerInvariant() switch
        {
            "requests" => nonCancelled.Where(o =>
                string.Equals(o.OrderStage, "Requested", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(o.OrderStage, "Quoting", StringComparison.OrdinalIgnoreCase)),
            "ordered" => nonCancelled.Where(o =>
                (string.IsNullOrWhiteSpace(o.OrderStage) || string.Equals(o.OrderStage, "Ordered", StringComparison.OrdinalIgnoreCase)) &&
                !string.Equals(o.ReceivingStatus, "Received", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(o.OrderingYard, "S", StringComparison.OrdinalIgnoreCase)),
            "partial" => nonCancelled.Where(o =>
                string.Equals(o.ReceivingStatus, "Partially Received", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(o.ReceivingStatus, "OS&D / Backorder", StringComparison.OrdinalIgnoreCase)),
            "site" => nonCancelled.Where(o =>
                string.Equals(o.OrderingYard, "S", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(o.OrderStage, "Direct to Site", StringComparison.OrdinalIgnoreCase)),
            "fulfilled" => nonCancelled.Where(o =>
                string.Equals(o.ReceivingStatus, "Received", StringComparison.OrdinalIgnoreCase)),
            _ => allNonTransferOrders
        };

        if (!string.IsNullOrWhiteSpace(vm.PurchaserFilter) && !vm.PurchaserFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(o => string.Equals(o.PurchaserType, vm.PurchaserFilter.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(vm.YardCodeFilter) && !vm.YardCodeFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(o => string.Equals(o.OrderingYard, vm.YardCodeFilter.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(vm.LoadTypeFilter) && !vm.LoadTypeFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(o => LoadTypeTagHelper.MatchesFilter(o.LoadType, vm.LoadTypeFilter));
        }

        if (!string.IsNullOrWhiteSpace(vm.SearchTerm))
        {
            var term = vm.SearchTerm.Trim();
            filtered = filtered.Where(o =>
                o.OrderId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.JobNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.PoNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.QuoteNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.VendorName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.ClientName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.ProjectManager.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.RequestedBy.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.LoadType.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.Notes.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.OrderLineItemsJson.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        bool desc = string.Equals(vm.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        vm.SortDir = desc ? "desc" : "asc";

        vm.Orders = (vm.SortBy?.Trim().ToLowerInvariant(), desc) switch
        {
            ("orderid", false) => filtered.OrderBy(o => o.OrderId, StringComparer.OrdinalIgnoreCase).ToList(),
            ("orderid", true) => filtered.OrderByDescending(o => o.OrderId, StringComparer.OrdinalIgnoreCase).ToList(),
            ("stage", false) => filtered.OrderBy(o => o.OrderStage, StringComparer.OrdinalIgnoreCase).ToList(),
            ("stage", true) => filtered.OrderByDescending(o => o.OrderStage, StringComparer.OrdinalIgnoreCase).ToList(),
            ("po", false) => filtered.OrderBy(o => o.PoNumber, StringComparer.OrdinalIgnoreCase).ToList(),
            ("po", true) => filtered.OrderByDescending(o => o.PoNumber, StringComparer.OrdinalIgnoreCase).ToList(),
            ("vendor", false) => filtered.OrderBy(o => o.VendorName, StringComparer.OrdinalIgnoreCase).ToList(),
            ("vendor", true) => filtered.OrderByDescending(o => o.VendorName, StringComparer.OrdinalIgnoreCase).ToList(),
            ("eta", false) => filtered.OrderBy(o => o.EffectiveExpectedDate ?? DateTime.MaxValue).ToList(),
            ("eta", true) => filtered.OrderByDescending(o => o.EffectiveExpectedDate ?? DateTime.MinValue).ToList(),
            _ => desc
                ? filtered.OrderByDescending(o => o.Id).ToList()
                : filtered.OrderBy(o => o.Id).ToList()
        };

        return View(vm);
    }

    [HttpGet("OrderDetails")]
    public async Task<IActionResult> OrderDetails(int id)
    {
        var order = await _context.ExpectedOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id);
        if (order == null) return NotFound();

        var shipments = (await _context.ReceivingLogs.AsNoTracking().ToListAsync())
            .Where(r => (r.ExpectedOrderId.HasValue && r.ExpectedOrderId.Value == order.Id) ||
                        (!string.IsNullOrWhiteSpace(order.OrderId) && string.Equals(r.OrderId, order.OrderId, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(r => r.ArrivalDateTime)
            .Select(r => new
            {
                r.Id,
                r.InspectionId,
                r.PackingSlipNumber,
                r.BolNumber,
                r.YardName,
                r.StagingLocation,
                r.Status,
                Arrival = r.ArrivalDateTime.ToString("yyyy-MM-dd HH:mm")
            })
            .ToList();

        return Json(new
        {
            success = true,
            order = new
            {
                order.Id,
                order.OrderId,
                order.JobNumber,
                order.ClientName,
                order.ProjectManager,
                order.PurchaserType,
                order.OrderingYard,
                order.DestinationYard,
                order.OrderStage,
                order.RequestedBy,
                order.QuoteNumber,
                order.VendorName,
                order.PoNumber,
                order.PackingSlipNumber,
                order.LoadType,
                order.IsLongLead,
                order.DriveLink,
                order.Notes,
                order.ReceivingStatus,
                order.YardStatus,
                NextExpectedReceivingDate = order.NextExpectedReceivingDate?.ToString("yyyy-MM-dd") ?? "",
                ExpectedFulfillmentDate = order.ExpectedFulfillmentDate?.ToString("yyyy-MM-dd") ?? "",
                Lines = ExpectedOrder.ParseLineItems(order.OrderLineItemsJson),
                Shipments = shipments
            }
        });
    }

    [HttpPost("CreateOrder")]
    public async Task<IActionResult> CreateOrder(
        string jobNumber,
        string? clientName,
        string purchaserType,
        string orderingYard,
        string? loadType = null,
        string? requestedBy = null,
        string? projectManager = null,
        string? orderStage = null,
        string? quoteNumber = null,
        string? vendorName = null,
        string? poNumber = null,
        DateTime? nextExpectedReceivingDate = null,
        DateTime? expectedFulfillmentDate = null,
        string? driveLink = null,
        bool isLongLead = false,
        string? notes = null,
        string? lineItemsJson = null,
        string Tab = "all",
        string? SearchTerm = null,
        string? PurchaserFilter = null,
        string? YardCodeFilter = null,
        string? SortBy = null,
        string SortDir = "desc",
        string[]? loadTypes = null,
        string? LoadTypeFilter = null)
    {
        if (!HUB.Core.Services.JobNumberNormalizer.TryParseJobAndSuffix(jobNumber, out var cleanJob, out var jobSuf))
        {
            SafeSetTempData("WarningMessage", "Job # is required and must be a 6-digit job number (e.g. 251078).");
            return RedirectWithState(Tab, SearchTerm, PurchaserFilter, YardCodeFilter, SortBy, SortDir, LoadTypeFilter);
        }

        string purchCode = UniqueIdService.ToPurchaserCode(purchaserType, isInterYard: false);
        string yardCode = UniqueIdService.ToYardCode(orderingYard, "SN");
        string destYard = OrderingDashboardViewModel.ResolveFullYardName(yardCode);
        var cleanPo = HUB.Core.Services.JobNumberNormalizer.NormalizePoNumber(poNumber, cleanJob, out var poSuf);
        var knownJob = ActiveJobsCatalog.FindByJob(cleanJob);
        string orderSuffix = HUB.Core.Services.JobNumberNormalizer.ResolveOrderSuffix(
            jobSuf ?? poSuf,
            destYard,
            knownJob?.RegionSuffix ?? "A");
        string effectiveStage = string.IsNullOrWhiteSpace(orderStage) ? "Requested" : orderStage.Trim();

        if (!CanManageScm && (string.Equals(effectiveStage, "Ordered", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(effectiveStage, "Direct to Site", StringComparison.OrdinalIgnoreCase)))
        {
            effectiveStage = "Requested";
        }

        if (string.Equals(effectiveStage, "Ordered", StringComparison.OrdinalIgnoreCase))
        {
            if (yardCode == "S")
            {
                effectiveStage = "Direct to Site";
            }
            else if (!OrderingDashboardViewModel.ValidateReleaseFields(purchCode, vendorName, poNumber, nextExpectedReceivingDate, expectedFulfillmentDate, out var valErr))
            {
                SafeSetTempData("WarningMessage", valErr);
                return RedirectWithState(Tab, SearchTerm, PurchaserFilter, YardCodeFilter, SortBy, SortDir, LoadTypeFilter);
            }
        }

        var existingOrderIds = await _context.ExpectedOrders
            .Where(o => !string.IsNullOrEmpty(o.OrderId))
            .Select(o => o.OrderId)
            .ToListAsync();

        string newOrderId = UniqueIdService.GenerateOrderId(existingOrderIds, cleanJob, purchCode, yardCode);

        string resolvedClient = !string.IsNullOrWhiteSpace(clientName)
            ? clientName.Trim()
            : (knownJob?.ClientName ?? UserPersonaService.InferClientForJob(cleanJob) ?? "CNRL");
        string resolvedPm = !string.IsNullOrWhiteSpace(projectManager)
            ? projectManager.Trim()
            : (knownJob?.ProjectManager ?? string.Empty);

        var parsedLines = ExpectedOrder.ParseLineItems(lineItemsJson);
        for (int i = 0; i < parsedLines.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(parsedLines[i].LineNumber))
            {
                parsedLines[i].LineNumber = $"{i + 1}.00";
            }
        }

        DateTime? effectiveEta = nextExpectedReceivingDate ?? expectedFulfillmentDate;
        var normalizedLoadType = LoadTypeTagHelper.NormalizeLoadTypes(loadType, loadTypes);
        if (string.IsNullOrWhiteSpace(normalizedLoadType))
        {
            normalizedLoadType = "Flanges & Fittings";
        }

        var entity = new ExpectedOrder
        {
            OrderId = newOrderId,
            PurchaserType = purchCode,
            OrderingYard = yardCode,
            DestinationYard = destYard,
            OrderStage = effectiveStage,
            OrderLineItemsJson = ExpectedOrder.SerializeLineItems(parsedLines),
            RequestedBy = string.IsNullOrWhiteSpace(requestedBy) ? _personaService.CurrentPersona.DisplayName : requestedBy.Trim(),
            QuoteNumber = quoteNumber?.Trim() ?? string.Empty,
            JobNumber = cleanJob,
            OrderSuffix = orderSuffix,
            PoNumber = cleanPo,
            VendorName = vendorName?.Trim() ?? string.Empty,
            LoadType = normalizedLoadType,
            OrderDate = DateTime.Today,
            NextExpectedReceivingDate = nextExpectedReceivingDate,
            ExpectedFulfillmentDate = expectedFulfillmentDate,
            ExpectedDate = effectiveEta,
            HasLandedInYard = false,
            YardStatus = effectiveStage == "Ordered" ? "In Transit" : effectiveStage,
            ReceivingStatus = "Not Received",
            ClientName = resolvedClient,
            ProjectManager = resolvedPm,
            ShipmentNature = purchCode == "CS" ? "Client Supplied" : "Vendor PO",
            IsLongLead = false,
            IsStructural = false,
            DriveLink = driveLink?.Trim() ?? string.Empty,
            Notes = notes?.Trim() ?? string.Empty
        };

        _context.ExpectedOrders.Add(entity);
        await _context.SaveChangesAsync();

        SafeSetTempData("SuccessMessage", effectiveStage == "Ordered"
            ? $"Order {entity.OrderId} created and released live to Expected Receiving ({entity.DestinationYard})."
            : $"Order Request {entity.OrderId} created in '{entity.OrderStage}' stage for SCM review.");
        return RedirectWithState(Tab, SearchTerm, PurchaserFilter, YardCodeFilter, SortBy, SortDir, LoadTypeFilter);
    }

    [HttpPost("UpdateOrder")]
    public async Task<IActionResult> UpdateOrder(
        int id,
        string? clientName,
        string? projectManager,
        string? orderingYard,
        string? orderStage,
        string? quoteNumber,
        string? vendorName,
        string? poNumber,
        string? packingSlipNumber,
        string? loadType,
        DateTime? nextExpectedReceivingDate,
        DateTime? expectedFulfillmentDate,
        string? driveLink,
        bool isLongLead = false,
        string? notes = null,
        string? lineItemsJson = null,
        bool releaseToExpectedReceiving = false,
        string Tab = "all",
        string? SearchTerm = null,
        string? PurchaserFilter = null,
        string? YardCodeFilter = null,
        string? SortBy = null,
        string SortDir = "desc",
        string[]? loadTypes = null,
        string? requestedBy = null,
        string? LoadTypeFilter = null)
    {
        var order = await _context.ExpectedOrders.FindAsync(id);
        if (order == null) return NotFound();

        if (!CanManageScm && !string.Equals(order.OrderStage, "Requested", StringComparison.OrdinalIgnoreCase))
        {
            return Forbid();
        }

        if (!string.IsNullOrWhiteSpace(orderingYard))
        {
            string yardCode = UniqueIdService.ToYardCode(orderingYard, "SN");
            order.OrderingYard = yardCode;
            order.DestinationYard = OrderingDashboardViewModel.ResolveFullYardName(yardCode);
        }

        if (!string.IsNullOrWhiteSpace(clientName)) order.ClientName = clientName.Trim();
        if (projectManager != null) order.ProjectManager = projectManager.Trim();
        if (requestedBy != null) order.RequestedBy = requestedBy.Trim();
        if (quoteNumber != null) order.QuoteNumber = quoteNumber.Trim();
        if (vendorName != null) order.VendorName = vendorName.Trim();
        if (poNumber != null) order.PoNumber = poNumber.Trim();
        if (packingSlipNumber != null) order.PackingSlipNumber = packingSlipNumber.Trim();
        var updatedLoadType = LoadTypeTagHelper.NormalizeLoadTypes(loadType, loadTypes);
        if (!string.IsNullOrWhiteSpace(updatedLoadType)) order.LoadType = updatedLoadType;
        if (driveLink != null) order.DriveLink = driveLink.Trim();
        if (notes != null) order.Notes = notes.Trim();
        order.IsLongLead = false;

        order.NextExpectedReceivingDate = nextExpectedReceivingDate;
        order.ExpectedFulfillmentDate = expectedFulfillmentDate;
        order.ExpectedDate = order.EffectiveExpectedDate;

        if (lineItemsJson != null)
        {
            var parsedLines = ExpectedOrder.ParseLineItems(lineItemsJson);
            for (int i = 0; i < parsedLines.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(parsedLines[i].LineNumber))
                {
                    parsedLines[i].LineNumber = $"{i + 1}.00";
                }
            }
            order.OrderLineItemsJson = ExpectedOrder.SerializeLineItems(parsedLines);
        }

        string targetStage = releaseToExpectedReceiving
            ? (order.OrderingYard == "S" ? "Direct to Site" : "Ordered")
            : (!string.IsNullOrWhiteSpace(orderStage) ? orderStage.Trim() : order.OrderStage);

        if (releaseToExpectedReceiving || string.Equals(targetStage, "Ordered", StringComparison.OrdinalIgnoreCase))
        {
            if (!CanManageScm) return Forbid();

            if (!OrderingDashboardViewModel.ValidateReleaseFields(order.PurchaserType, order.VendorName, order.PoNumber, order.NextExpectedReceivingDate, order.ExpectedFulfillmentDate, out var errMsg))
            {
                SafeSetTempData("WarningMessage", errMsg);
                return RedirectWithState(Tab, SearchTerm, PurchaserFilter, YardCodeFilter, SortBy, SortDir, LoadTypeFilter);
            }

            if (order.OrderingYard == "S")
            {
                targetStage = "Direct to Site";
            }
        }

        order.OrderStage = targetStage;
        if (!order.HasLandedInYard)
        {
            order.YardStatus = targetStage == "Ordered" ? "In Transit" : targetStage;
        }

        await _context.SaveChangesAsync();

        SafeSetTempData("SuccessMessage", releaseToExpectedReceiving
            ? $"Order {order.OrderId} (PO {order.PoNumber}) released to Expected Receiving ({order.DestinationYard})."
            : $"Order {order.OrderId} updated (Stage: {order.OrderStage}).");
        return RedirectWithState(Tab, SearchTerm, PurchaserFilter, YardCodeFilter, SortBy, SortDir, LoadTypeFilter);
    }

    [HttpPost("CancelOrder")]
    public async Task<IActionResult> CancelOrder(
        int id,
        string Tab = "all",
        string? SearchTerm = null,
        string? PurchaserFilter = null,
        string? YardCodeFilter = null,
        string? SortBy = null,
        string SortDir = "desc",
        string? LoadTypeFilter = null)
    {
        var order = await _context.ExpectedOrders.FindAsync(id);
        if (order == null) return NotFound();
        if (!CanManageScm) return Forbid();

        bool hasShipments = await _context.ReceivingLogs.AnyAsync(r =>
            r.ExpectedOrderId == order.Id || (!string.IsNullOrEmpty(order.OrderId) && r.OrderId == order.OrderId));
        if (hasShipments)
        {
            SafeSetTempData("WarningMessage", $"Cannot cancel {order.OrderId} because one or more shipments already arrived in Inspection Log.");
            return RedirectWithState(Tab, SearchTerm, PurchaserFilter, YardCodeFilter, SortBy, SortDir, LoadTypeFilter);
        }

        order.OrderStage = "Cancelled";
        order.YardStatus = "Cancelled";
        await _context.SaveChangesAsync();

        SafeSetTempData("SuccessMessage", $"Order {order.OrderId} marked as Cancelled.");
        return RedirectWithState(Tab, SearchTerm, PurchaserFilter, YardCodeFilter, SortBy, SortDir, LoadTypeFilter);
    }

    private void SafeSetTempData(string key, string value)
    {
        if (TempData != null) TempData[key] = value;
    }

    private IActionResult RedirectWithState(
        string Tab,
        string? SearchTerm,
        string? PurchaserFilter,
        string? YardCodeFilter,
        string? SortBy,
        string SortDir,
        string? LoadTypeFilter = null)
    {
        return RedirectToAction(nameof(Index), new { Tab, SearchTerm, PurchaserFilter, YardCodeFilter, SortBy, SortDir, LoadTypeFilter });
    }
}
