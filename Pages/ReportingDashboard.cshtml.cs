using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Pages;

public sealed record ChartSliceDto(string Label, decimal Value, string Color, string? DrillUrl = null);

public sealed record ModuleReportCardDto(
    string Key,
    string Title,
    string Subtitle,
    string ChartType, // "donut" or "bar"
    string PageRoute,
    string DrillLabel,
    string Icon,
    string AccentColor,
    string PrimaryStatLabel,
    string PrimaryStatValue,
    string SecondaryStatText,
    List<ChartSliceDto> Slices);

public sealed record YardWorkloadDto(
    string YardName,
    int ExpectedCount,
    int InspectingCount,
    int OpenErrorsCount,
    int ActiveKittingCount,
    int ReadyBolsCount);

public class ReportingDashboardModel : PageModel
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly AppDbContext _context;
    private readonly IUserPersonaService _personaService;

    public ReportingDashboardModel(AppDbContext context, IUserPersonaService? personaService = null)
    {
        _context = context;
        _personaService = personaService ?? new UserPersonaService();
    }

    [BindProperty(SupportsGet = true)]
    public string YardFilter { get; set; } = "all";

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => CurrentPersona.IsDevAdmin;
    public IReadOnlyList<string> YardOptions => _personaService.Yards;

    public string ScopeSummary
    {
        get
        {
            string yardPart = IsDevAdmin
                ? (string.IsNullOrWhiteSpace(YardFilter) || YardFilter.Equals("all", StringComparison.OrdinalIgnoreCase) ? "All 4 Yards" : YardFilter)
                : (CurrentPersona.AssignedYard ?? "Shep North");
            string clientPart = string.IsNullOrWhiteSpace(_personaService.ActiveClient) ? "All Clients" : _personaService.ActiveClient!;
            string jobPart = string.IsNullOrWhiteSpace(_personaService.ActiveJob) ? "All Jobs" : _personaService.ActiveJob!;
            return $"{yardPart} • {clientPart} • {jobPart}";
        }
    }

    // Executive Summary Totals
    public int TotalActiveOrders { get; set; }
    public int TotalReceivingQueue { get; set; }
    public int TotalAuditPending { get; set; }
    public int TotalOpenErrors { get; set; }
    public int TotalInventoryRecords { get; set; }
    public int TotalActivePickLists { get; set; }
    public int TotalDispatchedBols { get; set; }
    public int TotalAuditPdfsAttached { get; set; }

    public List<ModuleReportCardDto> ModuleCards { get; set; } = new();
    public List<YardWorkloadDto> YardWorkloads { get; set; } = new();

    public string ModuleCardsJson { get; set; } = "[]";
    public string YardWorkloadsJson { get; set; } = "[]";

    private bool MatchesYard(string? yard)
    {
        if (!_personaService.CanAccessYard(yard)) return false;
        if (IsDevAdmin && !string.IsNullOrWhiteSpace(YardFilter) && !YardFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            var normFilter = UserPersonaService.NormalizeYardName(YardFilter) ?? YardFilter.Trim();
            var normYard = UserPersonaService.NormalizeYardName(yard) ?? (yard ?? string.Empty).Trim();
            return string.Equals(normYard, normFilter, StringComparison.OrdinalIgnoreCase);
        }
        return true;
    }

    public async Task OnGetAsync()
    {
        string yardParam = string.IsNullOrWhiteSpace(YardFilter) ? "all" : YardFilter;
        var refDate = new DateTime(2026, 10, 5);
        var windowEnd = refDate.AddDays(3);

        var allOrders = (await _context.ExpectedOrders.AsNoTracking().ToListAsync())
            .Where(o => !o.IsStructural &&
                        MatchesYard(o.DestinationYard) &&
                        _personaService.MatchesClientJobScope(o.ClientName, o.JobNumber))
            .ToList();

        var allRecs = (await _context.ReceivingLogs.AsNoTracking().ToListAsync())
            .Where(r => MatchesYard(r.YardName) &&
                        _personaService.MatchesClientJobScope(r.ClientName, r.JobNumber))
            .ToList();

        var allErrors = (await _context.InspectionErrors.AsNoTracking().ToListAsync())
            .Where(e => _personaService.CanAccessError(e.YardName, e.OriginYard) &&
                        MatchesYard(e.YardName) &&
                        _personaService.MatchesClientJobScope(null, ExtractErrorJobNumber(e)))
            .ToList();

        var allMaterials = (await _context.Materials.AsNoTracking().ToListAsync())
            .Where(m => !string.Equals(m.Category, "Structural", StringComparison.OrdinalIgnoreCase) &&
                        MatchesYard(m.YardName) &&
                        _personaService.MatchesClientJobScope(null, m.JobNumber))
            .ToList();

        var allKitting = (await _context.KittingLogs.AsNoTracking().ToListAsync())
            .Where(k => MatchesYard(k.OriginYard) &&
                        _personaService.MatchesClientJobScope(k.ClientName, k.JobNumber))
            .ToList();

        var allBols = (await _context.BillsOfLading.AsNoTracking().ToListAsync())
            .Where(b => (MatchesYard(b.OriginYard) || (b.IsInterYardTransfer && MatchesYard(b.DestinationYard))) &&
                        _personaService.MatchesClientJobScope(null, b.JobNumber))
            .ToList();

        // 1. Ordering Dashboard
        int ordReq = allOrders.Count(o => string.Equals(o.OrderStage, "Requested", StringComparison.OrdinalIgnoreCase));
        int ordQuote = allOrders.Count(o => string.Equals(o.OrderStage, "Quoting", StringComparison.OrdinalIgnoreCase));
        int ordOrdered = allOrders.Count(o => (string.IsNullOrWhiteSpace(o.OrderStage) || string.Equals(o.OrderStage, "Ordered", StringComparison.OrdinalIgnoreCase)) && !string.Equals(o.ReceivingStatus, "Partially Received", StringComparison.OrdinalIgnoreCase));
        int ordPartial = allOrders.Count(o => string.Equals(o.ReceivingStatus, "Partially Received", StringComparison.OrdinalIgnoreCase));
        int ordSite = allOrders.Count(o => string.Equals(o.OrderStage, "Direct to Site", StringComparison.OrdinalIgnoreCase) || string.Equals(o.OrderingYard, "S", StringComparison.OrdinalIgnoreCase));
        int ordCs = allOrders.Count(o => string.Equals(o.PurchaserType, "CS", StringComparison.OrdinalIgnoreCase));
        TotalActiveOrders = allOrders.Count(o => !string.Equals(o.OrderStage, "Cancelled", StringComparison.OrdinalIgnoreCase));

        // 2. Expected Receiving (Receiving Log)
        var activeExpected = allOrders.Where(o =>
            !o.HasLandedInYard &&
            !string.Equals(o.OrderStage, "Requested", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(o.OrderStage, "Quoting", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(o.OrderStage, "Cancelled", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(o.DestinationYard, "Site", StringComparison.OrdinalIgnoreCase)).ToList();

        int expPastDue = activeExpected.Count(o => !o.IsInterYardTransfer && (string.Equals(o.YardStatus, "Past Due", StringComparison.OrdinalIgnoreCase) || (o.EffectiveExpectedDate.HasValue && o.EffectiveExpectedDate.Value.Date < refDate)));
        int expInterYard = activeExpected.Count(o => o.IsInterYardTransfer);
        int expWindow = activeExpected.Count(o => !o.IsInterYardTransfer && o.EffectiveExpectedDate.HasValue && o.EffectiveExpectedDate.Value.Date >= refDate && o.EffectiveExpectedDate.Value.Date <= windowEnd);
        int expFuture = Math.Max(0, activeExpected.Count - expPastDue - expInterYard - expWindow);

        // 3. Inspection Log (Ready to be Received)
        int recPendVerify = allRecs.Count(r => string.Equals(r.Status, "Pending Admin Verification", StringComparison.OrdinalIgnoreCase));
        int recLanded = allRecs.Count(r => string.Equals(r.Status, "Landed - Pending Inspection", StringComparison.OrdinalIgnoreCase));
        int recInspecting = allRecs.Count(r => string.Equals(r.Status, "In Inspection", StringComparison.OrdinalIgnoreCase) || string.Equals(r.Status, "Inspecting", StringComparison.OrdinalIgnoreCase));
        int recPendAdmin = allRecs.Count(r => string.Equals(r.Status, "Pending Admin Approval", StringComparison.OrdinalIgnoreCase));
        int recPendQa = allRecs.Count(r => string.Equals(r.Status, "Approved - Pending QA", StringComparison.OrdinalIgnoreCase));
        int recComplete = allRecs.Count(r => string.Equals(r.Status, "Complete", StringComparison.OrdinalIgnoreCase) || string.Equals(r.Status, "Approved", StringComparison.OrdinalIgnoreCase) || string.Equals(r.Status, "Approved for VISTA", StringComparison.OrdinalIgnoreCase));
        TotalReceivingQueue = recPendVerify + recLanded + recInspecting + recPendAdmin;

        // 4. Audit Log (QA & VISTA)
        int audHold = allRecs.Count(r => string.Equals(r.AuditStatus, "QA Hold", StringComparison.OrdinalIgnoreCase) || string.Equals(r.Status, "QA Hold", StringComparison.OrdinalIgnoreCase));
        int audPendingQa = allRecs.Count(r => string.IsNullOrEmpty(r.VistaExportBatch) && string.Equals(r.AuditStatus, "Pending Audit", StringComparison.OrdinalIgnoreCase) && r.HasPressurizedMaterial);
        int audPendingAdmin = allRecs.Count(r => string.IsNullOrEmpty(r.VistaExportBatch) && string.Equals(r.AuditStatus, "Pending Audit", StringComparison.OrdinalIgnoreCase) && !r.HasPressurizedMaterial);
        int audApproved = allRecs.Count(r => string.IsNullOrEmpty(r.VistaExportBatch) && string.Equals(r.AuditStatus, "Approved for VISTA", StringComparison.OrdinalIgnoreCase));
        int audExported = allRecs.Count(r => !string.IsNullOrEmpty(r.VistaExportBatch));
        TotalAuditPdfsAttached = allRecs.Count(r => UrlSafetyHelper.IsSafeAuditPdfPath(r.AuditPdfPath));
        TotalAuditPending = audPendingQa + audPendingAdmin + audHold;

        // 5. Error Log
        int errQa = allErrors.Count(e => !e.IsResolved && e.BallInCourt == "Materials / QA Admin");
        int errPm = allErrors.Count(e => !e.IsResolved && e.BallInCourt == "Project Manager");
        int errVendor = allErrors.Count(e => !e.IsResolved && e.BallInCourt == "Vendor");
        int errClient = allErrors.Count(e => !e.IsResolved && e.BallInCourt == "Client");
        int errResolved = allErrors.Count(e => e.IsResolved);
        int errQuarantined = allErrors.Count(e => !e.IsResolved && e.IsQuarantinedInInventory);
        TotalOpenErrors = allErrors.Count(e => !e.IsResolved);

        // 6. Inventory Log
        int invRec = allMaterials.Count(m => string.Equals(m.TransactionType, "Rec", StringComparison.OrdinalIgnoreCase) || string.Equals(m.TransactionType, "Transfer In", StringComparison.OrdinalIgnoreCase));
        int invStaged = allMaterials.Count(m => string.Equals(m.TransactionType, "Staged", StringComparison.OrdinalIgnoreCase));
        int invKitted = allMaterials.Count(m => string.Equals(m.TransactionType, "Kitted // Issued", StringComparison.OrdinalIgnoreCase));
        int invOutbound = allMaterials.Count(m => string.Equals(m.TransactionType, "Outbound", StringComparison.OrdinalIgnoreCase) && !m.IsOutboundCleared);
        int invQuar = allMaterials.Count(m => string.Equals(m.TransactionType, "Quarantine", StringComparison.OrdinalIgnoreCase));
        int invShipped = allMaterials.Count(m => string.Equals(m.TransactionType, "Shipped", StringComparison.OrdinalIgnoreCase));
        int invPressCount = allMaterials.Count(m => m.IsPressurized);
        TotalInventoryRecords = allMaterials.Count;

        // 7. Kitting Log
        int kitOpen = allKitting.Count(k => k.Status.StartsWith("Open", StringComparison.OrdinalIgnoreCase));
        int kitProg = allKitting.Count(k => k.Status.StartsWith("In Progress", StringComparison.OrdinalIgnoreCase));
        int kitReview = allKitting.Count(k => k.Status.StartsWith("Staged", StringComparison.OrdinalIgnoreCase));
        int kitReadyDriver = allKitting.Count(k => k.Status.Contains("Ready for Driver", StringComparison.OrdinalIgnoreCase));
        int kitComplete = allKitting.Count(k => k.Status.StartsWith("Complete", StringComparison.OrdinalIgnoreCase) || k.Status.StartsWith("Dispatched", StringComparison.OrdinalIgnoreCase));
        int kitConflicts = allKitting.Count(k => k.LineItems.Any(l => l.HasPickedConflict));
        TotalActivePickLists = kitOpen + kitProg + kitReview;

        // 8. Shipping Log
        int shipDraft = allBols.Count(b => string.Equals(b.Status, "Pick List", StringComparison.OrdinalIgnoreCase) || string.Equals(b.Status, "Draft", StringComparison.OrdinalIgnoreCase));
        int shipReady = allBols.Count(b => string.Equals(b.Status, "Ready for Driver", StringComparison.OrdinalIgnoreCase));
        int shipDispatched = allBols.Count(b => string.Equals(b.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase));
        int shipInterYard = allBols.Count(b => b.IsInterYardTransfer);
        TotalDispatchedBols = shipDispatched;

        ModuleCards = new List<ModuleReportCardDto>
        {
            new(
                Key: "ordering-dashboard",
                Title: "Ordering Dashboard",
                Subtitle: "Order Lifecycle & Client/Alstar Mix",
                ChartType: "donut",
                PageRoute: "/OrderingDashboard",
                DrillLabel: "Explore Ordering Dashboard",
                Icon: "bi-cart-plus-fill",
                AccentColor: "#2563eb",
                PrimaryStatLabel: "Active Orders",
                PrimaryStatValue: TotalActiveOrders.ToString(),
                SecondaryStatText: $"{ordCs} Client Supplied (CS) • {allOrders.Count - ordCs} Alstar (AS)",
                Slices: new List<ChartSliceDto>
                {
                    new("Requested", ordReq, "#f59e0b", "/OrderingDashboard?StageFilter=Requested"),
                    new("Quoting", ordQuote, "#0284c7", "/OrderingDashboard?StageFilter=Quoting"),
                    new("Ordered", ordOrdered, "#10b981", "/OrderingDashboard?StageFilter=Ordered"),
                    new("Partial Rec.", ordPartial, "#6366f1", "/OrderingDashboard?StageFilter=PartiallyReceived"),
                    new("Direct to Site", ordSite, "#8b5cf6", "/OrderingDashboard?StageFilter=DirectToSite")
                }),
            new(
                Key: "expected-receiving",
                Title: "Receiving Log (Expected Receiving)",
                Subtitle: "Schedule Window & Past-Due Exposures",
                ChartType: "bar",
                PageRoute: $"/OrderingLog?YardFilter={Uri.EscapeDataString(yardParam)}",
                DrillLabel: "Explore Expected Receiving",
                Icon: "bi-clock-history",
                AccentColor: "#0284c7",
                PrimaryStatLabel: "In Transit",
                PrimaryStatValue: activeExpected.Count.ToString(),
                SecondaryStatText: $"{expPastDue} Past Due • {expInterYard} Inter-Yard Transfers",
                Slices: new List<ChartSliceDto>
                {
                    new("3-Day Window", expWindow, "#0284c7", $"/OrderingLog?ViewMode=3day&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Past Due", expPastDue, "#dc2626", $"/OrderingLog?ViewMode=overdue&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Future ETA", expFuture, "#64748b", $"/OrderingLog?ViewMode=future&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Inter-Yard", expInterYard, "#7c3aed", $"/OrderingLog?YardFilter={Uri.EscapeDataString(yardParam)}")
                }),
            new(
                Key: "inspection-log",
                Title: "Inspection Log (Ready to be Received)",
                Subtitle: "Dock Unload -> Physical Count Funnel",
                ChartType: "bar",
                PageRoute: $"/ReceivingLog?YardFilter={Uri.EscapeDataString(yardParam)}",
                DrillLabel: "Explore Inspection Log",
                Icon: "bi-geo-alt-fill",
                AccentColor: "#059669",
                PrimaryStatLabel: "Total Trucks",
                PrimaryStatValue: allRecs.Count.ToString(),
                SecondaryStatText: $"{TotalReceivingQueue} Active Dock / Inspection Queue",
                Slices: new List<ChartSliceDto>
                {
                    new("Pending Verify", recPendVerify, "#f59e0b", $"/ReceivingLog?YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Pending Insp.", recLanded, "#0ea5e9", $"/ReceivingLog?YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Inspecting", recInspecting, "#2563eb", $"/ReceivingLog?YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Pending Admin", recPendAdmin, "#d97706", $"/ReceivingLog?YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Pending QA", recPendQa, "#8b5cf6", $"/ReceivingLog?YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Complete", recComplete, "#10b981", $"/ReceivingLog?YardFilter={Uri.EscapeDataString(yardParam)}")
                }),
            new(
                Key: "audit-log",
                Title: "Audit Log (QA & VISTA Handshake)",
                Subtitle: "Pressurized QA vs Admin Review & PDFs",
                ChartType: "donut",
                PageRoute: $"/AuditLog?YardFilter={Uri.EscapeDataString(yardParam)}",
                DrillLabel: "Explore Audit Log",
                Icon: "bi-shield-check",
                AccentColor: "#7c3aed",
                PrimaryStatLabel: "Pending Audit",
                PrimaryStatValue: TotalAuditPending.ToString(),
                SecondaryStatText: $"{TotalAuditPdfsAttached} PDF Packet(s) Attached • {audExported} Exported",
                Slices: new List<ChartSliceDto>
                {
                    new("Pending QA", audPendingQa, "#8b5cf6", $"/AuditLog?ActiveTab=pending-qa&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Pending Admin", audPendingAdmin, "#0284c7", $"/AuditLog?ActiveTab=pending-admin&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("QA Hold", audHold, "#dc2626", $"/AuditLog?ActiveTab=pending&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("VISTA Ready", audApproved, "#10b981", $"/AuditLog?ActiveTab=approved-vista&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Exported", audExported, "#64748b", $"/AuditLog?ActiveTab=exported&YardFilter={Uri.EscapeDataString(yardParam)}")
                }),
            new(
                Key: "error-log",
                Title: "Error Log (OS&D & Quarantine)",
                Subtitle: "Ball-in-Court Horizontal Accountability",
                ChartType: "donut",
                PageRoute: $"/ErrorLog?YardFilter={Uri.EscapeDataString(yardParam)}",
                DrillLabel: "Explore Error Log",
                Icon: "bi-exclamation-triangle-fill",
                AccentColor: "#dc2626",
                PrimaryStatLabel: "Open Issues",
                PrimaryStatValue: TotalOpenErrors.ToString(),
                SecondaryStatText: $"{errQuarantined} Held in Physical Quarantine",
                Slices: new List<ChartSliceDto>
                {
                    new("QA / Admin", errQa, "#6366f1", $"/ErrorLog?BallInCourtFilter=Materials+%2F+QA+Admin&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Project Mgr", errPm, "#f59e0b", $"/ErrorLog?BallInCourtFilter=Project+Manager&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Vendor", errVendor, "#8b5cf6", $"/ErrorLog?BallInCourtFilter=Vendor&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Client", errClient, "#0284c7", $"/ErrorLog?BallInCourtFilter=Client&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Resolved", errResolved, "#10b981", $"/ErrorLog?StatusFilter=resolved&YardFilter={Uri.EscapeDataString(yardParam)}")
                }),
            new(
                Key: "inventory-log",
                Title: "Inventory Log (Ledger & Stock Mix)",
                Subtitle: "Transactions & Pressurized Stock Share",
                ChartType: "bar",
                PageRoute: $"/InventoryLog?YardFilter={Uri.EscapeDataString(yardParam)}",
                DrillLabel: "Explore Inventory Log",
                Icon: "bi-boxes",
                AccentColor: "#0ea5e9",
                PrimaryStatLabel: "Ledger Rows",
                PrimaryStatValue: TotalInventoryRecords.ToString(),
                SecondaryStatText: $"{invPressCount} Pressurized Tagged Rows",
                Slices: new List<ChartSliceDto>
                {
                    new("Rec / Trans In", invRec, "#10b981", $"/InventoryLog?SelectedTab=rollup&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Staged", invStaged, "#f59e0b", $"/InventoryLog?SelectedTab=rollup&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Kitted/Issued", invKitted, "#0284c7", $"/InventoryLog?SelectedTab=ledger&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Outbound", invOutbound, "#6366f1", $"/InventoryLog?SelectedTab=outbound&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Quarantine", invQuar, "#dc2626", $"/InventoryLog?SelectedTab=quarantine&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Shipped", invShipped, "#64748b", $"/InventoryLog?SelectedTab=ledger&YardFilter={Uri.EscapeDataString(yardParam)}")
                }),
            new(
                Key: "kitting-log",
                Title: "Kitting Log (Picking & Exit Gate)",
                Subtitle: "Pick List Progress & Custody Transfers",
                ChartType: "donut",
                PageRoute: $"/KittingLog?YardFilter={Uri.EscapeDataString(yardParam)}",
                DrillLabel: "Explore Kitting Log",
                Icon: "bi-box-seam-fill",
                AccentColor: "#f59e0b",
                PrimaryStatLabel: "Active Pick Lists",
                PrimaryStatValue: TotalActivePickLists.ToString(),
                SecondaryStatText: $"{kitConflicts} Admin Revision Conflict(s)",
                Slices: new List<ChartSliceDto>
                {
                    new("Open", kitOpen, "#2563eb", $"/KittingLog?StatusFilter=Open&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("In Progress", kitProg, "#f59e0b", $"/KittingLog?StatusFilter=InProgress&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Admin Review", kitReview, "#0284c7", $"/KittingLog?StatusFilter=PendingReview&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Driver Ready", kitReadyDriver, "#7c3aed", $"/KittingLog?StatusFilter=ApprovedComplete&YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Complete", kitComplete, "#10b981", $"/KittingLog?StatusFilter=ApprovedComplete&YardFilter={Uri.EscapeDataString(yardParam)}")
                }),
            new(
                Key: "shipping-log",
                Title: "Shipping Log (BOLs & Dispatch)",
                Subtitle: "Outbound Dispatch & Inter-Yard Activity",
                ChartType: "bar",
                PageRoute: $"/Shipping?YardFilter={Uri.EscapeDataString(yardParam)}",
                DrillLabel: "Explore Shipping Log",
                Icon: "bi-truck",
                AccentColor: "#10b981",
                PrimaryStatLabel: "Total BOLs",
                PrimaryStatValue: allBols.Count.ToString(),
                SecondaryStatText: $"{shipInterYard} Inter-Yard Transfer BOL(s) • {TotalDispatchedBols} Dispatched",
                Slices: new List<ChartSliceDto>
                {
                    new("Pick List / Draft", shipDraft, "#f59e0b", $"/Shipping?YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Ready for Driver", shipReady, "#0284c7", $"/Shipping?YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Dispatched", shipDispatched, "#10b981", $"/Shipping?YardFilter={Uri.EscapeDataString(yardParam)}"),
                    new("Inter-Yard BOLs", shipInterYard, "#8b5cf6", $"/Shipping?YardFilter={Uri.EscapeDataString(yardParam)}")
                })
        };

        var visibleYards = IsDevAdmin && (string.IsNullOrWhiteSpace(YardFilter) || YardFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
            ? UserPersonaService.AllYards
            : new[] { IsDevAdmin ? (UserPersonaService.NormalizeYardName(YardFilter) ?? "Shep North") : (CurrentPersona.AssignedYard ?? "Shep North") };

        YardWorkloads = visibleYards.Select(y => new YardWorkloadDto(
            YardName: y,
            ExpectedCount: activeExpected.Count(o => string.Equals(UserPersonaService.NormalizeYardName(o.DestinationYard), y, StringComparison.OrdinalIgnoreCase)),
            InspectingCount: allRecs.Count(r => string.Equals(UserPersonaService.NormalizeYardName(r.YardName), y, StringComparison.OrdinalIgnoreCase) && !string.Equals(r.Status, "Complete", StringComparison.OrdinalIgnoreCase) && !string.Equals(r.Status, "Approved for VISTA", StringComparison.OrdinalIgnoreCase)),
            OpenErrorsCount: allErrors.Count(e => !e.IsResolved && string.Equals(UserPersonaService.NormalizeYardName(e.YardName), y, StringComparison.OrdinalIgnoreCase)),
            ActiveKittingCount: allKitting.Count(k => !k.Status.StartsWith("Complete", StringComparison.OrdinalIgnoreCase) && !k.Status.StartsWith("Dispatched", StringComparison.OrdinalIgnoreCase) && string.Equals(UserPersonaService.NormalizeYardName(k.OriginYard), y, StringComparison.OrdinalIgnoreCase)),
            ReadyBolsCount: allBols.Count(b => string.Equals(b.Status, "Ready for Driver", StringComparison.OrdinalIgnoreCase) && string.Equals(UserPersonaService.NormalizeYardName(b.OriginYard), y, StringComparison.OrdinalIgnoreCase))
        )).ToList();

        ModuleCardsJson = JsonSerializer.Serialize(ModuleCards, JsonOpts);
        YardWorkloadsJson = JsonSerializer.Serialize(YardWorkloads, JsonOpts);
    }

    private static string ExtractErrorJobNumber(InspectionError error)
    {
        if (!string.IsNullOrWhiteSpace(error.JobNumber)) return error.JobNumber;
        if (!string.IsNullOrWhiteSpace(error.JpKey) && error.JpKey.Length >= 7) return error.JpKey.Substring(0, 7);
        return error.JpKey;
    }
}
