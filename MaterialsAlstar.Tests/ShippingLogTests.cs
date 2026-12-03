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

    private static void AttachHttpContext(IMvcTestPage page)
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

        db.Materials.AddRange(
            new MaterialItem { JobNumber = "251078C", YardName = "Shep North", BomId = "FLG-101", Description = "2\" WN Flange CL150", QuantityReceived = 10, TransactionType = "Rec" },
            new MaterialItem { JobNumber = "251078C", YardName = "Shep North", BomId = "GSK-201", Description = "2\" Spiral Wound Gasket", QuantityReceived = 10, TransactionType = "Rec" },
            new MaterialItem { JobNumber = "251078C", YardName = "Shep North", BomId = "STD-301", Description = "5/8\" Studs x 3-1/2\"", QuantityReceived = 50, TransactionType = "Rec" },
            new MaterialItem { JobNumber = "251078C", YardName = "Shep North", BomId = "VLV-401", Description = "2\" Ball Valve Class 150", QuantityReceived = 10, TransactionType = "Rec" },
            new MaterialItem { JobNumber = "251078C", YardName = "Shep North", BomId = "VLV-402", Description = "2\" Check Valve Class 150", QuantityReceived = 10, TransactionType = "Rec" }
        );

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
            new BolLineItem { BomId = "FLG-101", Description = "2\" WN Flange CL150", Quantity = 4, KittedLocation = "Pallet 1" },
            new BolLineItem { BomId = "GSK-201", Description = "2\" Spiral Wound Gasket", Quantity = 4, KittedLocation = "Pallet 1" },
            new BolLineItem { BomId = "STD-301", Description = "5/8\" Studs x 3-1/2\"", Quantity = 16, KittedLocation = "Pallet 2" },
            new BolLineItem { BomId = "VLV-401", Description = "2\" Ball Valve Class 150", Quantity = 2, KittedLocation = "Crate 1" },
            new BolLineItem { BomId = "VLV-402", Description = "2\" Check Valve Class 150", Quantity = 1, KittedLocation = "Crate 1" }
        };

        var updated = await service.UpdateBolLineItemsAsync(bol, lineItems);

        Assert.True(updated);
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
        Assert.Equal("Signed & Dispatched", updatedBol!.Status);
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
        Assert.Equal(2, deductionRow!.QuantityReceived);
        Assert.Equal("FLG-101", deductionRow.BomId);
        Assert.Equal(bol.LineItems[0].Id, deductionRow.SourceBolLineItemId);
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

        var shepNorthPage = new ShippingModel(db, new UserPersonaService("shep-north"));
        AttachHttpContext(shepNorthPage);
        await shepNorthPage.OnGetAsync();

        Assert.Equal(2, shepNorthPage.BillsOfLading.Count);
        Assert.Contains(shepNorthPage.BillsOfLading, b => b.BolNumber == "AO26.BOL201");
        Assert.Contains(shepNorthPage.BillsOfLading, b => b.BolNumber == "AO26.BOL202");
        Assert.DoesNotContain(shepNorthPage.BillsOfLading, b => b.BolNumber == "AO26.BOL203");
        Assert.DoesNotContain(shepNorthPage.BillsOfLading, b => b.BolNumber == "AO26.BOL204");
        Assert.Equal(1, shepNorthPage.IncomingTransferCount);

        var snStockResult = await shepNorthPage.OnGetAvailableStockAsync(null, null) as JsonResult;
        var snStock = Assert.IsType<List<AvailableStockItem>>(snStockResult!.Value);
        Assert.Single(snStock);
        Assert.Equal("SN-PIPE", snStock[0].BomId);

        var fultonPage = new ShippingModel(db, new UserPersonaService("fulton"));
        AttachHttpContext(fultonPage);
        await fultonPage.OnGetAsync();
        Assert.Single(fultonPage.BillsOfLading);
        Assert.Equal("AO26.BOL203", fultonPage.BillsOfLading[0].BolNumber);

        var leducPage = new ShippingModel(db, new UserPersonaService("leduc"));
        AttachHttpContext(leducPage);
        await leducPage.OnGetAsync();
        Assert.Equal(2, leducPage.BillsOfLading.Count);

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
    public async Task CrossYardAuth_ShepSouthGetsForbid_WhenMutatingShepNorthIncomingBol()
    {
        var dbName = $"ShippingTest_CrossYardAuth_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);

        var northToSouthBol = new BillOfLading
        {
            BolNumber = "AO26.BOL250",
            JobNumber = "251078C",
            OriginYard = "Shep North",
            DestinationYard = "Shep South",
            Priorities = "1",
            Kitter = "Marcus",
            Status = "Ready for Driver",
            LineItems = new List<BolLineItem>
            {
                new BolLineItem { BomId = "ELB-100", Description = "4\" Elbow", Quantity = 2, KittedLocation = "Pallet 1" }
            }
        };
        db.BillsOfLading.Add(northToSouthBol);
        await db.SaveChangesAsync();

        var shepSouthPage = new ShippingModel(db, new UserPersonaService("shep-south"));
        AttachHttpContext(shepSouthPage);

        // Read-only incoming visibility in OnGetAsync, CanModifyBol must be false
        await shepSouthPage.OnGetAsync();
        Assert.Single(shepSouthPage.BillsOfLading);
        Assert.False(shepSouthPage.CanModifyBol(shepSouthPage.BillsOfLading[0]));

        // All mutating & cross-yard stock endpoints return ForbidResult
        var editRes = await shepSouthPage.OnPostEditBolAsync(northToSouthBol.Id, null, "251078C", null, null, 1, "1", "Shiploose", "Elena", 1, 0, "Tamper");
        Assert.IsType<ForbidResult>(editRes);

        var signRes = await shepSouthPage.OnPostSignAndDispatchAsync(northToSouthBol.Id, null, "Driver", "Carrier", "T1", "Elena", "data:image/png;base64,iVBORw0KGgo=");
        Assert.IsType<ForbidResult>(signRes);

        var deductRes = await shepSouthPage.OnPostDeductInventoryAsync(northToSouthBol.Id);
        Assert.IsType<ForbidResult>(deductRes);

        var saveItemsRes = await shepSouthPage.OnPostSaveLineItemsAsync(northToSouthBol.Id, "[]");
        Assert.IsType<ForbidResult>(saveItemsRes);

        var createWrongOriginRes = await shepSouthPage.OnPostCreateBolAsync("251078C", null, null, 1, "1", "Shiploose", "Elena", 0, 0, null, originYard: "Shep North");
        Assert.IsType<ForbidResult>(createWrongOriginRes);

        var stockWrongYardRes = await shepSouthPage.OnGetAvailableStockAsync(null, "Shep North");
        Assert.IsType<ForbidResult>(stockWrongYardRes);

        // Verify BOL was NOT modified or dispatched
        var unchanged = await db.BillsOfLading.FindAsync(northToSouthBol.Id);
        Assert.Equal("Ready for Driver", unchanged!.Status);
        Assert.False(unchanged.InventoryDeducted);
    }

    [Fact]
    public async Task DraftBol_DoesNotStageInventory_UntilTransitionedToReadyForDriver()
    {
        var dbName = $"ShippingTest_DraftVsReady_{Guid.NewGuid()}";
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

        // 1. Create as Draft -> must NOT stage stock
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
            notes: "Draft BOL",
            status: "Draft",
            lineItemsJson: lineItemsJson,
            originYard: "Shep North",
            destinationYard: "Shep South",
            controlNumber: "10101A",
            stagingLocation: "Walkway");

        var bol = await db.BillsOfLading.Include(b => b.LineItems).SingleAsync();
        Assert.Equal("Draft", bol.Status);
        Assert.False(bol.InventoryStaged);
        Assert.False(bol.InventoryDeducted);
        Assert.Equal(0, await db.Materials.CountAsync(m => m.LinkedBolId == bol.Id));

        var service = new ShippingService(db);
        var availableWhileDraft = await service.GetAvailableShiplooseStockAsync("ELB-100", "Shep North");
        Assert.Equal(10, availableWhileDraft[0].AvailableOnHand);

        // 2. Transition Draft -> Ready for Driver -> must stage stock with SourceBolLineItemId
        await shippingPage.OnPostEditBolAsync(
            id: bol.Id,
            bolNumber: bol.BolNumber,
            jobNumber: bol.JobNumber,
            shipFrom: bol.ShipFrom,
            shipTo: bol.ShipTo,
            batchId: bol.BatchId,
            priorities: bol.Priorities,
            type: bol.Type,
            kitter: bol.Kitter,
            palletCount: bol.PalletCount,
            crateCount: bol.CrateCount,
            notes: "Ready now",
            status: "Ready for Driver",
            destinationYard: "Shep South",
            stagingLocation: "Walkway");

        var refreshed = await db.BillsOfLading.Include(b => b.LineItems).SingleAsync(b => b.Id == bol.Id);
        Assert.Equal("Ready for Driver", refreshed.Status);
        Assert.True(refreshed.InventoryStaged);
        Assert.False(refreshed.InventoryDeducted);

        var stagedRow = await db.Materials.SingleAsync(m => m.LinkedBolId == bol.Id);
        Assert.Equal("Staged", stagedRow.TransactionType);
        Assert.Equal(refreshed.LineItems[0].Id, stagedRow.SourceBolLineItemId);
        Assert.Equal(0, await db.ExpectedOrders.CountAsync());
    }

    [Fact]
    public async Task OverStaging_RejectsCreationAndUpdate_WhenRequestedExceedsAvailableOnHand()
    {
        var dbName = $"ShippingTest_OverStaging_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var service = new ShippingService(db);

        db.Materials.Add(new MaterialItem
        {
            JobNumber = "251078C",
            YardName = "Shep North",
            BinLocation = "1A11",
            BomId = "FLG-OVR",
            Description = "6\" Flange",
            QuantityReceived = 5,
            TransactionType = "Rec"
        });
        await db.SaveChangesAsync();

        var shippingPage = new ShippingModel(db, new UserPersonaService("shep-north"));
        AttachHttpContext(shippingPage);

        // 1. Try creating BOL requesting 8 EA when only 5 EA available -> rejected cleanly
        var tooMuchJson = JsonSerializer.Serialize(new[]
        {
            new BolLineItem { BomId = "FLG-OVR", Description = "6\" Flange", Quantity = 8, KittedLocation = "Pallet 1" }
        });

        await shippingPage.OnPostCreateBolAsync(
            jobNumber: "251078C", shipFrom: null, shipTo: "Cenovus", batchId: 1, priorities: "1",
            type: "Shiploose", kitter: "Marcus", palletCount: 0, crateCount: 0, notes: null,
            status: "Ready for Driver", lineItemsJson: tooMuchJson);

        Assert.Equal(0, await db.BillsOfLading.CountAsync());
        Assert.Contains("Insufficient stock", shippingPage.TempData["WarningMessage"]?.ToString());

        // 2. Stage BOL A for 4 EA -> succeeds, leaving 1 EA available
        var bolAJson = JsonSerializer.Serialize(new[]
        {
            new BolLineItem { BomId = "FLG-OVR", Description = "6\" Flange", Quantity = 4, KittedLocation = "Pallet 1" }
        });
        await shippingPage.OnPostCreateBolAsync(
            jobNumber: "251078C", shipFrom: null, shipTo: "Cenovus", batchId: 1, priorities: "1",
            type: "Shiploose", kitter: "Marcus", palletCount: 0, crateCount: 0, notes: null,
            status: "Ready for Driver", lineItemsJson: bolAJson);

        var bolA = await db.BillsOfLading.Include(b => b.LineItems).SingleAsync();
        Assert.Single(await service.GetAvailableShiplooseStockAsync("FLG-OVR", "Shep North"));
        Assert.Equal(1, (await service.GetAvailableShiplooseStockAsync("FLG-OVR", "Shep North"))[0].AvailableOnHand);

        // 3. Multi-BOL double-staging: BOL B requests 2 EA when only 1 EA remains -> rejected cleanly
        var bolBJson = JsonSerializer.Serialize(new[]
        {
            new BolLineItem { BomId = "FLG-OVR", Description = "6\" Flange", Quantity = 2, KittedLocation = "Pallet 1" }
        });
        await shippingPage.OnPostCreateBolAsync(
            jobNumber: "251078C", shipFrom: null, shipTo: "Cenovus", batchId: 2, priorities: "2",
            type: "Shiploose", kitter: "Marcus", palletCount: 0, crateCount: 0, notes: null,
            status: "Ready for Driver", lineItemsJson: bolBJson);

        Assert.Equal(1, await db.BillsOfLading.CountAsync());

        // 4. Updating BOL A to 6 EA fails (> 5 total), while updating BOL A to 5 EA succeeds (excludes its own 4 staged)
        var (failUpdate, failMsg) = await service.TryUpdateBolLineItemsAsync(bolA, new List<BolLineItem>
        {
            new BolLineItem { BomId = "FLG-OVR", Description = "6\" Flange", Quantity = 6, KittedLocation = "Pallet 1" }
        });
        Assert.False(failUpdate);
        Assert.Contains("Insufficient stock", failMsg);

        var (okUpdate, _) = await service.TryUpdateBolLineItemsAsync(bolA, new List<BolLineItem>
        {
            new BolLineItem { BomId = "FLG-OVR", Description = "6\" Flange", Quantity = 5, KittedLocation = "Pallet 1" }
        });
        Assert.True(okUpdate);
        Assert.Empty(await service.GetAvailableShiplooseStockAsync("FLG-OVR", "Shep North")); // 0 available, never negative
    }

    [Fact]
    public async Task PostDispatchLock_And_PackageCountMath_WorkCorrectly()
    {
        var dbName = $"ShippingTest_LockAndCounts_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var service = new ShippingService(db);

        db.Materials.Add(new MaterialItem
        {
            JobNumber = "251078C",
            YardName = "Shep North",
            BinLocation = "1A11",
            BomId = "BOLT-10",
            Description = "Stud Bolt",
            QuantityReceived = 20,
            TransactionType = "Rec"
        });

        var bol = new BillOfLading
        {
            BolNumber = "AO26.BOL401",
            JobNumber = "251078C",
            OriginYard = "Shep North",
            Priorities = "1",
            Type = "Shiploose",
            Kitter = "Marcus",
            Status = "Ready for Driver"
        };
        db.BillsOfLading.Add(bol);
        await db.SaveChangesAsync();

        // Add 2 Pallets & 1 Crate -> (2, 1)
        await service.UpdateBolLineItemsAsync(bol, new List<BolLineItem>
        {
            new BolLineItem { BomId = "BOLT-10", Description = "Stud Bolt", Quantity = 2, KittedLocation = "Pallet 1" },
            new BolLineItem { BomId = "BOLT-10", Description = "Stud Bolt", Quantity = 2, KittedLocation = "Pallet 2" },
            new BolLineItem { BomId = "BOLT-10", Description = "Stud Bolt", Quantity = 2, KittedLocation = "Crate 1" }
        });
        Assert.Equal(2, bol.PalletCount);
        Assert.Equal(1, bol.CrateCount);

        // Remove Pallet 2 and Crate 1 -> decrements to (1, 0)
        await service.UpdateBolLineItemsAsync(bol, new List<BolLineItem>
        {
            new BolLineItem { BomId = "BOLT-10", Description = "Stud Bolt", Quantity = 2, KittedLocation = "Pallet 1" }
        });
        Assert.Equal(1, bol.PalletCount);
        Assert.Equal(0, bol.CrateCount);

        // Remove all items -> decrements to (0, 0)
        await service.UpdateBolLineItemsAsync(bol, new List<BolLineItem>());
        Assert.Equal(0, bol.PalletCount);
        Assert.Equal(0, bol.CrateCount);

        // Re-add 1 item and dispatch
        await service.UpdateBolLineItemsAsync(bol, new List<BolLineItem>
        {
            new BolLineItem { BomId = "BOLT-10", Description = "Stud Bolt", Quantity = 3, KittedLocation = "Pallet 1" }
        });

        var shippingPage = new ShippingModel(db, new UserPersonaService("shep-north"));
        AttachHttpContext(shippingPage);

        await shippingPage.OnPostSignAndDispatchAsync(
            bol.Id, bol.BolNumber, "John Driver", "Alstar Fleet", "TRK-1", "Marcus", "data:image/png;base64,iVBORw0KGgo=");

        // Post-dispatch lock: SaveLineItems and EditBol changing yard/destination/status must be blocked
        var saveAfterDispatch = await shippingPage.OnPostSaveLineItemsAsync(bol.Id, "[]");
        Assert.IsType<BadRequestObjectResult>(saveAfterDispatch);

        await shippingPage.OnPostEditBolAsync(
            bol.Id, bol.BolNumber, bol.JobNumber, bol.ShipFrom, bol.ShipTo, bol.BatchId,
            bol.Priorities, bol.Type, bol.Kitter, 5, 5, "Attempted unlock",
            status: "Draft", destinationYard: "Fulton");

        var lockedBol = await db.BillsOfLading.Include(b => b.LineItems).SingleAsync(b => b.Id == bol.Id);
        Assert.Equal("Signed & Dispatched", lockedBol.Status);
        Assert.Null(lockedBol.DestinationYard);
        Assert.Single(lockedBol.LineItems);
        Assert.Contains("locked", shippingPage.TempData["WarningMessage"]?.ToString());
    }

    [Fact]
    public async Task SignatureDataUrlValidation_RejectsMaliciousNonPngXssPayloads()
    {
        var dbName = $"ShippingTest_XssSig_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var service = new ShippingService(db);

        var bol = new BillOfLading
        {
            BolNumber = "AO26.BOL501",
            JobNumber = "251078C",
            OriginYard = "Shep North",
            Priorities = "1",
            Kitter = "Marcus",
            Status = "Ready for Driver"
        };
        db.BillsOfLading.Add(bol);
        await db.SaveChangesAsync();

        var shippingPage = new ShippingModel(db, new UserPersonaService("shep-north"));
        AttachHttpContext(shippingPage);

        // Malicious payloads
        Assert.False(ShippingService.IsValidPngDataUrl("data:text/html,<script>alert(1)</script>"));
        Assert.False(ShippingService.IsValidPngDataUrl("data:image/svg+xml;base64,PHN2Zz4="));
        Assert.False(ShippingService.IsValidPngDataUrl("data:image/png;base64,iVBOR\" onerror=\"alert(1)"));

        bool svcRejected = await service.SignAndDispatchAsync(bol.Id, "Driver", "Carrier", "T1", "Marcus", "data:text/html,<script>alert(1)</script>");
        Assert.False(svcRejected);

        await shippingPage.OnPostSignAndDispatchAsync(bol.Id, bol.BolNumber, "Driver", "Carrier", "T1", "Marcus", "data:image/png;base64,bad\"onerror=alert(1)");
        Assert.Contains("Invalid driver signature", shippingPage.TempData["WarningMessage"]?.ToString());

        var unchanged = await db.BillsOfLading.FindAsync(bol.Id);
        Assert.Equal("Ready for Driver", unchanged!.Status);
        Assert.Null(unchanged.DriverSignatureDataUrl);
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

        var stagedRow = await db.Materials.SingleAsync(m => m.LinkedBolId == bol.Id);
        Assert.Equal("Staged", stagedRow.TransactionType);
        Assert.Equal("Staged for Shipping", stagedRow.Status);
        Assert.Equal("Shep North", stagedRow.YardName);
        Assert.Equal("Shep North", stagedRow.OriginYard);
        Assert.Equal("Shep South", stagedRow.DestinationYard);
        Assert.Equal("Walkway", stagedRow.BinLocation);
        Assert.Equal("1A11", stagedRow.PreviousBinLocation);
        Assert.Equal(bol.LineItems[0].Id, stagedRow.SourceBolLineItemId);
        Assert.Equal(4, stagedRow.QuantityReceived);

        var service = new ShippingService(db);
        var snStock = await service.GetAvailableShiplooseStockAsync("ELB-100", "Shep North");
        Assert.Single(snStock);
        Assert.Equal(6, snStock[0].AvailableOnHand);

        Assert.Equal(0, await db.ExpectedOrders.CountAsync());
    }

    [Fact]
    public async Task DriverSignsInterYardBol_TransitionsStagedToOutboundAndCreatesExpectedOrder_Idempotently()
    {
        var dbName = $"ShippingTest_DriverInterYard_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var service = new ShippingService(db);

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

        bool staged = await service.StageBolInventoryAsync(bol, "Walkway");
        Assert.True(staged);
        Assert.Equal(0, await db.ExpectedOrders.CountAsync());

        string sigUrl = "data:image/png;base64,iVBORw0KGgo=";
        bool signed1 = await service.SignAndDispatchAsync(
            bol.Id,
            driverName: "Mike Driver",
            carrierName: "Alstar Fleet",
            truckNumber: "Unit 77",
            shipperSignedBy: "Marcus Vance",
            signatureDataUrl: sigUrl);

        Assert.True(signed1);

        var refreshedBol = await db.BillsOfLading.Include(b => b.LineItems).SingleAsync(b => b.Id == bol.Id);
        Assert.Equal("Signed & Dispatched", refreshedBol.Status);
        Assert.True(refreshedBol.InventoryStaged);
        Assert.True(refreshedBol.InventoryDeducted);
        Assert.NotNull(refreshedBol.DriverSignedAt);

        var outboundRows = await db.Materials.Where(m => m.LinkedBolId == bol.Id).ToListAsync();
        Assert.Single(outboundRows);
        Assert.Equal("Outbound", outboundRows[0].TransactionType);
        Assert.Equal("Outbound - In Transit", outboundRows[0].Status);
        Assert.False(outboundRows[0].IsOutboundCleared);
        Assert.Equal("Shep North", outboundRows[0].OriginYard);
        Assert.Equal("Shep South", outboundRows[0].DestinationYard);
        Assert.Equal(refreshedBol.LineItems[0].Id, outboundRows[0].SourceBolLineItemId);

        var orders = await db.ExpectedOrders.Where(o => o.SourceBolId == bol.Id).ToListAsync();
        Assert.Single(orders);
        Assert.Equal("Shep South", orders[0].DestinationYard);
        Assert.Equal("Shep North", orders[0].OriginYard);
        Assert.Equal("In Transit", orders[0].YardStatus);
        Assert.Equal("Not Received", orders[0].ReceivingStatus);
        Assert.Equal("Inter-Yard Transfer", orders[0].ShipmentNature);
        Assert.Equal(bol.BolNumber, orders[0].BolNumber);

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
            BinLocation = "1W Pad",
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
                SourceLocation = "1W Pad",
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

        var bol = await db.BillsOfLading.Include(b => b.LineItems).SingleAsync();
        Assert.False(bol.IsInterYardTransfer);
        Assert.Equal("Shep South", bol.OriginYard);
        Assert.Null(bol.DestinationYard);

        var stagedRow = await db.Materials.SingleAsync(m => m.LinkedBolId == bol.Id);
        Assert.Equal("Staged", stagedRow.TransactionType);
        Assert.Equal(bol.LineItems[0].Id, stagedRow.SourceBolLineItemId);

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

        var shippedRows = await db.Materials.Where(m => m.LinkedBolId == bol.Id).ToListAsync();
        Assert.Single(shippedRows);
        Assert.Equal("Shipped", shippedRows[0].TransactionType);
        Assert.Equal("Shipped", shippedRows[0].Status);
        Assert.Equal(bol.LineItems[0].Id, shippedRows[0].SourceBolLineItemId);

        Assert.Equal(0, await db.ExpectedOrders.CountAsync());

        var remaining = await service.GetAvailableShiplooseStockAsync("FLG-101", "Shep South");
        Assert.Single(remaining);
        Assert.Equal(7, remaining[0].AvailableOnHand);
    }

    [Fact]
    public async Task ClientAndJobScope_FiltersBolQueueAndKpiCounts_Correctly()
    {
        var dbName = $"ShippingTest_ClientJobScope_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);

        db.BillsOfLading.AddRange(
            new BillOfLading { BolNumber = "AO26.BOL601", JobNumber = "251078C", OriginYard = "Shep North", Priorities = "1", Kitter = "Marcus", Type = "Shiploose", PalletCount = 2, Status = "Ready for Driver" },
            new BillOfLading { BolNumber = "AO26.BOL602", JobNumber = "251082C", OriginYard = "Shep North", Priorities = "2", Kitter = "Marcus", Type = "Assembly", PalletCount = 3, Status = "Signed & Dispatched" },
            new BillOfLading { BolNumber = "AO26.BOL603", JobNumber = "261073C", OriginYard = "Shep North", Priorities = "3", Kitter = "Marcus", Type = "Shiploose", PalletCount = 1, Status = "Draft" }
        );
        await db.SaveChangesAsync();

        // 1. Client-level view (CNRL -> includes 251078C & 251082C, excludes Cenovus 261073C)
        var cnrlClientPage = new ShippingModel(db, new UserPersonaService("shep-north", activeClient: "CNRL", activeJob: null));
        AttachHttpContext(cnrlClientPage);
        await cnrlClientPage.OnGetAsync();

        Assert.Equal(2, cnrlClientPage.TotalBolsCount);
        Assert.Equal(5, cnrlClientPage.TotalPalletsCount);
        Assert.Equal(1, cnrlClientPage.ReadyForDriverCount);
        Assert.Equal(1, cnrlClientPage.DispatchedCount);
        Assert.Equal(0, cnrlClientPage.DraftCount);
        Assert.DoesNotContain(cnrlClientPage.BillsOfLading, b => b.JobNumber == "261073C");

        // 2. Job-level view (CNRL -> 251078C only)
        var cnrlJobPage = new ShippingModel(db, new UserPersonaService("shep-north", activeClient: "CNRL", activeJob: "251078C"));
        AttachHttpContext(cnrlJobPage);
        await cnrlJobPage.OnGetAsync();

        Assert.Single(cnrlJobPage.BillsOfLading);
        Assert.Equal("AO26.BOL601", cnrlJobPage.BillsOfLading[0].BolNumber);
        Assert.Equal(1, cnrlJobPage.TotalBolsCount);
        Assert.Equal(2, cnrlJobPage.TotalPalletsCount);

        // 3. Client-level view (Cenovus -> 261073C only)
        var cenovusPage = new ShippingModel(db, new UserPersonaService("shep-north", activeClient: "Cenovus", activeJob: null));
        AttachHttpContext(cenovusPage);
        await cenovusPage.OnGetAsync();

        Assert.Single(cenovusPage.BillsOfLading);
        Assert.Equal("AO26.BOL603", cenovusPage.BillsOfLading[0].BolNumber);
        Assert.Equal(1, cenovusPage.TotalBolsCount);
        Assert.Equal(1, cenovusPage.DraftCount);
    }

    [Fact]
    public async Task ColumnHeaderSorting_TogglesAscAndDescAcrossBolColumns()
    {
        var dbName = $"ShippingTest_Sorting_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);

        db.BillsOfLading.AddRange(
            new BillOfLading { BolNumber = "AO26.BOL702", JobNumber = "251078C", OriginYard = "Shep North", Priorities = "2", Kitter = "Kris", PalletCount = 5, CrateCount = 1, Status = "Ready for Driver", DateCreated = new DateTime(2026, 11, 2) },
            new BillOfLading { BolNumber = "AO26.BOL701", JobNumber = "251078C", OriginYard = "Shep North", Priorities = "1", Kitter = "Aaron", PalletCount = 1, CrateCount = 3, Status = "Draft", DateCreated = new DateTime(2026, 11, 1) },
            new BillOfLading { BolNumber = "AO26.BOL703", JobNumber = "251078C", OriginYard = "Shep North", Priorities = "3", Kitter = "Marcus", PalletCount = 3, CrateCount = 2, Status = "Signed & Dispatched", DateCreated = new DateTime(2026, 11, 3) }
        );
        await db.SaveChangesAsync();

        var page = new ShippingModel(db, new UserPersonaService("dev-admin"));
        AttachHttpContext(page);

        // Sort by BOL Number ascending
        page.SortBy = "bolnumber";
        page.SortDir = "asc";
        await page.OnGetAsync();
        Assert.Equal(new[] { "AO26.BOL701", "AO26.BOL702", "AO26.BOL703" }, page.BillsOfLading.Select(b => b.BolNumber).ToArray());
        Assert.Equal("▲", page.SortIndicator("bolnumber"));
        Assert.Equal("desc", page.NextSortDir("bolnumber"));
        Assert.Equal("asc", page.NextSortDir("pallets"));

        // Sort by BOL Number descending
        page.SortDir = "desc";
        await page.OnGetAsync();
        Assert.Equal(new[] { "AO26.BOL703", "AO26.BOL702", "AO26.BOL701" }, page.BillsOfLading.Select(b => b.BolNumber).ToArray());
        Assert.Equal("▼", page.SortIndicator("bolnumber"));
        Assert.Equal("asc", page.NextSortDir("bolnumber"));

        // Sort by Pallets ascending & descending
        page.SortBy = "pallets";
        page.SortDir = "asc";
        await page.OnGetAsync();
        Assert.Equal(new[] { 1, 3, 5 }, page.BillsOfLading.Select(b => b.PalletCount).ToArray());

        page.SortDir = "desc";
        await page.OnGetAsync();
        Assert.Equal(new[] { 5, 3, 1 }, page.BillsOfLading.Select(b => b.PalletCount).ToArray());

        // Sort by Kitter ascending & descending
        page.SortBy = "kitter";
        page.SortDir = "asc";
        await page.OnGetAsync();
        Assert.Equal(new[] { "Aaron", "Kris", "Marcus" }, page.BillsOfLading.Select(b => b.Kitter).ToArray());

        page.SortDir = "desc";
        await page.OnGetAsync();
        Assert.Equal(new[] { "Marcus", "Kris", "Aaron" }, page.BillsOfLading.Select(b => b.Kitter).ToArray());
    }

    [Theory]
    [InlineData("261037C", "CONOCO")]
    [InlineData("261030C", "Enbridge")]
    [InlineData("261073C", "Cenovus")]
    public async Task SignAndDispatch_InterYardTransfer_InfersTrueClientNameOnExpectedOrder(string jobNumber, string expectedClient)
    {
        var dbName = $"ShippingTest_ClientInference_{jobNumber}_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var service = new ShippingService(db);

        db.Materials.Add(new MaterialItem
        {
            JobNumber = jobNumber,
            YardName = "Shep North",
            BinLocation = "1A11",
            BomId = "FLG-CLNT",
            Description = "2\" 150# Flange",
            QuantityReceived = 20,
            TransactionType = "Rec"
        });

        var bol = new BillOfLading
        {
            BolNumber = "AO26.BOL801",
            JobNumber = jobNumber,
            OriginYard = "Shep North",
            DestinationYard = "Shep South",
            Priorities = "101",
            Type = "Shiploose",
            Kitter = "Marcus Vance",
            PalletCount = 1,
            Status = "Ready for Driver",
            LineItems = new List<BolLineItem>
            {
                new BolLineItem { BomId = "FLG-CLNT", Description = "2\" 150# Flange", Quantity = 4, SourceLocation = "1A11", KittedLocation = "Pallet 1" }
            }
        };
        db.BillsOfLading.Add(bol);
        await db.SaveChangesAsync();

        await service.StageBolInventoryAsync(bol, "Walkway");
        bool dispatched = await service.SignAndDispatchAsync(
            bol.Id, "Driver Test", "Alstar Fleet", "Unit 12", "Marcus Vance",
            "data:image/png;base64,iVBORw0KGgo=");

        Assert.True(dispatched);
        var expectedOrder = await db.ExpectedOrders.SingleAsync(o => o.SourceBolId == bol.Id);
        Assert.Equal(expectedClient, expectedOrder.ClientName);
        Assert.Equal("Shep North", expectedOrder.OriginYard);
        Assert.Equal("Shep South", expectedOrder.DestinationYard);
    }

    [Fact]
    public async Task MockDataSeeder_BuildsAllTransferTemplatesAndMultiClientBols_AcrossAllFourYards()
    {
        var now = new DateTime(2026, 11, 29, 10, 0, 0);
        var seededBols = ShippingMockDataSeeder.BuildActiveJobsMockBols(now);

        Assert.Equal(25, seededBols.Count); // 5 inter-yard templates (BOL101..105) + all 20 remaining active jobs (BOL110..129)
        Assert.All(seededBols, b =>
        {
            Assert.Equal(0, b.Id);
            Assert.NotEmpty(b.LineItems);
            Assert.All(b.LineItems, li =>
            {
                Assert.Equal(0, li.Id);
                Assert.Equal(0, li.BillOfLadingId);
                Assert.Equal(b.BolNumber, li.BolNumber);
            });
        });

        // Verify all 5 inter-yard templates match canonical BOL-{Job6}-{Orig}-{Dest}-0001 format
        var templateNumbers = ActiveJobsCatalog.GetInterYardTransferTemplates("26")
            .Select(t => t.BolNumber)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var bolNum in templateNumbers)
        {
            var tplBol = Assert.Single(seededBols, b => b.BolNumber == bolNum);
            Assert.StartsWith("BOL-", tplBol.BolNumber);
            Assert.Equal("Signed & Dispatched", tplBol.Status);
            Assert.True(tplBol.IsInterYardTransfer);
            Assert.True(tplBol.InventoryStaged);
            Assert.True(tplBol.InventoryDeducted);
        }

        // Verify 20 non-template job BOLs: canonical BOL- syntax, Draft unstaged, Ready staged, qty <= 25% InitialStockQty
        var batchBols = seededBols.Where(b => !templateNumbers.Contains(b.BolNumber)).ToList();
        Assert.Equal(20, batchBols.Count);
        Assert.All(batchBols, b => Assert.StartsWith("BOL-", b.BolNumber));
        Assert.Contains(batchBols, b => b.Status == "Draft" && !b.InventoryStaged && !b.InventoryDeducted);
        Assert.Contains(batchBols, b => b.Status == "Ready for Driver" && b.InventoryStaged && !b.InventoryDeducted);

        // Verify all 25/25 active jobs from ActiveJobsCatalog are covered
        var coveredJobs = seededBols.Select(b => b.JobNumber).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var activeJob in ActiveJobsCatalog.Jobs)
        {
            Assert.Contains(activeJob.JobNumber, coveredJobs);
        }

        foreach (var b in batchBols)
        {
            var jobDef = ActiveJobsCatalog.FindByJob(b.JobNumber);
            Assert.NotNull(jobDef);
            decimal totalQty = b.LineItems.Sum(l => l.Quantity);
            Assert.True(totalQty <= jobDef!.InitialStockQty * 0.25m,
                $"BOL {b.BolNumber} qty {totalQty} exceeds 25% of {jobDef.InitialStockQty} for {jobDef.JobNumber}");
        }

        // Verify all 7 clients and all 4 yards are covered across seeded BOLs
        var clientsCovered = seededBols
            .Select(b => UserPersonaService.InferClientForJob(b.JobNumber))
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var client in ActiveJobsCatalog.AllClients)
        {
            Assert.Contains(client, clientsCovered, StringComparer.OrdinalIgnoreCase);
        }

        var originYardsCovered = seededBols.Select(b => b.OriginYard).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var yard in UserPersonaService.AllYards)
        {
            Assert.Contains(yard, originYardsCovered, StringComparer.OrdinalIgnoreCase);
        }

        // Verify 4-yard persona isolation in ShippingModel when seeded into DB
        var dbName = $"ShippingTest_SeederIsolation_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        db.BillsOfLading.AddRange(seededBols);
        await db.SaveChangesAsync();

        foreach (var personaId in new[] { "shep-north", "shep-south", "fulton", "leduc" })
        {
            var personaSvc = new UserPersonaService(personaId);
            var page = new ShippingModel(db, personaSvc);
            AttachHttpContext(page);
            await page.OnGetAsync();

            Assert.NotEmpty(page.BillsOfLading);
            Assert.All(page.BillsOfLading, b =>
            {
                bool allowed = personaSvc.CanAccessYard(b.OriginYard) ||
                               (b.IsInterYardTransfer && personaSvc.CanAccessYard(b.DestinationYard));
                Assert.True(allowed, $"Persona {personaId} should not see BOL {b.BolNumber} ({b.OriginYard} -> {b.DestinationYard})");
            });
        }
    }

    [Fact]
    public async Task JobScopedStockValidation_And_StockPicker_PreventCrossJobBorrowing()
    {
        var dbName = $"ShippingTest_JobScopedStock_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var service = new ShippingService(db);

        // Same BOM ID in Shep North across two different clients/jobs: CONOCO (10 EA) vs CNRL (4 EA)
        db.Materials.AddRange(
            new MaterialItem
            {
                JobNumber = "261037C",
                YardName = "Shep North",
                BinLocation = "1A11",
                BomId = "FLG-SHARED",
                Description = "2\" Shared Flange",
                QuantityReceived = 10,
                TransactionType = "Rec"
            },
            new MaterialItem
            {
                JobNumber = "251078C",
                YardName = "Shep North",
                BinLocation = "1A11",
                BomId = "FLG-SHARED",
                Description = "2\" Shared Flange",
                QuantityReceived = 4,
                TransactionType = "Rec"
            });
        await db.SaveChangesAsync();

        // 1. ValidateStockForLineItemsAsync for CNRL 251078C requesting 6 EA MUST FAIL (only 4 EA belong to 251078C)
        var (cnrlOk, cnrlErr) = await service.ValidateStockForLineItemsAsync(
            "Shep North",
            new[] { new BolLineItem { BomId = "FLG-SHARED", Description = "2\" Shared Flange", Quantity = 6 } },
            bolJobNumber: "251078C");
        Assert.False(cnrlOk);
        Assert.Contains("251078C", cnrlErr);

        // 2. ValidateStockForLineItemsAsync for CONOCO 261037C requesting 6 EA MUST SUCCEED (10 EA belong to 261037C)
        var (conocoOk, _) = await service.ValidateStockForLineItemsAsync(
            "Shep North",
            new[] { new BolLineItem { BomId = "FLG-SHARED", Description = "2\" Shared Flange", Quantity = 6 } },
            bolJobNumber: "261037C");
        Assert.True(conocoOk);

        // 3. OnGetAvailableStockAsync scoped to CONOCO returns ONLY 261037C (10 EA), never CNRL 251078C
        var conocoPage = new ShippingModel(db, new UserPersonaService("shep-north", activeClient: "CONOCO", activeJob: null));
        AttachHttpContext(conocoPage);
        var jsonRes = await conocoPage.OnGetAvailableStockAsync("FLG-SHARED", null) as JsonResult;
        var stockItems = Assert.IsType<List<AvailableStockItem>>(jsonRes!.Value);
        Assert.Single(stockItems);
        Assert.Equal("261037C", stockItems[0].JobNumber);
        Assert.Equal(10m, stockItems[0].AvailableOnHand);
    }

    [Fact]
    public async Task CreatePickList_WithStockAndCustomLines_PersistsBolAndLinkedKittingEntry_AndEnforcesSingleJobRule()
    {
        var dbName = $"ShippingTest_PickListCreate_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var kitterPersona = new UserPersonaService("shep-north-kitter");

        db.Materials.AddRange(
            new MaterialItem
            {
                JobNumber = "251078C",
                YardName = "Shep North",
                BinLocation = "1A11",
                BomId = "FLG-251078",
                Description = "2\" 150# RFWN Flange",
                QuantityReceived = 10,
                HeatNumber = "HT-CNRL-01",
                TransactionType = "Rec"
            },
            new MaterialItem
            {
                JobNumber = "261037C",
                YardName = "Shep North",
                BinLocation = "2B14",
                BomId = "VLV-261037",
                Description = "3\" Ball Valve",
                QuantityReceived = 6,
                HeatNumber = "HT-CON-02",
                TransactionType = "Rec"
            });
        await db.SaveChangesAsync();

        var conocoStockMat = await db.Materials.FirstAsync(m => m.JobNumber == "261037C");
        var cnrlStockMat = await db.Materials.FirstAsync(m => m.JobNumber == "251078C");

        var page = new ShippingModel(db, kitterPersona);
        AttachHttpContext(page);

        // 1. Cross-job non-custom items MUST fail single-job validation
        var mixedLinesJson = JsonSerializer.Serialize(new[]
        {
            new PickListLineInput { SourceMaterialItemId = cnrlStockMat.Id, BomId = cnrlStockMat.BomId, Description = cnrlStockMat.Description, Quantity = 2, IsCustomLine = false },
            new PickListLineInput { SourceMaterialItemId = conocoStockMat.Id, BomId = conocoStockMat.BomId, Description = conocoStockMat.Description, Quantity = 1, IsCustomLine = false }
        });
        var mixedRes = await page.OnPostCreatePickListAsync(
            jobNumber: "251078C",
            originYard: "Shep North",
            destinationDepartment: "Driver / External Client",
            destinationYard: null,
            shipTo: "CNRL",
            type: "Shiploose",
            priorities: "101",
            controlNumber: null,
            notes: "Mixed test",
            linesJson: mixedLinesJson);
        Assert.IsType<BadRequestObjectResult>(mixedRes);

        // 2. Same-job stock + Custom Line (IsCustomLine = true) succeeds and leaves AvailableOnHand untouched
        var validLinesJson = JsonSerializer.Serialize(new[]
        {
            new PickListLineInput { SourceMaterialItemId = cnrlStockMat.Id, BomId = cnrlStockMat.BomId, Description = cnrlStockMat.Description, Quantity = 4, IsCustomLine = false },
            new PickListLineInput { BomId = "CUSTOM-SPOOL", Description = "Manual Painted Support Bracket", Quantity = 2, Unit = "EA", IsCustomLine = true }
        });
        var okRes = await page.OnPostCreatePickListAsync(
            jobNumber: "251078C",
            originYard: "Shep North",
            destinationDepartment: "Fabrication",
            destinationYard: null,
            shipTo: "Fabrication",
            type: "Shiploose",
            priorities: "101",
            controlNumber: "CTRL-99",
            notes: "Priority kit",
            linesJson: validLinesJson);
        Assert.IsType<JsonResult>(okRes);

        var bol = await db.BillsOfLading.Include(b => b.LineItems).SingleAsync();
        Assert.Equal("Pick List", bol.Status);
        Assert.Equal("Open - Pending Kitting", bol.PickListStatus);
        Assert.Equal("Fabrication", bol.DestinationDepartment);
        Assert.NotNull(bol.KittingLogEntryId);
        Assert.Equal(2, bol.LineItems.Count);
        Assert.Contains(bol.LineItems, l => l.IsCustomLine && l.BomId == "CUSTOM-SPOOL");
        Assert.False(bol.InventoryStaged);

        var kEntry = await db.KittingLogs.Include(k => k.LineItems).SingleAsync();
        Assert.Equal(bol.Id, kEntry.BillOfLadingId);
        Assert.Equal(2, kEntry.LineItems.Count);

        // Available stock remains 10 until Kitter actually picks in Kitting Log
        var stockCheck = await page.OnGetAvailableStockAsync(null, "Shep North", "251078C") as JsonResult;
        var stockItems = Assert.IsType<List<AvailableStockItem>>(stockCheck!.Value);
        Assert.Single(stockItems);
        Assert.Equal(10m, stockItems[0].AvailableOnHand);
    }

    [Fact]
    public async Task AdminEditPickList_LiveUpdatesBeforeSubmit_AndLocksAfterStagedPendingAdminReview()
    {
        var dbName = $"ShippingTest_PickListLiveEdit_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var adminPersona = new UserPersonaService("shep-north");
        var kitterPersona = new UserPersonaService("shep-north-kitter");

        var mat = new MaterialItem
        {
            JobNumber = "251078C",
            YardName = "Shep North",
            BinLocation = "1A11",
            BomId = "FLG-EDIT",
            Description = "4\" 300# Flange",
            QuantityReceived = 12,
            HeatNumber = "HT-EDIT-1",
            TransactionType = "Rec"
        };
        db.Materials.Add(mat);
        await db.SaveChangesAsync();

        var shippingService = new ShippingService(db);
        var syncService = new KittingSyncService(db, shippingService);
        var (createdOk, _, bol, kEntry) = await syncService.CreatePickListAsync(new PickListCreateRequest
        {
            JobNumber = "251078C",
            OriginYard = "Shep North",
            DestinationDepartment = "Driver / External Client",
            Priorities = "101",
            Lines = new List<PickListLineInput>
            {
                new() { SourceMaterialItemId = mat.Id, BomId = mat.BomId, Description = mat.Description, Quantity = 3, IsCustomLine = false }
            }
        }, adminPersona);
        Assert.True(createdOk);

        var adminPage = new ShippingModel(db, adminPersona, syncService);
        AttachHttpContext(adminPage);

        // 1. Live Admin Edit before Kitter Staged Submit succeeds and bumps RevisionVersion
        var existingKLine = await db.KittingLines.SingleAsync();
        var editLinesJson = JsonSerializer.Serialize(new[]
        {
            new PickListLineInput { ExistingKittingLineId = existingKLine.Id, SourceMaterialItemId = mat.Id, BomId = mat.BomId, Description = mat.Description, Quantity = 6, IsCustomLine = false },
            new PickListLineInput { BomId = "CUSTOM-KIT", Description = "Extra Bolt Pack", Quantity = 1, Unit = "BOX", IsCustomLine = true }
        });
        var editRes = await adminPage.OnPostEditPickListAsync(
            bolId: bol!.Id,
            jobNumber: "251078C",
            destinationDepartment: "Driver / External Client",
            destinationYard: null,
            shipTo: "CNRL",
            type: "Shiploose",
            priorities: "101",
            controlNumber: null,
            notes: "Revised qty",
            linesJson: editLinesJson);
        Assert.IsType<JsonResult>(editRes);

        var revBol = await db.BillsOfLading.Include(b => b.LineItems).SingleAsync(b => b.Id == bol.Id);
        Assert.Equal(2, revBol.RevisionVersion);
        Assert.Equal(2, revBol.LineItems.Count);
        Assert.Contains(revBol.LineItems, l => l.BomId == "FLG-EDIT" && l.Quantity == 6m && l.WasModifiedByAdmin);
        Assert.Contains(revBol.LineItems, l => l.BomId == "CUSTOM-KIT" && l.Quantity == 1m && l.WasAddedByAdmin);

        // 2. Kitter picks all active lines & submits Pick List to Staged - Pending Admin Review
        var activeKLines = await db.KittingLines.Where(k => k.KittingLogEntryId == kEntry!.Id && !k.WasRemovedByAdmin).ToListAsync();
        var pickUpdates = activeKLines.Select(kl => new KittingPickLineUpdate
        {
            KittingLineItemId = kl.Id,
            QuantityPicked = kl.QuantityOrdered,
            KitContainerType = "Pallet",
            KitLocation = "Pallet 1",
            StageBaseLocation = "Walkway"
        }).ToList();
        var (pickOk, pickErr, _) = await syncService.UpdatePickProgressAsync(kEntry!.Id, pickUpdates, kitterPersona);
        Assert.True(pickOk, pickErr);
        var (submitOk, submitErr) = await syncService.SubmitStagedKittingAsync(kEntry.Id, kitterPersona);
        Assert.True(submitOk, submitErr);

        // 3. Admin live edit MUST now be rejected (locked once staged for review)
        var lockedEditRes = await adminPage.OnPostEditPickListAsync(
            bolId: bol.Id,
            jobNumber: "251078C",
            destinationDepartment: "Driver / External Client",
            destinationYard: null,
            shipTo: "CNRL",
            type: "Shiploose",
            priorities: "101",
            controlNumber: null,
            notes: "Locked edit attempt",
            linesJson: editLinesJson);
        Assert.IsType<BadRequestObjectResult>(lockedEditRes);

        // 4. Direct OnPostSaveLineItemsAsync overwrite MUST also be blocked on Pick List BOLs
        var overwriteRes = await adminPage.OnPostSaveLineItemsAsync(bol.Id, "[]");
        Assert.IsType<BadRequestObjectResult>(overwriteRes);
    }

    [Fact]
    public async Task StagingLocationValidation_RequiresDetailForWarehouseBin_AndAcceptsCanonicalLocations()
    {
        var dbName = $"ShippingTest_YardLoc_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var adminPage = new ShippingModel(db, new UserPersonaService("shep-north"));
        AttachHttpContext(adminPage);

        db.Materials.Add(new MaterialItem
        {
            JobNumber = "251078C",
            YardName = "Shep North",
            BinLocation = "1A11",
            BomId = "FLG-LOC",
            Description = "2\" Flange",
            QuantityReceived = 5,
            TransactionType = "Rec"
        });
        await db.SaveChangesAsync();

        var itemsJson = JsonSerializer.Serialize(new[]
        {
            new BolLineItem { BomId = "FLG-LOC", Description = "2\" Flange", Quantity = 2, KittedLocation = "Pallet 1" }
        });

        // Missing bin detail for Warehouse Bin -> rejected, no BOL created
        await adminPage.OnPostCreateBolAsync(
            jobNumber: "251078C", shipFrom: null, shipTo: "CNRL", batchId: 1, priorities: "101",
            type: "Shiploose", kitter: "Marcus Vance", palletCount: 1, crateCount: 0, notes: null,
            status: "Ready for Driver", lineItemsJson: itemsJson, originYard: "Shep North",
            stagingLocation: "Warehouse Bin", stagingLocationDetail: "");
        Assert.Empty(await db.BillsOfLading.ToListAsync());

        // Valid detail for Warehouse Bin -> succeeds and formats "Warehouse Bin: 1C23"
        await adminPage.OnPostCreateBolAsync(
            jobNumber: "251078C", shipFrom: null, shipTo: "CNRL", batchId: 1, priorities: "101",
            type: "Shiploose", kitter: "Marcus Vance", palletCount: 1, crateCount: 0, notes: null,
            status: "Ready for Driver", lineItemsJson: itemsJson, originYard: "Shep North",
            stagingLocation: "Warehouse Bin", stagingLocationDetail: "1C23");

        var created = await db.BillsOfLading.SingleAsync();
        Assert.Equal("Ready for Driver", created.Status);
        var staged = await db.Materials.SingleAsync(m => m.LinkedBolId == created.Id && m.TransactionType == "Staged");
        Assert.Equal("Warehouse Bin: 1C23", staged.BinLocation);
    }

    [Fact]
    public async Task CustodyExitAuthorizationMatrix_EnforcesForbidForFloorWorkers_AndAllowsYardAdminAfterApproval()
    {
        var dbName = $"ShippingTest_AuthMatrix_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);

        var mat = new MaterialItem
        {
            JobNumber = "251078C",
            YardName = "Shep North",
            BinLocation = "1A11",
            BomId = "FLG-AUTH",
            Description = "2\" Auth Flange",
            QuantityReceived = 10,
            TransactionType = "Rec"
        };
        db.Materials.Add(mat);
        await db.SaveChangesAsync();

        var syncService = new KittingSyncService(db, new ShippingService(db));
        var kitterSvc = new UserPersonaService("shep-north-kitter");
        var (_, _, pickBol, kEntry) = await syncService.CreatePickListAsync(new PickListCreateRequest
        {
            JobNumber = "251078C",
            OriginYard = "Shep North",
            DestinationDepartment = "Driver / External Client",
            Priorities = "101",
            Lines = new List<PickListLineInput>
            {
                new() { SourceMaterialItemId = mat.Id, BomId = mat.BomId, Description = mat.Description, Quantity = 2, IsCustomLine = false }
            }
        }, kitterSvc);

        var readyBol = new BillOfLading
        {
            BolNumber = "AO26.BOL990",
            JobNumber = "251078C",
            OriginYard = "Shep North",
            Priorities = "101",
            Type = "Shiploose",
            Kitter = "Marcus Vance",
            Status = "Ready for Driver"
        };
        db.BillsOfLading.Add(readyBol);
        await db.SaveChangesAsync();

        var pickLinesJson = JsonSerializer.Serialize(new[]
        {
            new PickListLineInput { SourceMaterialItemId = mat.Id, BomId = mat.BomId, Description = mat.Description, Quantity = 3, IsCustomLine = false }
        });

        // All 3 floor worker categories (Unloader, Receiver, Kitter) receive 403 Forbid on custody-exit & Admin edit actions
        foreach (var floorPersonaId in new[] { "shep-north-unloader", "shep-north-receiver", "shep-north-kitter" })
        {
            var floorPage = new ShippingModel(db, new UserPersonaService(floorPersonaId), syncService);
            AttachHttpContext(floorPage);

            Assert.IsType<ForbidResult>(await floorPage.OnPostEditPickListAsync(
                pickBol!.Id, "251078C", "Driver / External Client", null, "CNRL", "Shiploose", "101", null, null, pickLinesJson));
            Assert.IsType<ForbidResult>(await floorPage.OnPostEditBolAsync(
                readyBol.Id, null, "251078C", null, "CNRL", 1, "101", "Shiploose", "Floor", 0, 0, null));
            Assert.IsType<ForbidResult>(await floorPage.OnPostSaveLineItemsAsync(readyBol.Id, "[]"));
            Assert.IsType<ForbidResult>(await floorPage.OnPostCreateBolAsync(
                "251078C", null, "CNRL", 1, "101", "Shiploose", "Floor", 0, 0, null, status: "Ready for Driver"));
            Assert.IsType<ForbidResult>(await floorPage.OnPostSignAndDispatchAsync(
                readyBol.Id, readyBol.BolNumber, "Driver", "Carrier", "T1", "Floor", "data:image/png;base64,iVBORw0KGgo="));
            Assert.IsType<ForbidResult>(await floorPage.OnPostDeductInventoryAsync(readyBol.Id));

            // Floor role CAN still create a Draft BOL via OnPostCreateBolAsync
            var draftRes = await floorPage.OnPostCreateBolAsync(
                "251078C", null, "CNRL", 1, "101", "Shiploose", "Floor", 0, 0, null, status: "Draft");
            Assert.IsType<RedirectToPageResult>(draftRes);
        }

        // Yard Admin CANNOT dispatch a Pick List before it is Staged & Admin-approved
        var adminSvc = new UserPersonaService("shep-north");
        var adminPage = new ShippingModel(db, adminSvc, syncService);
        AttachHttpContext(adminPage);

        await adminPage.OnPostSignAndDispatchAsync(
            pickBol!.Id, pickBol.BolNumber, "Driver", "Alstar", "T-10", null, "data:image/png;base64,iVBORw0KGgo=");
        var stillPickList = await db.BillsOfLading.AsNoTracking().SingleAsync(b => b.Id == pickBol.Id);
        Assert.Equal("Pick List", stillPickList.Status);

        // Kitter saves & submits -> Yard Admin approves -> Yard Admin dispatches (records CurrentPersona.DisplayName)
        var kLine = await db.KittingLines.SingleAsync(k => k.KittingLogEntryId == kEntry!.Id);
        var (updOk, updErr, _) = await syncService.UpdatePickProgressAsync(kEntry!.Id, new[]
        {
            new KittingPickLineUpdate
            {
                KittingLineItemId = kLine.Id,
                QuantityPicked = 2m,
                KitContainerType = "Pallet",
                KitLocation = "Pallet 1",
                StageBaseLocation = "Walkway"
            }
        }, kitterSvc);
        Assert.True(updOk, updErr);
        var (subOk, subErr) = await syncService.SubmitStagedKittingAsync(kEntry.Id, kitterSvc);
        Assert.True(subOk, subErr);
        var (approvedOk, approveErr) = await syncService.ApproveDepartmentExitAsync(
            kEntry.Id,
            "Driver / External Client",
            "Driver Dave",
            "Approved for driver exit",
            adminSvc);
        Assert.True(approvedOk, approveErr);

        await adminPage.OnPostSignAndDispatchAsync(
            pickBol.Id, pickBol.BolNumber, "Driver Dave", "Alstar Transport", "TRK-55", null, "data:image/png;base64,iVBORw0KGgo=");

        var dispatched = await db.BillsOfLading.AsNoTracking().SingleAsync(b => b.Id == pickBol.Id);
        Assert.Equal("Signed & Dispatched", dispatched.Status);
        Assert.Equal("Marcus Vance", dispatched.ShipperSignedBy);
        Assert.True(dispatched.InventoryDeducted);
    }

    [Fact]
    public async Task OnPostEditBolAsync_AllowsNotesUpdateOnDispatchedBol_AndRelocatesStagedBinWithoutLineItemsJson()
    {
        var dbName = $"ShippingTest_EditNotesAndRelocate_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var adminSvc = new UserPersonaService("shep-north");
        var adminPage = new ShippingModel(db, adminSvc);
        AttachHttpContext(adminPage);

        db.Materials.Add(new MaterialItem
        {
            JobNumber = "251078C",
            YardName = "Shep North",
            BomId = "VLV-RELOC",
            Description = "2\" Gate Valve",
            QuantityReceived = 10,
            TransactionType = "Rec",
            BinLocation = "Warehouse Bin: 1A11"
        });

        var readyBol = new BillOfLading
        {
            BolNumber = "AO26.BOL910",
            JobNumber = "251078C",
            OriginYard = "Shep North",
            ShipTo = "CNRL",
            Priorities = "101",
            Type = "Shiploose",
            Kitter = "Marcus Vance",
            Status = "Ready for Driver",
            LineItems =
            {
                new BolLineItem { BolNumber = "AO26.BOL910", BomId = "VLV-RELOC", Description = "2\" Gate Valve", Quantity = 4, KittedLocation = "Pallet 1" }
            }
        };
        var dispatchedBol = new BillOfLading
        {
            BolNumber = "AO26.BOL911",
            JobNumber = "251078C",
            OriginYard = "Shep North",
            ShipTo = "CNRL",
            Priorities = "101",
            Type = "Shiploose",
            Kitter = "Marcus Vance",
            Status = "Signed & Dispatched",
            InventoryDeducted = true,
            Notes = "Original dispatch note"
        };
        db.BillsOfLading.AddRange(readyBol, dispatchedBol);
        await db.SaveChangesAsync();

        var shippingSvc = new ShippingService(db);
        await shippingSvc.TryStageBolInventoryAsync(readyBol, "Walkway");

        // 1. Admin moves Ready for Driver staged load to Warehouse Floor: Aisle 2 without resending lineItemsJson
        await adminPage.OnPostEditBolAsync(
            id: readyBol.Id,
            bolNumber: readyBol.BolNumber,
            jobNumber: "251078C",
            shipFrom: readyBol.ShipFrom,
            shipTo: "CNRL",
            batchId: 0,
            priorities: "101",
            type: "Shiploose",
            kitter: "Marcus Vance",
            palletCount: 1,
            crateCount: 0,
            notes: "Moved to Aisle 2",
            status: "Ready for Driver",
            lineItemsJson: null,
            stagingLocation: "Warehouse Floor",
            stagingLocationDetail: "Aisle 2");

        var relocatedStaged = await db.Materials.SingleAsync(m => m.LinkedBolId == readyBol.Id && m.TransactionType == "Staged");
        Assert.Equal("Warehouse Floor: Aisle 2", relocatedStaged.BinLocation);

        // 2. Admin updates notes on Signed & Dispatched BOL passing matching Status == "Signed & Dispatched"
        await adminPage.OnPostEditBolAsync(
            id: dispatchedBol.Id,
            bolNumber: dispatchedBol.BolNumber,
            jobNumber: "251078C",
            shipFrom: dispatchedBol.ShipFrom,
            shipTo: "CNRL",
            batchId: 0,
            priorities: "101",
            type: "Shiploose",
            kitter: "Marcus Vance",
            palletCount: 1,
            crateCount: 0,
            notes: "Updated after delivery gate confirmation",
            status: "Signed & Dispatched",
            lineItemsJson: null);

        var updatedDispatched = await db.BillsOfLading.AsNoTracking().SingleAsync(b => b.Id == dispatchedBol.Id);
        Assert.Equal("Signed & Dispatched", updatedDispatched.Status);
        Assert.Equal("Updated after delivery gate confirmation", updatedDispatched.Notes);
    }

    [Fact]
    public async Task CreateBolAndPickList_InterYardTransfer_RejectsMatchingOriginAndDestinationYard()
    {
        var dbName = $"ShippingTest_SameYardReject_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var adminSvc = new UserPersonaService("admin-shep-north");
        var adminPage = new ShippingModel(db, adminSvc);
        AttachHttpContext(adminPage);

        // 1. OnPostCreateBolAsync with same OriginYard and DestinationYard should fail with warning
        var resultBol = await adminPage.OnPostCreateBolAsync(
            jobNumber: "251078C",
            shipFrom: "Shep North Yard",
            shipTo: "Alstar Group - Shep North Yard",
            batchId: 0,
            priorities: "101",
            type: "Shiploose",
            kitter: "Marcus Vance",
            palletCount: 1,
            crateCount: 0,
            notes: "Same yard transfer attempt",
            status: "Ready for Driver",
            lineItemsJson: null,
            originYard: "Shep North",
            destinationYard: "Shep North");

        Assert.IsType<RedirectToPageResult>(resultBol);
        Assert.Contains("Origin Yard and Target Yard cannot be the same", adminPage.TempData["WarningMessage"]?.ToString() ?? "");

        // 2. OnPostCreatePickListAsync with same OriginYard and DestinationYard should return BadRequest
        var resultPickList = await adminPage.OnPostCreatePickListAsync(
            jobNumber: "251078C",
            originYard: "Shep North",
            destinationDepartment: "Driver / Inter-Yard",
            destinationYard: "Shep North",
            shipTo: "Alstar Group - Shep North Yard",
            type: "Shiploose",
            priorities: "101",
            controlNumber: null,
            notes: "Same yard pick list attempt",
            linesJson: "[]");

        var badReq = Assert.IsType<BadRequestObjectResult>(resultPickList);
        Assert.Contains("Origin Yard and Target Yard cannot be the same", badReq.Value?.ToString() ?? "");
    }

    [Fact]
    public async Task CreatePickList_RequiresLoadType_AndAllowsBlankPriorities()
    {
        var dbName = $"ShippingTest_PickListTypeAndPriorities_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var adminSvc = new UserPersonaService("admin-shep-north");
        var adminPage = new ShippingModel(db, adminSvc);
        AttachHttpContext(adminPage);

        // 1. Missing type should be rejected with BadRequest
        var missingTypeResult = await adminPage.OnPostCreatePickListAsync(
            jobNumber: "251078C",
            originYard: "Shep North",
            destinationDepartment: "Driver / External Client",
            destinationYard: null,
            shipTo: "CNRL",
            type: "",
            priorities: "",
            controlNumber: "4012A",
            notes: "Test missing type",
            linesJson: "[{\"Description\":\"Test Line\",\"Quantity\":1,\"IsCustomLine\":true}]");

        var badReq = Assert.IsType<BadRequestObjectResult>(missingTypeResult);
        Assert.Contains("Load Type is required", badReq.Value?.ToString() ?? "");

        // 2. Blank priorities should succeed and not default to 101
        var validResult = await adminPage.OnPostCreatePickListAsync(
            jobNumber: "251078C",
            originYard: "Shep North",
            destinationDepartment: "Driver / External Client",
            destinationYard: null,
            shipTo: "CNRL",
            type: "Shiploose",
            priorities: "",
            controlNumber: "13011A.1",
            notes: "Test blank priorities",
            linesJson: "[{\"Description\":\"Test Line\",\"Quantity\":1,\"IsCustomLine\":true}]");

        var jsonRes = Assert.IsType<JsonResult>(validResult);
        dynamic val = jsonRes.Value!;
        Assert.True((bool)val.GetType().GetProperty("success")!.GetValue(val)!);
        int bolId = (int)val.GetType().GetProperty("bolId")!.GetValue(val)!;

        var createdBol = await db.BillsOfLading.AsNoTracking().SingleAsync(b => b.Id == bolId);
        Assert.Equal(string.Empty, createdBol.Priorities);
        Assert.Equal("Shiploose", createdBol.Type);
        Assert.Equal("13011A.1", createdBol.ControlNumber);
    }
}
