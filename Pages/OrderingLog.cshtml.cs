using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Pages;

public class OrderingLogModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly IWebHostEnvironment _env;
    private readonly IUserPersonaService _personaService;
    private readonly IDatabaseModeService? _dbModeService;

    public OrderingLogModel(
        AppDbContext context,
        IWebHostEnvironment env,
        IUserPersonaService? personaService = null,
        IDatabaseModeService? dbModeService = null)
    {
        _context = context;
        _env = env;
        _personaService = personaService ?? new UserPersonaService();
        _dbModeService = dbModeService;
    }

    // Persona & Yard Scoping
    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => CurrentPersona.IsDevAdmin;
    public IReadOnlyList<string> YardOptions => _personaService.Yards;
    public IReadOnlyList<string> StandardStagingLocations => YardLocationsCatalog.AllLocations;

    [BindProperty(SupportsGet = true)]
    public string? YardFilter { get; set; }

    // Filters
    [BindProperty(SupportsGet = true)]
    public string ViewMode { get; set; } = "3day"; // "3day", "pastdue", "future", "all"

    [BindProperty(SupportsGet = true)]
    public string? ReferenceDateStr { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SearchTerm { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? VendorFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? LoadTypeFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? YardStatusFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SortBy { get; set; }

    [BindProperty(SupportsGet = true)]
    public string SortDir { get; set; } = "asc";

    // Date properties
    public DateTime ReferenceDate { get; set; }
    public DateTime YesterdayBusinessDay { get; set; }
    public DateTime TomorrowBusinessDay { get; set; }
    public bool IsThursdayOrFriday => ReferenceDate.DayOfWeek == DayOfWeek.Thursday || ReferenceDate.DayOfWeek == DayOfWeek.Friday;
    public DateTime CurrentWeekFriday { get; set; }
    public DateTime NextWeekMonday { get; set; }
    public DateTime NextWeekFriday { get; set; }

    // Orders and KPIs
    public List<ExpectedOrder> Orders { get; set; } = new();
    public int TotalWindowOrders { get; set; }
    public int LandedInYardCount { get; set; }
    public int PastDueCount { get; set; }
    public int NextWeekCount { get; set; }
    public int TotalOpenOrders { get; set; }

    // Search state
    public bool IsSearchNotFound { get; set; }
    public bool IsJpSearchActive { get; set; }

    // Filter Options
    public List<string> VendorOptions { get; set; } = new();
    public List<string> LoadTypeOptions { get; set; } = new();
    public List<string> JobOptions { get; set; } = new();

    // Auto-suggest lookup options for Create New Shipment modal
    public List<string> ExistingVendors { get; set; } = new();
    public List<PoLookupOption> ExistingPOs { get; set; } = new();
    public List<JobLookupOption> ExistingJobs { get; set; } = new();

    public class PoLookupOption
    {
        public string PoNumber { get; set; } = string.Empty;
        public string? VendorName { get; set; }
        public string? JobNumber { get; set; }
        public string? LoadType { get; set; }
    }

    public class JobLookupOption
    {
        public string JobNumber { get; set; } = string.Empty;
        public string? ClientName { get; set; }
    }

    public async Task OnGetAsync()
    {
        // 1. Determine reference date (Live mode defaults to Today; Test mode aligns with Oct 5, 2026 mock baseline)
        if (!string.IsNullOrEmpty(ReferenceDateStr) && DateTime.TryParse(ReferenceDateStr, out var parsedRef))
        {
            ReferenceDate = parsedRef.Date;
        }
        else if (_dbModeService?.IsLiveMode == true)
        {
            ReferenceDate = DateTime.Today;
        }
        else
        {
            ReferenceDate = new DateTime(2026, 10, 5); // Base reference aligned with sample data
        }

        ComputeBusinessDays();

        // 2. Fetch all open ordered yard shipments (exclude structural steel, unscheduled requests/quotes, cancelled, and direct-to-site)
        var openOrderCandidates = (await _context.ExpectedOrders
            .Where(o => !o.IsStructural && o.ReceivingStatus != "Received")
            .ToListAsync())
            .Where(o => (string.IsNullOrWhiteSpace(o.OrderStage) || string.Equals(o.OrderStage, "Ordered", StringComparison.OrdinalIgnoreCase))
                        && !string.Equals(o.OrderingYard, "S", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(o.DestinationYard, "Site", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var allOpenOrders = openOrderCandidates
            .Where(o => _personaService.CanAccessYard(o.DestinationYard) &&
                        _personaService.MatchesClientJobScope(o.ClientName, o.JobNumber))
            .ToList();

        if (IsDevAdmin &&
            !string.IsNullOrWhiteSpace(YardFilter) &&
            !YardFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            var normalizedYardFilter = YardFilter.Trim();
            allOpenOrders = allOpenOrders
                .Where(o => string.Equals(
                    string.IsNullOrWhiteSpace(o.DestinationYard) ? "Shep North" : o.DestinationYard.Trim(),
                    normalizedYardFilter,
                    StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        TotalOpenOrders = allOpenOrders.Count;
        LandedInYardCount = allOpenOrders.Count(o => o.HasLandedInYard);

        // Calculate KPI counts (include unlanded inter-yard transfers in active arrival window)
        TotalWindowOrders = allOpenOrders.Count(o =>
            (o.IsInterYardTransfer && !o.HasLandedInYard) ||
            (o.EffectiveExpectedDate.HasValue &&
             o.EffectiveExpectedDate.Value.Date >= YesterdayBusinessDay.Date &&
             o.EffectiveExpectedDate.Value.Date <= TomorrowBusinessDay.Date));

        PastDueCount = allOpenOrders.Count(o =>
            o.EffectiveExpectedDate.HasValue &&
            o.EffectiveExpectedDate.Value.Date < YesterdayBusinessDay.Date &&
            !o.HasLandedInYard);

        NextWeekCount = allOpenOrders.Count(o =>
            o.EffectiveExpectedDate.HasValue &&
            o.EffectiveExpectedDate.Value.Date >= NextWeekMonday.Date &&
            o.EffectiveExpectedDate.Value.Date <= NextWeekFriday.Date);

        // Populate dropdown options
        VendorOptions = allOpenOrders
            .Select(o => o.VendorName)
            .Where(v => !string.IsNullOrEmpty(v))
            .Distinct()
            .OrderBy(v => v)
            .ToList();

        LoadTypeOptions = allOpenOrders
            .Select(o => o.LoadType)
            .Where(t => !string.IsNullOrEmpty(t))
            .Distinct()
            .OrderBy(t => t)
            .ToList();

        JobOptions = allOpenOrders
            .Select(o => o.JobNumber)
            .Where(j => !string.IsNullOrEmpty(j))
            .Distinct()
            .OrderBy(j => j)
            .ToList();

        // Populate Auto-suggest Options for Create New Shipment Modal using two consolidated queries
        var expectedSuggestions = await _context.ExpectedOrders
            .Select(o => new
            {
                o.VendorName,
                o.PoNumber,
                JobNumber = (string?)o.JobNumber,
                o.LoadType,
                ClientName = (string?)o.ClientName
            })
            .ToListAsync();

        var receivingSuggestions = await _context.ReceivingLogs
            .Select(r => new
            {
                r.VendorName,
                r.PoNumber,
                r.JobNumber,
                r.LoadType,
                r.ClientName
            })
            .ToListAsync();

        var combinedSuggestions = expectedSuggestions
            .Concat(receivingSuggestions)
            .Where(s => _personaService.MatchesClientJobScope(s.ClientName, s.JobNumber))
            .ToList();

        ExistingVendors = combinedSuggestions
            .Select(s => s.VendorName)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v)
            .ToList();

        ExistingPOs = combinedSuggestions
            .Where(s => !string.IsNullOrWhiteSpace(s.PoNumber))
            .GroupBy(s => s.PoNumber!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new PoLookupOption
            {
                PoNumber = g.Key,
                VendorName = g.Select(x => x.VendorName).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)),
                JobNumber = g.Select(x => x.JobNumber).FirstOrDefault(j => !string.IsNullOrWhiteSpace(j)),
                LoadType = g.Select(x => x.LoadType).FirstOrDefault(l => !string.IsNullOrWhiteSpace(l))
            })
            .OrderBy(p => p.PoNumber)
            .ToList();

        ExistingJobs = combinedSuggestions
            .Where(s => !string.IsNullOrWhiteSpace(s.JobNumber))
            .GroupBy(s => s.JobNumber!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new JobLookupOption
            {
                JobNumber = g.Key,
                ClientName = g.Select(x => x.ClientName).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))
            })
            .OrderBy(j => j.JobNumber)
            .ToList();

        // 3. Search Logic
        // If a SearchTerm / JP Key is provided, search across ALL accessible open orders
        IEnumerable<ExpectedOrder> filtered;

        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            IsJpSearchActive = true;
            var term = SearchTerm.Trim().ToLowerInvariant();
            var termClean = term.Replace("-", "").Replace(" ", "");

            filtered = allOpenOrders.Where(o =>
                (o.OrderId ?? string.Empty).ToLowerInvariant().Contains(term) ||
                (o.JpKey ?? string.Empty).ToLowerInvariant().Contains(termClean) ||
                $"{o.JobNumber}{o.PoNumber}".ToLowerInvariant().Contains(termClean) ||
                (o.JobNumber ?? string.Empty).ToLowerInvariant().Contains(term) ||
                (o.PoNumber ?? string.Empty).ToLowerInvariant().Contains(term) ||
                (o.VendorName ?? string.Empty).ToLowerInvariant().Contains(term) ||
                (o.PackingSlipNumber ?? string.Empty).ToLowerInvariant().Contains(term) ||
                (o.BolNumber ?? string.Empty).ToLowerInvariant().Contains(term) ||
                (o.ClientName ?? string.Empty).ToLowerInvariant().Contains(term) ||
                (o.LoadType ?? string.Empty).ToLowerInvariant().Contains(term));

            if (!filtered.Any())
            {
                IsSearchNotFound = true;
            }
        }
        else
        {
            // Apply ViewMode date filtering
            filtered = allOpenOrders;

            switch (ViewMode.ToLowerInvariant())
            {
                case "pastdue":
                    filtered = filtered.Where(o =>
                        o.EffectiveExpectedDate.HasValue &&
                        o.EffectiveExpectedDate.Value.Date < YesterdayBusinessDay.Date &&
                        !o.HasLandedInYard);
                    break;

                case "future":
                    if (IsThursdayOrFriday)
                    {
                        filtered = filtered.Where(o =>
                            o.EffectiveExpectedDate.HasValue &&
                            o.EffectiveExpectedDate.Value.Date >= NextWeekMonday.Date &&
                            o.EffectiveExpectedDate.Value.Date <= NextWeekFriday.Date);
                    }
                    else
                    {
                        filtered = filtered.Where(o =>
                            o.EffectiveExpectedDate.HasValue &&
                            o.EffectiveExpectedDate.Value.Date > TomorrowBusinessDay.Date &&
                            o.EffectiveExpectedDate.Value.Date <= NextWeekFriday.Date);
                    }
                    break;

                case "all":
                    break;

                case "3day":
                default:
                    filtered = filtered.Where(o =>
                        (o.IsInterYardTransfer && !o.HasLandedInYard) ||
                        (o.EffectiveExpectedDate.HasValue &&
                         o.EffectiveExpectedDate.Value.Date >= YesterdayBusinessDay.Date &&
                         o.EffectiveExpectedDate.Value.Date <= TomorrowBusinessDay.Date));
                    break;
            }
        }

        // 4. Apply additional interactive filters
        if (!string.IsNullOrWhiteSpace(VendorFilter))
        {
            filtered = filtered.Where(o => string.Equals(o.VendorName, VendorFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(LoadTypeFilter))
        {
            filtered = filtered.Where(o => string.Equals(o.LoadType, LoadTypeFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(YardStatusFilter))
        {
            if (YardStatusFilter.Equals("Landed", StringComparison.OrdinalIgnoreCase))
            {
                filtered = filtered.Where(o => o.HasLandedInYard);
            }
            else if (YardStatusFilter.Equals("InTransit", StringComparison.OrdinalIgnoreCase))
            {
                filtered = filtered.Where(o => !o.HasLandedInYard);
            }
        }

        // 5. Order results: Apply clickable column-header sort when specified, otherwise default operational ordering
        bool isDesc = string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        SortDir = isDesc ? "desc" : "asc";

        if (!string.IsNullOrWhiteSpace(SortBy))
        {
            var sortKey = SortBy.Trim().ToLowerInvariant();
            Orders = (sortKey, isDesc) switch
            {
                ("orderid", false) => filtered.OrderBy(o => o.DisplayTrackingId, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.PoNumber, StringComparer.OrdinalIgnoreCase).ToList(),
                ("orderid", true) => filtered.OrderByDescending(o => o.DisplayTrackingId, StringComparer.OrdinalIgnoreCase).ThenByDescending(o => o.PoNumber, StringComparer.OrdinalIgnoreCase).ToList(),
                ("jpkey", false) => filtered.OrderBy(o => o.DisplayTrackingId, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.PoNumber, StringComparer.OrdinalIgnoreCase).ToList(),
                ("jpkey", true) => filtered.OrderByDescending(o => o.DisplayTrackingId, StringComparer.OrdinalIgnoreCase).ThenByDescending(o => o.PoNumber, StringComparer.OrdinalIgnoreCase).ToList(),
                ("po", false) => filtered.OrderBy(o => o.PoNumber, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.JobNumber, StringComparer.OrdinalIgnoreCase).ToList(),
                ("po", true) => filtered.OrderByDescending(o => o.PoNumber, StringComparer.OrdinalIgnoreCase).ThenByDescending(o => o.JobNumber, StringComparer.OrdinalIgnoreCase).ToList(),
                ("vendor", false) => filtered.OrderBy(o => o.VendorName, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.DisplayTrackingId, StringComparer.OrdinalIgnoreCase).ToList(),
                ("vendor", true) => filtered.OrderByDescending(o => o.VendorName, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.DisplayTrackingId, StringComparer.OrdinalIgnoreCase).ToList(),
                ("slip", false) => filtered.OrderBy(o => o.PackingSlipNumber ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.DisplayTrackingId, StringComparer.OrdinalIgnoreCase).ToList(),
                ("slip", true) => filtered.OrderByDescending(o => o.PackingSlipNumber ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.DisplayTrackingId, StringComparer.OrdinalIgnoreCase).ToList(),
                ("loadtype", false) => filtered.OrderBy(o => o.LoadType, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.DisplayTrackingId, StringComparer.OrdinalIgnoreCase).ToList(),
                ("loadtype", true) => filtered.OrderByDescending(o => o.LoadType, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.DisplayTrackingId, StringComparer.OrdinalIgnoreCase).ToList(),
                ("expected", false) => filtered.OrderBy(o => o.EffectiveExpectedDate ?? DateTime.MaxValue).ThenBy(o => o.DisplayTrackingId, StringComparer.OrdinalIgnoreCase).ToList(),
                ("expected", true) => filtered.OrderByDescending(o => o.EffectiveExpectedDate ?? DateTime.MinValue).ThenBy(o => o.DisplayTrackingId, StringComparer.OrdinalIgnoreCase).ToList(),
                ("yardstatus", false) => filtered.OrderBy(GetYardStatusSortLabel, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.EffectiveExpectedDate ?? DateTime.MaxValue).ToList(),
                ("yardstatus", true) => filtered.OrderByDescending(GetYardStatusSortLabel, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.EffectiveExpectedDate ?? DateTime.MaxValue).ToList(),
                ("recstatus", false) => filtered.OrderBy(o => o.ReceivingStatus, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.DisplayTrackingId, StringComparer.OrdinalIgnoreCase).ToList(),
                ("recstatus", true) => filtered.OrderByDescending(o => o.ReceivingStatus, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.DisplayTrackingId, StringComparer.OrdinalIgnoreCase).ToList(),
                _ => DefaultOrder(filtered)
            };
        }
        else
        {
            Orders = DefaultOrder(filtered);
        }
    }

    private static List<ExpectedOrder> DefaultOrder(IEnumerable<ExpectedOrder> filtered) =>
        filtered
            .OrderByDescending(o => o.IsInterYardTransfer && !o.HasLandedInYard)
            .ThenByDescending(o => o.HasLandedInYard)
            .ThenBy(o => o.EffectiveExpectedDate)
            .ThenBy(o => o.JobNumber)
            .ThenBy(o => o.PoNumber)
            .ToList();

    private string GetYardStatusSortLabel(ExpectedOrder o) =>
        o.HasLandedInYard
            ? "Landed in Yard"
            : (o.IsInterYardTransfer
                ? "Inter-Yard Transit"
                : (o.EffectiveExpectedDate.HasValue && o.EffectiveExpectedDate.Value.Date < YesterdayBusinessDay.Date
                    ? "Overdue In Transit"
                    : "In Transit"));

    public string NextSortDir(string columnKey) =>
        string.Equals(SortBy, columnKey, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(SortDir, "asc", StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";

    public string SortIndicator(string columnKey) =>
        string.Equals(SortBy, columnKey, StringComparison.OrdinalIgnoreCase)
            ? (string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "▼" : "▲")
            : string.Empty;

    public async Task<IActionResult> OnPostAcceptShipmentAsync(
        int expectedOrderId,
        string packingSlipNumber,
        string bolNumber,
        int palletCount,
        int crateCount,
        int boxCount,
        string selectedLoadType,
        string stagingLocation,
        IFormFile? shipmentPhoto,
        string? checkInNotes,
        string? stagingLocationDetail = null)
    {
        var order = await _context.ExpectedOrders.FindAsync(expectedOrderId);
        if (order == null)
        {
            return NotFound();
        }

        if (!_personaService.CanPerformFloorOps(order.DestinationYard))
        {
            return Forbid();
        }

        var baseStagingLocation = string.IsNullOrWhiteSpace(stagingLocation) ? "Walkway" : stagingLocation.Trim();
        if (!YardLocationsCatalog.TryFormatLocation(baseStagingLocation, stagingLocationDetail, out var effectiveStagingLocation, out var locError))
        {
            TempData["WarningMessage"] = locError ?? "Invalid staging location selected.";
            return RedirectToPage(new { ViewMode, ReferenceDateStr, YardFilter, VendorFilter, LoadTypeFilter, YardStatusFilter, SearchTerm, SortBy, SortDir });
        }

        // Save optional photo if uploaded (enforces image extension allowlist)
        string? photoPath = null;
        if (shipmentPhoto != null && shipmentPhoto.Length > 0)
        {
            photoPath = await SaveUploadedPhotoAsync(shipmentPhoto, order.JpKey);
        }

        var effectiveYard = string.IsNullOrWhiteSpace(order.DestinationYard)
            ? (_personaService.CurrentPersona.AssignedYard ?? "Shep North")
            : order.DestinationYard.Trim();
        var cleanSlip = packingSlipNumber?.Trim() ?? string.Empty;
        var cleanBol = bolNumber?.Trim() ?? string.Empty;

        // Update ExpectedOrder status
        order.HasLandedInYard = true;
        order.ActualArrivalDate = DateTime.Now;
        order.YardStatus = "Landed in Yard";
        order.ReceivingStatus = "Pending Inspection";
        if (!string.IsNullOrWhiteSpace(cleanSlip))
        {
            order.PackingSlipNumber = string.IsNullOrWhiteSpace(order.PackingSlipNumber)
                ? cleanSlip
                : (order.PackingSlipNumber.Contains(cleanSlip, StringComparison.OrdinalIgnoreCase)
                    ? order.PackingSlipNumber
                    : $"{order.PackingSlipNumber}, {cleanSlip}");
        }
        order.BolNumber = cleanBol;
        order.StagingLocation = effectiveStagingLocation;
        order.PalletCount = palletCount;
        order.CrateCount = crateCount;
        order.BoxCount = boxCount;
        if (!string.IsNullOrEmpty(photoPath))
        {
            order.PhotoPath = photoPath;
        }

        var existingInsIds = await _context.ReceivingLogs
            .Select(r => r.InspectionId)
            .Where(id => !string.IsNullOrEmpty(id))
            .ToListAsync();
        string purchaserCode = UniqueIdService.ToPurchaserCode(order.PurchaserType, order.IsInterYardTransfer);
        string inspectionId = UniqueIdService.GenerateInspectionId(existingInsIds, order.JobNumber, purchaserCode, effectiveYard, order.IsInterYardTransfer);

        // Create new entry in Inspection Log ("Ready to be Received") carrying multi-yard & source BOL context
        var receivingEntry = new ReceivingLogEntry
        {
            InspectionId = inspectionId,
            OrderId = order.OrderId,
            PurchaserType = purchaserCode,
            RecId = inspectionId,
            JpKey = order.JpKey,
            JobNumber = order.JobNumber,
            PoNumber = order.PoNumber,
            VendorName = order.VendorName,
            PackingSlipNumber = cleanSlip,
            BolNumber = cleanBol,
            PalletCount = palletCount,
            CrateCount = crateCount,
            BoxCount = boxCount,
            LoadType = string.IsNullOrWhiteSpace(selectedLoadType) ? order.LoadType : selectedLoadType.Trim(),
            StagingLocation = effectiveStagingLocation,
            ArrivalDateTime = DateTime.Now,
            PhotoPath = photoPath,
            Status = "Landed - Pending Inspection",
            IsAdminVerified = true, // Expected from SCM / inter-yard BOL, automatically verified
            ExpectedOrderId = order.Id,
            ClientName = order.ClientName,
            ProjectManager = order.ProjectManager,
            Notes = checkInNotes,
            YardName = effectiveYard,
            OriginYard = order.OriginYard,
            SourceBolId = order.SourceBolId
        };

        _context.ReceivingLogs.Add(receivingEntry);
        await _context.SaveChangesAsync();

        // Pre-hydrate InspectionLineItems when accepting an Inter-Yard BOL transfer (remaining delta only)
        if (order.SourceBolId.HasValue)
        {
            var bolLines = await _context.BolLineItems
                .Where(li => li.BillOfLadingId == order.SourceBolId.Value)
                .OrderBy(li => li.Id)
                .ToListAsync();

            var priorReceivingIds = await _context.ReceivingLogs
                .Where(r => r.SourceBolId == order.SourceBolId.Value && r.Id != receivingEntry.Id)
                .Select(r => r.Id)
                .ToListAsync();

            var priorLines = priorReceivingIds.Count > 0
                ? await _context.InspectionLines
                    .Where(il => priorReceivingIds.Contains(il.ReceivingLogEntryId))
                    .ToListAsync()
                : new List<InspectionLineItem>();

            int addedLineCount = 0;
            for (int i = 0; i < bolLines.Count; i++)
            {
                var li = bolLines[i];
                var prevReceived = priorLines
                    .Where(il => il.SourceBolLineItemId.HasValue
                        ? il.SourceBolLineItemId.Value == li.Id
                        : (!string.IsNullOrWhiteSpace(li.BomId) &&
                           string.Equals(il.BomId, li.BomId, StringComparison.OrdinalIgnoreCase)))
                    .Sum(il => il.QuantityReceivedThisShipment);

                var remaining = Math.Max(0m, li.Quantity - prevReceived);
                if (remaining <= 0m)
                {
                    continue;
                }

                addedLineCount++;
                _context.InspectionLines.Add(new InspectionLineItem
                {
                    ReceivingLogEntryId = receivingEntry.Id,
                    InspectionId = receivingEntry.InspectionId,
                    OrderId = receivingEntry.OrderId,
                    JpKey = order.JpKey,
                    PoNumber = order.PoNumber,
                    PoLineNumber = $"{i + 1}.00",
                    ItemDescription = li.Description,
                    BomId = li.BomId,
                    QuantityOrdered = li.Quantity,
                    QuantityPreviouslyReceived = prevReceived,
                    QuantityDue = remaining,
                    UnitOfMeasure = string.IsNullOrWhiteSpace(li.Unit) ? "EA" : li.Unit,
                    QuantityReceivedThisShipment = remaining,
                    HeatNumber = li.HeatNumber,
                    SerialNumber = li.SerialOrTagNumber,
                    StorageLocation = effectiveStagingLocation,
                    Notes = li.Notes ?? string.Empty,
                    HasError = false,
                    SourceBolLineItemId = li.Id
                });
            }

            if (addedLineCount > 0)
            {
                await _context.SaveChangesAsync();
            }
        }
        else if (!string.IsNullOrWhiteSpace(order.OrderLineItemsJson))
        {
            // Hydrate InspectionLineItems from Ordering Dashboard BOM lines (supporting 1-to-many partial receipts)
            var orderLines = ExpectedOrder.ParseLineItems(order.OrderLineItemsJson);
            if (orderLines.Count > 0)
            {
                var priorRecIds = await _context.ReceivingLogs
                    .Where(r => r.Id != receivingEntry.Id &&
                                (r.ExpectedOrderId == order.Id || (!string.IsNullOrEmpty(order.OrderId) && r.OrderId == order.OrderId)))
                    .Select(r => r.Id)
                    .ToListAsync();

                var priorLines = priorRecIds.Count > 0
                    ? await _context.InspectionLines.Where(il => priorRecIds.Contains(il.ReceivingLogEntryId)).ToListAsync()
                    : new List<InspectionLineItem>();

                int addedLineCount = 0;
                for (int i = 0; i < orderLines.Count; i++)
                {
                    var ol = orderLines[i];
                    var lineNum = string.IsNullOrWhiteSpace(ol.LineNumber) ? $"{i + 1}.00" : ol.LineNumber.Trim();
                    decimal prevReceived = priorLines
                        .Where(il => (!string.IsNullOrWhiteSpace(ol.BomId) && string.Equals(il.BomId, ol.BomId, StringComparison.OrdinalIgnoreCase)) ||
                                     string.Equals(il.PoLineNumber, lineNum, StringComparison.OrdinalIgnoreCase))
                        .Sum(il => il.QuantityReceivedThisShipment);

                    decimal remaining = Math.Max(0m, ol.QuantityOrdered - prevReceived);
                    if (ol.QuantityOrdered > 0 && remaining <= 0m) continue;

                    addedLineCount++;
                    _context.InspectionLines.Add(new InspectionLineItem
                    {
                        ReceivingLogEntryId = receivingEntry.Id,
                        InspectionId = receivingEntry.InspectionId,
                        OrderId = receivingEntry.OrderId,
                        JpKey = order.JpKey,
                        PoNumber = order.PoNumber,
                        PoLineNumber = lineNum,
                        ItemDescription = ol.Description,
                        BomId = ol.BomId,
                        QuantityOrdered = ol.QuantityOrdered,
                        QuantityPreviouslyReceived = prevReceived,
                        QuantityDue = remaining,
                        UnitOfMeasure = string.IsNullOrWhiteSpace(ol.Unit) ? "EA" : ol.Unit,
                        QuantityReceivedThisShipment = remaining,
                        StorageLocation = effectiveStagingLocation,
                        Notes = ol.Notes ?? string.Empty,
                        HasError = false
                    });
                }

                if (addedLineCount > 0)
                {
                    await _context.SaveChangesAsync();
                }
            }
        }

        TempData["SuccessMessage"] = $"Shipment for {order.DisplayTrackingId} ({order.VendorName}) accepted and checked into {effectiveYard} at {effectiveStagingLocation}! Logged into Inspection Log ({receivingEntry.InspectionId}).";
        TempData["NewReceivingId"] = receivingEntry.Id;

        return RedirectToPage(new { ViewMode, ReferenceDateStr, YardFilter, VendorFilter, LoadTypeFilter, YardStatusFilter, SearchTerm, SortBy, SortDir });
    }

    public async Task<IActionResult> OnPostCreateNewShipmentAsync(
        string vendorName,
        string poNumber,
        string? jobNumber,
        string packingSlipNumber,
        string bolNumber,
        int palletCount,
        int crateCount,
        int boxCount,
        string loadType,
        string stagingLocation,
        IFormFile? shipmentPhoto,
        string? notes,
        string? destinationYard = null,
        string? stagingLocationDetail = null)
    {
        if (!IsDevAdmin && !string.IsNullOrWhiteSpace(destinationYard))
        {
            var requestedYard = UserPersonaService.NormalizeYardName(destinationYard) ?? destinationYard.Trim();
            if (!string.Equals(requestedYard, CurrentPersona.AssignedYard, StringComparison.OrdinalIgnoreCase))
            {
                return Forbid();
            }
        }

        var effectiveYard = IsDevAdmin && !string.IsNullOrWhiteSpace(destinationYard)
            ? (UserPersonaService.NormalizeYardName(destinationYard) ?? destinationYard.Trim())
            : (CurrentPersona.AssignedYard ?? "Shep North");

        if (!_personaService.CanPerformFloorOps(effectiveYard))
        {
            return Forbid();
        }

        var baseStaging = string.IsNullOrWhiteSpace(stagingLocation) ? "Walkway" : stagingLocation.Trim();
        if (!YardLocationsCatalog.TryFormatLocation(baseStaging, stagingLocationDetail, out var effectiveStaging, out var locError))
        {
            TempData["WarningMessage"] = locError ?? "Invalid staging location selected.";
            return RedirectToPage(new { ViewMode, ReferenceDateStr, YardFilter, VendorFilter, LoadTypeFilter, YardStatusFilter, SearchTerm, SortBy, SortDir });
        }

        var cleanPo = poNumber?.Trim() ?? string.Empty;
        var cleanVendor = vendorName?.Trim() ?? string.Empty;
        var cleanSlip = packingSlipNumber?.Trim() ?? string.Empty;
        var cleanBol = bolNumber?.Trim() ?? string.Empty;

        string jpKey = string.IsNullOrWhiteSpace(jobNumber)
            ? $"UNKNOWN-{cleanPo}"
            : $"{jobNumber.Trim()}{cleanPo}";

        string? photoPath = null;
        if (shipmentPhoto != null && shipmentPhoto.Length > 0)
        {
            photoPath = await SaveUploadedPhotoAsync(shipmentPhoto, jpKey);
        }

        var existingInsIds = await _context.ReceivingLogs
            .Select(r => r.InspectionId)
            .Where(id => !string.IsNullOrEmpty(id))
            .ToListAsync();
        string inspectionId = UniqueIdService.GenerateInspectionId(existingInsIds, jobNumber, "AS", effectiveYard, false);

        var entry = new ReceivingLogEntry
        {
            InspectionId = inspectionId,
            PurchaserType = "AS",
            RecId = inspectionId,
            JpKey = jpKey,
            JobNumber = string.IsNullOrWhiteSpace(jobNumber) ? null : jobNumber.Trim(),
            PoNumber = cleanPo,
            VendorName = cleanVendor,
            PackingSlipNumber = cleanSlip,
            BolNumber = cleanBol,
            PalletCount = palletCount,
            CrateCount = crateCount,
            BoxCount = boxCount,
            LoadType = loadType,
            StagingLocation = effectiveStaging,
            ArrivalDateTime = DateTime.Now,
            PhotoPath = photoPath,
            Status = "Pending Admin Verification",
            IsAdminVerified = false, // Must be verified by materials admin
            Notes = notes,
            YardName = effectiveYard
        };

        _context.ReceivingLogs.Add(entry);
        await _context.SaveChangesAsync();

        TempData["WarningMessage"] = $"Unscheduled shipment for PO {cleanPo} ({cleanVendor}) accepted at {effectiveYard} ({effectiveStaging}) and submitted for Materials Admin verification before appearing in receiving queue.";
        TempData["NewReceivingId"] = entry.Id;

        return RedirectToPage(new { ViewMode, ReferenceDateStr, YardFilter, VendorFilter, LoadTypeFilter, YardStatusFilter, SearchTerm, SortBy, SortDir });
    }

    private async Task<string?> SaveUploadedPhotoAsync(IFormFile photo, string identifier)
    {
        if (!UrlSafetyHelper.IsAllowedPhotoExtension(photo.FileName))
        {
            TempData["WarningMessage"] = "Photo upload rejected: only .jpg, .jpeg, .png, and .webp image files are allowed.";
            return null;
        }

        try
        {
            var webRoot = _env?.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
            var uploadsDir = Path.Combine(webRoot, "uploads", "shipments");
            if (!Directory.Exists(uploadsDir))
            {
                Directory.CreateDirectory(uploadsDir);
            }

            var ext = Path.GetExtension(photo.FileName).ToLowerInvariant();
            var safeId = string.Join("_", identifier.Split(Path.GetInvalidFileNameChars()));
            var fileName = $"shipment_{safeId}_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString()[..6]}{ext}";
            var fullPath = Path.Combine(uploadsDir, fileName);

            using var stream = new FileStream(fullPath, FileMode.Create);
            await photo.CopyToAsync(stream);

            return $"/uploads/shipments/{fileName}";
        }
        catch
        {
            return null;
        }
    }

    private void ComputeBusinessDays()
    {
        // Business days: Monday to Friday
        // Yesterday
        YesterdayBusinessDay = ReferenceDate.DayOfWeek switch
        {
            DayOfWeek.Monday => ReferenceDate.AddDays(-3),
            DayOfWeek.Sunday => ReferenceDate.AddDays(-2),
            DayOfWeek.Saturday => ReferenceDate.AddDays(-1),
            _ => ReferenceDate.AddDays(-1)
        };

        // Tomorrow
        TomorrowBusinessDay = ReferenceDate.DayOfWeek switch
        {
            DayOfWeek.Friday => ReferenceDate.AddDays(3),
            DayOfWeek.Saturday => ReferenceDate.AddDays(2),
            DayOfWeek.Sunday => ReferenceDate.AddDays(1),
            _ => ReferenceDate.AddDays(1)
        };

        // Current week's Friday
        int daysUntilFriday = ((int)DayOfWeek.Friday - (int)ReferenceDate.DayOfWeek + 7) % 7;
        CurrentWeekFriday = ReferenceDate.AddDays(daysUntilFriday);

        // Next week Monday to Friday
        int daysUntilNextMonday = ((int)DayOfWeek.Monday - (int)ReferenceDate.DayOfWeek + 7) % 7;
        if (daysUntilNextMonday == 0) daysUntilNextMonday = 7;
        NextWeekMonday = ReferenceDate.AddDays(daysUntilNextMonday);
        NextWeekFriday = NextWeekMonday.AddDays(4);
    }

    public string GetOrderRelativeDateBadge(ExpectedOrder order)
    {
        if (order.IsInterYardTransfer && !order.HasLandedInYard)
        {
            return "Inter-Yard Transit";
        }
        return GetRelativeDateBadge(order.EffectiveExpectedDate);
    }

    public string? GetSafeDriveLink(string? driveLink) => UrlSafetyHelper.SanitizeExternalUrl(driveLink);

    public string GetRelativeDateBadge(DateTime? expectedDate)
    {
        if (!expectedDate.HasValue) return "Date Pending";

        var d = expectedDate.Value.Date;
        if (d == ReferenceDate.Date) return "Today";
        if (d == YesterdayBusinessDay.Date) return "Yesterday";
        if (d == TomorrowBusinessDay.Date) return "Tomorrow";

        if (d < YesterdayBusinessDay.Date)
        {
            int diff = (YesterdayBusinessDay.Date - d).Days;
            return $"{diff}d past window";
        }

        int futureDiff = (d - ReferenceDate.Date).Days;
        return $"In {futureDiff}d";
    }

    public string GetLoadTypeBadgeClass(string? loadType)
    {
        if (string.IsNullOrWhiteSpace(loadType)) return "badge-default";
        var lower = loadType.ToLowerInvariant();
        if (lower.Contains("valve")) return "badge-valves";
        if (lower.Contains("flange") || lower.Contains("fitting")) return "badge-flanges";
        if (lower.Contains("support")) return "badge-supports";
        if (lower.Contains("pipe")) return "badge-pipe";
        if (lower.Contains("sng") || lower.Contains("bolt") || lower.Contains("fastener") || lower.Contains("stud") || lower.Contains("gasket")) return "badge-sng";
        if (lower.Contains("electrical")) return "badge-electrical";
        if (lower.Contains("instrument")) return "badge-instrumentation";
        return "badge-default";
    }
}
