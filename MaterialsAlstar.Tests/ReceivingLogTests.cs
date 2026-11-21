using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Pages;
using static MaterialsAlstar.Pages.ReceivingLogModel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace MaterialsAlstar.Tests;

public class ReceivingLogTests
{
    private AppDbContext CreateInMemoryDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task OnPostSubmitInspectionAsync_FlaggedLine_CreatesInspectionError_WithHeatDescriptionAndBallInCourt()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        var entry = new ReceivingLogEntry
        {
            Id = 1,
            JpKey = "251078C0435",
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Comco Pipe & Supply",
            PackingSlipNumber = "PS-9901",
            BolNumber = "BOL-9901",
            LoadType = "Valves",
            Status = "Landed - Pending Inspection"
        };
        db.ReceivingLogs.Add(entry);
        await db.SaveChangesAsync();

        var pageModel = new ReceivingLogModel(db, null!);
        var request = new InspectionSubmitRequest
        {
            EntryId = 1,
            ReceiverName = "John Doe",
            InspectionNotes = "Found damaged line during unboxing",
            Lines = new List<InspectionLineDto>
            {
                new InspectionLineDto
                {
                    PoLineNumber = "1",
                    ItemDescription = "2\" Gate Valve 600# Flanged",
                    BomId = "VLV-100",
                    QuantityOrdered = 10,
                    QuantityPreviouslyReceived = 0,
                    QuantityDue = 10,
                    QuantityReceivedThisShipment = 8,
                    UnitOfMeasure = "EA",
                    IsDescriptionMatched = true,
                    HeatNumber = "HT-VALVE-01",
                    SerialNumber = "SN-991",
                    StorageLocation = "Bay 1",
                    HasError = true,
                    Notes = "Damaged flange face"
                }
            }
        };

        // Act
        var result = await pageModel.OnPostSubmitInspectionAsync(request);

        // Assert
        var jsonResult = Assert.IsType<JsonResult>(result);
        Assert.NotNull(jsonResult.Value);

        var updatedEntry = await db.ReceivingLogs.FindAsync(1);
        Assert.NotNull(updatedEntry);
        Assert.Equal("Pending Admin Approval", updatedEntry.Status);
        Assert.Equal("John Doe", updatedEntry.ReceiverName);

        var errors = await db.InspectionErrors.Where(e => e.ReceivingLogEntryId == 1).ToListAsync();
        Assert.Single(errors);

        var err = errors[0];
        Assert.Equal("1", err.AffectedLineNumber);
        Assert.Equal("2\" Gate Valve 600# Flanged", err.ItemDescription);
        Assert.Equal("HT-VALVE-01", err.HeatNumber);
        Assert.Equal("Materials / QA Admin", err.BallInCourt);
        Assert.Equal("Damaged Goods", err.ErrorType);
        Assert.Equal("Open", err.Status);
        Assert.False(err.IsResolved);
    }

    [Fact]
    public async Task OnPostApproveInspectionAsync_CleanAndFlaggedLines_PostsRecAndQuarantine_AndUpdatesExpectedOrder()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());

        var expectedOrder = new ExpectedOrder
        {
            Id = 50,
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Comco Pipe & Supply",
            ReceivingStatus = "Pending Inspection",
            YardStatus = "Landed in Yard",
            HasLandedInYard = true
        };
        db.ExpectedOrders.Add(expectedOrder);

        var entry = new ReceivingLogEntry
        {
            Id = 2,
            ExpectedOrderId = 50,
            JpKey = "251078C0435",
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Comco Pipe & Supply",
            PackingSlipNumber = "PS-9902",
            BolNumber = "BOL-9902",
            LoadType = "Flanges & Fittings",
            Status = "Pending Admin Approval",
            ReceiverName = "Jane Smith"
        };
        db.ReceivingLogs.Add(entry);

        var cleanLine = new InspectionLineItem
        {
            ReceivingLogEntryId = 2,
            JpKey = "251078C0435",
            PoNumber = "0435",
            PoLineNumber = "1",
            ItemDescription = "2\" WN Flange CL600",
            BomId = "FLG-100",
            QuantityOrdered = 6,
            QuantityPreviouslyReceived = 0,
            QuantityDue = 6,
            QuantityReceivedThisShipment = 6,
            UnitOfMeasure = "EA",
            IsDescriptionMatched = true,
            HeatNumber = "HT-CLEAN",
            StorageLocation = "Rack A-01",
            HasError = false
        };

        var flaggedLine = new InspectionLineItem
        {
            ReceivingLogEntryId = 2,
            JpKey = "251078C0435",
            PoNumber = "0435",
            PoLineNumber = "2",
            ItemDescription = "3\" Blind Flange CL600",
            BomId = "FLG-200",
            QuantityOrdered = 4,
            QuantityPreviouslyReceived = 0,
            QuantityDue = 4,
            QuantityReceivedThisShipment = 4,
            UnitOfMeasure = "EA",
            IsDescriptionMatched = true,
            HeatNumber = "HT-FLAGGED",
            StorageLocation = "Rack A-02",
            HasError = true,
            Notes = "Crack detected on sealing face"
        };
        db.InspectionLines.AddRange(cleanLine, flaggedLine);

        var error = new InspectionError
        {
            ReceivingLogEntryId = 2,
            JpKey = "251078C0435",
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Comco Pipe & Supply",
            PackingSlipNumber = "PS-9902",
            AffectedLineNumber = "2",
            ItemDescription = "3\" Blind Flange CL600",
            HeatNumber = "HT-FLAGGED",
            BallInCourt = "Materials / QA Admin",
            ErrorType = "Damaged Goods",
            Status = "Open",
            IsResolved = false
        };
        db.InspectionErrors.Add(error);
        await db.SaveChangesAsync();

        var pageModel = new ReceivingLogModel(db, null!);

        // Act
        var result = await pageModel.OnPostApproveInspectionAsync(2, "Approved with quarantine segregation");

        // Assert
        Assert.IsType<RedirectToPageResult>(result);

        var materials = await db.Materials.ToListAsync();
        Assert.Equal(2, materials.Count);

        // Verify clean line material item
        var cleanMat = materials.FirstOrDefault(m => m.Description == "2\" WN Flange CL600");
        Assert.NotNull(cleanMat);
        Assert.Equal("Rec", cleanMat.TransactionType);
        Assert.Equal("PS-9902", cleanMat.FormNumber);
        Assert.Equal("Flanges & Fittings", cleanMat.Category);
        Assert.Equal("Rack A-01", cleanMat.BinLocation);
        Assert.Equal(6, cleanMat.QuantityReceived);
        Assert.Equal("Received - Pending QA", cleanMat.Status);
        Assert.Null(cleanMat.LinkedErrorId);

        // Verify flagged line material item
        var quarMat = materials.FirstOrDefault(m => m.Description == "3\" Blind Flange CL600");
        Assert.NotNull(quarMat);
        Assert.Equal("Quarantine", quarMat.TransactionType);
        Assert.Equal("Quarantine", quarMat.Status);
        Assert.Equal("Quarantine", quarMat.BinLocation);
        Assert.Equal("PS-9902", quarMat.FormNumber);
        Assert.Equal("Flanges & Fittings", quarMat.Category);
        Assert.Equal(4, quarMat.QuantityReceived);
        Assert.Equal(error.Id, quarMat.LinkedErrorId);

        // Verify error linkage
        var updatedError = await db.InspectionErrors.FindAsync(error.Id);
        Assert.NotNull(updatedError);
        Assert.True(updatedError.IsQuarantinedInInventory);
        Assert.Equal(quarMat.Id, updatedError.QuarantineMaterialItemId);

        // Verify ExpectedOrder receiving status reflects errors remaining -> "OS&D / Backorder"
        var updatedOrder = await db.ExpectedOrders.FindAsync(50);
        Assert.NotNull(updatedOrder);
        Assert.Equal("OS&D / Backorder", updatedOrder.ReceivingStatus);
    }

    [Fact]
    public async Task OnPostApproveInspectionAsync_PreventsDuplicateQuarantineCreation()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());

        var entry = new ReceivingLogEntry
        {
            Id = 3,
            JpKey = "251078C0435",
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Comco Pipe & Supply",
            PackingSlipNumber = "PS-9903",
            BolNumber = "BOL-9903",
            LoadType = "Pipe",
            Status = "Pending Admin Approval"
        };
        db.ReceivingLogs.Add(entry);

        var flaggedLine = new InspectionLineItem
        {
            ReceivingLogEntryId = 3,
            JpKey = "251078C0435",
            PoNumber = "0435",
            PoLineNumber = "1",
            ItemDescription = "6\" Sch 40 Seamless Pipe",
            QuantityOrdered = 10,
            QuantityDue = 10,
            QuantityReceivedThisShipment = 10,
            HasError = true,
            HeatNumber = "HT-PIPE-01"
        };
        db.InspectionLines.Add(flaggedLine);

        var existingError = new InspectionError
        {
            ReceivingLogEntryId = 3,
            AffectedLineNumber = "1",
            ItemDescription = "6\" Sch 40 Seamless Pipe",
            HeatNumber = "HT-PIPE-01",
            IsQuarantinedInInventory = true,
            QuarantineMaterialItemId = 999
        };
        db.InspectionErrors.Add(existingError);
        await db.SaveChangesAsync();

        var pageModel = new ReceivingLogModel(db, null!);

        // Act - Call approve when error is already marked quarantined
        await pageModel.OnPostApproveInspectionAsync(3, null);

        // Assert - No duplicate quarantine material should be added
        var materials = await db.Materials.Where(m => m.TransactionType == "Quarantine").ToListAsync();
        Assert.Empty(materials);
    }

    [Fact]
    public async Task OnPostApproveInspectionAsync_AllCleanLinesFullyReceived_UpdatesExpectedOrderToReceived()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());

        var expectedOrder = new ExpectedOrder
        {
            Id = 60,
            ReceivingStatus = "Pending Inspection"
        };
        db.ExpectedOrders.Add(expectedOrder);

        var entry = new ReceivingLogEntry
        {
            Id = 4,
            ExpectedOrderId = 60,
            JpKey = "251078C0435",
            PoNumber = "0435",
            VendorName = "Comco",
            PackingSlipNumber = "PS-FULL",
            LoadType = "Pipe",
            Status = "Pending Admin Approval"
        };
        db.ReceivingLogs.Add(entry);

        var line = new InspectionLineItem
        {
            ReceivingLogEntryId = 4,
            PoLineNumber = "1",
            ItemDescription = "Clean Pipe",
            QuantityOrdered = 10,
            QuantityPreviouslyReceived = 0,
            QuantityDue = 10,
            QuantityReceivedThisShipment = 10,
            HasError = false
        };
        db.InspectionLines.Add(line);
        await db.SaveChangesAsync();

        var pageModel = new ReceivingLogModel(db, null!);

        // Act
        await pageModel.OnPostApproveInspectionAsync(4, "Full receipt approved");

        // Assert
        var updatedOrder = await db.ExpectedOrders.FindAsync(60);
        Assert.NotNull(updatedOrder);
        Assert.Equal("Received", updatedOrder.ReceivingStatus);
    }

    [Fact]
    public async Task OnPostApproveInspectionAsync_PartialReceiptWithoutErrors_UpdatesExpectedOrderToPartiallyReceived()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());

        var expectedOrder = new ExpectedOrder
        {
            Id = 70,
            ReceivingStatus = "Pending Inspection"
        };
        db.ExpectedOrders.Add(expectedOrder);

        var entry = new ReceivingLogEntry
        {
            Id = 5,
            ExpectedOrderId = 70,
            JpKey = "251078C0435",
            PoNumber = "0435",
            VendorName = "Comco",
            PackingSlipNumber = "PS-PARTIAL",
            LoadType = "Pipe",
            Status = "Pending Admin Approval"
        };
        db.ReceivingLogs.Add(entry);

        var line = new InspectionLineItem
        {
            ReceivingLogEntryId = 5,
            PoLineNumber = "1",
            ItemDescription = "Partial Pipe",
            QuantityOrdered = 20,
            QuantityPreviouslyReceived = 0,
            QuantityDue = 20,
            QuantityReceivedThisShipment = 10,
            HasError = false
        };
        db.InspectionLines.Add(line);
        await db.SaveChangesAsync();

        var pageModel = new ReceivingLogModel(db, null!);

        // Act
        await pageModel.OnPostApproveInspectionAsync(5, "Partial delivery approved");

        // Assert
        var updatedOrder = await db.ExpectedOrders.FindAsync(70);
        Assert.NotNull(updatedOrder);
        Assert.Equal("Partially Received", updatedOrder.ReceivingStatus);
    }

    [Fact]
    public async Task SyncInspectionLinesAndErrors_PreservesExistingBallInCourtAndRouting()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());

        var entry = new ReceivingLogEntry
        {
            Id = 6,
            JpKey = "251078C0435",
            PoNumber = "0435",
            VendorName = "Comco",
            PackingSlipNumber = "PS-UPDATE",
            Status = "Inspecting"
        };
        db.ReceivingLogs.Add(entry);

        var existingError = new InspectionError
        {
            ReceivingLogEntryId = 6,
            AffectedLineNumber = "1",
            ItemDescription = "Old Description",
            HeatNumber = "OLD-HEAT",
            BallInCourt = "Project Manager",
            RoutingHistoryJson = "[{\"Stage\":\"Recognized\"},{\"Stage\":\"Project Manager\"}]",
            Status = "In Review",
            ErrorType = "Damaged Goods"
        };
        db.InspectionErrors.Add(existingError);
        await db.SaveChangesAsync();

        var pageModel = new ReceivingLogModel(db, null!);
        var request = new InspectionSubmitRequest
        {
            EntryId = 6,
            Lines = new List<InspectionLineDto>
            {
                new InspectionLineDto
                {
                    PoLineNumber = "1",
                    ItemDescription = "Updated Description",
                    HeatNumber = "NEW-HEAT",
                    QuantityOrdered = 10,
                    QuantityDue = 10,
                    QuantityReceivedThisShipment = 5,
                    HasError = true,
                    Notes = "Damaged packaging"
                }
            }
        };

        // Act
        await pageModel.OnPostSubmitInspectionAsync(request);

        // Assert
        var updatedError = await db.InspectionErrors.FirstAsync(e => e.ReceivingLogEntryId == 6);
        Assert.Equal("Updated Description", updatedError.ItemDescription);
        Assert.Equal("NEW-HEAT", updatedError.HeatNumber);
        // Preserved properties:
        Assert.Equal("Project Manager", updatedError.BallInCourt);
        Assert.Equal("[{\"Stage\":\"Recognized\"},{\"Stage\":\"Project Manager\"}]", updatedError.RoutingHistoryJson);
        Assert.Equal("In Review", updatedError.Status);
    }
}
