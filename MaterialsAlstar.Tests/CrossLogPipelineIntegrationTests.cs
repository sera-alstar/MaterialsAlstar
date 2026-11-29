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
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace MaterialsAlstar.Tests;

public class CrossLogPipelineIntegrationTests
{
    private class StubWebHostEnvironment : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = Path.Combine(Path.GetTempPath(), "MaterialsAlstarTestRoot");
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "MaterialsAlstar";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public string EnvironmentName { get; set; } = "Development";
    }

    private class NoOpTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object?> LoadTempData(HttpContext context) => new Dictionary<string, object?>();
        public void SaveTempData(HttpContext context, IDictionary<string, object?> values) { }
    }

    private class StubUrlHelper : IUrlHelper
    {
        public StubUrlHelper(ActionContext actionContext) => ActionContext = actionContext;
        public ActionContext ActionContext { get; }
        public string? Action(UrlActionContext actionContext) => "/";
        public string? Content(string? contentPath) => contentPath;
        public bool IsLocalUrl(string? url) => true;
        public string? Link(string? routeName, object? values) => "/";
        public string? RouteUrl(UrlRouteContext routeContext) => "/";
    }

    private static void AttachHttpContext(PageModel page)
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

    [Fact]
    public async Task EndToEnd_Ordering_To_Receiving_To_Error_To_Inventory_To_Shipping()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"E2EPipeline_{Guid.NewGuid()}")
            .Options;

        await using var db = new AppDbContext(options);
        var env = new StubWebHostEnvironment();

        // Seed 1 expected vendor order headed to Shep North
        var expected = new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Comco Pipe & Supply Company",
            LoadType = "Valves",
            DestinationYard = "Shep North",
            ExpectedDate = new DateTime(2026, 10, 5),
            YardStatus = "In Transit",
            ReceivingStatus = "Not Received",
            ClientName = "CNRL"
        };
        db.ExpectedOrders.Add(expected);
        await db.SaveChangesAsync();

        // 1. ORDERING LOG -> Accept Shipment into Receiving Log
        var orderingPage = new OrderingLogModel(db, env);
        AttachHttpContext(orderingPage);

        await orderingPage.OnPostAcceptShipmentAsync(
            expectedOrderId: expected.Id,
            packingSlipNumber: "PS-INT-0435",
            bolNumber: "BOL-INT-0435",
            palletCount: 1,
            crateCount: 0,
            boxCount: 1,
            selectedLoadType: "Valves",
            stagingLocation: "Bay 1 - Receiving Floor",
            shipmentPhoto: null,
            checkInNotes: "Integration check-in");

        var recEntry = await db.ReceivingLogs.SingleAsync(r => r.ExpectedOrderId == expected.Id);
        Assert.Equal("251078C0435", recEntry.JpKey);
        Assert.Equal("Shep North", recEntry.YardName);
        Assert.Equal("Landed - Pending Inspection", recEntry.Status);

        // 2. RECEIVING LOG -> Submit Inspection with 1 clean line & 1 flagged line -> Error Log
        var receivingPage = new ReceivingLogModel(db, env);
        AttachHttpContext(receivingPage);

        await receivingPage.OnPostSubmitInspectionAsync(new ReceivingLogModel.InspectionSubmitRequest
        {
            EntryId = recEntry.Id,
            ReceiverName = "Brandon",
            InspectionNotes = "Line 2 failed visual/chem verification",
            Lines =
            {
                new ReceivingLogModel.InspectionLineDto
                {
                    PoLineNumber = "1.00",
                    BomId = "VLV-INT-100",
                    ItemDescription = "2\" Gate Valve 150# RF",
                    QuantityOrdered = 10,
                    QuantityDue = 10,
                    QuantityReceivedThisShipment = 10,
                    UnitOfMeasure = "EA",
                    IsDescriptionMatched = true,
                    HeatNumber = "HT-OK-100",
                    StorageLocation = "Bay 1",
                    HasError = false
                },
                new ReceivingLogModel.InspectionLineDto
                {
                    PoLineNumber = "2.00",
                    BomId = "VLV-INT-100",
                    ItemDescription = "2\" Gate Valve 150# RF",
                    QuantityOrdered = 2,
                    QuantityDue = 2,
                    QuantityReceivedThisShipment = 2,
                    UnitOfMeasure = "EA",
                    IsDescriptionMatched = true,
                    HeatNumber = "HT-ERR-200",
                    StorageLocation = "Quarantine",
                    Notes = "Damaged body casting",
                    HasError = true
                }
            }
        });

        var createdError = await db.InspectionErrors.SingleAsync(e => e.ReceivingLogEntryId == recEntry.Id);
        Assert.Equal("HT-ERR-200", createdError.HeatNumber);
        Assert.Equal("Materials / QA Admin", createdError.BallInCourt);

        // 3. RECEIVING LOG -> Approve Inspection -> Posts clean Rec + Quarantine Inventory without duplicate
        await receivingPage.OnPostApproveInspectionAsync(recEntry.Id, "Approved clean line; flagged line to quarantine");

        var cleanMat = await db.Materials.SingleAsync(m => m.TransactionType == "Rec" && m.BomId == "VLV-INT-100");
        var quarMat = await db.Materials.SingleAsync(m => m.TransactionType == "Quarantine" && m.BomId == "VLV-INT-100");
        Assert.Equal(10, cleanMat.QuantityReceived);
        Assert.Equal(2, quarMat.QuantityReceived);
        Assert.Equal(createdError.Id, quarMat.LinkedErrorId);
        Assert.True(createdError.IsQuarantinedInInventory);

        // 4. ERROR LOG -> Horizontal Routing (PM -> Vendor -> PM) -> Resolve ("Approved for Use") -> Releases Quarantine to Rec
        var errorService = new ErrorLogService(db);
        var errorPage = new ErrorLogModel(db, errorService);
        AttachHttpContext(errorPage);

        await errorPage.OnPostRouteErrorAsync(createdError.Id, "Project Manager", "QA Admin", "Needs PM review");
        await errorPage.OnPostRouteErrorAsync(createdError.Id, "Vendor", "Project Manager", "Vendor reviewing casting report");
        await errorPage.OnPostRouteErrorAsync(createdError.Id, "Project Manager", "Vendor", "Casting NDE passed");
        Assert.Equal("Project Manager", createdError.BallInCourt);

        await errorPage.OnPostResolveErrorAsync(
            errorId: createdError.Id,
            resolutionAction: "Approved for Use",
            resolutionNotes: "Released after PM/NDE signoff",
            resolvedBy: "Aaron Victoria",
            markQcChecked: true,
            qcNotes: "NDE verified",
            markScmSubmitted: false,
            scmSubmittedAt: null,
            scmNotes: null,
            releaseBin: "Bay 1");

        Assert.Equal("Resolved", createdError.BallInCourt);
        Assert.Equal("Rec", quarMat.TransactionType);
        Assert.Equal("Released from Quarantine", quarMat.Status);
        Assert.Equal("Bay 1", quarMat.BinLocation);

        // 5. INVENTORY LOG -> Rolled-Up Net Qty = 12, Multi-Select Create Outgoing External Client BOL for 5 EA -> Staged in Walkway (Net Available = 7)
        var inventoryPage = new InventoryLogModel(db) { SelectedTab = "rollup" };
        AttachHttpContext(inventoryPage);
        await inventoryPage.OnGetAsync();

        var rolledUp = inventoryPage.RolledUpItems.Single(r => r.BomId == "VLV-INT-100");
        Assert.Equal(12m, rolledUp.AvailableOnHand);
        Assert.Equal(0m, rolledUp.QuarantinedQty);

        var bolSelection = JsonSerializer.Serialize(new[]
        {
            new { ItemId = cleanMat.Id, Quantity = 5m, Location = "Pallet 1", Notes = "Integration BOL Line" }
        });
        await inventoryPage.OnPostCreateBolFromSelectionAsync(
            selectedItemsJson: bolSelection,
            itemIds: null,
            quantities: null,
            locations: null,
            jobNumber: "251078C",
            shipTo: "Cenovus",
            kitter: "Aaron Victoria",
            type: "Shiploose",
            notes: "E2E external client shipment");

        var createdBol = await db.BillsOfLading.Include(b => b.LineItems).OrderByDescending(b => b.Id).FirstAsync();
        Assert.Equal("Ready for Driver", createdBol.Status);
        Assert.True(createdBol.InventoryStaged);
        Assert.False(createdBol.InventoryDeducted); // Not deducted to Shipped until Driver signs
        Assert.Single(createdBol.LineItems);
        Assert.Equal(5m, createdBol.LineItems[0].Quantity);

        await inventoryPage.OnGetAsync();
        var afterStage = inventoryPage.RolledUpItems.Single(r => r.BomId == "VLV-INT-100");
        Assert.Equal(7m, afterStage.AvailableOnHand);
        Assert.Equal(5m, afterStage.StagedQty);

        // 6. SHIPPING LOG -> Driver Digital Signature & Dispatch transitions Staged -> Shipped permanently without double-deducting
        var shippingPage = new ShippingModel(db);
        AttachHttpContext(shippingPage);

        await shippingPage.OnPostSignAndDispatchAsync(
            id: createdBol.Id,
            bolNumber: createdBol.BolNumber,
            driverName: "Mike Driver",
            carrierName: "Alstar Fleet",
            truckNumber: "TRK-204",
            shipperSignedBy: "Aaron Victoria",
            signatureDataUrl: "data:image/png;base64,iVBORw0KGgo=",
            receiverName: "Site Receiver");

        var dispatchedBol = await db.BillsOfLading.FindAsync(createdBol.Id);
        Assert.NotNull(dispatchedBol);
        Assert.Equal("Signed & Dispatched", dispatchedBol!.Status);
        Assert.True(dispatchedBol.InventoryDeducted);
        Assert.NotNull(dispatchedBol.DriverSignedAt);

        // Verify Staged row converted cleanly to Shipped (0 Staged, 1 Shipped of 5 EA -> 7 Net remaining)
        Assert.Equal(0, await db.Materials.CountAsync(m => m.LinkedBolId == createdBol.Id && m.TransactionType == "Staged"));
        Assert.Equal(1, await db.Materials.CountAsync(m => m.LinkedBolId == createdBol.Id && m.TransactionType == "Shipped"));
        await inventoryPage.OnGetAsync();
        var afterDispatch = inventoryPage.RolledUpItems.Single(r => r.BomId == "VLV-INT-100");
        Assert.Equal(7m, afterDispatch.AvailableOnHand);
        Assert.Equal(0m, afterDispatch.StagedQty);
    }

    [Fact]
    public async Task EndToEnd_InterYard_ClosedLoop_ShepNorth_To_ShepSouth_With_Personas_And_Kitting()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"MultiYardLoop_{Guid.NewGuid()}")
            .Options;

        await using var db = new AppDbContext(options);
        var env = new StubWebHostEnvironment();

        var devAdmin = new UserPersonaService("dev-admin");
        var shepNorth = new UserPersonaService("shep-north");
        var shepSouth = new UserPersonaService("shep-south");
        var fulton = new UserPersonaService("fulton");
        var leduc = new UserPersonaService("leduc");

        // 1. SUPPLY CHAIN: Seed identical bin names ("1A11", "Pipeyard") across separate yards
        var northStock = new MaterialItem
        {
            JobNumber = "251078C",
            PoNumber = "251078C0435",
            VendorName = "Comco Pipe & Supply",
            Description = "2\" 150# RF Weld Neck Flange A350-LF2",
            BomId = "FLG2-LOOP-350",
            QuantityShipped = 20,
            QuantityReceived = 20,
            Unit = "EA",
            HeatNumber = "HT-LOOP-88",
            BinLocation = "1A11",
            YardName = "Shep North",
            TransactionType = "Rec",
            Status = "Received",
            Category = "Flange"
        };
        var fultonStock = new MaterialItem
        {
            JobNumber = "251078C",
            PoNumber = "251078C0500",
            VendorName = "Comco Pipe & Supply",
            Description = "2\" 150# RF Weld Neck Flange A350-LF2",
            BomId = "FLG2-LOOP-350",
            QuantityShipped = 15,
            QuantityReceived = 15,
            Unit = "EA",
            HeatNumber = "HT-FULTON-11",
            BinLocation = "1A11",
            YardName = "Fulton",
            TransactionType = "Rec",
            Status = "Received",
            Category = "Flange"
        };
        var leducStock = new MaterialItem
        {
            JobNumber = "251078C",
            PoNumber = "251078C0600",
            VendorName = "CFP Industries",
            Description = "2\" Std Pipe A333-Gr.6",
            BomId = "PIPE2-LOOP-333",
            QuantityShipped = 12,
            QuantityReceived = 12,
            Unit = "EA",
            HeatNumber = "HT-LEDUC-77",
            BinLocation = "Pipeyard",
            YardName = "Leduc",
            TransactionType = "Rec",
            Status = "Received",
            Category = "Pipe"
        };
        db.Materials.AddRange(northStock, fultonStock, leducStock);
        await db.SaveChangesAsync();

        // 2. KITTER / DRAFTING: Kit 4 pcs to Fabrication on Spool Control # 10101A / Priority 101 at Shep North
        var northInvPage = new InventoryLogModel(db, shepNorth) { SelectedTab = "rollup" };
        AttachHttpContext(northInvPage);

        await northInvPage.OnPostLogKittingAsync(
            sourceMaterialItemId: northStock.Id,
            quantity: 4,
            kittingType: "Fabrication",
            controlNumber: "10101A",
            priority: "101",
            kitter: "Marcus Vance",
            heatNumber: "HT-LOOP-88",
            notes: "Fabrication kitting exit for Spool 10101A");

        await northInvPage.OnGetAsync();
        Assert.Single(northInvPage.RolledUpItems); // Only sees Shep North, NOT Fulton/Leduc
        Assert.Equal(16m, northInvPage.RolledUpItems[0].AvailableOnHand);

        // 3. SHIPPER (Shep North): Multi-select 6 pcs to create Inter-Yard BOL (Shep North -> Shep South)
        // Must STAGE in Shep North Walkway and NOT signal Shep South Ordering Log yet!
        var selectionJson = JsonSerializer.Serialize(new[]
        {
            new { ItemId = northStock.Id, Quantity = 6m, Location = "Pallet 1", Notes = "Transfer to Shep South" }
        });
        await northInvPage.OnPostCreateBolFromSelectionAsync(
            selectedItemsJson: selectionJson,
            jobNumber: "251078C",
            shipTo: null,
            kitter: "Marcus Vance",
            type: "Shiploose",
            notes: "Inter-yard shuttle Shep North -> Shep South",
            itemIds: null,
            quantities: null,
            locations: null,
            destinationYard: "Shep South",
            stagingLocation: "Walkway");

        var bol = await db.BillsOfLading.Include(b => b.LineItems).SingleAsync();
        Assert.Equal("Shep North", bol.OriginYard);
        Assert.Equal("Shep South", bol.DestinationYard);
        Assert.True(bol.IsInterYardTransfer);
        Assert.True(bol.InventoryStaged);
        Assert.False(bol.InventoryDeducted);

        var stagedRow = await db.Materials.SingleAsync(m => m.LinkedBolId == bol.Id && m.TransactionType == "Staged");
        Assert.Equal("Shep North", stagedRow.YardName);
        Assert.Equal("Walkway", stagedRow.BinLocation);
        Assert.Equal("1A11", stagedRow.PreviousBinLocation);

        await northInvPage.OnGetAsync();
        Assert.Equal(10m, northInvPage.RolledUpItems[0].AvailableOnHand);
        Assert.Equal(6m, northInvPage.RolledUpItems[0].StagedQty);

        // Confirm Shep South Ordering Log has 0 incoming loads BEFORE driver signs!
        var southOrderPage = new OrderingLogModel(db, env, shepSouth);
        AttachHttpContext(southOrderPage);
        await southOrderPage.OnGetAsync();
        Assert.Empty(southOrderPage.Orders);

        // 4. DRIVER: Signs BOL in Shipping Log -> Staged moves to Outbound AND signals Shep South Ordering Log!
        var northShippingPage = new ShippingModel(db, shepNorth);
        AttachHttpContext(northShippingPage);
        await northShippingPage.OnPostSignAndDispatchAsync(
            id: bol.Id,
            bolNumber: bol.BolNumber,
            driverName: "R. Henderson",
            carrierName: "Alstar Shuttle",
            truckNumber: "SH-12",
            shipperSignedBy: "Marcus Vance",
            signatureDataUrl: "data:image/png;base64,iVBORw0KGgo=",
            receiverName: null);

        var outboundRow = await db.Materials.SingleAsync(m => m.LinkedBolId == bol.Id && m.TransactionType == "Outbound");
        Assert.False(outboundRow.IsOutboundCleared);
        Assert.Equal("Shep North", outboundRow.OriginYard);
        Assert.Equal("Shep South", outboundRow.DestinationYard);

        // Verify Outbound Inventory tab visibility: Shep North & Shep South see it, Fulton does NOT
        var southInvOutbound = new InventoryLogModel(db, shepSouth) { SelectedTab = "outbound" };
        AttachHttpContext(southInvOutbound);
        await southInvOutbound.OnGetAsync();
        Assert.Single(southInvOutbound.OutboundItems);
        Assert.Equal(1, southInvOutbound.ActiveOutboundCount);

        var fultonInvOutbound = new InventoryLogModel(db, fulton) { SelectedTab = "outbound" };
        AttachHttpContext(fultonInvOutbound);
        await fultonInvOutbound.OnGetAsync();
        Assert.Empty(fultonInvOutbound.OutboundItems);

        // Verify Ordering Log persona isolation: Shep South sees the incoming transfer, Fulton & Leduc see 0!
        await southOrderPage.OnGetAsync();
        Assert.Single(southOrderPage.Orders);
        var incomingOrder = southOrderPage.Orders[0];
        Assert.Equal("Shep North", incomingOrder.OriginYard);
        Assert.Equal("Shep South", incomingOrder.DestinationYard);
        Assert.Equal(bol.Id, incomingOrder.SourceBolId);

        var fultonOrderPage = new OrderingLogModel(db, env, fulton);
        AttachHttpContext(fultonOrderPage);
        await fultonOrderPage.OnGetAsync();
        Assert.Empty(fultonOrderPage.Orders);

        var leducOrderPage = new OrderingLogModel(db, env, leduc);
        AttachHttpContext(leducOrderPage);
        await leducOrderPage.OnGetAsync();
        Assert.Empty(leducOrderPage.Orders);

        // 5. UNLOADER (Shep South): Accepts inter-yard arrival -> stages in Shep South Walkway + pre-hydrates BOL inspection lines
        await southOrderPage.OnPostAcceptShipmentAsync(
            expectedOrderId: incomingOrder.Id,
            packingSlipNumber: bol.BolNumber,
            bolNumber: bol.BolNumber,
            palletCount: 1,
            crateCount: 0,
            boxCount: 0,
            selectedLoadType: "Shiploose",
            stagingLocation: "Walkway",
            shipmentPhoto: null,
            checkInNotes: "Arrived at Shep South walkway");

        var southRecEntry = await db.ReceivingLogs.SingleAsync(r => r.SourceBolId == bol.Id);
        Assert.Equal("Shep South", southRecEntry.YardName);
        Assert.Equal("Shep North", southRecEntry.OriginYard);
        Assert.Equal("Walkway", southRecEntry.StagingLocation);

        var preHydratedLine = await db.InspectionLines.SingleAsync(l => l.ReceivingLogEntryId == southRecEntry.Id);
        Assert.Equal("FLG2-LOOP-350", preHydratedLine.BomId);
        Assert.Equal("HT-LOOP-88", preHydratedLine.HeatNumber);
        Assert.Equal(6m, preHydratedLine.QuantityOrdered);

        // 6. RECEIVER (Shep South): Inspects — 5 good pcs into Shep South Pipeyard, 1 pc damaged in transit!
        var southRecPage = new ReceivingLogModel(db, env, shepSouth);
        AttachHttpContext(southRecPage);

        await southRecPage.OnPostSubmitInspectionAsync(new ReceivingLogModel.InspectionSubmitRequest
        {
            EntryId = southRecEntry.Id,
            ReceiverName = "Elena Rostova",
            InspectionNotes = "5 flanges clean into Pipeyard; 1 damaged face in transit",
            Lines =
            {
                new ReceivingLogModel.InspectionLineDto
                {
                    PoLineNumber = "1.00",
                    BomId = "FLG2-LOOP-350",
                    ItemDescription = "2\" 150# RF Weld Neck Flange A350-LF2",
                    QuantityOrdered = 5,
                    QuantityDue = 5,
                    QuantityReceivedThisShipment = 5,
                    UnitOfMeasure = "EA",
                    IsDescriptionMatched = true,
                    HeatNumber = "HT-LOOP-88",
                    StorageLocation = "Pipeyard",
                    HasError = false
                },
                new ReceivingLogModel.InspectionLineDto
                {
                    PoLineNumber = "2.00",
                    BomId = "FLG2-LOOP-350",
                    ItemDescription = "2\" 150# RF Weld Neck Flange A350-LF2",
                    QuantityOrdered = 1,
                    QuantityDue = 1,
                    QuantityReceivedThisShipment = 1,
                    UnitOfMeasure = "EA",
                    IsDescriptionMatched = true,
                    HeatNumber = "HT-LOOP-88",
                    StorageLocation = "Quarantine",
                    Notes = "Damaged flange face during inter-yard transit",
                    HasError = true
                }
            }
        });

        // 7. BI-DIRECTIONAL ERROR LOG VERIFICATION: Both Shep North & Shep South see transit error; Fulton does NOT; Dev Admin DOES!
        var errService = new ErrorLogService(db);

        var northErrorPage = new ErrorLogModel(db, errService, shepNorth);
        AttachHttpContext(northErrorPage);
        await northErrorPage.OnGetAsync();
        Assert.Single(northErrorPage.Errors);

        var southErrorPage = new ErrorLogModel(db, errService, shepSouth);
        AttachHttpContext(southErrorPage);
        await southErrorPage.OnGetAsync();
        Assert.Single(southErrorPage.Errors);

        var fultonErrorPage = new ErrorLogModel(db, errService, fulton);
        AttachHttpContext(fultonErrorPage);
        await fultonErrorPage.OnGetAsync();
        Assert.Empty(fultonErrorPage.Errors);

        var devErrorPage = new ErrorLogModel(db, errService, devAdmin);
        AttachHttpContext(devErrorPage);
        await devErrorPage.OnGetAsync();
        Assert.Single(devErrorPage.Errors);

        var transitError = southErrorPage.Errors[0];
        Assert.Equal("Shep South", transitError.YardName);
        Assert.Equal("Shep North", transitError.OriginYard);

        // 8. MATERIALS AUDITOR (Shep South): Approves receipt -> clears Outbound, stores 5 in Shep South Pipeyard, quarantines 1 in Shep South Quarantine
        await southRecPage.OnPostApproveInspectionAsync(southRecEntry.Id, "Approved inter-yard receipt at Shep South");

        // Outbound row is now CLEARED!
        var refreshedOutbound = await db.Materials.SingleAsync(m => m.Id == outboundRow.Id);
        Assert.True(refreshedOutbound.IsOutboundCleared);

        await southInvOutbound.OnGetAsync();
        Assert.Equal(0, southInvOutbound.ActiveOutboundCount);
        Assert.Equal(2, southInvOutbound.ClearedOutboundCount); // 5 EA clean + 1 EA damaged proportionally cleared
        Assert.Equal(6m, southInvOutbound.OutboundItems.Where(o => o.IsOutboundCleared).Sum(o => o.QuantityReceived));

        // Shep South Inventory has 5 Available (Pipeyard) + 1 Quarantined (Quarantine)
        var southInvRollup = new InventoryLogModel(db, shepSouth) { SelectedTab = "rollup" };
        AttachHttpContext(southInvRollup);
        await southInvRollup.OnGetAsync();
        var southFlange = southInvRollup.RolledUpItems.Single(r => r.BomId == "FLG2-LOOP-350");
        Assert.Equal("Shep South", southFlange.YardName);
        Assert.Equal(5m, southFlange.AvailableOnHand);
        Assert.Equal(1m, southFlange.QuarantinedQty);
        Assert.Contains("Pipeyard", southFlange.ActiveLocations);

        // 9. QA AUDITOR: Routes transit error horizontally (PM -> Vendor -> Client -> PM) & resolves Approved for Use -> releases 1 pc into Shep South Pipeyard
        await southErrorPage.OnPostRouteErrorAsync(transitError.Id, "Project Manager", "Elena Rostova", "Transit nick inspection");
        await southErrorPage.OnPostRouteErrorAsync(transitError.Id, "Vendor", "Project Manager", "Checking resurface tolerance");
        await southErrorPage.OnPostRouteErrorAsync(transitError.Id, "Client", "Vendor", "CNRL QA review");
        await southErrorPage.OnPostRouteErrorAsync(transitError.Id, "Project Manager", "Client", "CNRL signed deviation");
        await southErrorPage.OnPostResolveErrorAsync(
            errorId: transitError.Id,
            resolutionAction: "Approved for Use",
            resolutionNotes: "Released to Shep South Pipeyard after QA pass",
            resolvedBy: "Aaron Victoria",
            markQcChecked: true,
            qcNotes: "Surface finish acceptable",
            markScmSubmitted: false,
            scmSubmittedAt: null,
            scmNotes: null,
            releaseBin: "Pipeyard");

        // Final Conservation-of-Mass Audit via Dev Admin Global Overview:
        // Shep North = 10 Available (20 - 4 Kitted - 6 Outbound)
        // Shep South = 6 Available (5 Transfer In + 1 Released from Quarantine), 0 Quarantined
        // Fulton     = 15 Available (completely isolated & untouched in its own "1A11" bin!)
        // Leduc      = 12 Available (completely isolated & untouched in its own "Pipeyard" bin!)
        var devInvRollup = new InventoryLogModel(db, devAdmin) { SelectedTab = "rollup" };
        AttachHttpContext(devInvRollup);
        await devInvRollup.OnGetAsync();

        Assert.Equal(10m, devInvRollup.RolledUpItems.Single(r => r.YardName == "Shep North" && r.BomId == "FLG2-LOOP-350").AvailableOnHand);
        Assert.Equal(6m, devInvRollup.RolledUpItems.Single(r => r.YardName == "Shep South" && r.BomId == "FLG2-LOOP-350").AvailableOnHand);
        Assert.Equal(0m, devInvRollup.RolledUpItems.Single(r => r.YardName == "Shep South" && r.BomId == "FLG2-LOOP-350").QuarantinedQty);
        Assert.Equal(15m, devInvRollup.RolledUpItems.Single(r => r.YardName == "Fulton" && r.BomId == "FLG2-LOOP-350").AvailableOnHand);
        Assert.Equal(12m, devInvRollup.RolledUpItems.Single(r => r.YardName == "Leduc" && r.BomId == "PIPE2-LOOP-333").AvailableOnHand);
    }

    [Fact]
    public async Task EndToEnd_PartialInterYardReceipt_SplitsOutboundAndHydratesRemainingDelta()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"PartialLoop_{Guid.NewGuid()}")
            .Options;

        await using var db = new AppDbContext(options);
        var env = new StubWebHostEnvironment();
        var shepNorth = new UserPersonaService("shep-north");
        var shepSouth = new UserPersonaService("shep-south");

        // Seed 20 EA in Shep North
        var northStock = new MaterialItem
        {
            JobNumber = "251078C",
            PoNumber = "251078C0435",
            VendorName = "Comco Pipe & Supply",
            Description = "2\" 150# RF Weld Neck Flange A350-LF2",
            BomId = "FLG2-PARTIAL-350",
            QuantityShipped = 20,
            QuantityReceived = 20,
            Unit = "EA",
            HeatNumber = "HT-PART-01",
            BinLocation = "1A11",
            YardName = "Shep North",
            TransactionType = "Rec",
            Status = "Received",
            Category = "Flange"
        };
        db.Materials.Add(northStock);
        await db.SaveChangesAsync();

        // 1. Shep North stages 6 EA onto Inter-Yard BOL -> Shep South, then Driver signs
        var northInv = new InventoryLogModel(db, shepNorth);
        AttachHttpContext(northInv);
        await northInv.OnPostCreateBolFromSelectionAsync(
            selectedItemsJson: JsonSerializer.Serialize(new[] { new { ItemId = northStock.Id, Quantity = 6m, Location = "Pallet 1" } }),
            jobNumber: "251078C",
            shipTo: null,
            kitter: "Marcus Vance",
            type: "Shiploose",
            notes: "Partial receipt test shuttle",
            itemIds: null,
            quantities: null,
            locations: null,
            destinationYard: "Shep South",
            stagingLocation: "Walkway");

        var bol = await db.BillsOfLading.Include(b => b.LineItems).SingleAsync();
        var northShip = new ShippingModel(db, shepNorth);
        AttachHttpContext(northShip);
        await northShip.OnPostSignAndDispatchAsync(
            bol.Id, bol.BolNumber, "R. Henderson", "Alstar Shuttle", "SH-12", "Marcus Vance",
            "data:image/png;base64,iVBORw0KGgo=", null);

        // 2. Shep South accepts 1st arrival -> inspects 4 of 6 EA (pure shortage of 2) -> approves
        var southOrder = new OrderingLogModel(db, env, shepSouth);
        AttachHttpContext(southOrder);
        await southOrder.OnGetAsync();
        var incomingOrder = Assert.Single(southOrder.Orders);

        await southOrder.OnPostAcceptShipmentAsync(
            incomingOrder.Id, bol.BolNumber, bol.BolNumber, 1, 0, 0, "Shiploose", "Walkway", null, "1st arrival");

        var rec1 = await db.ReceivingLogs.SingleAsync(r => r.SourceBolId == bol.Id);
        var line1 = await db.InspectionLines.SingleAsync(l => l.ReceivingLogEntryId == rec1.Id);
        Assert.Equal(6m, line1.QuantityDue);

        var southRec = new ReceivingLogModel(db, env, shepSouth);
        AttachHttpContext(southRec);
        await southRec.OnPostSubmitInspectionAsync(new ReceivingLogModel.InspectionSubmitRequest
        {
            EntryId = rec1.Id,
            ReceiverName = "Elena Rostova",
            InspectionNotes = "Received 4 of 6; 2 still coming on next shuttle",
            Lines =
            {
                new ReceivingLogModel.InspectionLineDto
                {
                    PoLineNumber = line1.PoLineNumber,
                    BomId = line1.BomId,
                    ItemDescription = line1.ItemDescription,
                    QuantityOrdered = 6,
                    QuantityDue = 6,
                    QuantityReceivedThisShipment = 4,
                    UnitOfMeasure = "EA",
                    IsDescriptionMatched = true,
                    HeatNumber = "HT-PART-01",
                    StorageLocation = "Pipeyard",
                    Notes = "Short 2 EA",
                    HasError = true,
                    SourceBolLineItemId = line1.SourceBolLineItemId
                }
            }
        });
        await southRec.OnPostApproveInspectionAsync(rec1.Id, "Approved 4 good EA");

        // Verify exact proportional split: 4 Transfer In at Shep South, 0 Quarantined, 2 STILL active Outbound!
        var activeOutboundAfter1 = await db.Materials
            .Where(m => m.LinkedBolId == bol.Id && m.TransactionType == "Outbound" && !m.IsOutboundCleared)
            .ToListAsync();
        Assert.Single(activeOutboundAfter1);
        Assert.Equal(2m, activeOutboundAfter1[0].QuantityReceived);

        var southInv = new InventoryLogModel(db, shepSouth) { SelectedTab = "rollup" };
        AttachHttpContext(southInv);
        await southInv.OnGetAsync();
        var southItem1 = southInv.RolledUpItems.Single(r => r.BomId == "FLG2-PARTIAL-350");
        Assert.Equal(4m, southItem1.AvailableOnHand);
        Assert.Equal(0m, southItem1.QuarantinedQty);

        // 3. Shep South re-accepts remaining 2 EA in Ordering Log -> must hydrate ONLY remaining 2 EA delta!
        await southOrder.OnPostAcceptShipmentAsync(
            incomingOrder.Id, bol.BolNumber + "-2", bol.BolNumber, 1, 0, 0, "Shiploose", "Walkway", null, "2nd arrival delta");

        var rec2 = await db.ReceivingLogs.OrderByDescending(r => r.Id).FirstAsync(r => r.SourceBolId == bol.Id);
        var line2 = await db.InspectionLines.SingleAsync(l => l.ReceivingLogEntryId == rec2.Id);
        Assert.Equal(4m, line2.QuantityPreviouslyReceived);
        Assert.Equal(2m, line2.QuantityDue);
        Assert.Equal(2m, line2.QuantityReceivedThisShipment);

        await southRec.OnPostSubmitInspectionAsync(new ReceivingLogModel.InspectionSubmitRequest
        {
            EntryId = rec2.Id,
            ReceiverName = "Elena Rostova",
            InspectionNotes = "Remaining 2 EA arrived clean",
            Lines =
            {
                new ReceivingLogModel.InspectionLineDto
                {
                    PoLineNumber = line2.PoLineNumber,
                    BomId = line2.BomId,
                    ItemDescription = line2.ItemDescription,
                    QuantityOrdered = 6,
                    QuantityPreviouslyReceived = 4,
                    QuantityDue = 2,
                    QuantityReceivedThisShipment = 2,
                    UnitOfMeasure = "EA",
                    IsDescriptionMatched = true,
                    HeatNumber = "HT-PART-01",
                    StorageLocation = "Pipeyard",
                    HasError = false,
                    SourceBolLineItemId = line2.SourceBolLineItemId
                }
            }
        });
        await southRec.OnPostApproveInspectionAsync(rec2.Id, "Final 2 EA approved");

        // All 6 EA now cleared from Outbound; Shep South = 6 EA, Shep North = 14 EA (14 + 6 = 20 EA!)
        Assert.Empty(await db.Materials.Where(m => m.LinkedBolId == bol.Id && m.TransactionType == "Outbound" && !m.IsOutboundCleared).ToListAsync());
        await southInv.OnGetAsync();
        Assert.Equal(6m, southInv.RolledUpItems.Single(r => r.BomId == "FLG2-PARTIAL-350").AvailableOnHand);
        await northInv.OnGetAsync();
        Assert.Equal(14m, northInv.RolledUpItems.Single(r => r.BomId == "FLG2-PARTIAL-350").AvailableOnHand);
    }

    [Fact]
    public async Task EndToEnd_UserReportedBug_64To54_Stage10_DriverSignShipped10_ReceiveAtOtherYard_AcrossAllViewsAndPersonas()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"Transfer64to54_{Guid.NewGuid()}")
            .Options;

        await using var db = new AppDbContext(options);
        var env = new StubWebHostEnvironment();

        var devAdmin = new UserPersonaService("dev-admin", activeClient: "CONOCO", activeJob: "261037C");
        var shepNorthConoco = new UserPersonaService("shep-north", activeClient: "CONOCO", activeJob: "261037C");
        var shepSouthConoco = new UserPersonaService("shep-south", activeClient: "CONOCO", activeJob: "261037C");
        var fultonConoco = new UserPersonaService("fulton", activeClient: "CONOCO", activeJob: "261037C");
        var shepNorthCnrlOnly = new UserPersonaService("shep-north", activeClient: "CNRL", activeJob: null);

        // Seed 64 EA on CONOCO Job 261037C at Shep North (bin 1A11)
        var northStock = new MaterialItem
        {
            JobNumber = "261037C",
            PoNumber = "261037C5100",
            VendorName = "Comco Pipe and Supply Company",
            Description = "2\" 150# RF Weld Neck Flange Std A350-LF2 CL.1",
            BomId = "FLG2-CONOCO-64",
            QuantityShipped = 64,
            QuantityReceived = 64,
            Unit = "EA",
            HeatNumber = "HT-261037C-01",
            BinLocation = "1A11",
            YardName = "Shep North",
            TransactionType = "Rec",
            Status = "Received",
            Category = "Flange"
        };
        db.Materials.Add(northStock);
        await db.SaveChangesAsync();

        // STEP 1: Initial Check (64 Available, 0 Shipped, 0 Outbound) across Rollup, Ledger, Outbound & Index
        var northRollup = new InventoryLogModel(db, shepNorthConoco) { SelectedTab = "rollup" };
        AttachHttpContext(northRollup);
        await northRollup.OnGetAsync();
        var item0 = northRollup.RolledUpItems.Single(r => r.BomId == "FLG2-CONOCO-64");
        Assert.Equal(64m, item0.AvailableOnHand);
        Assert.Equal(0m, item0.StagedQty);
        Assert.Equal(0m, item0.TotalIssuedShipped);
        Assert.Equal(0m, item0.OutboundQty);

        // CNRL client persona must NOT see CONOCO stock
        var cnrlRollup = new InventoryLogModel(db, shepNorthCnrlOnly) { SelectedTab = "rollup" };
        AttachHttpContext(cnrlRollup);
        await cnrlRollup.OnGetAsync();
        Assert.Empty(cnrlRollup.RolledUpItems);

        // STEP 2: Stage 10 EA onto Inter-Yard BOL (Shep North -> Shep South)
        await northRollup.OnPostCreateBolFromSelectionAsync(
            selectedItemsJson: JsonSerializer.Serialize(new[] { new { ItemId = northStock.Id, Quantity = 10m, Location = "Pallet 1" } }),
            jobNumber: "261037C",
            shipTo: null,
            kitter: "Marcus Vance",
            type: "Shiploose",
            notes: "Transfer 10 EA CONOCO to Shep South",
            itemIds: null,
            quantities: null,
            locations: null,
            destinationYard: "Shep South",
            stagingLocation: "Walkway");

        var bol = await db.BillsOfLading.Include(b => b.LineItems).SingleAsync();

        await northRollup.OnGetAsync();
        var stagedState = northRollup.RolledUpItems.Single(r => r.BomId == "FLG2-CONOCO-64");
        Assert.Equal(54m, stagedState.AvailableOnHand);
        Assert.Equal(10m, stagedState.StagedQty);
        Assert.Equal(0m, stagedState.TotalIssuedShipped);
        Assert.Equal(0m, stagedState.OutboundQty);
        Assert.Equal(0, northRollup.ActiveOutboundCount);

        // Shep South Ordering Log has 0 incoming loads before driver signs
        var southOrderPage = new OrderingLogModel(db, env, shepSouthConoco);
        AttachHttpContext(southOrderPage);
        await southOrderPage.OnGetAsync();
        Assert.Empty(southOrderPage.Orders);

        // STEP 3: Driver Signs BOL -> Staged(10) moves immediately into TotalIssuedShipped(10) + Active Outbound(10)!
        var northShip = new ShippingModel(db, shepNorthConoco);
        AttachHttpContext(northShip);
        await northShip.OnPostSignAndDispatchAsync(
            bol.Id, bol.BolNumber, "R. Henderson", "Alstar Shuttle", "SH-12", "Marcus Vance",
            "data:image/png;base64,iVBORw0KGgo=", null);

        await northRollup.OnGetAsync();
        var inTransitState = northRollup.RolledUpItems.Single(r => r.BomId == "FLG2-CONOCO-64");
        Assert.Equal(54m, inTransitState.AvailableOnHand);
        Assert.Equal(0m, inTransitState.StagedQty);
        Assert.Equal(10m, inTransitState.TotalIssuedShipped); // Immediately Shipped 10!
        Assert.Equal(10m, inTransitState.OutboundQty);        // Currently In-Transit 10!
        Assert.Equal(1, northRollup.ActiveOutboundCount);
        Assert.Contains("1A11", inTransitState.ActiveLocations);
        Assert.DoesNotContain("Walkway", inTransitState.ActiveLocations);

        // Verify Pipeline Home, Ordering Log & Outbound Tab across Personas while In Transit
        var northIndex = new IndexModel(db, shepNorthConoco);
        AttachHttpContext(northIndex);
        await northIndex.OnGetAsync();
        Assert.Equal(1, northIndex.InventoryOutboundCount);

        var southOutbound = new InventoryLogModel(db, shepSouthConoco) { SelectedTab = "outbound" };
        AttachHttpContext(southOutbound);
        await southOutbound.OnGetAsync();
        Assert.Equal(1, southOutbound.ActiveOutboundCount);
        Assert.Equal(10m, Assert.Single(southOutbound.OutboundItems).QuantityReceived);

        var fultonOutbound = new InventoryLogModel(db, fultonConoco) { SelectedTab = "outbound" };
        AttachHttpContext(fultonOutbound);
        await fultonOutbound.OnGetAsync();
        Assert.Empty(fultonOutbound.OutboundItems);

        // Incoming ExpectedOrder carries ClientName = CONOCO (not hardcoded CNRL!)
        await southOrderPage.OnGetAsync();
        var incomingOrder = Assert.Single(southOrderPage.Orders);
        Assert.Equal("CONOCO", incomingOrder.ClientName);
        Assert.Equal("261037C", incomingOrder.JobNumber);

        // STEP 4: Shep South accepts arrival -> submits inspection -> approves -> QA MTR releases
        await southOrderPage.OnPostAcceptShipmentAsync(
            incomingOrder.Id, bol.BolNumber, bol.BolNumber, 1, 0, 0, "Shiploose", "Walkway", null, "Arrived cleanly");

        var recEntry = await db.ReceivingLogs.SingleAsync(r => r.SourceBolId == bol.Id);
        Assert.Equal("CONOCO", recEntry.ClientName);
        Assert.Equal("261037C", recEntry.JobNumber);
        var lineItem = await db.InspectionLines.SingleAsync(l => l.ReceivingLogEntryId == recEntry.Id);

        var southRec = new ReceivingLogModel(db, env, shepSouthConoco);
        AttachHttpContext(southRec);
        await southRec.OnPostSubmitInspectionAsync(new ReceivingLogModel.InspectionSubmitRequest
        {
            EntryId = recEntry.Id,
            ReceiverName = "Elena Rostova",
            InspectionNotes = "All 10 EA verified",
            Lines =
            {
                new ReceivingLogModel.InspectionLineDto
                {
                    PoLineNumber = lineItem.PoLineNumber,
                    BomId = lineItem.BomId,
                    ItemDescription = lineItem.ItemDescription,
                    QuantityOrdered = 10,
                    QuantityDue = 10,
                    QuantityReceivedThisShipment = 10,
                    UnitOfMeasure = "EA",
                    IsDescriptionMatched = true,
                    HeatNumber = "HT-261037C-01",
                    StorageLocation = "2B14",
                    HasError = false,
                    SourceBolLineItemId = lineItem.SourceBolLineItemId
                }
            }
        });

        await southRec.OnPostApproveInspectionAsync(recEntry.Id, "Clean inter-yard receipt approved");
        await southRec.OnPostApproveQaMtrAsync(recEntry.Id, "MRR-CONOCO-01");

        // STEP 5: Final Verification after Destination Yard completes receiving
        await northRollup.OnGetAsync();
        var finalNorth = northRollup.RolledUpItems.Single(r => r.BomId == "FLG2-CONOCO-64");
        Assert.Equal(54m, finalNorth.AvailableOnHand);
        Assert.Equal(10m, finalNorth.TotalIssuedShipped); // Shipped stays 10!
        Assert.Equal(0m, finalNorth.OutboundQty);         // In-Transit Outbound is now 0!
        Assert.Equal(0, northRollup.ActiveOutboundCount);
        Assert.Equal(1, northRollup.ClearedOutboundCount);

        // Ledger view shows Delivered state cleanly
        var northLedger = new InventoryLogModel(db, shepNorthConoco) { SelectedTab = "ledger" };
        AttachHttpContext(northLedger);
        await northLedger.OnGetAsync();
        var deliveredRow = northLedger.LedgerItems.Single(m => m.TransactionType == "Outbound");
        Assert.True(deliveredRow.IsOutboundCleared);

        // Dev Admin Global view sees BOTH Shep North (54 avail, 10 shipped, 0 outbound) and Shep South (10 avail in 2B14)
        var devInv = new InventoryLogModel(db, devAdmin) { SelectedTab = "rollup" };
        AttachHttpContext(devInv);
        await devInv.OnGetAsync();
        var southFinal = devInv.RolledUpItems.Single(r => r.YardName == "Shep South" && r.BomId == "FLG2-CONOCO-64");
        Assert.Equal(10m, southFinal.TotalReceived);
        Assert.Equal(10m, southFinal.AvailableOnHand);
        Assert.Contains("2B14", southFinal.ActiveLocations);
        Assert.Equal(0, devInv.ActiveOutboundCount);
    }

    [Fact]
    public async Task DbInitializer_FullMockData_All25ActiveJobs_All7Clients_All4Yards_ConservationOfMassAndInProgressQueues()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"FullSeedAudit_{Guid.NewGuid()}")
            .Options;

        await using var db = new AppDbContext(options);
        DbInitializer.Initialize(db);
        var env = new StubWebHostEnvironment();

        // 1. All 25 jobs from MTS - Active Jobs.csv & all 7 clients exist across logs with zero Structural Steel
        Assert.Equal(25, ActiveJobsCatalog.Jobs.Count);
        var expectedJobs = ActiveJobsCatalog.Jobs.Select(j => j.JobNumber).ToList();

        Assert.DoesNotContain(db.ExpectedOrders, o => o.IsStructural);
        Assert.DoesNotContain(db.Materials, m => string.Equals(m.Category, "Structural", StringComparison.OrdinalIgnoreCase));

        foreach (var jobNumber in expectedJobs)
        {
            Assert.Contains(db.ExpectedOrders, o => o.JobNumber == jobNumber);
            Assert.Contains(db.ReceivingLogs, r => r.JobNumber == jobNumber);
            Assert.Contains(db.Materials, m => m.JobNumber == jobNumber);
            Assert.Contains(db.BillsOfLading, b => b.JobNumber == jobNumber);
            bool hasErrorOrBaseline = db.InspectionErrors.Any(e => e.JobNumber == jobNumber) ||
                                      string.Equals(jobNumber, "251078C", StringComparison.OrdinalIgnoreCase);
            Assert.True(hasErrorOrBaseline, $"Job {jobNumber} missing Error Log records.");
        }

        // Verify bidirectional QuarantineMaterialItemId <-> LinkedErrorId linkage and zero unlinked orphans
        var quarantinedMats = db.Materials.Where(m => m.TransactionType == "Quarantine").ToList();
        Assert.NotEmpty(quarantinedMats);
        Assert.All(quarantinedMats, qm => Assert.True(qm.LinkedErrorId.HasValue && qm.LinkedErrorId.Value > 0, $"Quarantine row {qm.Id} ({qm.JobNumber}) missing LinkedErrorId."));

        // Verify completed shuttle AOxx.BOL105 has a completed ReceivingLogEntry
        Assert.Contains(db.ReceivingLogs, r => r.JobNumber == "251071C" && r.Status == "Complete" && r.OriginYard == "Fulton");

        // 2. Global Conservation of Mass: EVERY (Yard, BOM ID) rollup group must have AvailableOnHand >= 0
        var devAdmin = new UserPersonaService("dev-admin");
        var devInv = new InventoryLogModel(db, devAdmin) { SelectedTab = "rollup" };
        AttachHttpContext(devInv);
        await devInv.OnGetAsync();

        Assert.All(devInv.RolledUpItems, r =>
            Assert.True(r.AvailableOnHand >= 0m,
                $"Negative AvailableOnHand detected at {r.YardName} for {r.BomId} ({r.Description}): {r.AvailableOnHand}"));

        // Specifically verify CONOCO 261037C at Shep North reflects 64 - 10 Outbound = 54 Available, Shipped 10, Outbound 10
        var devConoco = new InventoryLogModel(db, new UserPersonaService("dev-admin", activeClient: "CONOCO", activeJob: "261037C"))
        {
            SelectedTab = "rollup"
        };
        AttachHttpContext(devConoco);
        await devConoco.OnGetAsync();
        var conocoRollup = devConoco.RolledUpItems.Single(r => r.YardName == "Shep North" && r.BomId == "FLG2-1RFWNST350-J00");
        Assert.Equal(64m, conocoRollup.TotalReceived);
        Assert.Equal(54m, conocoRollup.AvailableOnHand);
        Assert.Equal(10m, conocoRollup.TotalIssuedShipped);
        Assert.Equal(10m, conocoRollup.OutboundQty);

        // Completed transfer Suncor AOxx.BOL105 (Fulton -> Shep North) shows Shipped (10 transfer + 4 kitted = 14) and OutboundQty 0 at Origin, plus 10 Transfer In at Shep North
        var devSuncor = new InventoryLogModel(db, new UserPersonaService("dev-admin", activeClient: "Suncor", activeJob: "251071C"))
        {
            SelectedTab = "rollup"
        };
        AttachHttpContext(devSuncor);
        await devSuncor.OnGetAsync();
        var suncorFulton = devSuncor.RolledUpItems.Single(r => r.YardName == "Fulton");
        Assert.Equal(14m, suncorFulton.TotalIssuedShipped);
        Assert.Equal(0m, suncorFulton.OutboundQty);
        var suncorShepNorth = devSuncor.RolledUpItems.Single(r => r.YardName == "Shep North");
        Assert.Equal(10m, suncorShepNorth.TotalReceived);
        Assert.Equal(10m, suncorShepNorth.AvailableOnHand);

        // 3. Multi-Persona Audit across ALL 4 yard leads + ALL 7 clients
        foreach (var personaId in new[] { "shep-north", "shep-south", "fulton", "leduc" })
        {
            var personaSvc = new UserPersonaService(personaId);
            var yardName = personaSvc.CurrentPersona.AssignedYard!;

            var ordPage = new OrderingLogModel(db, env, personaSvc) { ViewMode = "all" };
            AttachHttpContext(ordPage);
            await ordPage.OnGetAsync();
            Assert.NotEmpty(ordPage.Orders);
            Assert.All(ordPage.Orders, o => Assert.Equal(yardName, o.DestinationYard));

            var recPage = new ReceivingLogModel(db, env, personaSvc) { StatusFilter = "all" };
            AttachHttpContext(recPage);
            await recPage.OnGetAsync();
            Assert.NotEmpty(recPage.Items);
            Assert.All(recPage.Items, r => Assert.Equal(yardName, r.YardName));
            Assert.True(recPage.TotalAdminInspectionCount > 0 || recPage.TotalInInspectionCount > 0 || recPage.TotalAdminPendingCount > 0,
                $"Yard {yardName} has no active in-progress receiving queues.");

            var errPage = new ErrorLogModel(db, new ErrorLogService(db), personaSvc);
            AttachHttpContext(errPage);
            await errPage.OnGetAsync();
            Assert.NotEmpty(errPage.Errors);
            Assert.All(errPage.Errors, e => Assert.True(
                string.Equals(e.YardName, yardName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.OriginYard, yardName, StringComparison.OrdinalIgnoreCase)));
            Assert.Contains(errPage.Errors, e => !e.IsResolved);

            var invPage = new InventoryLogModel(db, personaSvc) { SelectedTab = "outbound" };
            AttachHttpContext(invPage);
            await invPage.OnGetAsync();
            Assert.True(invPage.ActiveOutboundCount >= 1, $"Yard {yardName} should see at least 1 active inter-yard shuttle.");

            var shipPage = new ShippingModel(db, personaSvc);
            AttachHttpContext(shipPage);
            await shipPage.OnGetAsync();
            Assert.NotEmpty(shipPage.BillsOfLading);
        }
    }
}
