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

        // Seed 1 expected order in Ordering Log
        var expected = new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Comco Pipe & Supply Company",
            LoadType = "Valves",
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

        // 5. INVENTORY LOG -> Rolled-Up Net Qty = 12, Multi-Select Create Outgoing BOL for 5 EA -> Deducts 5 EA (Net = 7)
        // Seed a Kitted // Issued row so EnsureFullTransactionsLoadedAsync does not wipe our integration test rows
        db.Materials.Add(new MaterialItem
        {
            JobNumber = "251078",
            BomId = "DUMMY-SEEDED",
            Description = "Marker row",
            TransactionType = "Kitted // Issued",
            QuantityReceived = 0
        });
        await db.SaveChangesAsync();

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
            notes: "E2E integration shipment");

        var createdBol = await db.BillsOfLading.Include(b => b.LineItems).OrderByDescending(b => b.Id).FirstAsync();
        Assert.Equal("Ready for Driver", createdBol.Status);
        Assert.True(createdBol.InventoryDeducted);
        Assert.Single(createdBol.LineItems);
        Assert.Equal(5m, createdBol.LineItems[0].Quantity);

        await inventoryPage.OnGetAsync();
        Assert.Equal(7m, inventoryPage.RolledUpItems.Single(r => r.BomId == "VLV-INT-100").AvailableOnHand);

        // 6. SHIPPING LOG -> Driver Digital Signature & Dispatch without double-deducting inventory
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
        Assert.NotNull(dispatchedBol.DriverSignedAt);

        // Verify inventory was NOT double-deducted (still only 1 Shipped row of 5 EA -> 7 Net remaining)
        Assert.Equal(1, await db.Materials.CountAsync(m => m.LinkedBolId == createdBol.Id && m.TransactionType == "Shipped"));
        await inventoryPage.OnGetAsync();
        Assert.Equal(7m, inventoryPage.RolledUpItems.Single(r => r.BomId == "VLV-INT-100").AvailableOnHand);
    }
}
