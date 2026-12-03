using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Pages;

public sealed record PipelinePageBlueprint(
    string NodeId,
    string StepBadge,
    string PageTitle,
    string Route,
    string Icon,
    string AccentColor,
    string UniqueIdSyntax,
    string UniqueIdExample,
    string[] TableKeys,
    string CardinalitySummary,
    string[] ImportantKeys,
    string[] InputReliances,
    string[] OutputFeeds,
    string[] Stakeholders,
    string ResponsibleOwner,
    string Purpose);

public class IndexModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly IUserPersonaService _personaService;

    public IndexModel(
        AppDbContext context,
        IUserPersonaService? personaService = null,
        DatabaseSchemaCatalog? schemaCatalog = null)
    {
        _context = context;
        _personaService = personaService ?? new UserPersonaService();
        SchemaCatalog = schemaCatalog ?? new DatabaseSchemaCatalog();
    }

    public DatabaseSchemaCatalog SchemaCatalog { get; }
    public IReadOnlyList<PipelinePageBlueprint> PageBlueprints { get; } = BuildBlueprints();

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => CurrentPersona.IsDevAdmin;
    public string? ActiveClient => _personaService.ActiveClient;
    public string? ActiveJob => _personaService.ActiveJob;

    public string ScopeSummary
    {
        get
        {
            string yardPart = IsDevAdmin ? "All 4 Yards" : $"{CurrentPersona.AssignedYard} Yard";
            string clientPart = string.IsNullOrWhiteSpace(ActiveClient) ? "All Clients" : ActiveClient;
            string jobPart = string.IsNullOrWhiteSpace(ActiveJob) ? "All Jobs" : ActiveJob;
            return $"{yardPart} • {clientPart} • {jobPart}";
        }
    }

    // Legacy / Compatibility Material Properties (scoped by Yard + Client + Job)
    public IList<MaterialItem> Materials { get; set; } = new List<MaterialItem>();
    public int TotalItems => Materials.Count;
    public decimal TotalQuantityReceived => Materials.Sum(m => m.QuantityReceived);
    public int UniqueJobsCount => Materials.Select(m => m.JobNumber).Distinct().Count();
    public int UniqueHeatNumbersCount => Materials.Select(m => m.HeatNumber).Where(h => !string.IsNullOrEmpty(h)).Distinct().Count();
    public int UniqueBinsCount => Materials.Select(m => m.BinLocation).Where(b => !string.IsNullOrEmpty(b)).Distinct().Count();
    public List<string> JobOptions => Materials.Select(m => m.JobNumber).Distinct().OrderBy(j => j).ToList();
    public List<string> BinOptions => Materials.Select(m => m.BinLocation).Where(b => !string.IsNullOrEmpty(b)).Distinct().OrderBy(b => b).ToList();
    public List<string> VendorOptions => Materials.Select(m => m.VendorName).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).ToList();
    public List<string> HeatOptions => Materials.Select(m => m.HeatNumber).Where(h => !string.IsNullOrEmpty(h)).Distinct().OrderBy(h => h).ToList();

    // Pipeline Node Live Scoped Counts
    // 0. Ordering Dashboard (Upstream SCM / PM / Drafting)
    public int OrderingDashboardRequestCount { get; set; }
    public int OrderingDashboardOrderedCount { get; set; }

    // 1. Ordering Log
    public int OrderingActiveCount { get; set; }
    public int OrderingPastDueCount { get; set; }
    public int OrderingInterYardCount { get; set; }

    // 2. Receiving Log
    public int ReceivingQueueCount { get; set; }
    public int ReceivingInspectingCount { get; set; }
    public int ReceivingPendingApprovalCount { get; set; }

    // 2b. Audit Log (QA & Materials Admin Handshake to VISTA)
    public int AuditPendingCount { get; set; }
    public int AuditPendingQaCount { get; set; }
    public int AuditPendingAdminCount { get; set; }
    public int AuditApprovedCount { get; set; }

    // 3. Error Log
    public int ErrorOpenCount { get; set; }
    public int ErrorQuarantinedCount { get; set; }

    // 4. Inventory Log
    public int InventoryUniqueBomCount { get; set; }
    public int InventoryShipmentCount { get; set; }
    public int InventoryStagedCount { get; set; }
    public int InventoryOutboundCount { get; set; }
    public int InventoryQuarantinedCount { get; set; }

    // 4b. Kitting Log (Outgoing Pick Lists)
    public int KittingQueueCount { get; set; }
    public int KittingOpenCount { get; set; }
    public int KittingInProgressCount { get; set; }
    public int KittingPendingApprovalCount { get; set; }

    // 5. Shipping Log (BOL)
    public int ShippingReadyCount { get; set; }
    public int ShippingDispatchedCount { get; set; }
    public int ShippingInterYardCount { get; set; }

    public async Task OnGetAsync()
    {
        // 0. Ordering Dashboard & 1. Ordering Log scoped counts
        var expectedOrders = await _context.ExpectedOrders.AsNoTracking().ToListAsync();
        var scopedOrders = expectedOrders
            .Where(o => !o.IsStructural &&
                        _personaService.CanAccessYard(o.DestinationYard) &&
                        _personaService.MatchesClientJobScope(o.ClientName, o.JobNumber))
            .ToList();

        OrderingDashboardRequestCount = scopedOrders.Count(o =>
            !o.IsInterYardTransfer &&
            (string.Equals(o.OrderStage, "Requested", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(o.OrderStage, "Quoting", StringComparison.OrdinalIgnoreCase)));

        OrderingDashboardOrderedCount = scopedOrders.Count(o =>
            !o.HasLandedInYard &&
            (string.IsNullOrWhiteSpace(o.OrderStage) ||
             string.Equals(o.OrderStage, "Ordered", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(o.OrderStage, "PartiallyReceived", StringComparison.OrdinalIgnoreCase)));

        var unlandedOrders = scopedOrders.Where(o =>
            !o.HasLandedInYard &&
            !string.Equals(o.OrderStage, "Requested", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(o.OrderStage, "Quoting", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(o.OrderStage, "Cancelled", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(o.OrderingYard, "S", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(o.DestinationYard, "Site", StringComparison.OrdinalIgnoreCase)).ToList();
        OrderingActiveCount = unlandedOrders.Count;
        OrderingPastDueCount = unlandedOrders.Count(o =>
            string.Equals(o.YardStatus, "Past Due", StringComparison.OrdinalIgnoreCase) ||
            (o.ExpectedDate.HasValue && o.ExpectedDate.Value.Date < new DateTime(2026, 10, 5) && !o.IsInterYardTransfer));
        OrderingInterYardCount = unlandedOrders.Count(o => o.IsInterYardTransfer);

        // 2. Receiving Log scoped counts
        var recLogs = await _context.ReceivingLogs.AsNoTracking().ToListAsync();
        var scopedRecLogs = recLogs
            .Where(r => _personaService.CanAccessYard(r.YardName) &&
                        _personaService.MatchesClientJobScope(r.ClientName, r.JobNumber))
            .ToList();

        var activeRecQueue = scopedRecLogs
            .Where(r => !string.Equals(r.Status, "Approved", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(r.Status, "Approved - Pending QA", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(r.Status, "Complete", StringComparison.OrdinalIgnoreCase))
            .ToList();
        ReceivingQueueCount = activeRecQueue.Count;
        ReceivingInspectingCount = activeRecQueue.Count(r =>
            string.Equals(r.Status, "In Inspection", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(r.Status, "Inspecting", StringComparison.OrdinalIgnoreCase));
        ReceivingPendingApprovalCount = activeRecQueue.Count(r => string.Equals(r.Status, "Pending Admin Approval", StringComparison.OrdinalIgnoreCase));

        // 2b. Audit Log scoped counts
        var auditSubmissions = scopedRecLogs
            .Where(r => string.Equals(r.Status, "Pending Audit", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(r.AuditStatus, "Pending Audit", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(r.AuditStatus, "Approved for VISTA", StringComparison.OrdinalIgnoreCase))
            .ToList();
        AuditPendingCount = auditSubmissions.Count(r => string.Equals(r.AuditStatus, "Pending Audit", StringComparison.OrdinalIgnoreCase));
        AuditPendingQaCount = auditSubmissions.Count(r => string.Equals(r.AuditStatus, "Pending Audit", StringComparison.OrdinalIgnoreCase) && r.HasPressurizedMaterial);
        AuditPendingAdminCount = auditSubmissions.Count(r => string.Equals(r.AuditStatus, "Pending Audit", StringComparison.OrdinalIgnoreCase) && !r.HasPressurizedMaterial);
        AuditApprovedCount = auditSubmissions.Count(r => string.Equals(r.AuditStatus, "Approved for VISTA", StringComparison.OrdinalIgnoreCase));

        // 3. Error Log scoped counts
        var errors = await _context.InspectionErrors.AsNoTracking().ToListAsync();
        var scopedErrors = errors
            .Where(e => _personaService.CanAccessError(e.YardName, e.OriginYard) &&
                        _personaService.MatchesClientJobScope(null, ExtractErrorJobNumber(e)))
            .ToList();

        ErrorOpenCount = scopedErrors.Count(e => !e.IsResolved);
        ErrorQuarantinedCount = scopedErrors.Count(e => !e.IsResolved && e.IsQuarantinedInInventory);

        // 4. Inventory Log scoped counts
        var allMaterials = await _context.Materials
            .AsNoTracking()
            .OrderBy(m => m.JobNumber)
            .ThenBy(m => m.PoNumber)
            .ThenBy(m => m.Id)
            .ToListAsync();

        Materials = allMaterials
            .Where(m => _personaService.CanAccessYard(m.YardName) &&
                        _personaService.MatchesClientJobScope(null, m.JobNumber))
            .ToList();

        InventoryUniqueBomCount = Materials
            .Select(m => (!string.IsNullOrWhiteSpace(m.BomId) && !m.BomId.Equals("N/A", StringComparison.OrdinalIgnoreCase))
                ? m.BomId.Trim()
                : (m.Description ?? string.Empty).Trim())
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        InventoryShipmentCount = Materials
            .Select(m => !string.IsNullOrWhiteSpace(m.FormNumber) ? m.FormNumber.Trim() : m.ReceiverId.Trim())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        InventoryStagedCount = Materials.Count(m => string.Equals(m.TransactionType, "Staged", StringComparison.OrdinalIgnoreCase));
        InventoryQuarantinedCount = Materials.Count(m => string.Equals(m.TransactionType, "Quarantine", StringComparison.OrdinalIgnoreCase));

        InventoryOutboundCount = allMaterials
            .Where(m => string.Equals(m.TransactionType, "Outbound", StringComparison.OrdinalIgnoreCase) && !m.IsOutboundCleared)
            .Where(m => (_personaService.CanAccessYard(m.OriginYard ?? m.YardName) ||
                         (!string.IsNullOrWhiteSpace(m.DestinationYard) && _personaService.CanAccessYard(m.DestinationYard))) &&
                        _personaService.MatchesClientJobScope(null, m.JobNumber))
            .Count();

        // 4b. Kitting Log scoped counts
        var kittingLogs = await _context.KittingLogs.AsNoTracking().ToListAsync();
        var scopedKitting = kittingLogs
            .Where(k => _personaService.CanAccessYard(k.OriginYard) &&
                        _personaService.MatchesClientJobScope(k.ClientName, k.JobNumber))
            .ToList();

        KittingOpenCount = scopedKitting.Count(k => string.Equals(k.Status, "Open - Pending Kitting", StringComparison.OrdinalIgnoreCase));
        KittingInProgressCount = scopedKitting.Count(k => string.Equals(k.Status, "In Progress - Kitting", StringComparison.OrdinalIgnoreCase));
        KittingPendingApprovalCount = scopedKitting.Count(k => string.Equals(k.Status, "Staged - Pending Admin Review", StringComparison.OrdinalIgnoreCase));
        KittingQueueCount = KittingOpenCount + KittingInProgressCount + KittingPendingApprovalCount;

        // 5. Shipping Log scoped counts
        var bols = await _context.BillsOfLading.AsNoTracking().ToListAsync();
        var scopedBols = bols
            .Where(b => (_personaService.CanAccessYard(b.OriginYard) ||
                         (b.IsInterYardTransfer && _personaService.CanAccessYard(b.DestinationYard))) &&
                        _personaService.MatchesClientJobScope(null, b.JobNumber))
            .ToList();

        ShippingReadyCount = scopedBols.Count(b => !string.Equals(b.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase));
        ShippingDispatchedCount = scopedBols.Count(b => string.Equals(b.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase));
        ShippingInterYardCount = scopedBols.Count(b => b.IsInterYardTransfer);
    }

    private static string ExtractErrorJobNumber(InspectionError error)
    {
        if (!string.IsNullOrWhiteSpace(error.JobNumber)) return error.JobNumber;
        if (!string.IsNullOrWhiteSpace(error.JpKey) && error.JpKey.Length >= 7) return error.JpKey.Substring(0, 7);
        return error.JpKey;
    }

    private static IReadOnlyList<PipelinePageBlueprint> BuildBlueprints() => new PipelinePageBlueprint[]
    {
        new(
            NodeId: "ext-ordering",
            StepBadge: "STEP 0 • UPSTREAM",
            PageTitle: "Ordering Dashboard",
            Route: "/OrderingDashboard",
            Icon: "bi-cart-plus-fill",
            AccentColor: "#2563eb",
            UniqueIdSyntax: "ORD-{Job6}-{AS|CS}-{YardCode}-{Seq4}",
            UniqueIdExample: "ORD-251078-AS-SN-0001",
            TableKeys: new[] { "ExpectedOrders" },
            CardinalitySummary: "1 ExpectedOrder -> 1:N ReceivingLogEntries (partial vendor trucks) -> N InspectionLines / MaterialItems / InspectionErrors",
            ImportantKeys: new[] { "Id (PK)", "OrderId (ORD-...)", "JobNumber + PoNumber (JpKey)", "OrderStage", "OrderingYard / DestinationYard", "EffectiveExpectedDate" },
            InputReliances: new[] { "PC / PM & Drafting order requisitions and BOM line lists", "SCM Quotes, Vendor selection, VISTA PO issuance", "Database Studio CSV/XML bulk PO imports" },
            OutputFeeds: new[] { "Receiving Log (Expected Receiving) once OrderStage = Ordered", "Pre-hydrated OrderLineItemsJson for Inspection Log" },
            Stakeholders: new[] { "SCM Buyers", "PC / PM", "Drafting / MMT", "Receiving Yards" },
            ResponsibleOwner: "SCM Lead (Requisition & PO Coordinator)",
            Purpose: "Captures upstream material requests from PC/PM/Drafting and manages SCM quotes, vendors, PO numbers, partial expected dates, and order fulfillment ETAs."
        ),
        new(
            NodeId: "mod-ordering",
            StepBadge: "STEP 1 • ARRIVAL QUEUE",
            PageTitle: "Receiving Log (Expected Receiving)",
            Route: "/OrderingLog",
            Icon: "bi-clock-history",
            AccentColor: "#0284c7",
            UniqueIdSyntax: "Inherits ORD-... (or BOL-... for Inter-Yard transfers)",
            UniqueIdExample: "ORD-251078-AS-SN-0001 / BOL-251078-SN-SS-0004",
            TableKeys: new[] { "ExpectedOrders" },
            CardinalitySummary: "Reads 1 ExpectedOrder and spawns 1..N ReceivingLogEntry dock check-ins (supports multi-truck partial receipts via RemainingBalance)",
            ImportantKeys: new[] { "ExpectedOrders.Id (FK Target)", "OrderId (ORD-...)", "SourceBolId (Inter-Yard FK)", "NextExpectedReceivingDate ?? ExpectedFulfillmentDate", "DestinationYard", "ReceivingStatus" },
            InputReliances: new[] { "Ordering Dashboard (OrderStage = Ordered)", "Shipping Log signed Inter-Yard BOLs (SourceBolId)", "Vendor packing slips & freight arrival notices" },
            OutputFeeds: new[] { "Inspection Log (Ready to be Received) upon Unloader truck check-in", "Auto-hydrated InspectionLineItems with remaining PO or BOL quantities" },
            Stakeholders: new[] { "Yard Unloaders", "Materials Yard Admins", "SCM Expediting" },
            ResponsibleOwner: "Materials Yard Admin & Dock Unloader Lead",
            Purpose: "Schedules and prioritizes upcoming trucks using 3-Day Window, Overdue, and Future queues driven by NextExpectedReceivingDate or ExpectedFulfillmentDate."
        ),
        new(
            NodeId: "mod-receiving",
            StepBadge: "STEP 2 • PHYSICAL INSPECTION",
            PageTitle: "Inspection Log (Ready to be Received)",
            Route: "/ReceivingLog",
            Icon: "bi-geo-alt-fill",
            AccentColor: "#059669",
            UniqueIdSyntax: "INS-{Job6}-{AS|CS|IY}-{YardCode}-{Seq4}",
            UniqueIdExample: "INS-251078-AS-SN-0001",
            TableKeys: new[] { "ReceivingLogs", "InspectionLines" },
            CardinalitySummary: "Many-to-1 -> ExpectedOrder (ExpectedOrderId); 1 ReceivingLogEntry -> N InspectionLineItems, N MaterialItems, N InspectionErrors",
            ImportantKeys: new[] { "ReceivingLogs.Id (PK)", "InspectionId (INS-...)", "ExpectedOrderId (FK)", "SourceBolId (FK)", "SourceBolLineItemId (FK)", "AuditPdfPath", "HasPressurizedMaterial" },
            InputReliances: new[] { "Expected Receiving truck check-ins & unscheduled blind arrivals", "Upstream OrderLineItemsJson, Inter-Yard BolLineItems, or VISTA BOM CSV" },
            OutputFeeds: new[] { "Immediate MaterialItem entries in Inventory Log (Pending QA if pressurized)", "Audit Log queue (AuditStatus = Pending Audit)", "Error Log tickets & Quarantine rows on OS&D lines", "Inter-Yard Outbound clearance (Outbound -> Transfer In)" },
            Stakeholders: new[] { "Yard Receivers", "Yard Unloaders", "Materials Yard Admins", "QA / MTR Lead" },
            ResponsibleOwner: "Yard Receiving Lead & Materials Yard Admin",
            Purpose: "Executes line-by-line physical counts, captures untruncated Heat #s and canonical 23-location storage bins, and injects stock into Inventory upon inspection submission."
        ),
        new(
            NodeId: "ext-review",
            StepBadge: "STEP 2B • QA / VISTA GATE",
            PageTitle: "Audit Log (QA & VISTA Handshake)",
            Route: "/AuditLog",
            Icon: "bi-shield-check",
            AccentColor: "#7c3aed",
            UniqueIdSyntax: "Audits INS-... headers & generates Batch ID VISTA-EXP-YYYYMMDD-HHmmss",
            UniqueIdExample: "INS-251078-AS-SN-0001 -> VISTA-EXP-20261202-093000",
            TableKeys: new[] { "ReceivingLogs" },
            CardinalitySummary: "1:1 Inspection Header governance + 1:N linked MaterialItems released from Pending QA -> Received & 1:N InspectionErrors",
            ImportantKeys: new[] { "ReceivingLogs.Id / InspectionId", "HasPressurizedMaterial", "AuditStatus", "VistaExportBatch", "AuditPdfPath (attached PDF)" },
            InputReliances: new[] { "Inspection Log submitted inspections (AuditStatus = Pending Audit)", "PressureClassificationService rules (Pipe/Flanges/Fittings/Valves vs Non-Press.)", "Uploaded Inspection / MTR PDF packets" },
            OutputFeeds: new[] { "Unlocks pressurized MaterialItems (IsQaApproved = true) for Kitting Log", "VISTA ERP batch export feed (VistaExportBatch)", "Error Log discrepancies + QA Hold status when MTRs fail" },
            Stakeholders: new[] { "QA / MTR Lead (Devon Miller)", "Materials Yard Admins", "Finance / VISTA ERP Team", "Drafting / SCM" },
            ResponsibleOwner: "QA / MTR Lead (Pressurized) & Materials Admin (Non-Pressurized)",
            Purpose: "Enforces packing-slip level pressure governance: QA Lead approves any shipment containing pressurized items for VISTA & kitting; Materials Admin approves non-pressurized receipts."
        ),
        new(
            NodeId: "mod-error",
            StepBadge: "STEP 3 • OS&D / QA HOLD",
            PageTitle: "Error Log (Discrepancies & Quarantine)",
            Route: "/ErrorLog",
            Icon: "bi-exclamation-triangle-fill",
            AccentColor: "#dc2626",
            UniqueIdSyntax: "ERR-{Job6}-{AS|CS|IY}-{YardCode}-{Seq4}",
            UniqueIdExample: "ERR-251078-AS-SN-0001",
            TableKeys: new[] { "InspectionErrors" },
            CardinalitySummary: "Many-to-1 -> ReceivingLogEntry (ReceivingLogEntryId) & ExpectedOrder (ExpectedOrderId); 1:1 <-> Quarantine MaterialItem (QuarantineMaterialItemId)",
            ImportantKeys: new[] { "InspectionErrors.Id (PK)", "ErrorId (ERR-...)", "ReceivingLogEntryId (FK)", "ExpectedOrderId (FK)", "QuarantineMaterialItemId (FK)", "BallInCourt" },
            InputReliances: new[] { "Inspection Log line-level shortages/damages/spec flags", "Audit Log MTR / QA discrepancies", "Manual discrepancy filings" },
            OutputFeeds: new[] { "Horizontal Ball-in-Court escalation (QA/Admin <-> PM <-> Vendor <-> Client)", "Inventory Log Quarantine release (Quarantine -> Rec) or terminal disposal (RMA/Scrap)" },
            Stakeholders: new[] { "Materials / QA Admin", "QA Lead", "Project Managers", "SCM / Vendors", "Client Concessions" },
            ResponsibleOwner: "Materials / QA Admin & Assigned Ball-in-Court Lead",
            Purpose: "Tracks physical Quarantine inventory and bi-directional accountability across internal QA, PM, Vendor, and Client stakeholders until material is released or retired."
        ),
        new(
            NodeId: "mod-inventory",
            StepBadge: "STEP 4 • LEDGER & CART",
            PageTitle: "Inventory Log (Stock Ledger & Pick Cart)",
            Route: "/InventoryLog",
            Icon: "bi-boxes",
            AccentColor: "#0ea5e9",
            UniqueIdSyntax: "INV-{Job6}-{AS|CS|IY}-{YardCode}-{Seq4}",
            UniqueIdExample: "INV-251078-AS-SN-0001",
            TableKeys: new[] { "Materials" },
            CardinalitySummary: "Many-to-1 -> ExpectedOrder (ExpectedOrderId), ReceivingLogEntry (ReceivingLogEntryId), InspectionLine (InspectionLineItemId); 1 Stock -> N Staged/Kitted/Outbound/Shipped children (SourceMaterialItemId)",
            ImportantKeys: new[] { "Materials.Id (PK)", "InventoryId (INV-...)", "ExpectedOrderId / ReceivingLogEntryId / SourceMaterialItemId (FKs)", "YardName + JobNumber + BomId", "IsPressurized / IsQaApproved", "TransactionType" },
            InputReliances: new[] { "Inspection Log receipts (Rec / Transfer In)", "Audit Log QA releases & Error Log Quarantine releases", "Admin client pre-approval Pressure Override toggles" },
            OutputFeeds: new[] { "Single-job Amazon Pick List Cart -> Kitting Log & Shipping Log", "Live AvailableOnHand conservation-of-mass math", "ABSA / B31.3 Heat # traceability chain (/api/traceability)" },
            Stakeholders: new[] { "Yard Kitters", "Materials Yard Admins", "Receivers", "Drafting / Shop Leads" },
            ResponsibleOwner: "Materials Yard Admin (Ledger & Overrides) & Kitting Team",
            Purpose: "Maintains yard- and job-isolated inventory movements across all bins and heats, enforcing QA pressure gates before kitters can allocate stock onto pick lists."
        ),
        new(
            NodeId: "mod-kitting",
            StepBadge: "STEP 5 • PICKING & CUSTODY",
            PageTitle: "Kitting Log (Live Picking & Exit Gate)",
            Route: "/KittingLog",
            Icon: "bi-box-seam-fill",
            AccentColor: "#f59e0b",
            UniqueIdSyntax: "Shares BOL-{Job6}-{OriginYardCode}-{DestCode}-{Seq4}",
            UniqueIdExample: "BOL-251078-SN-S-0001",
            TableKeys: new[] { "KittingLogs", "KittingLines" },
            CardinalitySummary: "1:1 synced <-> BillOfLading (BillOfLadingId); 1 KittingLogEntry -> N KittingLineItems -> BolLineItemId & SourceMaterialItemId",
            ImportantKeys: new[] { "KittingLogs.Id (PK)", "BillOfLadingId (1:1 FK)", "BolNumber", "KittingLineItem.BolLineItemId (FK)", "SourceMaterialItemId (FK)", "RevisionVersion" },
            InputReliances: new[] { "Inventory Log Pick List Cart submissions", "Shipping Log Pick List Manager edits (RevisionVersion conflict detection)" },
            OutputFeeds: new[] { "Live Staged MaterialItem sync in Inventory Log", "Shop Dept custody release (Kitted // Issued) OR Ready-for-Driver BOL queue" },
            Stakeholders: new[] { "Yard Kitters", "Materials Yard Admins", "Assembly / Fab / Hydro / Paint Leads" },
            ResponsibleOwner: "Lead Kitter (Picking) & Materials Yard Admin (Custody Exit)",
            Purpose: "Provides the shop-floor picking workbench for selecting heats, packing containers (Cart/Pallet/Crate/Box), staging bins, and enforcing Admin custody-exit sign-off."
        ),
        new(
            NodeId: "mod-shipping",
            StepBadge: "STEP 6 • DISPATCH & LOOP",
            PageTitle: "Shipping Log (Pick Lists & BOLs)",
            Route: "/Shipping",
            Icon: "bi-truck",
            AccentColor: "#10b981",
            UniqueIdSyntax: "BOL-{Job6}-{OriginYardCode}-{DestCode}-{Seq4}",
            UniqueIdExample: "BOL-251078-SN-SS-0004",
            TableKeys: new[] { "BillsOfLading", "BolLineItems" },
            CardinalitySummary: "1:1 synced <-> KittingLogEntry (KittingLogEntryId); 1 BillOfLading -> N BolLineItems; Inter-Yard BOL spawns 1:N ExpectedOrders & Outbound MaterialItems (SourceBolId)",
            ImportantKeys: new[] { "BillsOfLading.Id (PK)", "BolNumber (Unique)", "KittingLogEntryId (FK)", "SourceMaterialItemId (FK)", "OriginYard -> DestinationYard", "DriverSignedAt" },
            InputReliances: new[] { "Kitting Log Approved - Ready for Driver pick lists", "Inventory Log Pick Cart & Drafting Priority / Control # lists" },
            OutputFeeds: new[] { "Driver signature moves Staged -> Shipped (External Client) or Staged -> Outbound", "Inter-Yard Transfer Closed Loop creates incoming ExpectedOrder (SourceBolId)" },
            Stakeholders: new[] { "Materials Yard Admins", "Fleet / Third-Party Drivers", "Destination Yard Receivers", "Client Site Coordinators" },
            ResponsibleOwner: "Materials Yard Admin & Shipping Dispatcher",
            Purpose: "Manages pick list manifests, captures gatehouse digital driver signatures, deducts dispatched inventory, and closes inter-yard transfer loops."
        ),
        new(
            NodeId: "mod-reporting",
            StepBadge: "LANDING PAGE • ANALYTICS HUB",
            PageTitle: "Reporting Dashboard",
            Route: "/ReportingDashboard",
            Icon: "bi-bar-chart-line-fill",
            AccentColor: "#f59e0b",
            UniqueIdSyntax: "Cross-Log Executive Aggregation (Scoped by Client -> Job -> Yard)",
            UniqueIdExample: "KPI & Canvas Charts -> Drill-Down to Any Module",
            TableKeys: Array.Empty<string>(),
            CardinalitySummary: "Reads all 9 relational tables side-by-side by Yard, Job, Pressure State, Audit Batch, Ball-in-Court, and Dispatch Stage",
            ImportantKeys: new[] { "YardName / OriginYard / DestinationYard", "ClientName + JobNumber", "AuditStatus", "BallInCourt", "TransactionType" },
            InputReliances: new[] { "Live counts & breakdowns across Ordering, Receiving, Inspection, Audit, Error, Inventory, Kitting, and Shipping logs" },
            OutputFeeds: new[] { "1-click drill-down links into each underlying operational page pre-filtered to selected yard/job scope" },
            Stakeholders: new[] { "Operations Managers", "Project Managers", "QA Lead", "SCM Lead", "Materials Yard Admins" },
            ResponsibleOwner: "Operations Management & Yard Admins",
            Purpose: "Serves as the initial operational landing page with interactive module charts, 4-yard workload comparisons, and high-level KPIs for at-a-glance floor visibility."
        ),
        new(
            NodeId: "mod-dbstudio",
            StepBadge: "DEV STUDIO & IMPORTS",
            PageTitle: "Database Studio",
            Route: "/DeveloperDatabase",
            Icon: "bi-database-fill-gear",
            AccentColor: "#64748b",
            UniqueIdSyntax: "Switches Test Mock DB <-> Blank Live DB + CSV/XML Cell Mapper",
            UniqueIdExample: "MaterialsAlstarDb_Live (App_Data/live_database.json)",
            TableKeys: new[] { "ExpectedOrders", "Materials" },
            CardinalitySummary: "Manages both EF Core In-Memory stores, duplicate detection during import, and Schema Catalog hover metadata",
            ImportantKeys: new[] { "ActiveStoreName (Live vs Test)", "CsvCellMapper 1:1 / 1:N Bindings", "Duplicate Key Guardrails" },
            InputReliances: new[] { "CSV / XML exports from VISTA, MMT, or SCM ordering spreadsheets", "DatabaseSchemaCatalog table & field definitions" },
            OutputFeeds: new[] { "Populates any of the 9 live relational tables with auto-generated ORD-/INS-/ERR-/INV-/BOL- IDs" },
            Stakeholders: new[] { "Developers", "SCM Data Onboarding", "QA / Materials Leads" },
            ResponsibleOwner: "Dev Admin & System Maintainers",
            Purpose: "Enables switching between seeded mock data and a persistent blank Live database, inspecting spreadsheet bounds/headers, flagging duplicates, and importing clean records."
        )
    };
}
