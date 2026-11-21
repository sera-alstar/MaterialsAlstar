using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace MaterialsAlstar.Tests;

public class SharedContractSmokeTests
{
    [Fact]
    public async Task AppDbContext_RoundTripsAllCrossLogEntities()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"SmokeTest_{Guid.NewGuid()}")
            .Options;

        await using var db = new AppDbContext(options);

        var order = new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Comco Pipe & Supply"
        };
        db.ExpectedOrders.Add(order);

        var rec = new ReceivingLogEntry
        {
            JpKey = "251078C0435",
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Comco Pipe & Supply",
            PackingSlipNumber = "PS-100",
            BolNumber = "BOL-100"
        };
        db.ReceivingLogs.Add(rec);

        var err = new InspectionError
        {
            JpKey = "251078C0435",
            PoNumber = "0435",
            VendorName = "Comco Pipe & Supply",
            PackingSlipNumber = "PS-100",
            BallInCourt = "Project Manager",
            ItemDescription = "2\" Gate Valve",
            HeatNumber = "HT-123",
            IsQuarantinedInInventory = true
        };
        db.InspectionErrors.Add(err);

        var mat = new MaterialItem
        {
            JobNumber = "251078",
            PoNumber = "251078C0435",
            Description = "2\" Gate Valve",
            BomId = "VLV-200",
            QuantityReceived = 4,
            TransactionType = "Rec",
            FormNumber = "PS-100",
            Category = "Valve"
        };
        db.Materials.Add(mat);

        var bol = new BillOfLading
        {
            BolNumber = "AO26.BOL999",
            JobNumber = "251078C",
            Priorities = "11",
            Kitter = "Kris",
            Status = "Ready for Driver",
            LineItems =
            {
                new BolLineItem
                {
                    BolNumber = "AO26.BOL999",
                    BomId = "VLV-200",
                    Description = "2\" Gate Valve",
                    Quantity = 2,
                    KittedLocation = "Pallet 1"
                }
            }
        };
        db.BillsOfLading.Add(bol);

        await db.SaveChangesAsync();

        Assert.Equal(1, await db.ExpectedOrders.CountAsync());
        Assert.Equal(1, await db.ReceivingLogs.CountAsync());
        Assert.Equal(1, await db.InspectionErrors.CountAsync());
        Assert.Equal(1, await db.Materials.CountAsync());
        Assert.Equal(1, await db.BillsOfLading.CountAsync());
        Assert.Equal(1, await db.BolLineItems.CountAsync());
    }

    [Fact]
    public void DbInitializer_SeedsAllFourYardsWithoutIdentityConflicts()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"DbInitSmoke_{Guid.NewGuid()}")
            .Options;

        using var db = new AppDbContext(options);
        DbInitializer.Initialize(db);

        Assert.True(db.Materials.Any());
        Assert.True(db.ExpectedOrders.Any());
        Assert.True(db.ReceivingLogs.Any());
        Assert.True(db.InspectionErrors.Any());
        Assert.True(db.BillsOfLading.Any());

        foreach (var yard in new[] { "Shep North", "Shep South", "Fulton", "Leduc" })
        {
            Assert.Contains(db.Materials, m => m.YardName == yard);
            Assert.Contains(db.ExpectedOrders, o => o.DestinationYard == yard);
        }
    }
}
