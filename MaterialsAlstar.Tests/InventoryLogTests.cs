using System.Text;
using System.Text.Json;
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
        // CSV with embedded newlines in quotes and escaped double quotes
        string sampleCsv =
            "Type,Form,Date Logged,PO,Category,Subcategory,Item Description,BOMID,Qty,Tag #,Heat #,Dimensions,Location,Notes,Receiver/Kitter\r\n" +
            "Rec,80225923,9/17/2025,0013,Valve,Choke,\"4\"\" HUB CONNECTION ANGLE CHOKE VALVE 1500# TAG# HV-XX05\",CNRL-CSS-026,10,HV-XX05,\"1000353567\r\n1000353568\r\n1000353569\",,Walkway,,Kris\r\n" +
            "Rec,80227860,9/17/2025,0014,Structural,Beam,\"W12x40 BEAM 20FT\",ST-01,2,TAG-ST,\"HEAT-STRUCT-1\",,Yard,,Brandon\r\n" +
            "Kitted // Issued,FORM-99,9/18/2025,0013,Valve,Choke,\"4\"\" HUB CONNECTION ANGLE CHOKE VALVE 1500# TAG# HV-XX05\",CNRL-CSS-026,4,HV-XX05,\"1000353567\",,Pallet 1,Issued to Skid,Kris\r\n";

        using var reader = new StringReader(sampleCsv);
        var records = InventoryImportService.ReadCsvRecords(reader).ToList();

        // 1 header + 3 data rows = 4 records
        Assert.Equal(4, records.Count);

        // Header check
        Assert.Equal("Type", records[0][0]);

        // Record 1 check (embedded newlines in Heat # and escaped quotes in Item Description)
        var row1 = records[1];
        Assert.Equal("Rec", row1[0]);
        Assert.Equal("80225923", row1[1]);
        Assert.Equal("4\" HUB CONNECTION ANGLE CHOKE VALVE 1500# TAG# HV-XX05", row1[6]);
        Assert.Equal("10", row1[8]);
        Assert.Contains("1000353567\r\n1000353568", row1[10]);

        // Record 2 (Structural)
        var row2 = records[2];
        Assert.Equal("Structural", row2[4]);

        // Record 3 (Kitted)
        var row3 = records[3];
        Assert.Equal("Kitted // Issued", row3[0]);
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

            // Structural item should be excluded
            Assert.DoesNotContain(items, i => i.Category.Contains("Structural", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(2, items.Count);

            // Untruncated heat numbers preserved
            var valveItem = items.First(i => i.Category == "Valve");
            Assert.Contains("HT-1", valveItem.HeatNumber);
            Assert.Contains("HT-20", valveItem.HeatNumber);
            Assert.True(valveItem.HeatNumber.Length > 80);

            // Quarantine item imported with correct status and transaction type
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
    public void RolledUpNetQuantity_CalculatesOnHandAndAggregatesHeatsAndLocations()
    {
        var items = new List<MaterialItem>
        {
            new()
            {
                Id = 1,
                BomId = "CNRL-VALVE-01",
                Description = "2\" Ball Valve 600# RF",
                Category = "Valve",
                Subcategory = "Ball",
                QuantityReceived = 10,
                TransactionType = "Rec",
                HeatNumber = "HT-101\nHT-102",
                BinLocation = "Bin 4"
            },
            new()
            {
                Id = 2,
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
                BomId = "CNRL-VALVE-01",
                Description = "2\" Ball Valve 600# RF",
                Category = "Valve",
                Subcategory = "Ball",
                QuantityReceived = 3,
                TransactionType = "Kitted // Issued",
                HeatNumber = "HT-101",
                BinLocation = "K+R" // Non-physical location marker
            },
            new()
            {
                Id = 4,
                BomId = "CNRL-VALVE-01",
                Description = "2\" Ball Valve 600# RF",
                Category = "Valve",
                Subcategory = "Ball",
                QuantityReceived = 1,
                TransactionType = "Transfer Out",
                HeatNumber = "HT-102",
                BinLocation = "LEGACY" // Non-physical location marker
            },
            new()
            {
                Id = 5,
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
                BomId = "CNRL-VALVE-01",
                Description = "2\" Ball Valve 600# RF",
                Category = "Valve",
                Subcategory = "Ball",
                QuantityReceived = 2,
                TransactionType = "Quarantine",
                HeatNumber = "HT-BAD-99",
                BinLocation = "QUARANTINE" // Non-physical location marker
            }
        };

        var key = InventoryLogModel.GetGroupKey(items[0]);
        Assert.Equal("BOM:CNRL-VALVE-01", key);

        var rollup = InventoryLogModel.BuildRolledUpItem(key, items);

        // Net On Hand = (10 Rec + 2 Transfer In) - (3 Kitted + 1 Transfer Out + 1 Surplus + 0 Shipped) = 12 - 5 = 7
        Assert.Equal(12, rollup.TotalReceived);
        Assert.Equal(5, rollup.TotalIssuedShipped);
        Assert.Equal(2, rollup.QuarantinedQty);
        Assert.Equal(7, rollup.AvailableOnHand);

        // Heat Numbers aggregated & naturally sorted
        Assert.Contains("HT-101", rollup.ActiveHeatNumbers);
        Assert.Contains("HT-102", rollup.ActiveHeatNumbers);
        Assert.Contains("HT-103", rollup.ActiveHeatNumbers);
        Assert.Contains("HT-BAD-99", rollup.ActiveHeatNumbers);
        Assert.Equal(4, rollup.ActiveHeatNumbers.Count);

        // Non-physical location markers excluded from ActiveLocations
        Assert.DoesNotContain("K+R", rollup.ActiveLocations);
        Assert.DoesNotContain("QUARANTINE", rollup.ActiveLocations);
        Assert.DoesNotContain("LEGACY", rollup.ActiveLocations);

        // Physical locations naturally sorted ("Bin 2", "Bin 4", "Bin 12")
        Assert.Equal(3, rollup.ActiveLocations.Count);
        Assert.Equal("Bin 2", rollup.ActiveLocations[0]);
        Assert.Equal("Bin 4", rollup.ActiveLocations[1]);
        Assert.Equal("Bin 12", rollup.ActiveLocations[2]);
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
        Assert.Equal(1, p3); // Default fallback when no explicit pallet/crate
        Assert.Equal(0, c3);
    }

    [Fact]
    public async Task OnPostCreateBolFromSelectionAsync_CreatesBolAndDeductsInventory()
    {
        await using var db = CreateInMemoryDbContext($"Test_BolCreation_{Guid.NewGuid()}");

        // Seed 2 source material items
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
            BinLocation = "Rack A-1",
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
            BinLocation = "Yard B",
            TransactionType = "Rec",
            FormNumber = "PS-002"
        };

        db.Materials.AddRange(item1, item2);
        await db.SaveChangesAsync();

        var pageModel = new InventoryLogModel(db);

        // Prepare JSON payload for selection
        var selection = new List<InventoryLogModel.BolItemSelectionDto>
        {
            new() { ItemId = 101, Quantity = 4, Location = "Pallet 1", Notes = "Skid 104 Check Valve" },
            new() { ItemId = 102, Quantity = 8, Location = "Pallet 2", Notes = "Skid 104 Flanges" }
        };
        string selectionJson = JsonSerializer.Serialize(selection);

        var result = await pageModel.OnPostCreateBolFromSelectionAsync(
            selectedItemsJson: selectionJson,
            jobNumber: "251078C",
            shipTo: "Cenovus",
            kitter: "Kris",
            type: "Shiploose",
            notes: "Outgoing shipment for Skid 104",
            itemIds: null,
            quantities: null,
            locations: null
        );

        // Verify redirect to /Shipping
        var redirect = Assert.IsType<Microsoft.AspNetCore.Mvc.RedirectToPageResult>(result);
        Assert.Equal("/Shipping", redirect.PageName);

        // Verify BillOfLading was created in DB
        var createdBol = await db.BillsOfLading.FirstOrDefaultAsync();
        Assert.NotNull(createdBol);
        Assert.StartsWith("AO", createdBol.BolNumber);
        Assert.Contains(".BOL", createdBol.BolNumber);
        Assert.Equal("251078C", createdBol.JobNumber);
        Assert.Equal("Cenovus", createdBol.ShipTo);
        Assert.Equal("Shiploose", createdBol.Type);
        Assert.Equal("Kris", createdBol.Kitter);
        Assert.Equal("Ready for Driver", createdBol.Status);
        Assert.True(createdBol.InventoryDeducted);
        Assert.Equal(2, createdBol.PalletCount); // Pallet 1 and Pallet 2
        Assert.Equal(0, createdBol.CrateCount);

        // Verify BolLineItems were created
        var lines = await db.BolLineItems.Where(l => l.BillOfLadingId == createdBol.Id).ToListAsync();
        Assert.Equal(2, lines.Count);
        Assert.Contains(lines, l => l.BomId == "VALVE-100" && l.Quantity == 4 && l.KittedLocation == "Pallet 1");
        Assert.Contains(lines, l => l.BomId == "FLG-200" && l.Quantity == 8 && l.KittedLocation == "Pallet 2");

        // Verify Shipped MaterialItem ledger deduction rows were added
        var shippedMaterials = await db.Materials.Where(m => m.TransactionType == "Shipped").ToListAsync();
        Assert.Equal(2, shippedMaterials.Count);
        Assert.Contains(shippedMaterials, m => m.BomId == "VALVE-100" && m.QuantityReceived == 4 && m.LinkedBolId == createdBol.Id);
        Assert.Contains(shippedMaterials, m => m.BomId == "FLG-200" && m.QuantityReceived == 8 && m.LinkedBolId == createdBol.Id);

        // Verify that AvailableOnHand calculation now deducts the shipped items
        var allMat = await db.Materials.ToListAsync();
        var valveGroup = allMat.Where(m => m.BomId == "VALVE-100").ToList();
        var rollupValve = InventoryLogModel.BuildRolledUpItem("BOM:VALVE-100", valveGroup);

        // 10 Rec - 4 Shipped = 6 Available
        Assert.Equal(10, rollupValve.TotalReceived);
        Assert.Equal(4, rollupValve.TotalIssuedShipped);
        Assert.Equal(6, rollupValve.AvailableOnHand);
    }
}
