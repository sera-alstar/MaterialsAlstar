using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Pages;

public class OrderingDashboardModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly IUserPersonaService _personaService;
    private readonly IDatabaseModeService? _dbModeService;

    public OrderingDashboardModel(
        AppDbContext context,
        IUserPersonaService? personaService = null,
        IDatabaseModeService? dbModeService = null)
    {
        _context = context;
        _personaService = personaService ?? new UserPersonaService();
        _dbModeService = dbModeService;
    }

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool CanManageScm => _personaService.CanManageScmOrders;
    public bool IsLiveMode => _dbModeService?.IsLiveMode ?? false;
    public IReadOnlyList<ActiveJobDefinition> ActiveJobs => ActiveJobsCatalog.Jobs;
    public IReadOnlyList<string> ClientsList => ActiveJobsCatalog.AllClients;

    public static readonly IReadOnlyList<(string Code, string Label, string YardName)> OrderingYardOptions = new[]
    {
        ("SN", "SN — Shep North", "Shep North"),
        ("SS", "SS — Shep South", "Shep South"),
        ("L", "L — Leduc", "Leduc"),
        ("F", "F — Fulton", "Fulton"),
        ("S", "S — Direct to Site", "Site")
    };

    public static readonly IReadOnlyList<string> LoadTypeChoices = new[]
    {
        "Pipe",
        "Valves",
        "Flanges & Fittings",
        "SNG",
        "Instrumentation",
        "Supports",
        "Assembly",
        "Other"
    };

    [BindProperty(SupportsGet = true)]
    public string Tab { get; set; } = "all"; // "all", "requests", "ordered", "partial", "site", "fulfilled"

    [BindProperty(SupportsGet = true)]
    public string? SearchTerm { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? PurchaserFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? YardCodeFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SortBy { get; set; }

    [BindProperty(SupportsGet = true)]
    public string SortDir { get; set; } = "desc";

    // Dashboard KPIs
    public int TotalOrdersCount { get; set; }
    public int RequestsAndQuotingCount { get; set; }
    public int OrderedOpenCount { get; set; }
    public int PartialOrOsdCount { get; set; }
    public int DirectToSiteCount { get; set; }
    public int FulfilledCount { get; set; }

    public List<ExpectedOrder> Orders { get; set; } = new();
    public Dictionary<int, List<ReceivingLogEntry>> ShipmentsByOrderId { get; set; } = new();
    public List<string> VendorSuggestions { get; set; } = new();
    public List<string> JobSuggestions { get; set; } = new();

    public async Task OnGetAsync()
    {
        var allNonTransferOrders = (await _context.ExpectedOrders
            .AsNoTracking()
            .Where(o => !o.IsStructural)
            .ToListAsync())
            .Where(o => !o.IsInterYardTransfer)
            .Where(o => _personaService.CanAccessYard(o.DestinationYard) || string.Equals(o.OrderingYard, "S", StringComparison.OrdinalIgnoreCase))
            .Where(o => _personaService.MatchesClientJobScope(o.ClientName, o.JobNumber))
            .ToList();

        // Populate auto-suggest lists
        VendorSuggestions = allNonTransferOrders
            .Select(o => o.VendorName)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v)
            .ToList();

        JobSuggestions = ActiveJobsCatalog.Jobs
            .Select(j => j.JobNumber)
            .Concat(allNonTransferOrders.Select(o => o.JobNumber))
            .Where(j => !string.IsNullOrWhiteSpace(j))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(j => j)
            .ToList();

        // Load linked shipments for 1:Many display
        var allOrderKeys = allNonTransferOrders.Select(o => o.Id).ToHashSet();
        var canonicalIds = allNonTransferOrders.Select(o => o.OrderId).Where(id => !string.IsNullOrEmpty(id)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var recEntries = await _context.ReceivingLogs.AsNoTracking().ToListAsync();
        ShipmentsByOrderId = new Dictionary<int, List<ReceivingLogEntry>>();
        foreach (var order in allNonTransferOrders)
        {
            var matched = recEntries
                .Where(r => (r.ExpectedOrderId.HasValue && r.ExpectedOrderId.Value == order.Id) ||
                            (!string.IsNullOrWhiteSpace(order.OrderId) && string.Equals(r.OrderId, order.OrderId, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(r => r.ArrivalDateTime)
                .ToList();
            ShipmentsByOrderId[order.Id] = matched;
        }

        // KPI Counts (excluding Cancelled from "Active" totals unless filtered)
        var nonCancelled = allNonTransferOrders
            .Where(o => !string.Equals(o.OrderStage, "Cancelled", StringComparison.OrdinalIgnoreCase))
            .ToList();

        TotalOrdersCount = nonCancelled.Count;
        RequestsAndQuotingCount = nonCancelled.Count(o =>
            string.Equals(o.OrderStage, "Requested", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(o.OrderStage, "Quoting", StringComparison.OrdinalIgnoreCase));
        OrderedOpenCount = nonCancelled.Count(o =>
            (string.IsNullOrWhiteSpace(o.OrderStage) || string.Equals(o.OrderStage, "Ordered", StringComparison.OrdinalIgnoreCase)) &&
            !string.Equals(o.ReceivingStatus, "Received", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(o.OrderingYard, "S", StringComparison.OrdinalIgnoreCase));
        PartialOrOsdCount = nonCancelled.Count(o =>
            string.Equals(o.ReceivingStatus, "Partially Received", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(o.ReceivingStatus, "OS&D / Backorder", StringComparison.OrdinalIgnoreCase));
        DirectToSiteCount = nonCancelled.Count(o =>
            string.Equals(o.OrderingYard, "S", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(o.OrderStage, "Direct to Site", StringComparison.OrdinalIgnoreCase));
        FulfilledCount = nonCancelled.Count(o =>
            string.Equals(o.ReceivingStatus, "Received", StringComparison.OrdinalIgnoreCase));

        // Tab filtering
        IEnumerable<ExpectedOrder> filtered = Tab?.Trim().ToLowerInvariant() switch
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

        if (!string.IsNullOrWhiteSpace(PurchaserFilter) && !PurchaserFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(o => string.Equals(o.PurchaserType, PurchaserFilter.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(YardCodeFilter) && !YardCodeFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(o => string.Equals(o.OrderingYard, YardCodeFilter.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            var term = SearchTerm.Trim();
            filtered = filtered.Where(o =>
                o.OrderId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.JobNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.PoNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.QuoteNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.VendorName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.ClientName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.RequestedBy.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.LoadType.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.Notes.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                o.OrderLineItemsJson.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        bool desc = string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        SortDir = desc ? "desc" : "asc";

        Orders = (SortBy?.Trim().ToLowerInvariant(), desc) switch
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
    }

    public string NextSortDir(string col) =>
        string.Equals(SortBy, col, StringComparison.OrdinalIgnoreCase) && string.Equals(SortDir, "asc", StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";

    public string SortIndicator(string col) =>
        string.Equals(SortBy, col, StringComparison.OrdinalIgnoreCase)
            ? (string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "▼" : "▲")
            : string.Empty;

    public async Task<IActionResult> OnGetOrderDetailsAsync(int id)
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

        return new JsonResult(new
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

    public async Task<IActionResult> OnPostCreateOrderAsync(
        string jobNumber,
        string? clientName,
        string purchaserType,
        string orderingYard,
        string loadType,
        string? requestedBy,
        string? projectManager,
        string? orderStage,
        string? quoteNumber,
        string? vendorName,
        string? poNumber,
        DateTime? nextExpectedReceivingDate,
        DateTime? expectedFulfillmentDate,
        string? driveLink,
        bool isLongLead,
        string? notes,
        string? lineItemsJson)
    {
        if (string.IsNullOrWhiteSpace(jobNumber))
        {
            SafeSetTempData("WarningMessage", "Job # is required to create an Order Request.");
            return RedirectWithState();
        }

        string cleanJob = jobNumber.Trim().ToUpperInvariant();
        string purchCode = UniqueIdService.ToPurchaserCode(purchaserType, isInterYard: false);
        string yardCode = UniqueIdService.ToYardCode(orderingYard, "SN");
        string destYard = ResolveFullYardName(yardCode);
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
            else if (!ValidateReleaseFields(purchCode, vendorName, poNumber, nextExpectedReceivingDate, expectedFulfillmentDate, out var valErr))
            {
                SafeSetTempData("WarningMessage", valErr);
                return RedirectWithState();
            }
        }

        var existingOrderIds = await _context.ExpectedOrders
            .Where(o => !string.IsNullOrEmpty(o.OrderId))
            .Select(o => o.OrderId)
            .ToListAsync();

        string newOrderId = UniqueIdService.GenerateOrderId(existingOrderIds, cleanJob, purchCode, yardCode);

        var knownJob = ActiveJobsCatalog.FindByJob(cleanJob);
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

        var entity = new ExpectedOrder
        {
            OrderId = newOrderId,
            PurchaserType = purchCode,
            OrderingYard = yardCode,
            DestinationYard = destYard,
            OrderStage = effectiveStage,
            OrderLineItemsJson = ExpectedOrder.SerializeLineItems(parsedLines),
            RequestedBy = string.IsNullOrWhiteSpace(requestedBy) ? CurrentPersona.DisplayName : requestedBy.Trim(),
            QuoteNumber = quoteNumber?.Trim() ?? string.Empty,
            JobNumber = cleanJob,
            PoNumber = poNumber?.Trim() ?? string.Empty,
            VendorName = vendorName?.Trim() ?? string.Empty,
            LoadType = string.IsNullOrWhiteSpace(loadType) ? "Flanges & Fittings" : loadType.Trim(),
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
            IsLongLead = isLongLead,
            IsStructural = false,
            DriveLink = driveLink?.Trim() ?? string.Empty,
            Notes = notes?.Trim() ?? string.Empty
        };

        _context.ExpectedOrders.Add(entity);
        await _context.SaveChangesAsync();

        SafeSetTempData("SuccessMessage", effectiveStage == "Ordered"
            ? $"Order {entity.OrderId} created and released live to Expected Receiving ({entity.DestinationYard})."
            : $"Order Request {entity.OrderId} created in '{entity.OrderStage}' stage for SCM review.");
        return RedirectWithState();
    }

    public async Task<IActionResult> OnPostUpdateOrderAsync(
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
        bool isLongLead,
        string? notes,
        string? lineItemsJson,
        bool releaseToExpectedReceiving = false)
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
            order.DestinationYard = ResolveFullYardName(yardCode);
        }

        if (!string.IsNullOrWhiteSpace(clientName)) order.ClientName = clientName.Trim();
        if (projectManager != null) order.ProjectManager = projectManager.Trim();
        if (quoteNumber != null) order.QuoteNumber = quoteNumber.Trim();
        if (vendorName != null) order.VendorName = vendorName.Trim();
        if (poNumber != null) order.PoNumber = poNumber.Trim();
        if (packingSlipNumber != null) order.PackingSlipNumber = packingSlipNumber.Trim();
        if (!string.IsNullOrWhiteSpace(loadType)) order.LoadType = loadType.Trim();
        if (driveLink != null) order.DriveLink = driveLink.Trim();
        if (notes != null) order.Notes = notes.Trim();
        order.IsLongLead = isLongLead;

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

            if (!ValidateReleaseFields(order.PurchaserType, order.VendorName, order.PoNumber, order.NextExpectedReceivingDate, order.ExpectedFulfillmentDate, out var errMsg))
            {
                SafeSetTempData("WarningMessage", errMsg);
                return RedirectWithState();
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
        return RedirectWithState();
    }

    public async Task<IActionResult> OnPostCancelOrderAsync(int id)
    {
        var order = await _context.ExpectedOrders.FindAsync(id);
        if (order == null) return NotFound();
        if (!CanManageScm) return Forbid();

        bool hasShipments = await _context.ReceivingLogs.AnyAsync(r =>
            r.ExpectedOrderId == order.Id || (!string.IsNullOrEmpty(order.OrderId) && r.OrderId == order.OrderId));
        if (hasShipments)
        {
            SafeSetTempData("WarningMessage", $"Cannot cancel {order.OrderId} because one or more shipments already arrived in Inspection Log.");
            return RedirectWithState();
        }

        order.OrderStage = "Cancelled";
        order.YardStatus = "Cancelled";
        await _context.SaveChangesAsync();

        SafeSetTempData("SuccessMessage", $"Order {order.OrderId} marked as Cancelled.");
        return RedirectWithState();
    }

    public static string ResolveFullYardName(string? codeOrName) => UniqueIdService.ToYardCode(codeOrName, "SN") switch
    {
        "SN" => "Shep North",
        "SS" => "Shep South",
        "L" => "Leduc",
        "F" => "Fulton",
        "S" => "Site",
        _ => "Shep North"
    };

    private static bool ValidateReleaseFields(
        string purchaserType,
        string? vendorName,
        string? poNumber,
        DateTime? nextExpectedDate,
        DateTime? expectedFulfillmentDate,
        out string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(vendorName))
        {
            errorMessage = "Vendor / Supplier is required before releasing an order to Expected Receiving.";
            return false;
        }
        if (string.Equals(purchaserType, "AS", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(poNumber))
        {
            errorMessage = "PO # is required for Alstar Supplied (AS) orders before releasing to Expected Receiving.";
            return false;
        }
        if (!nextExpectedDate.HasValue && !expectedFulfillmentDate.HasValue)
        {
            errorMessage = "Provide either Next Expected Receiving Date or Expected Fulfillment Date before releasing.";
            return false;
        }

        errorMessage = string.Empty;
        return true;
    }

    private void SafeSetTempData(string key, string value)
    {
        if (TempData != null) TempData[key] = value;
    }

    private IActionResult RedirectWithState()
        => RedirectToPage(new { Tab, SearchTerm, PurchaserFilter, YardCodeFilter, SortBy, SortDir });
}
