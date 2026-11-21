using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;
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

        Assert.Equal(2, bol.PalletCount); // Distinct Pallet 1, Pallet 2
        Assert.Equal(1, bol.CrateCount);  // Distinct Crate 1
        Assert.Equal(5, await db.BolLineItems.CountAsync(l => l.BillOfLadingId == bol.Id));
    }

    [Fact]
    public async Task DeductShopInventory_IsIdempotent_NeverDoubleDeducts()
    {
        var dbName = $"ShippingTest_Deduct_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);
        var service = new ShippingService(db);

        // Initial shop inventory receipt
        var shopItem = new MaterialItem
        {
            JobNumber = "251078C",
            PoNumber = "0435",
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
                    KittedLocation = "Pallet 1"
                }
            }
        };
        db.BillsOfLading.Add(bol);
        await db.SaveChangesAsync();

        // First deduction
        bool firstDeduction = await service.DeductShopInventoryAsync(bol);
        Assert.True(firstDeduction);
        Assert.True(bol.InventoryDeducted);

        int shippedRowsAfterFirst = await db.Materials.CountAsync(m => m.LinkedBolId == bol.Id && m.TransactionType == "Shipped");
        Assert.Equal(1, shippedRowsAfterFirst);

        // Second deduction attempt on same BOL (e.g. re-dispatch or edit)
        bool secondDeduction = await service.DeductShopInventoryAsync(bol);
        Assert.False(secondDeduction); // Idempotent: must return false and not add more rows!

        int shippedRowsAfterSecond = await db.Materials.CountAsync(m => m.LinkedBolId == bol.Id && m.TransactionType == "Shipped");
        Assert.Equal(1, shippedRowsAfterSecond); // Still exactly 1 row, never double-deducted!

        // Verify available on-hand stock calculation reflects deduction
        var availableStock = await service.GetAvailableShiplooseStockAsync("VLV-401");
        Assert.Single(availableStock);
        Assert.Equal(7, availableStock[0].AvailableOnHand); // 10 received - 3 shipped = 7 available
    }

    [Fact]
    public void PriorityRangeNormalization_SortsAndDeduplicatesProperly()
    {
        // Simple and range mixed input
        string raw1 = "1, 3, 5-8, 12";
        string norm1 = ShippingService.NormalizePriorities(raw1);
        Assert.Equal("1, 3, 5-8, 12", norm1);

        // Reverse range (10-6 should flip to 6-10)
        string raw2 = "10-6, 2";
        string norm2 = ShippingService.NormalizePriorities(raw2);
        Assert.Equal("6-10, 2", norm2);

        // Duplicate tokens
        string raw3 = "1, 4, 1, 4-7, 4-7";
        string norm3 = ShippingService.NormalizePriorities(raw3);
        Assert.Equal("1, 4, 4-7", norm3);

        // Semicolon separators and extra whitespace
        string raw4 = " 5 ; 8 ; 9 - 11 ";
        string norm4 = ShippingService.NormalizePriorities(raw4);
        Assert.Equal("5, 8, 9-11", norm4);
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

        // Confirm inventory deduction row created
        var deductionRow = await db.Materials.FirstOrDefaultAsync(m => m.LinkedBolId == bol.Id && m.TransactionType == "Shipped");
        Assert.NotNull(deductionRow);
        Assert.Equal(2, deductionRow.QuantityReceived);
        Assert.Equal("FLG-101", deductionRow.BomId);
    }
}
