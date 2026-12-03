using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Pages;
using MaterialsAlstar.Services;
using Xunit;

namespace MaterialsAlstar.Tests;

public class InventoryLogTests
{
    private AppDbContext CreateInMemoryDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public void ReadCsvRecords_ProperlyParsesEmbeddedNewlinesAndQuotes()
    {
        string sampleCsv =
            "Type,Form,Date Logged,PO,Category,Subcategory,Item Description,BOMID,Qty,Tag #,Heat #,Dimensions,Location,Notes,Receiver/Kitter\r\n" +
            "Rec,80225923,9/17/2025,0013,Valve,Choke,\"4\"\" HUB CONNECTION ANGLE CHOKE VALVE 1500# TAG# HV-XX05\",CNRL-CSS-026,10,HV-XX05,\"1000353567\r\n1000353568\r\n1000353569\",,Walkway,,Kris\r\n" +
            "Rec,80227860,9/17/2025,0014,Structural,Beam,\"W12x40 BEAM 20FT\",ST-01,2,TAG-ST,\"HEAT-STRUCT-1\",,Yard,,Brandon\r\n" +
            "Kitted // Issued,FORM-99,9/18/2025,0013,Valve,Choke,\"4\"\" HUB CONNECTION ANGLE CHOKE VALVE 1500# TAG# HV-XX05\",CNRL-CSS-026,4,HV-XX05,\"1000353567\",,Pallet 1,Issued to Skid,Kris\r\n";

        using var reader = new StringReader(sampleCsv);
        var records = InventoryImportService.ReadCsvRecords(reader).ToList();

        Assert.Equal(4, records.Count);
        Assert.Equal("Type", records[0][0]);

        var row1 = records[1];
        Assert.Equal("Rec", row1[0]);
        Assert.Equal("80225923", row1[1]);
        Assert.Equal("4\" HUB CONNECTION ANGLE CHOKE VALVE 1500# TAG# HV-XX05", row1[6]);
        Assert.Equal("10", row1[8]);
        Assert.Contains("1000353567\r\n1000353568", row1[10]);

        Assert.Equal("Structural", records[2][4]);
        Assert.Equal("Kitted // Issued", records[3][0]);
    }

    [Fact]
    public void LoadAllInventoryTransactions_ExcludesStructuralAndKeepsUntruncatedHeatNumbers()
    {
        string sampleCsv =
            "Type,Form,Date Logged,PO,Category,Subcategory,Item Description,BOMID,Qty,Tag #,Heat #,Dimensions,Location,Notes,Receiver/Kitter\n" +
            "Rec,80225923,9/17/2025,0013,Valve,Choke,Angle Choke Valve,CNRL-CSS-026,10,HV-XX05,\"HT-1\nHT-2\nHT-3\nHT-4\nHT-5\nHT-6\nHT-7\nHT-8\nHT-9\nHT-10\nHT-11\nHT-12\nHT-13\nHT-14\nHT-15\nHT-16\nHT-17\nHT-18\nHT-19\nHT-20\",,Walkway,,Kris\n" +
            "Rec,STRUCT-1,9/18/2025,0014,Structural,Channel,C10x20 Channel,N/A,5,TAG-01,HEAT-S1,,Yard,,Brandon\n" +
            "Quarantine,ERR-01,9/19/2025,0015,Fittings,Elbow,2\" 90 LR Elbow,FIT-001,3,TAG-02,HEAT-F1,,Quarantine,Bad bevel,Kris\n";

        var tempFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(tempFile, sampleCsv, Encoding.UTF8);

            var service = new InventoryImportService();
            var items = service.LoadAllInventoryTransactions(tempFile);

            Assert.DoesNotContain(items, i => i.Category.Contains("Structural", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(2, items.Count);

            var valveItem = items.First(i => i.Category == "Valve");
            Assert.Contains("HT-1", valveItem.HeatNumber);
            Assert.Contains("HT-20", valveItem.HeatNumber);
            Assert.True(valveItem.HeatNumber.Length > 80);

            var qItem = items.First(i => i.Category == "Fittings");
            Assert.Equal("Quarantine", qItem.TransactionType);
            Assert.Equal("Quarantine", qItem.Status);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void RolledUpNetQuantity_CalculatesOnHandIncludingStagedAndOutboundAndAggregatesHeatsAndLocations()
    {
        var items = new List<MaterialItem>
        {
            new()
            {
                Id = 1,
                YardName = "Shep North",
                BomId = "CNRL-VALVE-01",
                Description = "2\" Ball Valve 600# RF",
                Category = "Valve",
                Subcategory = "Ball",
                QuantityReceived = 15,
                TransactionType = "Rec",
                HeatNumber = "HT-101\nHT-102",
                BinLocation = "Bin 4"
            },
            new()
            {
                Id = 2,
                YardName = "Shep North",
                BomId = "CNRL-VALVE-01",
                Description = "2\" Ball Valve 600# RF",
                Category = "Valve",
                Subcategory = "Ball",
                QuantityReceived = 2,
                TransactionType = "Transfer In",
                HeatNumber = "HT-103",
                BinLocation = "Bin 12"
            },
            new()
            {
                Id = 3,
                YardName = "Shep North",
                BomId = "CNRL-VALVE-01",
                Description = "2\" Ball Valve 600# RF",
                Category = "Valve",
                Subcategory = "Ball",
                QuantityReceived = 3,
                TransactionType = "Kitted // Issued",
                HeatNumber = "HT-101",
                BinLocation = "K+R"
            },
            new()
            {
                Id = 4,
                YardName = "Shep North",
                BomId = "CNRL-VALVE-01",
                Description = "2\" Ball Valve 600# RF",
                Category = "Valve",
                Subcategory = "Ball",
                QuantityReceived = 1,
                TransactionType = "Transfer Out",
                HeatNumber = "HT-102",
                BinLocation = "LEGACY"
            },
            new()
            {
                Id = 5,
                YardName = "Shep North",
                BomId = "CNRL-VALVE-01",
                Description = "2\" Ball Valve 600# RF",
                Category = "Valve",
                Subcategory = "Ball",
                QuantityReceived = 1,
                TransactionType = "Surplus",
                HeatNumber = "HT-102",
                BinLocation = "Bin 2"
            },
            new()
            {
                Id = 6,
                YardName = "Shep North",
                BomId = "CNRL-VALVE-01",
                Description = "2\" Ball Valve 600# RF",
                Category = "Valve",
                Subcategory = "Ball",
                QuantityReceived = 2,
                TransactionType = "Quarantine",
                HeatNumber = "HT-BAD-99",
                BinLocation = "QUARANTINE"
            },
            new()
            {
                Id = 7,
                YardName = "Shep North",
                BomId = "CNRL-VALVE-01",
                Description = "2\" Ball Valve 600# RF",
                Category = "Valve",
                Subcategory = "Ball",
                QuantityReceived = 2,
                TransactionType = "Staged",
                HeatNumber = "HT-101",
                BinLocation = "Walkway"
            },
            new()
            {
                Id = 8,
                YardName = "Shep North",
                BomId = "CNRL-VALVE-01",
                Description = "2\" Ball Valve 600# RF",
                Category = "Valve",
                Subcategory = "Ball",
                QuantityReceived = 1,
                TransactionType = "Outbound",
                HeatNumber = "HT-103",
                BinLocation = "Walkway"
            }
        };

        var key = InventoryLogModel.GetGroupKey(items[0]);
        Assert.Equal("SHEP NORTH|BOM:CNRL-VALVE-01", key);

        var rollup = InventoryLogModel.BuildRolledUpItem(key, items);

        // TotalReceived = 15 + 2 = 17
        // TotalIssuedShipped = 3 + 1 + 1 + 1 (active Outbound) = 6
        // StagedQty = 2, OutboundQty = 1, QuarantinedQty = 2
        // AvailableOnHand = 17 - 6 - 2 = 9
        Assert.Equal(17, rollup.TotalReceived);
        Assert.Equal(6, rollup.TotalIssuedShipped);
        Assert.Equal(2, rollup.StagedQty);
        Assert.Equal(1, rollup.OutboundQty);
        Assert.Equal(2, rollup.QuarantinedQty);
        Assert.Equal(9, rollup.AvailableOnHand);

        Assert.Contains("HT-101", rollup.ActiveHeatNumbers);
        Assert.Contains("HT-102", rollup.ActiveHeatNumbers);
        Assert.Contains("HT-103", rollup.ActiveHeatNumbers);
        Assert.Contains("HT-BAD-99", rollup.ActiveHeatNumbers);
        Assert.Equal(4, rollup.ActiveHeatNumbers.Count);

        Assert.DoesNotContain("K+R", rollup.ActiveLocations);
        Assert.DoesNotContain("QUARANTINE", rollup.ActiveLocations);
        Assert.DoesNotContain("LEGACY", rollup.ActiveLocations);

        // Naturally sorted: Bin 2, Bin 4, Bin 12, Walkway
        Assert.Equal(4, rollup.ActiveLocations.Count);
        Assert.Equal("Bin 2", rollup.ActiveLocations[0]);
        Assert.Equal("Bin 4", rollup.ActiveLocations[1]);
        Assert.Equal("Bin 12", rollup.ActiveLocations[2]);
        Assert.Equal("Walkway", rollup.ActiveLocations[3]);
    }

    [Fact]
    public void NaturalCompare_CorrectlyOrdersAlphanumericStrings()
    {
        var list = new List<string> { "Bin 10", "Bin 2", "Bin 1", "Bin 20", "Bin 3" };
        list.Sort(InventoryLogModel.NaturalCompare);

        Assert.Equal(new[] { "Bin 1", "Bin 2", "Bin 3", "Bin 10", "Bin 20" }, list);

        var heats = new List<string> { "1000353570", "1000353568", "1000353569", "1000353567" };
        heats.Sort(InventoryLogModel.NaturalCompare);

        Assert.Equal(new[] { "1000353567", "1000353568", "1000353569", "1000353570" }, heats);
    }

    [Fact]
    public void CountPalletsAndCrates_CorrectlyCalculatesDistinctCounts()
    {
        var locs1 = new[] { "Pallet 1", "Pallet 2", "Pallet 1", "Crate 1" };
        var (p1, c1) = InventoryLogModel.CountPalletsAndCrates(locs1);
        Assert.Equal(2, p1);
        Assert.Equal(1, c1);

        var locs2 = new[] { "Crate A", "Crate B", "Crate A" };
        var (p2, c2) = InventoryLogModel.CountPalletsAndCrates(locs2);
        Assert.Equal(0, p2);
        Assert.Equal(2, c2);

        var locs3 = new[] { "Walkway" };
        var (p3, c3) = InventoryLogModel.CountPalletsAndCrates(locs3);
        Assert.Equal(1, p3);
        Assert.Equal(0, c3);
    }

    [Fact]
    public async Task OnPostCreateBolFromSelectionAsync_StagesInventoryInWalkwayBeforeDriverSignature()
    {
        await using var db = CreateInMemoryDbContext($"Test_BolStaging_{Guid.NewGuid()}");

        var item1 = new MaterialItem
        {
            Id = 101,
            JobNumber = "251078C",
            PoNumber = "0435",
            BomId = "VALVE-100",
            Description = "2\" Check Valve",
            Category = "Valve",
            Subcategory = "Check",
            QuantityReceived = 10,
            Unit = "EA",
            HeatNumber = "HT-CHK-01",
            SerialNumber = "SN-100",
            BinLocation = "1A11",
            YardName = "Shep North",
            TransactionType = "Rec",
            FormNumber = "PS-001"
        };

        var item2 = new MaterialItem
        {
            Id = 102,
            JobNumber = "251078C",
            PoNumber = "0435",
            BomId = "FLG-200",
            Description = "2\" 600# WN Flange",
            Category = "Flange",
            Subcategory = "Weld Neck",
            QuantityReceived = 20,
            Unit = "EA",
            HeatNumber = "HT-FLG-02",
            SerialNumber = "SN-200",
            BinLocation = "1W Pad",
            YardName = "Shep North",
            TransactionType = "Rec",
            FormNumber = "PS-002"
        };

        db.Materials.AddRange(item1, item2);
        await db.SaveChangesAsync();

        var persona = new UserPersonaService("shep-north");
        var pageModel = new InventoryLogModel(db, persona);

        var selection = new List<InventoryLogModel.BolItemSelectionDto>
        {
            new() { ItemId = 101, Quantity = 4, Location = "Pallet 1", Notes = "Skid 104 Check Valve" },
            new() { ItemId = 102, Quantity = 8, Location = "Pallet 2", Notes = "Skid 104 Flanges" }
        };
        string selectionJson = JsonSerializer.Serialize(selection);

        // Create Inter-Yard Pick List (Shep North -> Shep South) via Amazon Cart -> KittingSyncService
        var result = await pageModel.OnPostCreateBolFromSelectionAsync(
            selectedItemsJson: selectionJson,
            jobNumber: "251078C",
            shipTo: "Cenovus",
            kitter: "Marcus Vance",
            type: "Shiploose",
            notes: "Inter-yard transfer staged for driver",
            itemIds: null,
            quantities: null,
            locations: null,
            destinationYard: "Shep South",
            stagingLocation: "Walkway"
        );

        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal("/KittingLog", redirect.PageName);

        var createdBol = await db.BillsOfLading.FirstOrDefaultAsync();
        Assert.NotNull(createdBol);
        Assert.StartsWith("BOL-251078-SN-SS-", createdBol!.BolNumber);
        Assert.Equal("Shep North", createdBol.OriginYard);
        Assert.Equal("Shep South", createdBol.DestinationYard);
        Assert.Equal("Alstar Group - Shep South Yard", createdBol.ShipTo);
        Assert.Equal("Pick List", createdBol.Status);
        Assert.Equal("Open - Pending Kitting", createdBol.PickListStatus);
        Assert.False(createdBol.InventoryStaged);
        Assert.False(createdBol.InventoryDeducted); // MUST NOT be deducted or staged before Kitter actually picks!

        // Inventory stays available until Kitter picks items live in Kitting Log
        var kittingEntry = await db.KittingLogs.Include(k => k.LineItems).SingleAsync(k => k.BillOfLadingId == createdBol.Id);
        Assert.Empty(await db.Materials.Where(m => m.TransactionType == "Staged").ToListAsync());

        // Kitter picks & stages live, then Yard Admin approves exit for Driver
        var kitterPersona = new UserPersonaService("shep-north-kitter");
        var kittingSync = new KittingSyncService(db, new ShippingService(db));
        var startRes = await kittingSync.StartKittingAsync(kittingEntry.Id, kitterPersona);
        Assert.True(startRes.Success, startRes.ErrorMessage);

        var kLine1 = kittingEntry.LineItems.Single(l => l.BomId == "VALVE-100");
        var kLine2 = kittingEntry.LineItems.Single(l => l.BomId == "FLG-200");
        var pickRes = await kittingSync.UpdatePickProgressAsync(kittingEntry.Id, new[]
        {
            new KittingPickLineUpdate { KittingLineItemId = kLine1.Id, QuantityPicked = 4, KitContainerType = "Pallet", KitLocation = "Pallet 1", StageBaseLocation = "Walkway" },
            new KittingPickLineUpdate { KittingLineItemId = kLine2.Id, QuantityPicked = 8, KitContainerType = "Pallet", KitLocation = "Pallet 2", StageBaseLocation = "Walkway" }
        }, kitterPersona);
        Assert.True(pickRes.Success, pickRes.ErrorMessage);

        var submitRes = await kittingSync.SubmitStagedKittingAsync(kittingEntry.Id, kitterPersona);
        Assert.True(submitRes.Success, submitRes.ErrorMessage);
        var approveRes = await kittingSync.ApproveDepartmentExitAsync(kittingEntry.Id, "Driver / Inter-Yard", "Mike Driver", "Approved for shuttle", persona);
        Assert.True(approveRes.Success, approveRes.ErrorMessage);

        createdBol = await db.BillsOfLading.FindAsync(createdBol.Id);
        Assert.Equal("Ready for Driver", createdBol!.Status);
        Assert.True(createdBol.InventoryStaged);
        Assert.False(createdBol.InventoryDeducted);
        Assert.Equal(2, createdBol.PalletCount);
        Assert.Equal(0, createdBol.CrateCount);

        // Verify no ExpectedOrder created yet (only Shipping driver signature creates ExpectedOrder)
        Assert.Empty(await db.ExpectedOrders.ToListAsync());

        // Verify BolLineItems
        var lines = await db.BolLineItems.Where(l => l.BillOfLadingId == createdBol.Id).ToListAsync();
        Assert.Equal(2, lines.Count);
        Assert.Contains(lines, l => l.BomId == "VALVE-100" && l.Quantity == 4 && l.SourceLocation == "1A11" && l.KittedLocation == "Pallet 1");

        // Verify Staged MaterialItem rows (NOT Shipped or Outbound yet!)
        Assert.Empty(await db.Materials.Where(m => m.TransactionType == "Shipped" || m.TransactionType == "Outbound").ToListAsync());

        var stagedRows = await db.Materials.Where(m => m.TransactionType == "Staged").ToListAsync();
        Assert.Equal(2, stagedRows.Count);
        Assert.All(stagedRows, s =>
        {
            Assert.Equal("Staged in Kitting", s.Status);
            Assert.Equal("Shep North", s.YardName);
            Assert.Equal("Shep North", s.OriginYard);
            Assert.Equal("Shep South", s.DestinationYard);
            Assert.Equal("Walkway", s.BinLocation);
            Assert.Equal(createdBol.Id, s.LinkedBolId);
        });
        Assert.Contains(stagedRows, s => s.BomId == "VALVE-100" && s.PreviousBinLocation == "1A11" && s.QuantityReceived == 4);
        Assert.Contains(stagedRows, s => s.BomId == "FLG-200" && s.PreviousBinLocation == "1W Pad" && s.QuantityReceived == 8);

        // Verify SourceBolLineItemId is stamped on every Staged MaterialItem row
        var valveLine = lines.Single(l => l.BomId == "VALVE-100");
        var flgLine = lines.Single(l => l.BomId == "FLG-200");
        Assert.Equal(valveLine.Id, stagedRows.Single(s => s.BomId == "VALVE-100").SourceBolLineItemId);
        Assert.Equal(flgLine.Id, stagedRows.Single(s => s.BomId == "FLG-200").SourceBolLineItemId);

        // Verify Rolled-Up Net Qty reflects reduced AvailableOnHand and accurate StagedQty
        await pageModel.OnGetAsync();
        var valveRollup = pageModel.RolledUpItems.Single(r => r.BomId == "VALVE-100");
        Assert.Equal(10, valveRollup.TotalReceived);
        Assert.Equal(4, valveRollup.StagedQty);
        Assert.Equal(6, valveRollup.AvailableOnHand);
    }

    [Theory]
    [InlineData("shep-north", "Shep North", 10)]
    [InlineData("shep-south", "Shep South", 20)]
    [InlineData("fulton", "Fulton", 30)]
    [InlineData("leduc", "Leduc", 40)]
    public async Task MultiPersona_IdenticalBinNames_RemainStrictlyIsolatedPerYard(string personaId, string expectedYard, decimal expectedQty)
    {
        await using var db = CreateInMemoryDbContext($"Test_YardIsolation_{personaId}_{Guid.NewGuid()}");

        // Seed identical BOM and identical bin names ("1A11", "1W Pad", "Quarantine") in all 4 yards
        db.Materials.AddRange(
            new MaterialItem { YardName = "Shep North", BomId = "SHARED-FLG", Description = "2\" Flange", BinLocation = "1A11", QuantityReceived = 10, TransactionType = "Rec" },
            new MaterialItem { YardName = "Shep South", BomId = "SHARED-FLG", Description = "2\" Flange", BinLocation = "1A11", QuantityReceived = 20, TransactionType = "Rec" },
            new MaterialItem { YardName = "Fulton", BomId = "SHARED-FLG", Description = "2\" Flange", BinLocation = "1W Pad", QuantityReceived = 30, TransactionType = "Rec" },
            new MaterialItem { YardName = "Leduc", BomId = "SHARED-FLG", Description = "2\" Flange", BinLocation = "Quarantine", QuantityReceived = 40, TransactionType = "Rec" }
        );
        await db.SaveChangesAsync();

        // Yard persona sees ONLY its own yard
        var yardModel = new InventoryLogModel(db, new UserPersonaService(personaId));
        await yardModel.OnGetAsync();

        Assert.Single(yardModel.RolledUpItems);
        Assert.Equal(expectedYard, yardModel.RolledUpItems[0].YardName);
        Assert.Equal(expectedQty, yardModel.RolledUpItems[0].AvailableOnHand);
        Assert.Single(yardModel.LedgerItems);
        Assert.Equal(expectedYard, yardModel.LedgerItems[0].YardName);

        // Dev Admin sees all 4 yards kept completely separate (no bin collision)
        var devModel = new InventoryLogModel(db, new UserPersonaService("dev-admin"));
        await devModel.OnGetAsync();

        Assert.Equal(4, devModel.RolledUpItems.Count);
        Assert.Equal(100, devModel.TotalAvailableOnHand);
        Assert.Equal(10, devModel.RolledUpItems.Single(r => r.YardName == "Shep North").AvailableOnHand);
        Assert.Equal(20, devModel.RolledUpItems.Single(r => r.YardName == "Shep South").AvailableOnHand);
        Assert.Equal(30, devModel.RolledUpItems.Single(r => r.YardName == "Fulton").AvailableOnHand);
        Assert.Equal(40, devModel.RolledUpItems.Single(r => r.YardName == "Leduc").AvailableOnHand);

        // Dev Admin can narrow with YardFilter
        devModel.YardFilter = expectedYard;
        await devModel.OnGetAsync();
        Assert.Single(devModel.RolledUpItems);
        Assert.Equal(expectedQty, devModel.RolledUpItems[0].AvailableOnHand);
    }

    [Fact]
    public async Task OutboundTab_ShowsActiveAndClearedTransfersForOriginAndDestinationYards_AndHidesUnrelatedYards()
    {
        await using var db = CreateInMemoryDbContext($"Test_Outbound_{Guid.NewGuid()}");

        db.Materials.AddRange(
            new MaterialItem
            {
                BomId = "FLG-OB-1",
                Description = "Active Transfer SN -> SS",
                TransactionType = "Outbound",
                Status = "Outbound - In Transit",
                YardName = "Shep North",
                OriginYard = "Shep North",
                DestinationYard = "Shep South",
                PreviousBinLocation = "1A11",
                BinLocation = "Walkway",
                FormNumber = "AO26.BOL010",
                QuantityReceived = 6,
                IsOutboundCleared = false
            },
            new MaterialItem
            {
                BomId = "VLV-OB-2",
                Description = "Cleared Transfer SN -> SS",
                TransactionType = "Outbound",
                Status = "Delivered to Shep South",
                YardName = "Shep North",
                OriginYard = "Shep North",
                DestinationYard = "Shep South",
                PreviousBinLocation = "2B01",
                BinLocation = "Walkway",
                FormNumber = "AO26.BOL008",
                QuantityReceived = 3,
                IsOutboundCleared = true
            }
        );
        await db.SaveChangesAsync();

        // Origin yard (Shep North) sees both active and cleared
        var snModel = new InventoryLogModel(db, new UserPersonaService("shep-north")) { SelectedTab = "outbound" };
        await snModel.OnGetAsync();
        Assert.Equal(2, snModel.OutboundItems.Count);
        Assert.Equal(1, snModel.ActiveOutboundCount);
        Assert.Equal(1, snModel.ClearedOutboundCount);

        // Destination yard (Shep South) ALSO sees both active and cleared
        var ssModel = new InventoryLogModel(db, new UserPersonaService("shep-south")) { SelectedTab = "outbound" };
        await ssModel.OnGetAsync();
        Assert.Equal(2, ssModel.OutboundItems.Count);
        Assert.Equal(1, ssModel.ActiveOutboundCount);
        Assert.Equal(1, ssModel.ClearedOutboundCount);

        // Filter to active only
        ssModel.OutboundStatusFilter = "active";
        await ssModel.OnGetAsync();
        Assert.Single(ssModel.OutboundItems);
        Assert.False(ssModel.OutboundItems[0].IsOutboundCleared);

        // Unrelated yard (Fulton) sees ZERO outbound rows
        var fultonModel = new InventoryLogModel(db, new UserPersonaService("fulton")) { SelectedTab = "outbound" };
        await fultonModel.OnGetAsync();
        Assert.Empty(fultonModel.OutboundItems);
        Assert.Equal(0, fultonModel.ActiveOutboundCount);
    }

    [Fact]
    public async Task OnPostLogKittingAsync_DeductsStockPermanentlyWithKittingMetadata_AndEnforcesYardScope()
    {
        await using var db = CreateInMemoryDbContext($"Test_Kitting_{Guid.NewGuid()}");

        var source = new MaterialItem
        {
            JobNumber = "251078C",
            PoNumber = "251078C0435",
            BomId = "FLG2-1RFWNST350",
            Description = "2\" 150# RF Weld Neck",
            Category = "Flange",
            QuantityReceived = 20,
            Unit = "EA",
            HeatNumber = "HT-SN-01",
            BinLocation = "1A11",
            YardName = "Shep North",
            TransactionType = "Rec",
            FormNumber = "PS-SN-1001"
        };
        db.Materials.Add(source);
        await db.SaveChangesAsync();

        // Fulton persona cannot kit Shep North stock -> returns ForbidResult
        var fultonModel = new InventoryLogModel(db, new UserPersonaService("fulton"));
        var unauthResult = await fultonModel.OnPostLogKittingAsync(source.Id, 4, "Fabrication", "10101A", "101", "Devon", "HT-SN-01", "Unauthorized");
        Assert.IsType<ForbidResult>(unauthResult);
        Assert.Single(await db.Materials.ToListAsync());

        // Shep North persona logs Fabrication, Assembly, and Shiploose kitting exits
        var snModel = new InventoryLogModel(db, new UserPersonaService("shep-north"));
        await snModel.OnPostLogKittingAsync(source.Id, 4, "Fabrication", "10101A", "101", "Marcus Vance", "HT-SN-01", "Spool 10101A");
        await snModel.OnPostLogKittingAsync(source.Id, 2, "Assembly", "ASM-202", "102", "Marcus Vance", "HT-SN-01", "Assm pack");
        await snModel.OnPostLogKittingAsync(source.Id, 3, "Shiploose", null, "101", "Marcus Vance", "HT-SN-01", "Priority 101 loose");

        var kittedRows = await db.Materials.Where(m => m.TransactionType == "Kitted // Issued").ToListAsync();
        Assert.Equal(3, kittedRows.Count);

        var fabRow = kittedRows.Single(r => r.KittingType == "Fabrication");
        Assert.Equal("10101A", fabRow.ControlNumber);
        Assert.Equal("101", fabRow.Priority);
        Assert.Equal("HT-SN-01", fabRow.HeatNumber);
        Assert.Equal("1A11", fabRow.PreviousBinLocation);
        Assert.Equal("Shep North", fabRow.YardName);

        // Verify AvailableOnHand permanently reduced: 20 - (4 + 2 + 3) = 11
        await snModel.OnGetAsync();
        var rollup = snModel.RolledUpItems.Single(r => r.BomId == "FLG2-1RFWNST350");
        Assert.Equal(20, rollup.TotalReceived);
        Assert.Equal(9, rollup.TotalIssuedShipped);
        Assert.Equal(11, rollup.AvailableOnHand);
    }

    [Fact]
    public async Task EnsureFullTransactionsLoadedAsync_PreservesMultiYardAndStagedRows()
    {
        await using var db = CreateInMemoryDbContext($"Test_Preserve_{Guid.NewGuid()}");

        db.Materials.AddRange(
            new MaterialItem { YardName = "Shep South", BomId = "SS-01", TransactionType = "Rec", QuantityReceived = 5 },
            new MaterialItem { YardName = "Shep North", BomId = "SN-01", TransactionType = "Staged", QuantityReceived = 2 }
        );
        await db.SaveChangesAsync();

        await InventoryImportService.EnsureFullTransactionsLoadedAsync(db);

        var all = await db.Materials.ToListAsync();
        Assert.Equal(2, all.Count);
        Assert.Contains(all, m => m.YardName == "Shep South" && m.BomId == "SS-01");
        Assert.Contains(all, m => m.TransactionType == "Staged" && m.BomId == "SN-01");
    }

    [Fact]
    public async Task IndexModel_OnGetAsync_ScopesMaterialsByYardPersona()
    {
        await using var db = CreateInMemoryDbContext($"Test_IndexScope_{Guid.NewGuid()}");

        db.Materials.AddRange(
            new MaterialItem { YardName = "Shep North", BomId = "SN-01", Description = "North Valve", QuantityReceived = 5, BinLocation = "1A11" },
            new MaterialItem { YardName = "Shep South", BomId = "SS-01", Description = "South Flange", QuantityReceived = 8, BinLocation = "1A11" },
            new MaterialItem { YardName = "Fulton", BomId = "FL-01", Description = "Fulton Pipe", QuantityReceived = 12, BinLocation = "1W Pad" }
        );
        await db.SaveChangesAsync();

        var ssIndex = new IndexModel(db, new UserPersonaService("shep-south"));
        await ssIndex.OnGetAsync();
        Assert.Single(ssIndex.Materials);
        Assert.Equal("SS-01", ssIndex.Materials[0].BomId);
        Assert.Equal(8m, ssIndex.TotalQuantityReceived);

        var devIndex = new IndexModel(db, new UserPersonaService("dev-admin"));
        await devIndex.OnGetAsync();
        Assert.Equal(3, devIndex.TotalItems);
        Assert.Equal(25m, devIndex.TotalQuantityReceived);
    }

    [Fact]
    public async Task OnPostCreateBolFromSelectionAsync_CrossYardAuthorization_ReturnsForbid()
    {
        await using var db = CreateInMemoryDbContext($"Test_BolForbid_{Guid.NewGuid()}");

        var northItem = new MaterialItem
        {
            JobNumber = "251078C",
            BomId = "VLV-AUTH",
            Description = "North Only Valve",
            QuantityReceived = 10,
            YardName = "Shep North",
            BinLocation = "1A11",
            TransactionType = "Rec"
        };
        db.Materials.Add(northItem);
        await db.SaveChangesAsync();

        var southModel = new InventoryLogModel(db, new UserPersonaService("shep-south"));
        var payload = JsonSerializer.Serialize(new[] { new { ItemId = northItem.Id, Quantity = 2m, Location = "Pallet 1" } });

        var result = await southModel.OnPostCreateBolFromSelectionAsync(
            selectedItemsJson: payload,
            jobNumber: "251078C",
            shipTo: "Cenovus",
            kitter: "Elena",
            type: "Shiploose",
            notes: null,
            itemIds: null,
            quantities: null,
            locations: null);

        Assert.IsType<ForbidResult>(result);
        Assert.Empty(await db.BillsOfLading.ToListAsync());
        Assert.Empty(await db.Materials.Where(m => m.TransactionType == "Staged").ToListAsync());
    }

    [Fact]
    public async Task OnPostLogKittingAsync_RejectsQuarantineAndNonAvailableSourceRows()
    {
        await using var db = CreateInMemoryDbContext($"Test_KitQuar_{Guid.NewGuid()}");

        var quarItem = new MaterialItem
        {
            JobNumber = "251078C",
            BomId = "Q-VALVE",
            Description = "Damaged Valve",
            QuantityReceived = 5,
            YardName = "Shep North",
            BinLocation = "Quarantine",
            TransactionType = "Quarantine",
            Status = "Quarantine"
        };
        db.Materials.Add(quarItem);
        await db.SaveChangesAsync();

        var snModel = new InventoryLogModel(db, new UserPersonaService("shep-north"));
        var result = await snModel.OnPostLogKittingAsync(quarItem.Id, 1m, "Fabrication", "10101A", "101", "Marcus", null, null);

        Assert.IsType<RedirectToPageResult>(result);
        Assert.Empty(await db.Materials.Where(m => m.TransactionType == "Kitted // Issued").ToListAsync());
    }

    [Fact]
    public async Task OnPostLogKittingAsync_RejectsOverKittingExceedingAvailableOnHand()
    {
        await using var db = CreateInMemoryDbContext($"Test_OverKit_{Guid.NewGuid()}");

        var recItem = new MaterialItem
        {
            JobNumber = "251078C",
            BomId = "FLG-LIMIT",
            Description = "Limited Flange",
            QuantityReceived = 5,
            YardName = "Shep North",
            BinLocation = "1A11",
            TransactionType = "Rec"
        };
        db.Materials.Add(recItem);
        await db.SaveChangesAsync();

        var snModel = new InventoryLogModel(db, new UserPersonaService("shep-north"));

        // Attempt to kit 6 when only 5 are available -> rejected
        await snModel.OnPostLogKittingAsync(recItem.Id, 6m, "Fabrication", "10101A", "101", "Marcus", null, null);
        Assert.Empty(await db.Materials.Where(m => m.TransactionType == "Kitted // Issued").ToListAsync());

        // Kit 3 -> succeeds, leaving 2 available
        await snModel.OnPostLogKittingAsync(recItem.Id, 3m, "Fabrication", "10101A", "101", "Marcus", null, null);
        Assert.Single(await db.Materials.Where(m => m.TransactionType == "Kitted // Issued").ToListAsync());

        // Attempt to kit 3 more when only 2 remain -> rejected (zero negative AvailableOnHand)
        await snModel.OnPostLogKittingAsync(recItem.Id, 3m, "Assembly", "ASM-1", "101", "Marcus", null, null);
        Assert.Single(await db.Materials.Where(m => m.TransactionType == "Kitted // Issued").ToListAsync());

        await snModel.OnGetAsync();
        Assert.Equal(2m, snModel.RolledUpItems.Single(r => r.BomId == "FLG-LIMIT").AvailableOnHand);
    }

    [Fact]
    public async Task OnPostCreateBolFromSelectionAsync_RejectsOverStagingAndMultiBolDoubleStaging()
    {
        await using var db = CreateInMemoryDbContext($"Test_OverStage_{Guid.NewGuid()}");

        var recItem = new MaterialItem
        {
            JobNumber = "251078C",
            BomId = "VLV-STAGE",
            Description = "Stage Limit Valve",
            QuantityReceived = 6,
            YardName = "Shep North",
            BinLocation = "1A11",
            TransactionType = "Rec"
        };
        db.Materials.Add(recItem);
        await db.SaveChangesAsync();

        var snPersona = new UserPersonaService("shep-north");
        var snModel = new InventoryLogModel(db, snPersona);

        // Pick List #1 -> Kitter picks 4 live -> 2 EA left
        var payload1 = JsonSerializer.Serialize(new[] { new { ItemId = recItem.Id, Quantity = 4m, Location = "Pallet 1" } });
        await snModel.OnPostCreateBolFromSelectionAsync(payload1, "251078C", "Cenovus", "Marcus", "Shiploose", null, null, null, null);
        Assert.Single(await db.BillsOfLading.ToListAsync());

        var kEntry = await db.KittingLogs.Include(k => k.LineItems).SingleAsync();
        var sync = new KittingSyncService(db, new ShippingService(db));
        await sync.UpdatePickProgressAsync(kEntry.Id, new[]
        {
            new KittingPickLineUpdate { KittingLineItemId = kEntry.LineItems[0].Id, QuantityPicked = 4m, KitContainerType = "Pallet", KitLocation = "Pallet 1", StageBaseLocation = "Walkway" }
        }, snPersona);

        // Second Pick List tries to reserve 4 more (only 2 left) -> rejected (prevents multi-BOL double-staging!)
        var payload2 = JsonSerializer.Serialize(new[] { new { ItemId = recItem.Id, Quantity = 4m, Location = "Pallet 2" } });
        var overResult = await snModel.OnPostCreateBolFromSelectionAsync(payload2, "251078C", "Cenovus", "Marcus", "Shiploose", null, null, null, null);
        var redirect = Assert.IsType<RedirectToPageResult>(overResult);
        Assert.Null(redirect.PageName); // Redirects back to InventoryLog, not /KittingLog
        Assert.Single(await db.BillsOfLading.ToListAsync());
        Assert.Single(await db.Materials.Where(m => m.TransactionType == "Staged").ToListAsync());

        await snModel.OnGetAsync();
        Assert.Equal(2m, snModel.RolledUpItems.Single(r => r.BomId == "VLV-STAGE").AvailableOnHand);
    }

    [Fact]
    public async Task OnPostCreateBolFromSelectionAsync_RejectsMultiYardMixedSelections()
    {
        await using var db = CreateInMemoryDbContext($"Test_MixedYard_{Guid.NewGuid()}");

        var snItem = new MaterialItem { BomId = "MIX-1", Description = "North Item", YardName = "Shep North", BinLocation = "1A11", QuantityReceived = 5, TransactionType = "Rec" };
        var ssItem = new MaterialItem { BomId = "MIX-2", Description = "South Item", YardName = "Shep South", BinLocation = "1A11", QuantityReceived = 5, TransactionType = "Rec" };
        db.Materials.AddRange(snItem, ssItem);
        await db.SaveChangesAsync();

        var devModel = new InventoryLogModel(db, new UserPersonaService("dev-admin"));
        var payload = JsonSerializer.Serialize(new[]
        {
            new { ItemId = snItem.Id, Quantity = 1m, Location = "Pallet 1" },
            new { ItemId = ssItem.Id, Quantity = 1m, Location = "Pallet 1" }
        });

        var result = await devModel.OnPostCreateBolFromSelectionAsync(payload, "251078C", "Cenovus", "Aaron", "Shiploose", null, null, null, null);
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Null(redirect.PageName);
        Assert.Empty(await db.BillsOfLading.ToListAsync());
        Assert.Empty(await db.Materials.Where(m => m.TransactionType == "Staged").ToListAsync());
    }

    [Fact]
    public async Task InventoryLogModel_GlobalClientAndJobScope_FiltersAllViewsAndKpis()
    {
        await using var db = CreateInMemoryDbContext($"Test_ClientJobScope_{Guid.NewGuid()}");

        db.Materials.AddRange(
            new MaterialItem { JobNumber = "251078C", BomId = "CNRL-78-A", Description = "CNRL 78 Valve", YardName = "Shep North", FormNumber = "PS-78A", QuantityReceived = 5, TransactionType = "Rec" },
            new MaterialItem { JobNumber = "251082C", BomId = "CNRL-82-B", Description = "CNRL 82 Flange", YardName = "Shep North", FormNumber = "PS-82B", QuantityReceived = 8, TransactionType = "Rec" },
            new MaterialItem { JobNumber = "261073C", BomId = "CEN-73-C", Description = "Cenovus 73 Gasket", YardName = "Shep North", FormNumber = "PS-73C", QuantityReceived = 12, TransactionType = "Rec" },
            new MaterialItem { JobNumber = "251078C", BomId = "CNRL-78-OB", Description = "CNRL 78 Outbound", YardName = "Shep North", OriginYard = "Shep North", DestinationYard = "Shep South", FormNumber = "BOL-78", QuantityReceived = 2, TransactionType = "Outbound" },
            new MaterialItem { JobNumber = "261073C", BomId = "CEN-73-OB", Description = "Cenovus 73 Outbound", YardName = "Shep North", OriginYard = "Shep North", DestinationYard = "Shep South", FormNumber = "BOL-73", QuantityReceived = 4, TransactionType = "Outbound" }
        );
        await db.SaveChangesAsync();

        // 1. Client-level CNRL (All CNRL Jobs: 251078C + 251082C)
        var cnrlAllModel = new InventoryLogModel(db, new UserPersonaService("dev-admin", true, activeClient: "CNRL", activeJob: null));
        await cnrlAllModel.OnGetAsync();
        Assert.Equal(3, cnrlAllModel.TotalUniqueBomCount);
        Assert.Equal(3, cnrlAllModel.TotalShipmentsCount);
        Assert.DoesNotContain(cnrlAllModel.RolledUpItems, r => r.BomId == "CEN-73-C");
        Assert.Contains(cnrlAllModel.RolledUpItems, r => r.BomId == "CNRL-78-A");
        Assert.Contains(cnrlAllModel.RolledUpItems, r => r.BomId == "CNRL-82-B");
        Assert.Single(cnrlAllModel.OutboundItems);
        Assert.Equal("CNRL-78-OB", cnrlAllModel.OutboundItems[0].BomId);

        // 2. Job-level CNRL -> 251078C only
        var cnrl78Model = new InventoryLogModel(db, new UserPersonaService("dev-admin", true, activeClient: "CNRL", activeJob: "251078C"));
        await cnrl78Model.OnGetAsync();
        Assert.Equal(2, cnrl78Model.TotalUniqueBomCount);
        Assert.Contains(cnrl78Model.RolledUpItems, r => r.BomId == "CNRL-78-A");
        Assert.DoesNotContain(cnrl78Model.RolledUpItems, r => r.BomId == "CNRL-82-B");
        Assert.DoesNotContain(cnrl78Model.RolledUpItems, r => r.BomId == "CEN-73-C");

        // 3. Client-level Cenovus -> 261073C only
        var cenovusModel = new InventoryLogModel(db, new UserPersonaService("dev-admin", true, activeClient: "Cenovus", activeJob: null));
        await cenovusModel.OnGetAsync();
        Assert.Equal(2, cenovusModel.TotalUniqueBomCount);
        Assert.Contains(cenovusModel.RolledUpItems, r => r.BomId == "CEN-73-C");
        Assert.DoesNotContain(cenovusModel.RolledUpItems, r => r.BomId == "CNRL-78-A");
        Assert.Single(cenovusModel.OutboundItems);
        Assert.Equal("CEN-73-OB", cenovusModel.OutboundItems[0].BomId);
    }

    [Fact]
    public async Task InventoryLogModel_ClickableSorting_OrdersRollupAndLedgerViewsAscAndDesc()
    {
        await using var db = CreateInMemoryDbContext($"Test_Sorting_{Guid.NewGuid()}");

        db.Materials.AddRange(
            new MaterialItem { JobNumber = "251078C", BomId = "BOM-10", Dimensions = "4\"", Description = "Bravo Valve", FormNumber = "PS-20", QuantityReceived = 5, YardName = "Shep North", TransactionType = "Rec", ReceivedDate = new DateTime(2026, 10, 2) },
            new MaterialItem { JobNumber = "251078C", BomId = "BOM-2", Dimensions = "2\"", Description = "Alpha Flange", FormNumber = "PS-3", QuantityReceived = 25, YardName = "Shep North", TransactionType = "Rec", ReceivedDate = new DateTime(2026, 10, 5) },
            new MaterialItem { JobNumber = "251078C", BomId = "BOM-1", Dimensions = "6\"", Description = "Charlie Pipe", FormNumber = "PS-100", QuantityReceived = 12, YardName = "Shep North", TransactionType = "Rec", ReceivedDate = new DateTime(2026, 10, 1) }
        );
        await db.SaveChangesAsync();

        // Rollup view: Natural BOM ID ascending (BOM-1, BOM-2, BOM-10)
        var rollupAsc = new InventoryLogModel(db, new UserPersonaService("shep-north")) { SelectedTab = "rollup", SortBy = "bom", SortDir = "asc" };
        await rollupAsc.OnGetAsync();
        Assert.Equal(new[] { "BOM-1", "BOM-2", "BOM-10" }, rollupAsc.RolledUpItems.Select(r => r.BomId).ToArray());
        Assert.Equal("▲", rollupAsc.GetSortIndicator("bom"));
        Assert.Equal("desc", rollupAsc.GetNextSortDir("bom"));

        // Rollup view: Available descending (25, 12, 5)
        var rollupAvailDesc = new InventoryLogModel(db, new UserPersonaService("shep-north")) { SelectedTab = "rollup", SortBy = "available", SortDir = "desc" };
        await rollupAvailDesc.OnGetAsync();
        Assert.Equal(new[] { 25m, 12m, 5m }, rollupAvailDesc.RolledUpItems.Select(r => r.AvailableOnHand).ToArray());
        Assert.Equal("▼", rollupAvailDesc.GetSortIndicator("available"));
        Assert.Equal("asc", rollupAvailDesc.GetNextSortDir("available"));

        // Shipment / Ledger view: Form # ascending natural (PS-3, PS-20, PS-100) and descending
        var ledgerFormAsc = new InventoryLogModel(db, new UserPersonaService("shep-north")) { SelectedTab = "ledger", SortBy = "form", SortDir = "asc" };
        await ledgerFormAsc.OnGetAsync();
        Assert.Equal(new[] { "PS-3", "PS-20", "PS-100" }, ledgerFormAsc.LedgerItems.Select(m => m.FormNumber).ToArray());

        var ledgerDateDesc = new InventoryLogModel(db, new UserPersonaService("shep-north")) { SelectedTab = "ledger", SortBy = "date", SortDir = "desc" };
        await ledgerDateDesc.OnGetAsync();
        Assert.Equal(new[] { "BOM-2", "BOM-10", "BOM-1" }, ledgerDateDesc.LedgerItems.Select(m => m.BomId).ToArray());
    }

    [Fact]
    public async Task IndexModel_PipelineCounts_RespectYardClientAndJobScope()
    {
        await using var db = CreateInMemoryDbContext($"Test_PipelineCounts_{Guid.NewGuid()}");

        db.ExpectedOrders.AddRange(
            new ExpectedOrder { JobNumber = "251078C", PoNumber = "0100", ClientName = "CNRL", DestinationYard = "Shep North", HasLandedInYard = false },
            new ExpectedOrder { JobNumber = "251078C", PoNumber = "0101", ClientName = "CNRL", OriginYard = "Shep North", DestinationYard = "Shep South", HasLandedInYard = false },
            new ExpectedOrder { JobNumber = "261073C", PoNumber = "0200", ClientName = "Cenovus", DestinationYard = "Shep North", HasLandedInYard = false }
        );
        db.ReceivingLogs.AddRange(
            new ReceivingLogEntry { JobNumber = "251078C", ClientName = "CNRL", YardName = "Shep North", Status = "Inspecting" },
            new ReceivingLogEntry { JobNumber = "261073C", ClientName = "Cenovus", YardName = "Shep North", Status = "Pending Admin Approval" }
        );
        db.InspectionErrors.AddRange(
            new InspectionError { JpKey = "251078C0100", JobNumber = "251078C", YardName = "Shep North", IsResolved = false, IsQuarantinedInInventory = true },
            new InspectionError { JpKey = "261073C0200", JobNumber = "261073C", YardName = "Shep South", IsResolved = false, IsQuarantinedInInventory = false }
        );
        db.Materials.AddRange(
            new MaterialItem { JobNumber = "251078C", BomId = "SN-PIPE", FormNumber = "PS-1", YardName = "Shep North", TransactionType = "Rec", QuantityReceived = 10 },
            new MaterialItem { JobNumber = "251078C", BomId = "SN-PIPE", FormNumber = "BOL-1", YardName = "Shep North", TransactionType = "Staged", QuantityReceived = 2 },
            new MaterialItem { JobNumber = "251078C", BomId = "SN-OB", FormNumber = "BOL-2", YardName = "Shep North", OriginYard = "Shep North", DestinationYard = "Shep South", TransactionType = "Outbound", QuantityReceived = 3, IsOutboundCleared = false },
            new MaterialItem { JobNumber = "261073C", BomId = "CEN-PIPE", FormNumber = "PS-9", YardName = "Shep North", TransactionType = "Rec", QuantityReceived = 4 }
        );
        db.BillsOfLading.AddRange(
            new BillOfLading { BolNumber = "AO26.BOL001", JobNumber = "251078C", OriginYard = "Shep North", Status = "Ready for Driver" },
            new BillOfLading { BolNumber = "AO26.BOL002", JobNumber = "251078C", OriginYard = "Shep North", DestinationYard = "Shep South", Status = "Signed & Dispatched" },
            new BillOfLading { BolNumber = "AO26.BOL003", JobNumber = "261073C", OriginYard = "Shep North", Status = "Ready for Driver" }
        );
        await db.SaveChangesAsync();

        // Shep North + CNRL + 251078C
        var snCnrlIndex = new IndexModel(db, new UserPersonaService("shep-north", true, activeClient: "CNRL", activeJob: "251078C"));
        await snCnrlIndex.OnGetAsync();

        Assert.Equal(1, snCnrlIndex.OrderingActiveCount);
        Assert.Equal(1, snCnrlIndex.ReceivingQueueCount);
        Assert.Equal(1, snCnrlIndex.ReceivingInspectingCount);
        Assert.Equal(1, snCnrlIndex.ErrorOpenCount);
        Assert.Equal(1, snCnrlIndex.ErrorQuarantinedCount);
        Assert.Equal(2, snCnrlIndex.InventoryUniqueBomCount); // SN-PIPE + SN-OB
        Assert.Equal(1, snCnrlIndex.InventoryStagedCount);
        Assert.Equal(1, snCnrlIndex.InventoryOutboundCount);
        Assert.Equal(1, snCnrlIndex.ShippingReadyCount);
        Assert.Equal(1, snCnrlIndex.ShippingDispatchedCount);

        // Shep South + CNRL sees incoming inter-yard Ordering count and Outbound transfer from Shep North
        var ssCnrlIndex = new IndexModel(db, new UserPersonaService("shep-south", true, activeClient: "CNRL", activeJob: null));
        await ssCnrlIndex.OnGetAsync();
        Assert.Equal(1, ssCnrlIndex.OrderingInterYardCount);
        Assert.Equal(1, ssCnrlIndex.InventoryOutboundCount);
        Assert.Equal(1, ssCnrlIndex.ShippingInterYardCount);

        // Dev Admin + Cenovus sees only Cenovus 261073C pipeline counts
        var devCenovusIndex = new IndexModel(db, new UserPersonaService("dev-admin", true, activeClient: "Cenovus", activeJob: null));
        await devCenovusIndex.OnGetAsync();
        Assert.Equal(1, devCenovusIndex.OrderingActiveCount);
        Assert.Equal(1, devCenovusIndex.ReceivingPendingApprovalCount);
        Assert.Equal(1, devCenovusIndex.ErrorOpenCount);
        Assert.Equal(1, devCenovusIndex.InventoryUniqueBomCount);
        Assert.Equal(1, devCenovusIndex.ShippingReadyCount);
    }

    [Fact]
    public async Task InterYardTransferRollup_Tracks_64_To_54_Shipped10_AcrossLifecycle()
    {
        await using var db = CreateInMemoryDbContext($"Test_64_54_10_{Guid.NewGuid()}");

        var recItem = new MaterialItem
        {
            JobNumber = "261037C",
            PoNumber = "261037C5100",
            BomId = "FLG2-1RFWNST350",
            Description = "2\" 150# RF Weld Neck Flange Std A350-LF2 CL.1",
            Category = "Flange",
            QuantityReceived = 64m,
            Unit = "EA",
            HeatNumber = "HT-261037C-01",
            BinLocation = "1A11",
            YardName = "Shep North",
            TransactionType = "Rec",
            FormNumber = "PS-261037C-5100"
        };
        db.Materials.Add(recItem);
        await db.SaveChangesAsync();

        var snModel = new InventoryLogModel(db, new UserPersonaService("shep-north", true, activeClient: "CONOCO", activeJob: "261037C"));

        // Step 1: Initial 64 Rec -> Avail 64, Staged 0, Shipped 0, OutboundQty 0
        await snModel.OnGetAsync();
        var step1 = snModel.RolledUpItems.Single(r => r.BomId == "FLG2-1RFWNST350");
        Assert.Equal("261037C", step1.PrimaryJobNumber);
        Assert.Equal(64m, step1.AvailableOnHand);
        Assert.Equal(0m, step1.StagedQty);
        Assert.Equal(0m, step1.TotalIssuedShipped);
        Assert.Equal(0m, step1.OutboundQty);

        // Step 2: Create Inter-Yard Pick List (10 EA) and stage via Kitter + Admin -> Avail 54, Staged 10, Shipped 0
        var payload = JsonSerializer.Serialize(new[] { new { ItemId = recItem.Id, Quantity = 10m, Location = "Pallet 1" } });
        await snModel.OnPostCreateBolFromSelectionAsync(
            selectedItemsJson: payload,
            jobNumber: "261037C",
            shipTo: null,
            kitter: "Marcus Vance",
            type: "Shiploose",
            notes: "Inter-yard shuttle",
            itemIds: null,
            quantities: null,
            locations: null,
            destinationYard: "Shep South",
            stagingLocation: "Walkway");

        var xferKitting = await db.KittingLogs.Include(k => k.LineItems).SingleAsync();
        var xferSync = new KittingSyncService(db, new ShippingService(db));
        var northAdmin = new UserPersonaService("shep-north", true, activeClient: "CONOCO", activeJob: "261037C");
        await xferSync.UpdatePickProgressAsync(xferKitting.Id, new[]
        {
            new KittingPickLineUpdate { KittingLineItemId = xferKitting.LineItems[0].Id, QuantityPicked = 10m, KitContainerType = "Pallet", KitLocation = "Pallet 1", StageBaseLocation = "Walkway" }
        }, northAdmin);
        await xferSync.SubmitStagedKittingAsync(xferKitting.Id, northAdmin);
        await xferSync.ApproveDepartmentExitAsync(xferKitting.Id, "Driver / Inter-Yard", "Mike Driver", null, northAdmin);

        await snModel.OnGetAsync();
        var step2 = snModel.RolledUpItems.Single(r => r.BomId == "FLG2-1RFWNST350");
        Assert.Equal(54m, step2.AvailableOnHand);
        Assert.Equal(10m, step2.StagedQty);
        Assert.Equal(0m, step2.TotalIssuedShipped);
        Assert.Equal(0m, step2.OutboundQty);

        // Step 3: Driver signs BOL -> Staged transitions in-place to Outbound (IsOutboundCleared = false)
        // Avail stays 54, Staged drops to 0, TotalIssuedShipped = 10, OutboundQty = 10
        var stagedRow = await db.Materials.SingleAsync(m => m.TransactionType == "Staged");
        stagedRow.TransactionType = "Outbound";
        stagedRow.Status = "Outbound - In Transit";
        stagedRow.IsOutboundCleared = false;
        await db.SaveChangesAsync();

        await snModel.OnGetAsync();
        var step3 = snModel.RolledUpItems.Single(r => r.BomId == "FLG2-1RFWNST350");
        Assert.Equal(54m, step3.AvailableOnHand);
        Assert.Equal(0m, step3.StagedQty);
        Assert.Equal(10m, step3.TotalIssuedShipped);
        Assert.Equal(10m, step3.OutboundQty);
        Assert.Single(snModel.OutboundItems);
        Assert.False(snModel.OutboundItems[0].IsOutboundCleared);

        // Step 4: Destination yard (Shep South) receives & clears Outbound -> Transfer In = 10
        stagedRow.IsOutboundCleared = true;
        stagedRow.Status = "Delivered to Shep South";
        db.Materials.Add(new MaterialItem
        {
            JobNumber = "261037C",
            PoNumber = stagedRow.FormNumber,
            BomId = "FLG2-1RFWNST350",
            Description = recItem.Description,
            Category = "Flange",
            QuantityReceived = 10m,
            Unit = "EA",
            HeatNumber = "HT-261037C-01",
            BinLocation = "2B14",
            YardName = "Shep South",
            OriginYard = "Shep North",
            TransactionType = "Transfer In",
            FormNumber = stagedRow.FormNumber,
            Status = "Received"
        });
        await db.SaveChangesAsync();

        // Origin yard (Shep North): Avail stays 54, TotalIssuedShipped stays 10, OutboundQty drops to 0
        await snModel.OnGetAsync();
        var step4Origin = snModel.RolledUpItems.Single(r => r.BomId == "FLG2-1RFWNST350");
        Assert.Equal(54m, step4Origin.AvailableOnHand);
        Assert.Equal(0m, step4Origin.StagedQty);
        Assert.Equal(10m, step4Origin.TotalIssuedShipped);
        Assert.Equal(0m, step4Origin.OutboundQty);
        Assert.Single(snModel.OutboundItems);
        Assert.True(snModel.OutboundItems[0].IsOutboundCleared);

        // Destination yard (Shep South): sees 10 EA Transfer In on hand and cleared outbound record
        var ssModel = new InventoryLogModel(db, new UserPersonaService("shep-south", true, activeClient: "CONOCO", activeJob: "261037C"));
        await ssModel.OnGetAsync();
        var step4Dest = ssModel.RolledUpItems.Single(r => r.BomId == "FLG2-1RFWNST350");
        Assert.Equal(10m, step4Dest.TotalReceived);
        Assert.Equal(10m, step4Dest.AvailableOnHand);
        Assert.Single(ssModel.OutboundItems);
        Assert.True(ssModel.OutboundItems[0].IsOutboundCleared);
    }

    [Fact]
    public async Task InventoryMockDataSeeder_BuildActiveJobsMockMaterials_CoversAll25JobsAnd4YardsWithPositiveAvailable()
    {
        var now = new DateTime(2026, 11, 29, 10, 0, 0);
        string yy = (now.Year % 100).ToString("00");
        var templates = ActiveJobsCatalog.GetInterYardTransferTemplates(yy);

        var seededBols = templates.Select((tpl, idx) => new BillOfLading
        {
            Id = idx + 1,
            BolNumber = tpl.BolNumber,
            JobNumber = tpl.JobNumber,
            OriginYard = tpl.OriginYard,
            DestinationYard = tpl.DestinationYard,
            Status = "Signed & Dispatched",
            InventoryStaged = true,
            InventoryDeducted = true,
            Kitter = "Marcus Vance",
            Priorities = tpl.Priority,
            LineItems =
            {
                new BolLineItem
                {
                    Id = idx + 100,
                    BillOfLadingId = idx + 1,
                    BolNumber = tpl.BolNumber,
                    BomId = tpl.BomId,
                    Description = tpl.Description,
                    Category = tpl.Category,
                    Quantity = tpl.Quantity,
                    Unit = tpl.Unit,
                    HeatNumber = tpl.HeatNumber,
                    SourceLocation = tpl.SourceLocation,
                    KittedLocation = "Pallet 1"
                }
            }
        }).ToList();

        // Also add a Ready for Driver external BOL for staging coverage
        seededBols.Add(new BillOfLading
        {
            Id = 99,
            BolNumber = $"AO{yy}.BOL199",
            JobNumber = "251078C",
            OriginYard = "Leduc",
            DestinationYard = null,
            Status = "Ready for Driver",
            InventoryStaged = true,
            InventoryDeducted = false,
            Kitter = "Tasha Sterling",
            Priorities = "101",
            LineItems =
            {
                new BolLineItem
                {
                    Id = 199,
                    BillOfLadingId = 99,
                    BolNumber = $"AO{yy}.BOL199",
                    BomId = "ELB3-90LRSTD-Y52-J07",
                    Description = "3\" 90 Deg LR Elbow STD WPHY-52",
                    Category = "Fittings",
                    Quantity = 4m,
                    Unit = "EA",
                    HeatNumber = "HT-251078C-08-01",
                    SourceLocation = "1W Pad",
                    KittedLocation = "Pallet 1"
                }
            }
        });

        var materials = InventoryMockDataSeeder.BuildActiveJobsMockMaterials(seededBols, now);
        Assert.NotEmpty(materials);

        await using var db = CreateInMemoryDbContext($"Test_MockSeeder_{Guid.NewGuid()}");
        db.Materials.AddRange(materials);
        await db.SaveChangesAsync();

        var devModel = new InventoryLogModel(db, new UserPersonaService("dev-admin"));
        await devModel.OnGetAsync();

        // All 25 jobs must be represented and maintain AvailableOnHand > 0
        foreach (var job in ActiveJobsCatalog.Jobs)
        {
            var jobRollups = devModel.RolledUpItems.Where(r => string.Equals(r.PrimaryJobNumber, job.JobNumber, StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.NotEmpty(jobRollups);
            Assert.All(jobRollups, r => Assert.True(r.AvailableOnHand > 0, $"Job {job.JobNumber} ({r.BomId}) had AvailableOnHand={r.AvailableOnHand}"));
        }

        // Verify 261037C at Shep North shows exact 64 -> 54 -> Outbound 10
        var conocoRollup = devModel.RolledUpItems.Single(r => r.YardName == "Shep North" && r.BomId == "FLG2-1RFWNST350-J00");
        Assert.Equal(64m, conocoRollup.TotalReceived);
        Assert.Equal(10m, conocoRollup.TotalIssuedShipped);
        Assert.Equal(10m, conocoRollup.OutboundQty);
        Assert.Equal(54m, conocoRollup.AvailableOnHand);

        // Verify all 4 yards have stock + quarantine rows + kitting exits across Fab/Assm/Shiploose
        foreach (var yard in UserPersonaService.AllYards)
        {
            Assert.Contains(materials, m => m.YardName == yard && m.TransactionType == "Rec");
            Assert.Contains(materials, m => m.YardName == yard && m.TransactionType == "Quarantine");
        }
        Assert.Contains(materials, m => m.TransactionType == "Kitted // Issued" && m.KittingType == "Fabrication");
        Assert.Contains(materials, m => m.TransactionType == "Kitted // Issued" && m.KittingType == "Assembly");
        Assert.Contains(materials, m => m.TransactionType == "Kitted // Issued" && m.KittingType == "Shiploose");
        Assert.Contains(materials, m => m.TransactionType == "Staged");
        Assert.Contains(materials, m => m.TransactionType == "Outbound" && !m.IsOutboundCleared);
        Assert.Contains(materials, m => m.TransactionType == "Outbound" && m.IsOutboundCleared);
        Assert.Contains(materials, m => m.TransactionType == "Transfer In");

        // Verify multi-client filtering across new ActiveJobsCatalog clients (e.g. CONOCO, Enbridge)
        var conocoFilterModel = new InventoryLogModel(db, new UserPersonaService("dev-admin", true, activeClient: "CONOCO", activeJob: null));
        await conocoFilterModel.OnGetAsync();
        Assert.All(conocoFilterModel.RolledUpItems, r => Assert.Contains(r.PrimaryJobNumber, new[] { "261037C", "261008C", "261099C" }));

        var enbridgeFilterModel = new InventoryLogModel(db, new UserPersonaService("dev-admin", true, activeClient: "Enbridge", activeJob: null));
        await enbridgeFilterModel.OnGetAsync();
        Assert.All(enbridgeFilterModel.RolledUpItems, r => Assert.Equal("261030C", r.PrimaryJobNumber));
    }

    [Fact]
    public async Task GetGroupKey_IsolatesJobsWithIdenticalBomId_AndPreventsCrossClientStockBorrowing()
    {
        await using var db = CreateInMemoryDbContext($"Test_JobIsolation_{Guid.NewGuid()}");
        var conocoMat = new MaterialItem
        {
            JobNumber = "261037C",
            PoNumber = "261037C5100",
            ReceiverId = "REC-CONOCO",
            BomId = "SHARED-FLG-01",
            Description = "2\" Shared Flange",
            YardName = "Shep North",
            QuantityShipped = 10m,
            QuantityReceived = 10m,
            Unit = "EA",
            TransactionType = "Rec",
            Status = "Received"
        };
        var cnrlMat = new MaterialItem
        {
            JobNumber = "251078C",
            PoNumber = "251078C0435",
            ReceiverId = "REC-CNRL",
            BomId = "SHARED-FLG-01",
            Description = "2\" Shared Flange",
            YardName = "Shep North",
            QuantityShipped = 50m,
            QuantityReceived = 50m,
            Unit = "EA",
            TransactionType = "Rec",
            Status = "Received"
        };

        db.Materials.AddRange(conocoMat, cnrlMat);
        await db.SaveChangesAsync();

        Assert.Equal("SHEP NORTH|261037|BOM:SHARED-FLG-01", InventoryLogModel.GetGroupKey(conocoMat));
        Assert.Equal("SHEP NORTH|251078|BOM:SHARED-FLG-01", InventoryLogModel.GetGroupKey(cnrlMat));
        Assert.NotEqual(InventoryLogModel.GetGroupKey(conocoMat), InventoryLogModel.GetGroupKey(cnrlMat));

        var model = new InventoryLogModel(db, new UserPersonaService("shep-north"));
        await model.OnGetAsync();
        Assert.Equal(2, model.RolledUpItems.Count);

        // Attempting to kit 15 EA from CONOCO (only 10 available) must be blocked and NOT borrow CNRL's 50 EA
        await model.OnPostLogKittingAsync(conocoMat.Id, 15m, "Fabrication", null, null, null, null, null, "Shep North", "rollup");
        Assert.Empty(await db.Materials.Where(m => m.TransactionType == "Kitted // Issued").ToListAsync());

        // Kitting within CONOCO's 10 EA succeeds while leaving CNRL's 50 EA untouched
        await model.OnPostLogKittingAsync(conocoMat.Id, 10m, "Fabrication", null, null, null, null, null, "Shep North", "rollup");
        Assert.Single(await db.Materials.Where(m => m.TransactionType == "Kitted // Issued").ToListAsync());
        await model.OnGetAsync();
        Assert.Equal(0m, model.RolledUpItems.Single(r => r.PrimaryJobNumber == "261037C").AvailableOnHand);
        Assert.Equal(50m, model.RolledUpItems.Single(r => r.PrimaryJobNumber == "251078C").AvailableOnHand);
    }

    [Fact]
    public async Task IndexModel_ReceivingQueueAndUniqueBomKpis_MatchOperationalDefinitions()
    {
        await using var db = CreateInMemoryDbContext($"Test_IndexParity_{Guid.NewGuid()}");
        db.ReceivingLogs.AddRange(
            new ReceivingLogEntry { JpKey = "261037C5100", JobNumber = "261037C", PoNumber = "5100", ClientName = "CONOCO", YardName = "Shep North", Status = "In Inspection", LoadType = "SNG", PackingSlipNumber = "PS-1" },
            new ReceivingLogEntry { JpKey = "261030C5101", JobNumber = "261030C", PoNumber = "5101", ClientName = "Enbridge", YardName = "Shep South", Status = "Pending Admin Approval", LoadType = "Valves", PackingSlipNumber = "PS-2" },
            new ReceivingLogEntry { JpKey = "261008C5102", JobNumber = "261008C", PoNumber = "5102", ClientName = "CONOCO", YardName = "Fulton", Status = "Approved - Pending QA", LoadType = "Pipe", PackingSlipNumber = "PS-3" },
            new ReceivingLogEntry { JpKey = "251103C5103", JobNumber = "251103C", PoNumber = "5103", ClientName = "CNRL", YardName = "Leduc", Status = "Complete", LoadType = "Fittings", PackingSlipNumber = "PS-4" }
        );
        db.Materials.AddRange(
            new MaterialItem { JobNumber = "261037C", YardName = "Shep North", BomId = "SHARED-BOM", Description = "Shared Flange", QuantityReceived = 5m, TransactionType = "Rec" },
            new MaterialItem { JobNumber = "251078C", YardName = "Shep North", BomId = "SHARED-BOM", Description = "Shared Flange", QuantityReceived = 8m, TransactionType = "Rec" },
            new MaterialItem { JobNumber = "261030C", YardName = "Shep South", BomId = "UNIQUE-BOM-2", Description = "Ball Valve", QuantityReceived = 4m, TransactionType = "Rec" }
        );
        await db.SaveChangesAsync();

        var indexModel = new IndexModel(db, new UserPersonaService("dev-admin"));
        await indexModel.OnGetAsync();

        var invModel = new InventoryLogModel(db, new UserPersonaService("dev-admin"));
        await invModel.OnGetAsync();

        // Excludes Approved - Pending QA and Complete -> 2 active queue items (In Inspection + Pending Admin Approval)
        Assert.Equal(2, indexModel.ReceivingQueueCount);
        Assert.Equal(1, indexModel.ReceivingInspectingCount);
        Assert.Equal(1, indexModel.ReceivingPendingApprovalCount);
        Assert.Equal(invModel.TotalUniqueBomCount, indexModel.InventoryUniqueBomCount);
        Assert.Equal(2, indexModel.InventoryUniqueBomCount);
    }

    [Fact]
    public async Task AmazonCartPickList_SingleJobEnforcement_RejectsCrossJobInventory_WhileAllowingCustomLines()
    {
        await using var db = CreateInMemoryDbContext($"Test_CartSingleJob_{Guid.NewGuid()}");
        var conocoItem = new MaterialItem { JobNumber = "261037C", YardName = "Shep North", BomId = "FLG-A", Description = "CONOCO Flange", QuantityReceived = 10m, TransactionType = "Rec", BinLocation = "1A11" };
        var cnrlItem = new MaterialItem { JobNumber = "251078C", YardName = "Shep North", BomId = "FLG-B", Description = "CNRL Flange", QuantityReceived = 10m, TransactionType = "Rec", BinLocation = "1A12" };
        db.Materials.AddRange(conocoItem, cnrlItem);
        await db.SaveChangesAsync();

        var model = new InventoryLogModel(db, new UserPersonaService("shep-north-kitter"));

        // 1. Cross-job inventory mix must be rejected
        var mixedPayload = JsonSerializer.Serialize(new[]
        {
            new { ItemId = conocoItem.Id, Quantity = 2m },
            new { ItemId = cnrlItem.Id, Quantity = 2m }
        });
        var mixedResult = await model.OnPostCreateBolFromSelectionAsync(
            mixedPayload, "261037C", null, null, null, null, null, null, null,
            destinationDepartment: "Assembly", priorities: "101");
        var backRedirect = Assert.IsType<RedirectToPageResult>(mixedResult);
        Assert.Null(backRedirect.PageName);
        Assert.Empty(await db.BillsOfLading.ToListAsync());
        Assert.Empty(await db.KittingLogs.ToListAsync());

        // 2. Single-job cart + Custom Line succeeds and creates linked Pick List on both /Shipping and /KittingLog without deducting stock prematurely
        var singleJobPayload = JsonSerializer.Serialize(new[] { new { ItemId = conocoItem.Id, Quantity = 3m, Notes = "Heat verified" } });
        var customPayload = JsonSerializer.Serialize(new[]
        {
            new { Description = "Completed Spool SP-10101A", Quantity = 2m, Unit = "SPOOL", Category = "Custom / Spool", Notes = "Cross-job shop extra" }
        });

        var okResult = await model.OnPostCreateBolFromSelectionAsync(
            singleJobPayload, "261037C", "Assembly Lead", null, null, "Urgent spool cart",
            null, null, null, customLinesJson: customPayload, destinationDepartment: "Assembly", priorities: "101", controlNumber: "10101A");
        var kitRedirect = Assert.IsType<RedirectToPageResult>(okResult);
        Assert.Equal("/KittingLog", kitRedirect.PageName);

        var bol = await db.BillsOfLading.Include(b => b.LineItems).SingleAsync();
        var kEntry = await db.KittingLogs.Include(k => k.LineItems).SingleAsync();
        Assert.Equal("Pick List", bol.Status);
        Assert.Equal("Open - Pending Kitting", bol.PickListStatus);
        Assert.Equal("Assembly", bol.DestinationDepartment);
        Assert.Equal(kEntry.Id, bol.KittingLogEntryId);
        Assert.Equal(2, kEntry.LineItems.Count);
        Assert.Contains(kEntry.LineItems, l => !l.IsCustomLine && l.BomId == "FLG-A" && l.QuantityOrdered == 3m);
        Assert.Contains(kEntry.LineItems, l => l.IsCustomLine && l.BomId == "CUSTOM" && l.Description == "Completed Spool SP-10101A" && l.QuantityOrdered == 2m);
        Assert.Empty(await db.Materials.Where(m => m.TransactionType == "Staged").ToListAsync());
    }

    [Theory]
    [InlineData("shep-north-unloader")]
    [InlineData("shep-north-receiver")]
    [InlineData("shep-north-kitter")]
    public async Task FloorRoles_CanCreateCartPickList_WhileDirectKittingReturnsForbidResult(string floorPersonaId)
    {
        await using var db = CreateInMemoryDbContext($"Test_FloorBoundary_{floorPersonaId}_{Guid.NewGuid()}");
        var mat = new MaterialItem { JobNumber = "261037C", YardName = "Shep North", BomId = "FLG-CUSTODY", Description = "2\" Flange", QuantityReceived = 12m, TransactionType = "Rec", BinLocation = "Walkway" };
        db.Materials.Add(mat);
        await db.SaveChangesAsync();

        var floorModel = new InventoryLogModel(db, new UserPersonaService(floorPersonaId));

        // Floor role CAN create a Cart Pick List for Kitting Log (CanPerformFloorOps == true)
        var cartPayload = JsonSerializer.Serialize(new[] { new { ItemId = mat.Id, Quantity = 4m } });
        var cartResult = await floorModel.OnPostCreateBolFromSelectionAsync(
            cartPayload, "261037C", null, null, null, null, null, null, null,
            destinationDepartment: "Fabrication");
        var redirect = Assert.IsType<RedirectToPageResult>(cartResult);
        Assert.Equal("/KittingLog", redirect.PageName);
        Assert.Single(await db.KittingLogs.ToListAsync());

        // Floor role CANNOT execute direct custody exit (OnPostLogKittingAsync -> ForbidResult!)
        var directKitResult = await floorModel.OnPostLogKittingAsync(mat.Id, 2m, "Fabrication", "10101A", "101", null, null, "Unauthorized exit");
        Assert.IsType<ForbidResult>(directKitResult);
        Assert.Empty(await db.Materials.Where(m => m.TransactionType == "Kitted // Issued").ToListAsync());

        // Cross-yard floor role CANNOT create a Cart Pick List in Shep North (ForbidResult!)
        var crossYardModel = new InventoryLogModel(db, new UserPersonaService("shep-south-kitter"));
        var crossYardResult = await crossYardModel.OnPostCreateBolFromSelectionAsync(cartPayload, "261037C", null, null, null, null, null, null, null);
        Assert.IsType<ForbidResult>(crossYardResult);
    }

    [Fact]
    public async Task IndexModel_KittingLogCounts_TrackOpenInProgressAndPendingAdminApproval()
    {
        await using var db = CreateInMemoryDbContext($"Test_IndexKitting_{Guid.NewGuid()}");
        db.KittingLogs.AddRange(
            new KittingLogEntry { BolNumber = "AO26.BOL501", ClientName = "CONOCO", JobNumber = "261037C", OriginYard = "Shep North", Status = "Open - Pending Kitting" },
            new KittingLogEntry { BolNumber = "AO26.BOL502", ClientName = "CONOCO", JobNumber = "261037C", OriginYard = "Shep North", Status = "In Progress - Kitting" },
            new KittingLogEntry { BolNumber = "AO26.BOL503", ClientName = "CONOCO", JobNumber = "261037C", OriginYard = "Shep North", Status = "Staged - Pending Admin Review" },
            new KittingLogEntry { BolNumber = "AO26.BOL504", ClientName = "Enbridge", JobNumber = "261030C", OriginYard = "Shep South", Status = "Open - Pending Kitting" },
            new KittingLogEntry { BolNumber = "AO26.BOL505", ClientName = "CONOCO", JobNumber = "261037C", OriginYard = "Shep North", Status = "Complete - Custody Transferred" }
        );
        await db.SaveChangesAsync();

        var northIndex = new IndexModel(db, new UserPersonaService("shep-north"));
        await northIndex.OnGetAsync();
        Assert.Equal(1, northIndex.KittingOpenCount);
        Assert.Equal(1, northIndex.KittingInProgressCount);
        Assert.Equal(1, northIndex.KittingPendingApprovalCount);
        Assert.Equal(3, northIndex.KittingQueueCount);

        var devIndex = new IndexModel(db, new UserPersonaService("dev-admin"));
        await devIndex.OnGetAsync();
        Assert.Equal(2, devIndex.KittingOpenCount);
        Assert.Equal(4, devIndex.KittingQueueCount);
    }
}
