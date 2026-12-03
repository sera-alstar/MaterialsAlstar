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

public class KittingLogTests
{
    private static AppDbContext CreateDb(string name)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"{name}_{Guid.NewGuid()}")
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

    private static KittingLogModel CreatePage(
        AppDbContext db,
        string personaId = "dev-admin",
        bool isAjax = false,
        string? activeClient = null,
        string? activeJob = null)
    {
        var shippingSvc = new ShippingService(db);
        var syncSvc = new KittingSyncService(db, shippingSvc);
        var personaSvc = new UserPersonaService(personaId, true, activeClient, activeJob);
        var page = new KittingLogModel(db, syncSvc, shippingSvc, personaSvc);

        var httpContext = new DefaultHttpContext();
        if (isAjax)
        {
            httpContext.Request.Headers["X-Requested-With"] = "XMLHttpRequest";
        }
        var descriptor = new PageActionDescriptor
        {
            RouteValues = new Dictionary<string, string?> { ["page"] = "/KittingLog" }
        };
        var actionContext = new ActionContext(httpContext, new RouteData(), descriptor, new ModelStateDictionary());
        page.PageContext = new PageContext(actionContext);
        page.TempData = new TempDataDictionary(httpContext, new NoOpTempDataProvider());
        page.Url = new StubUrlHelper(actionContext);
        return page;
    }

    private static async Task<(BillOfLading Bol, KittingLogEntry Entry)> SeedSinglePickListAsync(
        AppDbContext db,
        string yard = "Shep North",
        string job = "251078C",
        string destDept = "Driver / External Client",
        decimal stockQty = 10m,
        decimal orderedQty = 6m)
    {
        db.Materials.Add(new MaterialItem
        {
            JobNumber = job,
            PoNumber = "251078C0435",
            BomId = "VLV-100",
            Description = "2\" Gate Valve 150# RF",
            Category = "Valve",
            Unit = "EA",
            QuantityReceived = stockQty,
            YardName = yard,
            OriginYard = yard,
            BinLocation = "Warehouse Bin: 1A11",
            HeatNumber = "HT-100, HT-101",
            TransactionType = "Rec",
            Status = "Received"
        });
        await db.SaveChangesAsync();

        var shippingSvc = new ShippingService(db);
        var syncSvc = new KittingSyncService(db, shippingSvc);
        var adminPersona = new UserPersonaService("dev-admin");

        var (ok, err, bol, entry) = await syncSvc.CreatePickListAsync(new PickListCreateRequest
        {
            JobNumber = job,
            OriginYard = yard,
            DestinationDepartment = destDept,
            ShipTo = destDept.StartsWith("Driver") ? "CNRL Site 1" : $"{yard} {destDept}",
            Type = "Shiploose",
            Priorities = "101",
            Lines =
            {
                new PickListLineInput
                {
                    BomId = "VLV-100",
                    Description = "2\" Gate Valve 150# RF",
                    Quantity = orderedQty,
                    Unit = "EA",
                    HeatNumber = "HT-100, HT-101",
                    SourceLocation = "Warehouse Bin: 1A11"
                }
            }
        }, adminPersona);

        Assert.True(ok, err);
        return (bol!, entry!);
    }

    [Fact]
    public async Task SavePickProgress_UpdatesLiveStagedInventoryDelta_AndContainerCounts()
    {
        await using var db = CreateDb("LiveStagedDelta");
        var (bol, entry) = await SeedSinglePickListAsync(db, stockQty: 10m, orderedQty: 8m);
        var line = entry.LineItems.Single();

        var shippingSvc = new ShippingService(db);
        var kitterPage = CreatePage(db, "shep-north-kitter", isAjax: true);

        // 1. Pick 4 EA -> creates Staged row (4) and reduces AvailableOnHand from 10 -> 6
        var res1 = await kitterPage.OnPostSavePickProgressAsync(entry.Id, new List<KittingPickLineUpdate>
        {
            new()
            {
                KittingLineItemId = line.Id,
                QuantityPicked = 4m,
                SelectedHeatNumber = "HT-101",
                KitContainerType = "Assembly Cart",
                KitLocation = "Assembly Cart 1",
                StageBaseLocation = "Warehouse Bin",
                StageLocationDetail = "1C23"
            }
        });

        var json1 = Assert.IsType<JsonResult>(res1);
        using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(json1.Value)))
        {
            Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal(4m, doc.RootElement.GetProperty("totalPicked").GetDecimal());
            Assert.Equal("In Progress - Kitting", doc.RootElement.GetProperty("status").GetString());
            Assert.Equal(1, doc.RootElement.GetProperty("containerCounts").GetProperty("assemblyCarts").GetInt32());
            Assert.Equal(6m, doc.RootElement.GetProperty("availableOnHand").GetProperty(line.Id.ToString()).GetDecimal());
        }

        var stagedRows1 = await db.Materials.Where(m => m.LinkedBolId == bol.Id && m.TransactionType == "Staged").ToListAsync();
        Assert.Single(stagedRows1);
        Assert.Equal(4m, stagedRows1[0].QuantityReceived);
        Assert.Equal("Warehouse Bin: 1C23", stagedRows1[0].BinLocation);
        Assert.Equal("HT-101", stagedRows1[0].HeatNumber);

        // 2. Increase pick to 7 EA -> updates same Staged row to 7, AvailableOnHand -> 3
        await kitterPage.OnPostSavePickProgressAsync(entry.Id, new List<KittingPickLineUpdate>
        {
            new()
            {
                KittingLineItemId = line.Id,
                QuantityPicked = 7m,
                SelectedHeatNumber = "HT-101",
                KitContainerType = "Assembly Cart",
                KitLocation = "Assembly Cart 1",
                StageBaseLocation = "Warehouse Bin",
                StageLocationDetail = "1C23"
            }
        });

        var stagedRows2 = await db.Materials.Where(m => m.LinkedBolId == bol.Id && m.TransactionType == "Staged").ToListAsync();
        Assert.Single(stagedRows2);
        Assert.Equal(7m, stagedRows2[0].QuantityReceived);

        var availAfter7 = await shippingSvc.GetAvailableShiplooseStockAsync(originYard: "Shep North");
        Assert.Equal(3m, availAfter7.Single(a => a.BomId == "VLV-100").AvailableOnHand);

        // 3. Reset pick to 0 -> deletes Staged row, restores AvailableOnHand to 10 & status to Open
        var res3 = await kitterPage.OnPostSavePickProgressAsync(entry.Id, new List<KittingPickLineUpdate>
        {
            new()
            {
                KittingLineItemId = line.Id,
                QuantityPicked = 0m,
                KitContainerType = "Assembly Cart",
                KitLocation = "",
                StageBaseLocation = ""
            }
        });
        var json3 = Assert.IsType<JsonResult>(res3);
        using (var doc3 = JsonDocument.Parse(JsonSerializer.Serialize(json3.Value)))
        {
            Assert.Equal(0m, doc3.RootElement.GetProperty("totalPicked").GetDecimal());
            Assert.Equal("Open - Pending Kitting", doc3.RootElement.GetProperty("status").GetString());
        }
        Assert.Empty(await db.Materials.Where(m => m.LinkedBolId == bol.Id && m.TransactionType == "Staged").ToListAsync());
    }

    [Theory]
    [InlineData("Warehouse Floor")]
    [InlineData("Warehouse Bin")]
    [InlineData("Other")]
    public async Task SavePickProgress_RejectsConditionalStageLocationsWithoutDetail(string baseLocation)
    {
        await using var db = CreateDb($"StageDetailReject_{baseLocation}");
        var (bol, entry) = await SeedSinglePickListAsync(db);
        var line = entry.LineItems.Single();
        var kitterPage = CreatePage(db, "shep-north-kitter", isAjax: true);

        var res = await kitterPage.OnPostSavePickProgressAsync(entry.Id, new List<KittingPickLineUpdate>
        {
            new()
            {
                KittingLineItemId = line.Id,
                QuantityPicked = 2m,
                KitContainerType = "Pallet",
                KitLocation = "Pallet 1",
                StageBaseLocation = baseLocation,
                StageLocationDetail = "   "
            }
        });

        var bad = Assert.IsType<BadRequestObjectResult>(res);
        Assert.NotNull(bad.Value);
        Assert.Empty(await db.Materials.Where(m => m.LinkedBolId == bol.Id && m.TransactionType == "Staged").ToListAsync());
    }

    [Theory]
    [InlineData("Warehouse Floor", "Aisle 2", "Warehouse Floor: Aisle 2")]
    [InlineData("Warehouse Bin", "1C23", "Warehouse Bin: 1C23")]
    [InlineData("Other", "Stratus", "Other: Stratus")]
    [InlineData("Walkway", null, "Walkway")]
    public async Task SavePickProgress_AcceptsValidCanonicalAndDetailedStageLocations(
        string baseLocation,
        string? detail,
        string expectedFormatted)
    {
        await using var db = CreateDb($"StageDetailAccept_{baseLocation}");
        var (_, entry) = await SeedSinglePickListAsync(db);
        var line = entry.LineItems.Single();
        var kitterPage = CreatePage(db, "shep-north-kitter", isAjax: true);

        var res = await kitterPage.OnPostSavePickProgressAsync(entry.Id, new List<KittingPickLineUpdate>
        {
            new()
            {
                KittingLineItemId = line.Id,
                QuantityPicked = 2m,
                KitContainerType = "Crate",
                KitLocation = "Crate 1",
                StageBaseLocation = baseLocation,
                StageLocationDetail = detail
            }
        });

        Assert.IsType<JsonResult>(res);
        var refreshedLine = await db.KittingLines.FirstAsync(l => l.Id == line.Id);
        Assert.Equal(expectedFormatted, refreshedLine.StageLocation);
    }

    [Fact]
    public async Task LiveAdminEdit_IncrementsRevision_FlagsPickedConflict_AndClearsWhenResolved()
    {
        await using var db = CreateDb("LiveAdminConflict");
        var (bol, entry) = await SeedSinglePickListAsync(db, stockQty: 20m, orderedQty: 8m);
        var line = entry.LineItems.Single();

        // Kitter picks 6 EA
        var kitterPage = CreatePage(db, "shep-north-kitter", isAjax: true);
        await kitterPage.OnPostSavePickProgressAsync(entry.Id, new List<KittingPickLineUpdate>
        {
            new()
            {
                KittingLineItemId = line.Id,
                QuantityPicked = 6m,
                KitContainerType = "Pallet",
                KitLocation = "Pallet 1",
                StageBaseLocation = "Walkway"
            }
        });

        // Admin edits active Pick List: drops ordered qty 8 -> 4
        var shippingSvc = new ShippingService(db);
        var syncSvc = new KittingSyncService(db, shippingSvc);
        var adminSvc = new UserPersonaService("shep-north");

        var (editOk, editErr) = await syncSvc.AdminEditPickListAsync(bol.Id, new PickListCreateRequest
        {
            JobNumber = "251078C",
            OriginYard = "Shep North",
            DestinationDepartment = "Driver / External Client",
            ShipTo = "CNRL Site 1",
            Lines =
            {
                new PickListLineInput
                {
                    ExistingKittingLineId = line.Id,
                    BomId = "VLV-100",
                    Description = "2\" Gate Valve 150# RF",
                    Quantity = 4m
                }
            }
        }, adminSvc);
        Assert.True(editOk, editErr);

        // Verify CheckRevision detects change from rev 1 -> rev 2
        var checkStale = Assert.IsType<JsonResult>(await kitterPage.OnGetCheckRevisionAsync(entry.Id, 1));
        using (var docStale = JsonDocument.Parse(JsonSerializer.Serialize(checkStale.Value)))
        {
            Assert.True(docStale.RootElement.GetProperty("changed").GetBoolean());
            Assert.Equal(2, docStale.RootElement.GetProperty("revisionVersion").GetInt32());
            Assert.Equal("Marcus Vance", docStale.RootElement.GetProperty("lastEditedBy").GetString());
        }

        var checkCurrent = Assert.IsType<JsonResult>(await kitterPage.OnGetCheckRevisionAsync(entry.Id, 2));
        using (var docCurr = JsonDocument.Parse(JsonSerializer.Serialize(checkCurrent.Value)))
        {
            Assert.False(docCurr.RootElement.GetProperty("changed").GetBoolean());
        }

        // Verify HasPickedConflict & PreviousOrderedQuantity
        var updatedEntry = await db.KittingLogs.Include(k => k.LineItems).FirstAsync(k => k.Id == entry.Id);
        var modifiedLine = updatedEntry.LineItems.Single(l => l.Id == line.Id);
        Assert.True(modifiedLine.WasModifiedByAdmin);
        Assert.Equal(8m, modifiedLine.PreviousOrderedQuantity);
        Assert.Equal(4m, modifiedLine.QuantityOrdered);
        Assert.True(modifiedLine.HasPickedConflict);

        // Submitting while conflict exists fails
        var submitFail = await kitterPage.OnPostSubmitStagedAsync(entry.Id);
        Assert.IsType<BadRequestObjectResult>(submitFail);

        // Kitter resolves conflict by adjusting picked qty down to 4
        var resolveRes = await kitterPage.OnPostSavePickProgressAsync(entry.Id, new List<KittingPickLineUpdate>
        {
            new()
            {
                KittingLineItemId = modifiedLine.Id,
                QuantityPicked = 4m,
                KitContainerType = "Pallet",
                KitLocation = "Pallet 1",
                StageBaseLocation = "Walkway"
            }
        });
        if (resolveRes is BadRequestObjectResult badResolve)
        {
            Assert.Fail($"Unexpected BadRequest on resolveRes: {JsonSerializer.Serialize(badResolve.Value)}");
        }
        Assert.IsType<JsonResult>(resolveRes);

        var clearedLine = await db.KittingLines.FirstAsync(l => l.Id == modifiedLine.Id);
        Assert.False(clearedLine.HasPickedConflict);

        // Now SubmitStaged succeeds
        var submitOk = await kitterPage.OnPostSubmitStagedAsync(entry.Id);
        Assert.IsType<JsonResult>(submitOk);
        var submittedEntry = await db.KittingLogs.FirstAsync(k => k.Id == entry.Id);
        Assert.Equal("Staged - Pending Admin Review", submittedEntry.Status);
    }

    [Fact]
    public async Task LiveAdminRemoveLine_FlagsPickedConflict_AndUnstagesWhenResetToZero()
    {
        await using var db = CreateDb("LiveAdminRemoveConflict");
        db.Materials.AddRange(
            new MaterialItem
            {
                JobNumber = "251078C",
                BomId = "VLV-100",
                Description = "2\" Gate Valve",
                Unit = "EA",
                QuantityReceived = 10m,
                YardName = "Shep North",
                BinLocation = "Warehouse Bin: 1A11",
                TransactionType = "Rec"
            },
            new MaterialItem
            {
                JobNumber = "251078C",
                BomId = "GSK-200",
                Description = "2\" Gasket",
                Unit = "EA",
                QuantityReceived = 10m,
                YardName = "Shep North",
                BinLocation = "Warehouse Bin: 2B14",
                TransactionType = "Rec"
            });
        await db.SaveChangesAsync();

        var shippingSvc = new ShippingService(db);
        var syncSvc = new KittingSyncService(db, shippingSvc);
        var adminSvc = new UserPersonaService("shep-north");

        var (ok, err, bol, entry) = await syncSvc.CreatePickListAsync(new PickListCreateRequest
        {
            JobNumber = "251078C",
            OriginYard = "Shep North",
            DestinationDepartment = "Driver / External Client",
            ShipTo = "CNRL Pad 4",
            Lines =
            {
                new PickListLineInput { BomId = "VLV-100", Description = "2\" Gate Valve", Quantity = 2m },
                new PickListLineInput { BomId = "GSK-200", Description = "2\" Gasket", Quantity = 4m }
            }
        }, adminSvc);
        Assert.True(ok, err);

        var valveLine = entry!.LineItems.Single(l => l.BomId == "VLV-100");
        var gasketLine = entry.LineItems.Single(l => l.BomId == "GSK-200");

        // Kitter picks both lines
        var kitterPage = CreatePage(db, "shep-north-kitter", isAjax: true);
        Assert.IsType<JsonResult>(await kitterPage.OnPostSavePickProgressAsync(entry.Id, new List<KittingPickLineUpdate>
        {
            new() { KittingLineItemId = valveLine.Id, QuantityPicked = 2m, KitContainerType = "Pallet", KitLocation = "Pallet 1", StageBaseLocation = "Walkway" },
            new() { KittingLineItemId = gasketLine.Id, QuantityPicked = 4m, KitContainerType = "Box", KitLocation = "Box 1", StageBaseLocation = "Walkway" }
        }));

        // Admin removes gasket line while already picked
        var (editOk, editErr) = await syncSvc.AdminEditPickListAsync(bol!.Id, new PickListCreateRequest
        {
            JobNumber = "251078C",
            OriginYard = "Shep North",
            DestinationDepartment = "Driver / External Client",
            ShipTo = "CNRL Pad 4",
            Lines =
            {
                new PickListLineInput { ExistingKittingLineId = valveLine.Id, BomId = "VLV-100", Description = "2\" Gate Valve", Quantity = 2m }
            }
        }, adminSvc);
        Assert.True(editOk, editErr);

        var flaggedGasket = await db.KittingLines.FirstAsync(l => l.Id == gasketLine.Id);
        Assert.True(flaggedGasket.WasRemovedByAdmin);
        Assert.True(flaggedGasket.HasPickedConflict);

        // Kitter resets removed gasket line to 0 -> unstages gasket Staged row & clears conflict
        Assert.IsType<JsonResult>(await kitterPage.OnPostSavePickProgressAsync(entry.Id, new List<KittingPickLineUpdate>
        {
            new() { KittingLineItemId = gasketLine.Id, QuantityPicked = 0m, KitContainerType = "Box", KitLocation = "", StageBaseLocation = "" }
        }));

        var clearedGasket = await db.KittingLines.FirstAsync(l => l.Id == gasketLine.Id);
        Assert.False(clearedGasket.HasPickedConflict);
        Assert.DoesNotContain(await db.Materials.Where(m => m.LinkedBolId == bol.Id && m.TransactionType == "Staged").ToListAsync(), m => m.BomId == "GSK-200");
        Assert.IsType<JsonResult>(await kitterPage.OnPostSubmitStagedAsync(entry.Id));
    }

    [Theory]
    [InlineData("shep-north-unloader")]
    [InlineData("shep-north-receiver")]
    [InlineData("shep-north-kitter")]
    public async Task FloorRoles_HaveEqualAccess_OnStartSaveAndSubmitStaged(string personaId)
    {
        await using var db = CreateDb($"FloorEqual_{personaId}");
        var (_, entry) = await SeedSinglePickListAsync(db, yard: "Shep North", stockQty: 10m, orderedQty: 5m);
        var line = entry.LineItems.Single();
        var page = CreatePage(db, personaId, isAjax: true);

        Assert.IsType<JsonResult>(await page.OnPostStartKittingAsync(entry.Id));
        Assert.IsType<JsonResult>(await page.OnPostSavePickProgressAsync(entry.Id, new List<KittingPickLineUpdate>
        {
            new()
            {
                KittingLineItemId = line.Id,
                QuantityPicked = 5m,
                KitContainerType = "Pallet",
                KitLocation = "Pallet 1",
                StageBaseLocation = "1W Pad"
            }
        }));
        Assert.IsType<JsonResult>(await page.OnPostSubmitStagedAsync(entry.Id));

        var updated = await db.KittingLogs.FirstAsync(k => k.Id == entry.Id);
        Assert.Equal("Staged - Pending Admin Review", updated.Status);
    }

    [Theory]
    [InlineData("shep-north-unloader")]
    [InlineData("shep-north-receiver")]
    [InlineData("shep-north-kitter")]
    [InlineData("shep-south")]
    public async Task NonAdminFloorRoles_AndCrossYardAdmin_Receive403Forbid_OnApproveExitAndReturnToKitter(string personaId)
    {
        await using var db = CreateDb($"GateForbid_{personaId}");
        var (bol, entry) = await SeedSinglePickListAsync(db, yard: "Shep North", destDept: "Assembly", stockQty: 10m, orderedQty: 4m);
        var line = entry.LineItems.Single();

        // Kitter prepares and submits staged
        var kitterPage = CreatePage(db, "shep-north-kitter", isAjax: true);
        await kitterPage.OnPostSavePickProgressAsync(entry.Id, new List<KittingPickLineUpdate>
        {
            new()
            {
                KittingLineItemId = line.Id,
                QuantityPicked = 4m,
                KitContainerType = "Assembly Cart",
                KitLocation = "Assembly Cart 1",
                StageBaseLocation = "Assembly"
            }
        });
        await kitterPage.OnPostSubmitStagedAsync(entry.Id);

        // Attempt Admin-only actions with restricted persona
        var restrictedPage = CreatePage(db, personaId, isAjax: true);
        Assert.IsType<ForbidResult>(await restrictedPage.OnPostApproveExitAsync(entry.Id, "Assembly", "Peter M. (Assembly)", null));
        Assert.IsType<ForbidResult>(await restrictedPage.OnPostReturnToKitterAsync(entry.Id, "Test return"));

        // Status and Staged rows must remain unchanged
        var unchanged = await db.KittingLogs.FirstAsync(k => k.Id == entry.Id);
        Assert.Equal("Staged - Pending Admin Review", unchanged.Status);
        Assert.Empty(await db.Materials.Where(m => m.LinkedBolId == bol.Id && m.TransactionType == "Kitted // Issued").ToListAsync());
    }

    [Fact]
    public async Task AdminApproval_ShopDepartment_CreatesKittedIssuedAndPaperTrail_WhileDriverCreatesReadyForDriver()
    {
        await using var db = CreateDb("AdminApprovalFlows");

        // Flow A: Shop Department (Assembly)
        var (bolShop, entryShop) = await SeedSinglePickListAsync(db, yard: "Shep North", destDept: "Assembly", stockQty: 10m, orderedQty: 3m);
        var lineShop = entryShop.LineItems.Single();
        var kitterPage = CreatePage(db, "shep-north-kitter", isAjax: true);
        await kitterPage.OnPostSavePickProgressAsync(entryShop.Id, new List<KittingPickLineUpdate>
        {
            new()
            {
                KittingLineItemId = lineShop.Id,
                QuantityPicked = 3m,
                KitContainerType = "Assembly Cart",
                KitLocation = "Assembly Cart 1",
                StageBaseLocation = "Assembly"
            }
        });
        await kitterPage.OnPostSubmitStagedAsync(entryShop.Id);

        var adminPage = CreatePage(db, "shep-north", isAjax: true);

        // Missing recipient for shop department is rejected
        Assert.IsType<BadRequestObjectResult>(await adminPage.OnPostApproveExitAsync(entryShop.Id, "Assembly", " ", null));

        // Valid shop department approval -> Kitted // Issued + Paper Trail
        var okShop = await adminPage.OnPostApproveExitAsync(entryShop.Id, "Assembly", "Peter M. (Assembly)", "Verified heat numbers");
        Assert.IsType<JsonResult>(okShop);

        var finalizedShop = await db.KittingLogs.FirstAsync(k => k.Id == entryShop.Id);
        var finalizedBolShop = await db.BillsOfLading.FirstAsync(b => b.Id == bolShop.Id);
        Assert.Equal("Complete - Custody Transferred", finalizedShop.Status);
        Assert.Equal("Assembly: Peter M. (Assembly)", finalizedShop.CustodyTransferredTo);
        Assert.Equal("Released to Assembly", finalizedBolShop.Status);
        Assert.True(finalizedBolShop.InventoryDeducted);

        var issuedRows = await db.Materials.Where(m => m.LinkedBolId == bolShop.Id && m.TransactionType == "Kitted // Issued").ToListAsync();
        Assert.Single(issuedRows);
        Assert.Equal("Peter M. (Assembly)", issuedRows[0].ReceivedBy);
        Assert.Equal("Issued to Assembly", issuedRows[0].Status);

        var trail = KittingSyncService.ParsePaperTrail(finalizedShop.CustodyPaperTrailJson);
        Assert.Contains(trail, e => e.Action == "Custody Transferred Outside Department" && e.ActorName == "Marcus Vance");

        // Flow B: Driver / External Client -> Ready for Driver
        var (bolDriver, entryDriver) = await SeedSinglePickListAsync(db, yard: "Shep North", destDept: "Driver / External Client", stockQty: 10m, orderedQty: 2m);
        var lineDriver = entryDriver.LineItems.Single();
        await kitterPage.OnPostSavePickProgressAsync(entryDriver.Id, new List<KittingPickLineUpdate>
        {
            new()
            {
                KittingLineItemId = lineDriver.Id,
                QuantityPicked = 2m,
                KitContainerType = "Pallet",
                KitLocation = "Pallet 1",
                StageBaseLocation = "Walkway"
            }
        });
        await kitterPage.OnPostSubmitStagedAsync(entryDriver.Id);

        // Test ReturnToKitter -> back to In Progress, then re-submit & approve
        Assert.IsType<JsonResult>(await adminPage.OnPostReturnToKitterAsync(entryDriver.Id, "Verify pallet strap"));
        Assert.Equal("In Progress - Kitting", (await db.KittingLogs.AsNoTracking().FirstAsync(k => k.Id == entryDriver.Id)).Status);

        await kitterPage.OnPostSubmitStagedAsync(entryDriver.Id);
        Assert.IsType<JsonResult>(await adminPage.OnPostApproveExitAsync(entryDriver.Id, "Driver / External Client", null, "Cleared for dock"));

        var approvedEntry = await db.KittingLogs.FirstAsync(k => k.Id == entryDriver.Id);
        var approvedBol = await db.BillsOfLading.FirstAsync(b => b.Id == bolDriver.Id);
        Assert.Equal("Approved - Ready for Driver", approvedEntry.Status);
        Assert.Equal("Ready for Driver", approvedBol.Status);
        Assert.Single(await db.Materials.Where(m => m.LinkedBolId == bolDriver.Id && m.TransactionType == "Staged").ToListAsync());
    }

    [Fact]
    public async Task KittingMockDataSeeder_IsIdempotent_CoversAll4Yards_AndSeedsConflictAndStagedRows()
    {
        await using var db = CreateDb("SeederTest");
        KittingMockDataSeeder.Seed(db);
        int firstCount = await db.KittingLogs.CountAsync();
        Assert.True(firstCount >= 7);

        // Idempotency check
        KittingMockDataSeeder.Seed(db);
        Assert.Equal(firstCount, await db.KittingLogs.CountAsync());

        // Covers all 4 yards
        var yards = await db.KittingLogs.Select(k => k.OriginYard).Distinct().ToListAsync();
        foreach (var y in new[] { "Shep North", "Shep South", "Fulton", "Leduc" })
        {
            Assert.Contains(y, yards);
        }

        // Includes live Admin-edited conflict line and matching Staged MaterialItems
        Assert.Contains(await db.KittingLines.ToListAsync(), l => l.WasModifiedByAdmin && l.HasPickedConflict);
        Assert.True(await db.Materials.AnyAsync(m => m.TransactionType == "Staged" && m.LinkedBolId != null));
        Assert.True(await db.Materials.AnyAsync(m => m.TransactionType == "Kitted // Issued" && m.LinkedBolId != null));

        // Page OnGetAsync honors yard/client/job scope, search, and openId deep link
        var inProgressConflict = await db.KittingLogs.FirstAsync(k => k.Status == "In Progress - Kitting");
        var page = CreatePage(db, "shep-north-kitter", activeClient: "CNRL", activeJob: "251078C");
        page.OpenId = inProgressConflict.Id;
        await page.OnGetAsync();

        Assert.All(page.Entries, e =>
        {
            Assert.Equal("Shep North", e.OriginYard);
            Assert.Equal("251078C", e.JobNumber);
        });
        Assert.NotNull(page.ActiveEntry);
        Assert.Equal(inProgressConflict.Id, page.ActiveEntry!.Id);
        Assert.False(string.IsNullOrWhiteSpace(page.ActiveEntryJson));
    }

    [Fact]
    public async Task OptionalLocationNote_ParenthesesFormat_RoundTripsAcrossPartialAjaxSavesAndSubmitStaged()
    {
        await using var db = CreateDb("ParenthesesRoundTrip");
        db.Materials.AddRange(
            new MaterialItem { JobNumber = "251078C", YardName = "Shep North", BomId = "B-RT-1", Description = "Line 1", QuantityReceived = 5, TransactionType = "Rec", BinLocation = "1A11" },
            new MaterialItem { JobNumber = "251078C", YardName = "Shep North", BomId = "B-RT-2", Description = "Line 2", QuantityReceived = 5, TransactionType = "Rec", BinLocation = "1A12" });
        await db.SaveChangesAsync();

        var kitterSvc = new UserPersonaService("shep-north-kitter");
        var sync = new KittingSyncService(db, new ShippingService(db));
        var (_, _, _, entry) = await sync.CreatePickListAsync(new PickListCreateRequest
        {
            JobNumber = "251078C",
            OriginYard = "Shep North",
            DestinationDepartment = "Driver / External Client",
            Lines =
            {
                new() { BomId = "B-RT-1", Description = "Line 1", Quantity = 2m, JobNumber = "251078C" },
                new() { BomId = "B-RT-2", Description = "Line 2", Quantity = 3m, JobNumber = "251078C" }
            }
        }, kitterSvc);

        var line1 = entry!.LineItems.First(l => l.BomId == "B-RT-1");
        var line2 = entry.LineItems.First(l => l.BomId == "B-RT-2");
        var kitterPage = CreatePage(db, "shep-north-kitter");

        // Save Line 1 with optional note ("Walkway" + "Bay Door 2" -> "Walkway (Bay Door 2)")
        await kitterPage.OnPostSavePickProgressAsync(entry.Id, new List<KittingPickLineUpdate>
        {
            new() { KittingLineItemId = line1.Id, QuantityPicked = 2m, KitContainerType = "Pallet", KitLocation = "Pallet 1", StageBaseLocation = "Walkway", StageLocationDetail = "Bay Door 2" }
        });
        Assert.Equal("Walkway (Bay Door 2)", (await db.KittingLines.FindAsync(line1.Id))!.StageLocation);

        // Partial save Line 2 alone must not fail re-validating Line 1's "Walkway (Bay Door 2)"
        await kitterPage.OnPostSavePickProgressAsync(entry.Id, new List<KittingPickLineUpdate>
        {
            new() { KittingLineItemId = line2.Id, QuantityPicked = 3m, KitContainerType = "Box", KitLocation = "Box 1", StageBaseLocation = "1W Pad" }
        });

        await kitterPage.OnPostSubmitStagedAsync(entry.Id);
        Assert.Equal("Staged - Pending Admin Review", (await db.KittingLogs.FindAsync(entry.Id))!.Status);
    }

    [Fact]
    public void KittingLogMarkup_HasNoGridBootstrapColumnCollision_AndIncludesThreeTierResponsiveBreakpoints()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MaterialsAlstar.csproj")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);

        var cshtml = File.ReadAllText(Path.Combine(dir!.FullName, "HUB.Modules.Materials", "Views", "KittingLog", "Index.cshtml"));
        var css = File.ReadAllText(Path.Combine(dir.FullName, "wwwroot", "css", "kitting-log.css"));

        Assert.DoesNotContain("alstar-metric-strip row", cshtml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("kit-kpi-grid", cshtml);
        Assert.Contains("alstar-table-responsive", cshtml);
        Assert.Contains("data-label=", cshtml);

        Assert.Contains("1279.98px", css);
        Assert.Contains("991.98px", css);
        Assert.Contains("767.98px", css);
    }
}
