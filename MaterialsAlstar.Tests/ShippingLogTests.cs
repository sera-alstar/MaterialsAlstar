using System.Text.Json;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Pages;
using MaterialsAlstar.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace MaterialsAlstar.Tests;

public class ShippingLogTests
{
    private AppDbContext CreateInMemoryDb(string dbName)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        return new AppDbContext(options);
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
            RouteValues = new Dictionary<string, string?> { ["page"] = "/Shipping" }
        };
        var actionContext = new ActionContext(httpContext, new RouteData(), actionDescriptor, new ModelStateDictionary());
        page.PageContext = new PageContext(actionContext);
        page.TempData = new TempDataDictionary(httpContext, new NoOpTempDataProvider());
        page.Url = new StubUrlHelper(actionContext);
    }

    [Fact]
    public async Task CreateBol_WithLineItems_AutoComputesDistinctPalletAndCrateCounts()
    {
        var dbName = $"ShippingTest_Counts_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var service = new ShippingService(db);

        var bol = new BillOfLading
        {
            BolNumber = "AO26.BOL101",
            JobNumber = "251078C",
            OriginYard = "Shep North",
            Priorities = "1, 2-4",
            Type = "Shiploose",
            Kitter = "Kris",
            Status = "Ready for Driver"
        };
        db.BillsOfLading.Add(bol);
        await db.SaveChangesAsync();

        var lineItems = new List<BolLineItem>
        {
            new BolLineItem
            {
                BillOfLadingId = bol.Id,
                BolNumber = bol.BolNumber,
                BomId = "FLG-101",
                Description = "2\" WN Flange CL150",
                Quantity = 4,
                KittedLocation = "Pallet 1"
            },
            new BolLineItem
            {
                BillOfLadingId = bol.Id,
                BolNumber = bol.BolNumber,
                BomId = "GSK-201",
                Description = "2\" Spiral Wound Gasket",
                Quantity = 4,
                KittedLocation = "Pallet 1" // Same Pallet 1
            },
            new BolLineItem
            {
                BillOfLadingId = bol.Id,
                BolNumber = bol.BolNumber,
                BomId = "STD-301",
                Description = "5/8\" Studs x 3-1/2\"",
                Quantity = 16,
                KittedLocation = "Pallet 2" // Pallet 2
            },
            new BolLineItem
            {
                BillOfLadingId = bol.Id,
                BolNumber = bol.BolNumber,
                BomId = "VLV-401",
                Description = "2\" Ball Valve Class 150",
                Quantity = 2,
                KittedLocation = "Crate 1" // Crate 1
            },
            new BolLineItem
            {
                BillOfLadingId = bol.Id,
                BolNumber = bol.BolNumber,
                BomId = "VLV-402",
                Description = "2\" Check Valve Class 150",
                Quantity = 1,
                KittedLocation = "Crate 1" // Same Crate 1
            }
        };

        await service.UpdateBolLineItemsAsync(bol, lineItems);

        Assert.Equal(2, bol.PalletCount);
        Assert.Equal(1, bol.CrateCount);
        Assert.Equal(5, await db.BolLineItems.CountAsync(l => l.BillOfLadingId == bol.Id));
    }

    [Fact]
    public async Task DeductShopInventory_IsIdempotent_NeverDoubleDeducts()
    {
        var dbName = $"ShippingTest_Deduct_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var service = new ShippingService(db);

        var shopItem = new MaterialItem
        {
            JobNumber = "251078C",
            PoNumber = "0435",
            YardName = "Shep North",
            BinLocation = "1A11",
            Description = "2\" Ball Valve Class 150",
            BomId = "VLV-401",
            QuantityReceived = 10,
            QuantityShipped = 0,
            TransactionType = "Rec",
            FormNumber = "PS-100",
            Category = "Valve",
            Status = "Received"
        };
        db.Materials.Add(shopItem);

        var bol = new BillOfLading
        {
            BolNumber = "AO26.BOL102",
            JobNumber = "251078C",
            OriginYard = "Shep North",
            Priorities = "3",
            Type = "Shiploose",
            Kitter = "Brandon",
            Status = "Ready for Driver",
            InventoryDeducted = false,
            LineItems = new List<BolLineItem>
            {
                new BolLineItem
                {
                    BomId = "VLV-401",
                    Description = "2\" Ball Valve Class 150",
                    Quantity = 3,
                    SourceLocation = "1A11",
                    KittedLocation = "Pallet 1"
                }
            }
        };
        db.BillsOfLading.Add(bol);
        await db.SaveChangesAsync();

        bool firstDeduction = await service.DeductShopInventoryAsync(bol);
        Assert.True(firstDeduction);
        Assert.True(bol.InventoryDeducted);

        int shippedRowsAfterFirst = await db.Materials.CountAsync(m => m.LinkedBolId == bol.Id && m.TransactionType == "Shipped");
        Assert.Equal(1, shippedRowsAfterFirst);

        bool secondDeduction = await service.DeductShopInventoryAsync(bol);
        Assert.False(secondDeduction);

        int shippedRowsAfterSecond = await db.Materials.CountAsync(m => m.LinkedBolId == bol.Id && m.TransactionType == "Shipped");
        Assert.Equal(1, shippedRowsAfterSecond);

        var availableStock = await service.GetAvailableShiplooseStockAsync("VLV-401", "Shep North");
        Assert.Single(availableStock);
        Assert.Equal(7, availableStock[0].AvailableOnHand);
    }

    [Fact]
    public void PriorityRangeNormalization_SortsAndDeduplicatesProperly()
    {
        Assert.Equal("1, 3, 5-8, 12", ShippingService.NormalizePriorities("1, 3, 5-8, 12"));
        Assert.Equal("6-10, 2", ShippingService.NormalizePriorities("10-6, 2"));
        Assert.Equal("1, 4, 4-7", ShippingService.NormalizePriorities("1, 4, 1, 4-7, 4-7"));
        Assert.Equal("5, 8, 9-11", ShippingService.NormalizePriorities(" 5 ; 8 ; 9 - 11 "));
    }

    [Fact]
    public async Task SignAndDispatch_AdvancesStatusAndStampsTimestampAndDeductsInventory()
    {
        var dbName = $"ShippingTest_SignDispatch_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var service = new ShippingService(db);

        var bol = new BillOfLading
        {
            BolNumber = "AO26.BOL103",
            JobNumber = "251078C",
            OriginYard = "Shep North",
            Priorities = "1",
            Type = "Shiploose",
            Kitter = "Kris",
            Status = "Ready for Driver",
            InventoryDeducted = false,
            LineItems = new List<BolLineItem>
            {
                new BolLineItem
                {
                    BomId = "FLG-101",
                    Description = "2\" WN Flange CL150",
                    Quantity = 2,
                    KittedLocation = "Pallet 1"
                }
            }
        };
        db.BillsOfLading.Add(bol);
        await db.SaveChangesAsync();

        string fakeSigDataUrl = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

        bool result = await service.SignAndDispatchAsync(
            bol.Id,
            driverName: "John Doe",
            carrierName: "Alstar Transport",
            truckNumber: "Unit 305",
            shipperSignedBy: "Kris",
            signatureDataUrl: fakeSigDataUrl,
            receiverName: "Cenovus Site Receiving");

        Assert.True(result);

        var updatedBol = await db.BillsOfLading.FindAsync(bol.Id);
        Assert.NotNull(updatedBol);
        Assert.Equal("Signed & Dispatched", updatedBol.Status);
        Assert.Equal("John Doe", updatedBol.DriverName);
        Assert.Equal("Alstar Transport", updatedBol.CarrierName);
        Assert.Equal("Unit 305", updatedBol.TruckNumber);
        Assert.Equal("Kris", updatedBol.ShipperSignedBy);
        Assert.Equal("Cenovus Site Receiving", updatedBol.ReceiverName);
        Assert.Equal(fakeSigDataUrl, updatedBol.DriverSignatureDataUrl);
        Assert.NotNull(updatedBol.DriverSignedAt);
        Assert.True(updatedBol.InventoryDeducted);

        var deductionRow = await db.Materials.FirstOrDefaultAsync(m => m.LinkedBolId == bol.Id && m.TransactionType == "Shipped");
        Assert.NotNull(deductionRow);
        Assert.Equal(2, deductionRow.QuantityReceived);
        Assert.Equal("FLG-101", deductionRow.BomId);
    }

    [Fact]
    public async Task PersonaYardScoping_FiltersBolsAndStockAcrossAllFourYardsAndDevAdmin()
    {
        var dbName = $"ShippingTest_PersonaScoping_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);

        db.BillsOfLading.AddRange(
            new BillOfLading { BolNumber = "AO26.BOL201", JobNumber = "251078C", OriginYard = "Shep North", Priorities = "1", Kitter = "Marcus", Status = "Ready for Driver" },
            new BillOfLading { BolNumber = "AO26.BOL202", JobNumber = "251078C", OriginYard = "Shep South", DestinationYard = "Shep North", Priorities = "2", Kitter = "Elena", Status = "Ready for Driver" },
            new BillOfLading { BolNumber = "AO26.BOL203", JobNumber = "251078C", OriginYard = "Fulton", DestinationYard = "Leduc", Priorities = "3", Kitter = "Devon", Status = "Ready for Driver" },
            new BillOfLading { BolNumber = "AO26.BOL204", JobNumber = "251078C", OriginYard = "Leduc", Priorities = "4", Kitter = "Tasha", Status = "Draft" }
        );

        db.Materials.AddRange(
            new MaterialItem { JobNumber = "251078C", YardName = "Shep North", BinLocation = "1A11", BomId = "SN-PIPE", Description = "Shep North Pipe", QuantityReceived = 10, TransactionType = "Rec" },
            new MaterialItem { JobNumber = "251078C", YardName = "Fulton", BinLocation = "1A11", BomId = "FL-PIPE", Description = "Fulton Pipe", QuantityReceived = 8, TransactionType = "Rec" },
            new MaterialItem { JobNumber = "251078C", YardName = "Leduc", BinLocation = "Walkway", BomId = "LD-VALVE", Description = "Leduc Valve", QuantityReceived = 5, TransactionType = "Rec" }
        );
        await db.SaveChangesAsync();

        // Shep North sees its outgoing BOL (BOL201) + incoming transfer to Shep North (BOL202), never Fulton/Leduc (BOL203, BOL204)
        var shepNorthPage = new ShippingModel(db, new UserPersonaService("shep-north"));
        AttachHttpContext(shepNorthPage);
        await shepNorthPage.OnGetAsync();

        Assert.Equal(2, shepNorthPage.BillsOfLading.Count);
        Assert.Contains(shepNorthPage.BillsOfLading, b => b.BolNumber == "AO26.BOL201");
        Assert.Contains(shepNorthPage.BillsOfLading, b => b.BolNumber == "AO26.BOL202");
        Assert.DoesNotContain(shepNorthPage.BillsOfLading, b => b.BolNumber == "AO26.BOL203");
        Assert.DoesNotContain(shepNorthPage.BillsOfLading, b => b.BolNumber == "AO26.BOL204");
        Assert.Equal(1, shepNorthPage.IncomingTransferCount);

        // Shep North available stock endpoint only returns Shep North items
        var snStockResult = await shepNorthPage.OnGetAvailableStockAsync(null, null) as JsonResult;
        var snStock = Assert.IsType<List<AvailableStockItem>>(snStockResult!.Value);
        Assert.Single(snStock);
        Assert.Equal("SN-PIPE", snStock[0].BomId);

        // Fulton sees BOL203 only
        var fultonPage = new ShippingModel(db, new UserPersonaService("fulton"));
        AttachHttpContext(fultonPage);
        await fultonPage.OnGetAsync();
        Assert.Single(fultonPage.BillsOfLading);
        Assert.Equal("AO26.BOL203", fultonPage.BillsOfLading[0].BolNumber);

        // Leduc sees incoming BOL203 + outgoing BOL204
        var leducPage = new ShippingModel(db, new UserPersonaService("leduc"));
        AttachHttpContext(leducPage);
        await leducPage.OnGetAsync();
        Assert.Equal(2, leducPage.BillsOfLading.Count);

        // Dev Admin sees all 4 BOLs and can narrow via YardFilter
        var adminPage = new ShippingModel(db, new UserPersonaService("dev-admin"));
        AttachHttpContext(adminPage);
        await adminPage.OnGetAsync();
        Assert.Equal(4, adminPage.BillsOfLading.Count);

        adminPage.YardFilter = "Fulton";
        await adminPage.OnGetAsync();
        Assert.Single(adminPage.BillsOfLading);
        Assert.Equal("AO26.BOL203", adminPage.BillsOfLading[0].BolNumber);
    }

    [Fact]
    public async Task UnsignedInterYardBol_StagesStockInWalkway_WithoutCreatingExpectedOrder()
    {
        var dbName = $"ShippingTest_UnsignedStage_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);

        db.Materials.Add(new MaterialItem
        {
            JobNumber = "251078C",
            YardName = "Shep North",
            BinLocation = "1A11",
            BomId = "ELB-100",
            Description = "4\" 90 Deg Elbow",
            QuantityReceived = 10,
            TransactionType = "Rec"
        });
        await db.SaveChangesAsync();

        var shippingPage = new ShippingModel(db, new UserPersonaService("shep-north"));
        AttachHttpContext(shippingPage);

        var lineItemsJson = JsonSerializer.Serialize(new[]
        {
            new BolLineItem
            {
                BomId = "ELB-100",
                Description = "4\" 90 Deg Elbow",
                Quantity = 4,
                Unit = "EA",
                HeatNumber = "HT-991",
                SourceLocation = "1A11",
                KittedLocation = "Pallet 1"
            }
        });

        await shippingPage.OnPostCreateBolAsync(
            jobNumber: "251078C",
            shipFrom: null,
            shipTo: null,
            batchId: 201,
            priorities: "101",
            type: "Shiploose",
            kitter: "Marcus Vance",
            palletCount: 0,
            crateCount: 0,
            notes: "Inter-yard staging test",
            status: "Ready for Driver",
            lineItemsJson: lineItemsJson,
            originYard: "Shep North",
            destinationYard: "Shep South",
            controlNumber: "10101A",
            stagingLocation: "Walkway");

        var bol = await db.BillsOfLading.Include(b => b.LineItems).SingleAsync();
        Assert.Equal("Shep North", bol.OriginYard);
        Assert.Equal("Shep South", bol.DestinationYard);
        Assert.True(bol.IsInterYardTransfer);
        Assert.Equal("Ready for Driver", bol.Status);
        Assert.True(bol.InventoryStaged);
        Assert.False(bol.InventoryDeducted);
        Assert.Equal(1, bol.PalletCount);

        // Stock must be Staged in Walkway at Shep North, with PreviousBinLocation = 1A11
        var stagedRow = await db.Materials.SingleAsync(m => m.LinkedBolId == bol.Id);
        Assert.Equal("Staged", stagedRow.TransactionType);
        Assert.Equal("Staged for Shipping", stagedRow.Status);
        Assert.Equal("Shep North", stagedRow.YardName);
        Assert.Equal("Shep North", stagedRow.OriginYard);
        Assert.Equal("Shep South", stagedRow.DestinationYard);
        Assert.Equal("Walkway", stagedRow.BinLocation);
        Assert.Equal("1A11", stagedRow.PreviousBinLocation);
        Assert.Equal(4, stagedRow.QuantityReceived);

        // Available stock at Shep North decreases from 10 to 6 because Staged is subtracted
        var service = new ShippingService(db);
        var snStock = await service.GetAvailableShiplooseStockAsync("ELB-100", "Shep North");
        Assert.Single(snStock);
        Assert.Equal(6, snStock[0].AvailableOnHand);

        // CRITICAL: ExpectedOrder must NOT be created yet before driver signs
        Assert.Equal(0, await db.ExpectedOrders.CountAsync());
    }

    [Fact]
    public async Task DriverSignsInterYardBol_TransitionsStagedToOutboundAndCreatesExpectedOrder_Idempotently()
    {
        var dbName = $"ShippingTest_DriverInterYard_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var service = new ShippingService(db);

        var bol = new BillOfLading
        {
            BolNumber = "AO26.BOL301",
            JobNumber = "251078C",
            OriginYard = "Shep North",
            DestinationYard = "Shep South",
            ControlNumber = "10102B",
            Priorities = "101",
            Type = "Shiploose",
            Kitter = "Marcus Vance",
            PalletCount = 1,
            CrateCount = 0,
            Status = "Ready for Driver",
            LineItems = new List<BolLineItem>
            {
                new BolLineItem
                {
                    BomId = "ELB-100",
                    Description = "4\" 90 Deg Elbow",
                    Quantity = 4,
                    SourceLocation = "1A11",
                    KittedLocation = "Pallet 1"
                }
            }
        };
        db.BillsOfLading.Add(bol);
        await db.SaveChangesAsync();

        // Step 1: Stage inventory while unsigned
        bool staged = await service.StageBolInventoryAsync(bol, "Walkway");
        Assert.True(staged);
        Assert.Equal(0, await db.ExpectedOrders.CountAsync());

        // Step 2: Driver signs the BOL
        string sigUrl = "data:image/png;base64,iVBORw0KGgo=";
        bool signed1 = await service.SignAndDispatchAsync(
            bol.Id,
            driverName: "Mike Driver",
            carrierName: "Alstar Fleet",
            truckNumber: "Unit 77",
            shipperSignedBy: "Marcus Vance",
            signatureDataUrl: sigUrl);

        Assert.True(signed1);

        var refreshedBol = await db.BillsOfLading.FindAsync(bol.Id);
        Assert.Equal("Signed & Dispatched", refreshedBol!.Status);
        Assert.True(refreshedBol.InventoryStaged);
        Assert.True(refreshedBol.InventoryDeducted);
        Assert.NotNull(refreshedBol.DriverSignedAt);

        // Staged row transitioned in-place to Outbound (IsOutboundCleared == false)
        var outboundRows = await db.Materials.Where(m => m.LinkedBolId == bol.Id).ToListAsync();
        Assert.Single(outboundRows);
        Assert.Equal("Outbound", outboundRows[0].TransactionType);
        Assert.Equal("Outbound - In Transit", outboundRows[0].Status);
        Assert.False(outboundRows[0].IsOutboundCleared);
        Assert.Equal("Shep North", outboundRows[0].OriginYard);
        Assert.Equal("Shep South", outboundRows[0].DestinationYard);

        // Exactly 1 ExpectedOrder created at DestinationYard = Shep South
        var orders = await db.ExpectedOrders.Where(o => o.SourceBolId == bol.Id).ToListAsync();
        Assert.Single(orders);
        Assert.Equal("Shep South", orders[0].DestinationYard);
        Assert.Equal("Shep North", orders[0].OriginYard);
        Assert.Equal("In Transit", orders[0].YardStatus);
        Assert.Equal("Not Received", orders[0].ReceivingStatus);
        Assert.Equal("Inter-Yard Transfer", orders[0].ShipmentNature);
        Assert.Equal(bol.BolNumber, orders[0].BolNumber);

        // Step 3: Repeat SignAndDispatchAsync / DeductShopInventoryAsync -> strictly idempotent
        await service.SignAndDispatchAsync(bol.Id, "Mike Driver", "Alstar Fleet", "Unit 77", "Marcus Vance", sigUrl);
        await service.DeductShopInventoryAsync(refreshedBol);

        Assert.Equal(1, await db.Materials.CountAsync(m => m.LinkedBolId == bol.Id));
        Assert.Equal(1, await db.ExpectedOrders.CountAsync(o => o.SourceBolId == bol.Id));
    }

    [Fact]
    public async Task DriverSignsExternalClientPriority101Bol_TransitionsStagedToShipped_WithNoExpectedOrder()
    {
        var dbName = $"ShippingTest_ExternalPriority101_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var service = new ShippingService(db);

        db.Materials.Add(new MaterialItem
        {
            JobNumber = "251078C",
            YardName = "Shep South",
            BinLocation = "Pipeyard",
            BomId = "FLG-101",
            Description = "2\" WN Flange CL150",
            QuantityReceived = 12,
            TransactionType = "Rec"
        });
        await db.SaveChangesAsync();

        var shippingPage = new ShippingModel(db, new UserPersonaService("shep-south"));
        AttachHttpContext(shippingPage);

        var lineItemsJson = JsonSerializer.Serialize(new[]
        {
            new BolLineItem
            {
                BomId = "FLG-101",
                Description = "2\" WN Flange CL150",
                Quantity = 5,
                Unit = "EA",
                SourceLocation = "Pipeyard",
                KittedLocation = "Crate 1"
            }
        });

        await shippingPage.OnPostCreateBolAsync(
            jobNumber: "251078C",
            shipFrom: null,
            shipTo: "Cenovus",
            batchId: 101,
            priorities: "101",
            type: "Shiploose",
            kitter: "Elena Rostova",
            palletCount: 0,
            crateCount: 0,
            notes: "Priority 101 Shiploose delivery",
            status: "Ready for Driver",
            lineItemsJson: lineItemsJson,
            originYard: "Shep South",
            destinationYard: "",
            controlNumber: "10105C",
            stagingLocation: "Walkway");

        var bol = await db.BillsOfLading.SingleAsync();
        Assert.False(bol.IsInterYardTransfer);
        Assert.Equal("Shep South", bol.OriginYard);
        Assert.Null(bol.DestinationYard);

        // Staged first
        var stagedRow = await db.Materials.SingleAsync(m => m.LinkedBolId == bol.Id);
        Assert.Equal("Staged", stagedRow.TransactionType);

        // Driver signs external BOL
        await shippingPage.OnPostSignAndDispatchAsync(
            id: bol.Id,
            bolNumber: bol.BolNumber,
            driverName: "External Carrier",
            carrierName: "Mullen Trucking",
            truckNumber: "TRK-900",
            shipperSignedBy: "Elena Rostova",
            signatureDataUrl: "data:image/png;base64,iVBORw0KGgo=");

        var updatedBol = await db.BillsOfLading.FindAsync(bol.Id);
        Assert.Equal("Signed & Dispatched", updatedBol!.Status);
        Assert.True(updatedBol.InventoryDeducted);

        // Staged row transitioned in-place to permanent Shipped
        var shippedRows = await db.Materials.Where(m => m.LinkedBolId == bol.Id).ToListAsync();
        Assert.Single(shippedRows);
        Assert.Equal("Shipped", shippedRows[0].TransactionType);
        Assert.Equal("Shipped", shippedRows[0].Status);

        // NO ExpectedOrder created for external client shipments
        Assert.Equal(0, await db.ExpectedOrders.CountAsync());

        // Remaining available stock at Shep South = 12 - 5 = 7
        var remaining = await service.GetAvailableShiplooseStockAsync("FLG-101", "Shep South");
        Assert.Single(remaining);
        Assert.Equal(7, remaining[0].AvailableOnHand);
    }
}
