using System.Text;
using System.Text.Json;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Pages;
using MaterialsAlstar.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace MaterialsAlstar.Tests;

public class OrderingDashboardAndDuplicateImportTests
{
    private sealed class StubWebHostEnvironment : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = Path.Combine(Path.GetTempPath(), "MaterialsAlstarTestRoot");
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "MaterialsAlstar";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public string EnvironmentName { get; set; } = "Development";
    }

    private sealed class NoOpTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object?> LoadTempData(HttpContext context) => new Dictionary<string, object?>();
        public void SaveTempData(HttpContext context, IDictionary<string, object?> values) { }
    }

    private sealed class StubUrlHelper : IUrlHelper
    {
        public StubUrlHelper(ActionContext actionContext) => ActionContext = actionContext;
        public ActionContext ActionContext { get; }
        public string? Action(UrlActionContext actionContext) => "/";
        public string? Content(string? contentPath) => contentPath;
        public bool IsLocalUrl(string? url) => true;
        public string? Link(string? routeName, object? values) => "/";
        public string? RouteUrl(UrlRouteContext routeContext) => "/";
    }

    private static void AttachHttpContext(IMvcTestPage page)
    {
        var httpContext = new DefaultHttpContext();
        var actionDescriptor = new PageActionDescriptor
        {
            RouteValues = new Dictionary<string, string?> { ["page"] = "/Test" }
        };
        var actionContext = new ActionContext(httpContext, new RouteData(), actionDescriptor, new ModelStateDictionary());
        page.PageContext = new PageContext(actionContext);
        page.TempData = new TempDataDictionary(httpContext, new NoOpTempDataProvider());
        page.Url = new StubUrlHelper(actionContext);
    }

    private static DbContextOptions<AppDbContext> NewDbOptions() =>
        new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase("OrdDashDupTests_" + Guid.NewGuid())
            .Options;

    [Fact]
    public async Task OrderingDashboard_CreateRequest_StaysOutOfExpectedReceiving_UntilScmReleases_ThenAcceptHydratesBom()
    {
        var options = NewDbOptions();
        await using var db = new AppDbContext(options);
        var env = new StubWebHostEnvironment();

        // 1. Upstream PM creates an Order Request with 2 BOM line items
        var pmPersona = new UserPersonaService("pm-lead");
        Assert.True(pmPersona.CurrentPersona.IsUpstreamRole);
        Assert.False(pmPersona.CanPerformFloorOps("Shep North"));
        Assert.False(pmPersona.CanManageScmOrders);

        var dashPm = new OrderingDashboardModel(db, pmPersona);
        AttachHttpContext(dashPm);

        var bomJson = JsonSerializer.Serialize(new[]
        {
            new OrderRequestedLineDto { LineNumber = "1", BomId = "BM-101", Description = "4\" STD A106B Pipe 20ft", Category = "Pipe", QuantityOrdered = 12, Unit = "FT" },
            new OrderRequestedLineDto { LineNumber = "2", BomId = "BM-102", Description = "4\" 150# WNRF Flange", Category = "Flanges & Fittings", QuantityOrdered = 4, Unit = "EA" }
        });

        await dashPm.OnPostCreateOrderAsync(
            jobNumber: "251078C",
            clientName: "CNRL",
            purchaserType: "AS",
            orderingYard: "SN",
            loadType: "Pipe & Valves",
            requestedBy: "Ryan Kallis (PM)",
            projectManager: "Ryan Kallis",
            orderStage: "Requested",
            quoteNumber: null,
            vendorName: null,
            poNumber: null,
            nextExpectedReceivingDate: null,
            expectedFulfillmentDate: new DateTime(2026, 10, 12),
            driveLink: null,
            isLongLead: false,
            notes: "Urgent spool material",
            lineItemsJson: bomJson);

        var created = await db.ExpectedOrders.SingleAsync();
        Assert.Equal("ORD-251078-AS-SN-0001", created.OrderId);
        Assert.Equal("Requested", created.OrderStage);
        Assert.Equal("Shep North", created.DestinationYard);

        // 2. Receiving Log (Expected Receiving) must NOT list Requested orders
        var snUnloader = new UserPersonaService("shep-north-unloader");
        var expReceiving = new OrderingLogModel(db, env, snUnloader)
        {
            ReferenceDateStr = "2026-10-05",
            ViewMode = "all"
        };
        AttachHttpContext(expReceiving);
        await expReceiving.OnGetAsync();
        Assert.Empty(expReceiving.Orders);

        // 3. PM cannot issue/release an SCM PO
        await dashPm.OnPostUpdateOrderAsync(
            created.Id, "CNRL", "Ryan Kallis", "SN", "Ordered",
            "Q-99", "Vallen", "0435", null, "Pipe & Valves",
            new DateTime(2026, 10, 6), new DateTime(2026, 10, 12),
            null, false, null, bomJson, releaseToExpectedReceiving: true);
        Assert.Equal("Requested", (await db.ExpectedOrders.FindAsync(created.Id))!.OrderStage);

        // 4. SCM Lead enters quote/vendor/PO + NextExpectedReceivingDate and releases to Expected Receiving
        var scmPersona = new UserPersonaService("scm-lead");
        Assert.True(scmPersona.CanManageScmOrders);
        var dashScm = new OrderingDashboardModel(db, scmPersona);
        AttachHttpContext(dashScm);

        await dashScm.OnPostUpdateOrderAsync(
            created.Id, "CNRL", "Ryan Kallis", "SN", "Ordered",
            "Q-2026-88", "Vallen Canada", "0435", null, "Pipe & Valves",
            new DateTime(2026, 10, 6), new DateTime(2026, 10, 12),
            "https://drive.example/po-0435", false, "Split delivery #1", bomJson, releaseToExpectedReceiving: true);

        var released = await db.ExpectedOrders.FindAsync(created.Id);
        Assert.NotNull(released);
        Assert.Equal("Ordered", released!.OrderStage);
        Assert.Equal("251078C0435", released.JpKey);
        Assert.Equal(new DateTime(2026, 10, 6), released.ExpectedDate);

        // 5. Expected Receiving now surfaces it in the 3-day window (2026-10-05 to 2026-10-08)
        expReceiving = new OrderingLogModel(db, env, snUnloader)
        {
            ReferenceDateStr = "2026-10-05",
            ViewMode = "3day"
        };
        AttachHttpContext(expReceiving);
        await expReceiving.OnGetAsync();
        Assert.Contains(expReceiving.Orders, o => o.Id == created.Id);

        // 6. Dock unloader accepts Shipment #1 -> Inspection Log entry + BOM lines auto-hydrated
        await expReceiving.OnPostAcceptShipmentAsync(
            expectedOrderId: created.Id,
            packingSlipNumber: "PS-4401",
            bolNumber: "BOL-TRUCK-1",
            palletCount: 1,
            crateCount: 0,
            boxCount: 1,
            selectedLoadType: "Pipe & Valves",
            stagingLocation: "1W Pad",
            shipmentPhoto: null,
            checkInNotes: "Partial drop 1");

        var recEntry = await db.ReceivingLogs.SingleAsync();
        Assert.Equal("ORD-251078-AS-SN-0001", recEntry.OrderId);
        Assert.StartsWith("INS-251078-AS-SN-", recEntry.InspectionId);
        var lines = await db.InspectionLines.Where(l => l.ReceivingLogEntryId == recEntry.Id).ToListAsync();
        Assert.Equal(2, lines.Count);
        Assert.Contains(lines, l => l.BomId == "BM-101" && l.QuantityOrdered == 12 && l.QuantityDue == 12);
        Assert.Contains(lines, l => l.BomId == "BM-102" && l.QuantityOrdered == 4 && l.QuantityDue == 4);
    }

    [Fact]
    public async Task OrderingDashboard_MultiShipmentPartialReceipt_ComputesRemainingDueQuantities()
    {
        var options = NewDbOptions();
        await using var db = new AppDbContext(options);
        var env = new StubWebHostEnvironment();

        var scm = new OrderingDashboardModel(db, new UserPersonaService("scm-lead"));
        AttachHttpContext(scm);

        var bomJson = JsonSerializer.Serialize(new[]
        {
            new OrderRequestedLineDto { LineNumber = "1", BomId = "BM-201", Description = "6\" SCH40 90 Deg Elbow", Category = "Flanges & Fittings", QuantityOrdered = 10, Unit = "EA" }
        });

        await scm.OnPostCreateOrderAsync(
            "251078C", "CNRL", "CS", "SS", "Fittings", "Jordan Mercer", "Ryan Kallis",
            "Ordered", "Q-50", "MRC Global", "0777",
            new DateTime(2026, 10, 6), new DateTime(2026, 10, 15),
            null, false, null, bomJson);

        var order = await db.ExpectedOrders.SingleAsync();
        Assert.Equal("ORD-251078-CS-SS-0001", order.OrderId);

        var unloader = new OrderingLogModel(db, env, new UserPersonaService("shep-south-unloader"));
        AttachHttpContext(unloader);

        // Shipment #1 arrives with 4 of 10 received
        await unloader.OnPostAcceptShipmentAsync(
            order.Id, "PS-S1", "", 1, 0, 0, "Fittings", "2W Pad", null, "First drop");
        var firstRec = await db.ReceivingLogs.SingleAsync();
        var line1 = await db.InspectionLines.SingleAsync(l => l.ReceivingLogEntryId == firstRec.Id);
        line1.QuantityReceivedThisShipment = 4;
        line1.QuantityDue = 6;
        await db.SaveChangesAsync();

        // Shipment #2 arrives on the exact same OrderId -> should prefill QtyDue = 10 - 4 = 6
        await unloader.OnPostAcceptShipmentAsync(
            order.Id, "PS-S2", "", 1, 0, 0, "Fittings", "2W Pad", null, "Balance drop");
        var secondRec = await db.ReceivingLogs.OrderBy(r => r.Id).LastAsync();
        var line2 = await db.InspectionLines.SingleAsync(l => l.ReceivingLogEntryId == secondRec.Id);
        Assert.Equal(10, line2.QuantityOrdered);
        Assert.Equal(4, line2.QuantityPreviouslyReceived);
        Assert.Equal(6, line2.QuantityDue);
    }

    [Fact]
    public async Task OrderingDashboard_DirectToSite_NeverEntersYardUnloaderQueue()
    {
        var options = NewDbOptions();
        await using var db = new AppDbContext(options);
        var env = new StubWebHostEnvironment();

        var scm = new OrderingDashboardModel(db, new UserPersonaService("scm-lead"));
        AttachHttpContext(scm);
        await scm.OnPostCreateOrderAsync(
            "251078C", "CNRL", "AS", "S", "Valves", "Jordan Mercer", "Ryan Kallis",
            "Ordered", "Q-SITE", "Emerson", "0888",
            new DateTime(2026, 10, 6), new DateTime(2026, 10, 10),
            null, false, "Ships directly to CNRL Horizon Site", null);

        var siteOrder = await db.ExpectedOrders.SingleAsync();
        Assert.Equal("ORD-251078-AS-S-0001", siteOrder.OrderId);
        Assert.Equal("Site", siteOrder.DestinationYard);

        // Verify OrderingDashboard Direct-to-Site tab lists it
        scm.Tab = "site";
        await scm.OnGetAsync();
        Assert.Single(scm.Orders);

        // Verify even Dev Admin sees 0 Direct-to-Site rows in Expected Receiving yard queues
        var receivingPage = new OrderingLogModel(db, env, new UserPersonaService("dev-admin"))
        {
            ReferenceDateStr = "2026-10-05",
            ViewMode = "all"
        };
        AttachHttpContext(receivingPage);
        await receivingPage.OnGetAsync();
        Assert.DoesNotContain(receivingPage.Orders, o => o.Id == siteOrder.Id);
    }

    [Fact]
    public async Task AppDbContext_LiveMode_SaveChangesHook_PersistsOrderingDashboardMutations()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "MaterialsAlstarLiveHook_" + Guid.NewGuid());
        Directory.CreateDirectory(tempDir);
        try
        {
            var modeService = new DatabaseModeService(tempDir, DatabaseMode.Live);
            var persistence = new LiveDatabasePersistenceService(modeService);

            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase("LiveHookDb_" + Guid.NewGuid())
                .Options;

            await using (var db = new AppDbContext(options))
            {
                db.OnSavedAsync = ctx => persistence.SaveFromLiveContextAsync(ctx);
                var dash = new OrderingDashboardModel(db, new UserPersonaService("scm-lead"), modeService);
                AttachHttpContext(dash);

                await dash.OnPostCreateOrderAsync(
                    "251078C", "CNRL", "AS", "L", "Pipe", "Jordan Mercer", "Ryan Kallis",
                    "Requested", null, "Wolseley", "0910",
                    null, new DateTime(2026, 10, 20), null, false, "Saved live", null);
            }

            Assert.True(File.Exists(persistence.SnapshotFilePath));

            // Simulate app restart into blank Live InMemory store -> LoadIntoLiveContext
            var restartOptions = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase("LiveHookRestart_" + Guid.NewGuid())
                .Options;
            await using var reloadedDb = new AppDbContext(restartOptions);
            persistence.LoadIntoLiveContext(reloadedDb);

            var persistedOrder = await reloadedDb.ExpectedOrders.SingleAsync();
            Assert.Equal("ORD-251078-AS-L-0001", persistedOrder.OrderId);
            Assert.Equal("Wolseley", persistedOrder.VendorName);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task SpreadsheetImportEngine_DuplicateDetection_FlagsExistingAndInFileDuplicates_AndAppliesResolutions()
    {
        var options = NewDbOptions();
        await using var db = new AppDbContext(options);

        // Seed an existing ExpectedOrder matching Job 251078C / PO 0435
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            OrderId = "ORD-251078-AS-SN-0001",
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Old Vendor Name",
            DestinationYard = "Shep North",
            OrderingYard = "SN",
            PurchaserType = "AS",
            LoadType = "Pipe"
        });
        await db.SaveChangesAsync();

        var cache = new MemoryCache(new MemoryCacheOptions());
        var catalog = new DatabaseSchemaCatalog();
        var engine = new SpreadsheetImportEngine(cache, catalog);

        var csv = new StringBuilder()
            .AppendLine("Job,PO,Vendor,Yard,LoadType")
            .AppendLine("251078C,0435,Updated Vendor Row 2,Shep North,Valves") // Row 2: matches existing DB record
            .AppendLine("251078C,0435,Duplicate In-File Row 3,Shep North,Fittings") // Row 3: duplicate within file + matches DB
            .AppendLine("251078C,0999,Fresh Vendor Row 4,Leduc,Pipe") // Row 4: new unique record
            .AppendLine("251078C,0999,Dup Fresh Row 5,Leduc,Pipe") // Row 5: within-file dup of Row 4
            .ToString();

        using var ms = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        var session = engine.ParseAndCreateSession("orders_upload.csv", ms);

        var request = new ImportExecutionRequest
        {
            SessionId = session.SessionId,
            HeaderRow1Based = 1,
            StartRow1Based = 2,
            EndRow1Based = 5,
            StartCol1Based = 1,
            EndCol1Based = 5,
            DefaultYard = "Shep North",
            Mappings = new List<ColumnMappingDto>
            {
                new() { SourceCol1Based = 1, Targets = new() { new() { TableKey = "ExpectedOrders", FieldName = "JobNumber" } } },
                new() { SourceCol1Based = 2, Targets = new() { new() { TableKey = "ExpectedOrders", FieldName = "PoNumber" } } },
                new() { SourceCol1Based = 3, Targets = new() { new() { TableKey = "ExpectedOrders", FieldName = "VendorName" } } },
                new() { SourceCol1Based = 4, Targets = new() { new() { TableKey = "ExpectedOrders", FieldName = "DestinationYard" } } },
                new() { SourceCol1Based = 5, Targets = new() { new() { TableKey = "ExpectedOrders", FieldName = "LoadType" } } }
            }
        };

        var dupCheck = await engine.CheckDuplicatesAsync(db, session.SessionId, request);
        Assert.True(dupCheck.Success);
        Assert.Equal(4, dupCheck.TotalCandidateRows);
        Assert.Equal(3, dupCheck.Duplicates.Count); // Row 2 (DB), Row 3 (DB), Row 5 (WithinFile of Row 4)
        Assert.Equal(1, dupCheck.CleanRowCount);    // Row 4

        var row2Dup = dupCheck.Duplicates.Single(d => d.SpreadsheetRow1Based == 2);
        Assert.Equal("ExistingDatabaseRecord", row2Dup.DuplicateKind);

        var row5Dup = dupCheck.Duplicates.Single(d => d.SpreadsheetRow1Based == 5);
        Assert.Equal("DuplicateWithinFile", row5Dup.DuplicateKind);
        Assert.Equal(4, row5Dup.ConflictingRow1Based);

        // Apply per-row review decisions:
        // Row 2 -> Overwrite existing DB record
        // Row 3 -> Skip
        // Row 5 -> AddAsNew
        request.DefaultDuplicateAction = "Skip";
        request.DuplicateResolutions[row2Dup.Key] = "Overwrite";
        request.DuplicateResolutions["ExpectedOrders:3"] = "Skip";
        request.DuplicateResolutions[row5Dup.Key] = "AddAsNew";

        var execResult = await engine.ExecuteImportAsync(db, session.SessionId, request, persistLiveSnapshot: false);
        Assert.True(execResult.Success);
        Assert.Equal(1, execResult.DuplicatesOverwritten);
        Assert.Equal(1, execResult.DuplicatesSkipped);
        Assert.Equal(1, execResult.DuplicatesAddedAsNew);

        var allOrders = await db.ExpectedOrders.OrderBy(o => o.Id).ToListAsync();
        // Seeded overwritten record (id=1) + Row 4 + Row 5 AddedAsNew = 3 total rows
        Assert.Equal(3, allOrders.Count);
        Assert.Equal("Updated Vendor Row 2", allOrders[0].VendorName);
        Assert.Equal("Valves", allOrders[0].LoadType);
        Assert.Contains(allOrders, o => o.PoNumber == "0999" && o.VendorName == "Fresh Vendor Row 4");
        Assert.Contains(allOrders, o => o.PoNumber == "0999" && o.VendorName == "Dup Fresh Row 5");
    }

    [Fact]
    public async Task OrderingDashboard_SupportsMultipleLoadTypes_SeparatePmAndNotes_AndOmitsLongLeadAndManualLines()
    {
        var options = NewDbOptions();
        await using var db = new AppDbContext(options);

        var scm = new OrderingDashboardModel(db, new UserPersonaService("scm-lead"));
        AttachHttpContext(scm);

        await scm.OnPostCreateOrderAsync(
            jobNumber: "251078C",
            clientName: "CNRL",
            purchaserType: "AS",
            orderingYard: "SN",
            loadType: "Pipe, Valves, Pipe",
            requestedBy: "Jordan Mercer",
            projectManager: "Ryan Kallis",
            orderStage: "Ordered",
            quoteNumber: "Q-701",
            vendorName: "Comco Pipe",
            poNumber: "0001",
            nextExpectedReceivingDate: new DateTime(2026, 10, 6),
            expectedFulfillmentDate: new DateTime(2026, 10, 12),
            driveLink: "https://drive.example/spec-701",
            isLongLead: true,
            notes: "Deliver to Gate 2");

        var created = await db.ExpectedOrders.SingleAsync();
        Assert.Equal("Pipe, Valves", created.LoadType);
        Assert.False(created.IsLongLead);
        Assert.Equal("Ryan Kallis", created.ProjectManager);
        Assert.Equal("Deliver to Gate 2", created.Notes);
        Assert.Equal("https://drive.example/spec-701", created.DriveLink);

        // Update with multiple loadTypes array + updated separate PM and Notes
        await scm.OnPostUpdateOrderAsync(
            id: created.Id,
            clientName: "CNRL",
            projectManager: "Alex Rivera",
            orderingYard: "SN",
            orderStage: "Ordered",
            quoteNumber: "Q-701",
            vendorName: "Comco Pipe",
            poNumber: "0001",
            packingSlipNumber: "PS-100",
            loadType: "Valves",
            nextExpectedReceivingDate: new DateTime(2026, 10, 6),
            expectedFulfillmentDate: new DateTime(2026, 10, 14),
            driveLink: "https://drive.example/spec-701-v2",
            isLongLead: true,
            notes: "Separate field note updated",
            lineItemsJson: null,
            releaseToExpectedReceiving: false,
            loadTypes: new[] { "Valves", "Flanges & Fittings" });

        var detailsJson = Assert.IsType<JsonResult>(await scm.OnGetOrderDetailsAsync(created.Id));
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(detailsJson.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        var orderObj = doc.RootElement.GetProperty("order");
        Assert.Equal("Valves, Flanges & Fittings", orderObj.GetProperty("loadType").GetString());
        Assert.Equal("Alex Rivera", orderObj.GetProperty("projectManager").GetString());
        Assert.Equal("Separate field note updated", orderObj.GetProperty("notes").GetString());

        // Filter Ordering Dashboard by a single constituent load type
        scm.LoadTypeFilter = "Flanges & Fittings";
        await scm.OnGetAsync();
        Assert.Single(scm.Orders);

        // Assert view cleanup contracts across OrderingDashboard & OrderingLog
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var ordDashView = File.ReadAllText(Path.Combine(repoRoot, "HUB.Modules.Materials", "Views", "OrderingDashboard", "Index.cshtml"));
        var ordLogView = File.ReadAllText(Path.Combine(repoRoot, "HUB.Modules.Materials", "Views", "OrderingLog", "Index.cshtml"));

        Assert.DoesNotContain("isLongLead", ordDashView, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("addOrderLineRow", ordDashView, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("createLinesBody", ordDashView, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("editLinesBody", ordDashView, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("id=\"editPmInput\"", ordDashView);
        Assert.Contains("id=\"editNotesInput\"", ordDashView);
        Assert.Contains("alstar-load-chip-group", ordDashView);
        Assert.DoesNotContain("Long Lead", ordLogView, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AcceptShipment_WithoutOrderLines_AutoPopulatesFromVistaBom_StrictlyByJobAndPo()
    {
        var options = NewDbOptions();
        await using var db = new AppDbContext(options);
        var env = new StubWebHostEnvironment();

        var orderJob251078 = new ExpectedOrder
        {
            OrderId = "ORD-251078-AS-SN-0001",
            JobNumber = "251078",
            OrderSuffix = "C",
            PoNumber = "0001",
            VendorName = "Comco Pipe and Supply Company",
            DestinationYard = "Shep North",
            OrderingYard = "SN",
            PurchaserType = "AS",
            ClientName = "CNRL",
            OrderStage = "Ordered",
            LoadType = "Pipe, Flanges & Fittings"
        };
        var orderJob260112 = new ExpectedOrder
        {
            OrderId = "ORD-260112-AS-SN-0001",
            JobNumber = "260112",
            OrderSuffix = "C",
            PoNumber = "0001",
            VendorName = "Different Vendor",
            DestinationYard = "Shep North",
            OrderingYard = "SN",
            PurchaserType = "AS",
            ClientName = "ConocoPhillips",
            OrderStage = "Ordered",
            LoadType = "Valves"
        };
        db.ExpectedOrders.AddRange(orderJob251078, orderJob260112);
        await db.SaveChangesAsync();

        var ordLog = new OrderingLogModel(db, env, new UserPersonaService("shep-north-unloader"));
        AttachHttpContext(ordLog);

        await ordLog.OnPostAcceptShipmentAsync(
            expectedOrderId: orderJob251078.Id,
            packingSlipNumber: "PS-251078-0001",
            bolNumber: "BOL-1",
            palletCount: 1,
            crateCount: 0,
            boxCount: 0,
            selectedLoadType: "Pipe, Flanges & Fittings",
            stagingLocation: "Walkway",
            shipmentPhoto: null,
            checkInNotes: "Auto-hydrated from VISTA");

        await ordLog.OnPostAcceptShipmentAsync(
            expectedOrderId: orderJob260112.Id,
            packingSlipNumber: "PS-260112-0001",
            bolNumber: "BOL-2",
            palletCount: 1,
            crateCount: 0,
            boxCount: 0,
            selectedLoadType: "Valves",
            stagingLocation: "Walkway",
            shipmentPhoto: null,
            checkInNotes: "Other job PO 0001");

        var rec251078 = await db.ReceivingLogs.SingleAsync(r => r.ExpectedOrderId == orderJob251078.Id);
        var rec260112 = await db.ReceivingLogs.SingleAsync(r => r.ExpectedOrderId == orderJob260112.Id);

        var lines251078 = await db.InspectionLines.Where(l => l.ReceivingLogEntryId == rec251078.Id).ToListAsync();
        var lines260112 = await db.InspectionLines.Where(l => l.ReceivingLogEntryId == rec260112.Id).ToListAsync();

        Assert.NotEmpty(lines251078);
        Assert.Contains(lines251078, l => l.BomId == "PIPE1640XH106");
        Assert.Empty(lines260112);
    }
}
