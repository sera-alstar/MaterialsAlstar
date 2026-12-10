using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Pages;
using MaterialsAlstar.Services;
using static MaterialsAlstar.ViewModels.ReceivingLogViewModel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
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
                    StorageLocation = "1W Pad",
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
        Assert.Equal(1, err.AffectedLineNumber);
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
            StorageLocation = "Warehouse Bin: 1A01",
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
            StorageLocation = "Warehouse Bin: 1A02",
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
            AffectedLineNumber = 2,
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
        Assert.Equal("Warehouse Bin: 1A01", cleanMat.BinLocation);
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
            AffectedLineNumber = 1,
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
            AffectedLineNumber = 1,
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

    [Fact]
    public async Task OnGetAsync_YardPersonaScoping_IsolatesQueuesPerYard_AndDevAdminSeesAll()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.AddRange(
            new ReceivingLogEntry { Id = 101, JpKey = "251078C0001", PoNumber = "0001", VendorName = "V1", PackingSlipNumber = "PS1", BolNumber = "B1", YardName = "Shep North", IsAdminVerified = true, Status = "Landed - Pending Inspection" },
            new ReceivingLogEntry { Id = 102, JpKey = "251078C0002", PoNumber = "0002", VendorName = "V2", PackingSlipNumber = "PS2", BolNumber = "B2", YardName = "Shep South", IsAdminVerified = true, Status = "Pending Admin Approval" },
            new ReceivingLogEntry { Id = 103, JpKey = "251078C0003", PoNumber = "0003", VendorName = "V3", PackingSlipNumber = "PS3", BolNumber = "B3", YardName = "Fulton", IsAdminVerified = false, Status = "Pending Admin Verification" },
            new ReceivingLogEntry { Id = 104, JpKey = "251078C0004", PoNumber = "0004", VendorName = "V4", PackingSlipNumber = "PS4", BolNumber = "B4", YardName = "Leduc", IsAdminVerified = true, Status = "Landed - Pending Inspection" }
        );
        await db.SaveChangesAsync();

        // Act & Assert: Shep South Receiver/Lead sees only Shep South
        var shepSouthModel = new ReceivingLogModel(db, null!, new UserPersonaService("shep-south"));
        await shepSouthModel.OnGetAsync();
        Assert.Single(shepSouthModel.Items);
        Assert.Equal("Shep South", shepSouthModel.Items[0].YardName);
        Assert.Single(shepSouthModel.AdminInspectionApprovalQueue);
        Assert.Empty(shepSouthModel.AdminPendingShipments);

        // Fulton Lead sees only Fulton pending verification
        var fultonModel = new ReceivingLogModel(db, null!, new UserPersonaService("fulton"));
        await fultonModel.OnGetAsync();
        Assert.Empty(fultonModel.Items);
        Assert.Single(fultonModel.AdminPendingShipments);
        Assert.Equal("Fulton", fultonModel.AdminPendingShipments[0].YardName);

        // Leduc Lead sees only Leduc
        var leducModel = new ReceivingLogModel(db, null!, new UserPersonaService("leduc"));
        await leducModel.OnGetAsync();
        Assert.Single(leducModel.Items);
        Assert.Equal("Leduc", leducModel.Items[0].YardName);

        // Shep North Lead sees only Shep North
        var shepNorthModel = new ReceivingLogModel(db, null!, new UserPersonaService("shep-north"));
        await shepNorthModel.OnGetAsync();
        Assert.Single(shepNorthModel.Items);
        Assert.Equal("Shep North", shepNorthModel.Items[0].YardName);

        // Dev Admin sees all 4 yards across queues
        var devAdminAll = new ReceivingLogModel(db, null!, new UserPersonaService("dev-admin"));
        await devAdminAll.OnGetAsync();
        Assert.Equal(3, devAdminAll.Items.Count);
        Assert.Single(devAdminAll.AdminPendingShipments);
        Assert.Single(devAdminAll.AdminInspectionApprovalQueue);

        // Dev Admin narrowing via YardFilter
        var devAdminFiltered = new ReceivingLogModel(db, null!, new UserPersonaService("dev-admin"))
        {
            YardFilter = "Leduc"
        };
        await devAdminFiltered.OnGetAsync();
        Assert.Single(devAdminFiltered.Items);
        Assert.Equal("Leduc", devAdminFiltered.Items[0].YardName);
    }

    [Fact]
    public async Task OnPostSubmitInspectionAsync_InterYardDiscrepancyAtShepSouth_StampsOriginAndReceivingYardsAndBolId()
    {
        // Arrange: Inter-yard receipt from Shep North -> Shep South
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        var entry = new ReceivingLogEntry
        {
            Id = 201,
            JpKey = "251078C0435",
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Alstar Group - Shep North",
            PackingSlipNumber = "AO26.BOL101",
            BolNumber = "AO26.BOL101",
            YardName = "Shep South",
            OriginYard = "Shep North",
            SourceBolId = 88,
            Status = "Landed - Pending Inspection"
        };
        db.ReceivingLogs.Add(entry);
        await db.SaveChangesAsync();

        var receiverModel = new ReceivingLogModel(db, null!, new UserPersonaService("shep-south"));
        var request = new InspectionSubmitRequest
        {
            EntryId = 201,
            ReceiverName = "Elena Rostova",
            Lines = new List<InspectionLineDto>
            {
                new InspectionLineDto
                {
                    PoLineNumber = "1",
                    ItemDescription = "4\" Ball Valve CL600",
                    BomId = "VLV-400",
                    QuantityOrdered = 2,
                    QuantityDue = 2,
                    QuantityReceivedThisShipment = 2,
                    HeatNumber = "HT-INTERYARD-01",
                    StorageLocation = "1W Pad",
                    HasError = true,
                    Notes = "Transit damage on actuator"
                }
            }
        };

        // Act
        await receiverModel.OnPostSubmitInspectionAsync(request);

        // Assert: InspectionError carries OriginYard = "Shep North", YardName = "Shep South", SourceBolId = 88
        var err = await db.InspectionErrors.FirstAsync(e => e.ReceivingLogEntryId == 201);
        Assert.Equal("Shep North", err.OriginYard);
        Assert.Equal("Shep South", err.YardName);
        Assert.Equal(88, err.SourceBolId);
        Assert.Equal("HT-INTERYARD-01", err.HeatNumber);
        Assert.Equal("4\" Ball Valve CL600", err.ItemDescription);
        Assert.Equal("Materials / QA Admin", err.BallInCourt);
    }

    [Fact]
    public async Task OnPostApproveInspectionAsync_InterYardReceiptAtShepSouth_ClearsOutbound_PostsTransferInAndYardQuarantine()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());

        // Seed Shep North Outbound in-transit row from BOL 99
        var outboundMat = new MaterialItem
        {
            Id = 500,
            JobNumber = "251078",
            PoNumber = "0435",
            Description = "6\" Sch 40 Pipe",
            BomId = "PIPE-600",
            QuantityReceived = 10,
            TransactionType = "Outbound",
            Status = "In Transit",
            YardName = "Shep North",
            OriginYard = "Shep North",
            DestinationYard = "Shep South",
            BinLocation = "Walkway",
            LinkedBolId = 99,
            IsOutboundCleared = false
        };
        db.Materials.Add(outboundMat);

        var entry = new ReceivingLogEntry
        {
            Id = 301,
            JpKey = "251078C0435",
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Alstar Group - Shep North",
            PackingSlipNumber = "AO26.BOL102",
            BolNumber = "AO26.BOL102",
            LoadType = "Pipe",
            YardName = "Shep South",
            OriginYard = "Shep North",
            SourceBolId = 99,
            Status = "Pending Admin Approval",
            ReceiverName = "Elena Rostova"
        };
        db.ReceivingLogs.Add(entry);

        var cleanLine = new InspectionLineItem
        {
            ReceivingLogEntryId = 301,
            PoLineNumber = "1",
            ItemDescription = "6\" Sch 40 Pipe",
            BomId = "PIPE-600",
            QuantityOrdered = 8,
            QuantityDue = 8,
            QuantityReceivedThisShipment = 8,
            HeatNumber = "HT-PIPE-CLEAN",
            StorageLocation = "1W Pad",
            HasError = false
        };

        var damagedLine = new InspectionLineItem
        {
            ReceivingLogEntryId = 301,
            PoLineNumber = "2",
            ItemDescription = "6\" Sch 40 Pipe (Damaged Bevel)",
            BomId = "PIPE-600",
            QuantityOrdered = 2,
            QuantityDue = 2,
            QuantityReceivedThisShipment = 2,
            HeatNumber = "HT-PIPE-DMG",
            StorageLocation = "1W Pad",
            HasError = true,
            Notes = "Damaged bevel in transit"
        };
        db.InspectionLines.AddRange(cleanLine, damagedLine);

        var transitError = new InspectionError
        {
            ReceivingLogEntryId = 301,
            AffectedLineNumber = 2,
            ItemDescription = "6\" Sch 40 Pipe (Damaged Bevel)",
            HeatNumber = "HT-PIPE-DMG",
            YardName = "Shep South",
            OriginYard = "Shep North",
            SourceBolId = 99,
            ErrorType = "Damaged Goods",
            Status = "Open"
        };
        db.InspectionErrors.Add(transitError);
        await db.SaveChangesAsync();

        var auditorModel = new ReceivingLogModel(db, null!, new UserPersonaService("shep-south"));

        // Act
        var result = await auditorModel.OnPostApproveInspectionAsync(301, "Inter-yard receipt audited");

        // Assert
        Assert.IsType<RedirectToPageResult>(result);

        // 1. Shep North Outbound cleared
        var updatedOutbound = await db.Materials.FindAsync(500);
        Assert.NotNull(updatedOutbound);
        Assert.True(updatedOutbound.IsOutboundCleared);
        Assert.Equal("Delivered to Shep South", updatedOutbound.Status);
        Assert.Contains("Received at Shep South", updatedOutbound.Notes);

        // 2. Clean received items in Shep South inventory as Transfer In at 1W Pad
        var transferIn = await db.Materials.FirstOrDefaultAsync(m =>
            m.TransactionType == "Transfer In" && m.YardName == "Shep South");
        Assert.NotNull(transferIn);
        Assert.Equal("Received", transferIn.Status);
        Assert.Equal("1W Pad", transferIn.BinLocation);
        Assert.Equal("Shep North", transferIn.OriginYard);
        Assert.Equal(99, transferIn.LinkedBolId);
        Assert.Equal(8, transferIn.QuantityReceived);

        // 3. Damaged items in Shep South Quarantine without duplication
        var quarItems = await db.Materials.Where(m =>
            m.TransactionType == "Quarantine" && m.YardName == "Shep South").ToListAsync();
        Assert.Single(quarItems);
        Assert.Equal("Quarantine", quarItems[0].Status);
        Assert.Equal("Quarantine", quarItems[0].BinLocation);
        Assert.Equal("Shep North", quarItems[0].OriginYard);
        Assert.Equal(99, quarItems[0].LinkedBolId);
        Assert.Equal(transitError.Id, quarItems[0].LinkedErrorId);

        var updatedErr = await db.InspectionErrors.FindAsync(transitError.Id);
        Assert.NotNull(updatedErr);
        Assert.True(updatedErr.IsQuarantinedInInventory);
        Assert.Equal(quarItems[0].Id, updatedErr.QuarantineMaterialItemId);

        // Re-running approval should NOT create duplicate Quarantine rows
        await auditorModel.OnPostApproveInspectionAsync(301, null);
        var quarAfterReapprove = await db.Materials.Where(m =>
            m.TransactionType == "Quarantine" && m.YardName == "Shep South").ToListAsync();
        Assert.Single(quarAfterReapprove);
    }

    [Fact]
    public async Task OnGetInspectionDataAsync_ScopesAutocompleteBinsToEntryYardPlusStandardBins()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.Add(new ReceivingLogEntry
        {
            Id = 401,
            JpKey = "251078C0999",
            JobNumber = "251078",
            PoNumber = "0999",
            VendorName = "Vendor",
            PackingSlipNumber = "PS-999",
            BolNumber = "BOL-999",
            YardName = "Shep South",
            StagingLocation = "1W Pad",
            Status = "Landed - Pending Inspection"
        });
        db.Materials.AddRange(
            new MaterialItem { JobNumber = "251078", YardName = "Shep South", BinLocation = "SS-Rack-7", Description = "A" },
            new MaterialItem { JobNumber = "251078", YardName = "Shep North", BinLocation = "SN-Custom-9", Description = "B" },
            new MaterialItem { JobNumber = "251078", YardName = "Fulton", BinLocation = "FUL-Bay-4", Description = "C" }
        );
        await db.SaveChangesAsync();

        var model = new ReceivingLogModel(db, null!, new UserPersonaService("shep-south"));

        // Act
        var res = await model.OnGetInspectionDataAsync(401, "Elena");

        // Assert
        var jsonResult = Assert.IsType<JsonResult>(res);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(jsonResult.Value));
        var bins = doc.RootElement.GetProperty("autocomplete").GetProperty("binLocations")
            .EnumerateArray().Select(e => e.GetString()).ToList();

        Assert.Contains("SS-Rack-7", bins);
        Assert.Contains("Walkway", bins);
        Assert.Contains("1W Pad", bins);
        Assert.Contains("Warehouse Bin", bins);
        Assert.Contains("Quarantine", bins);
        Assert.DoesNotContain("SN-Custom-9", bins);
        Assert.DoesNotContain("FUL-Bay-4", bins);
    }

    private sealed class DummyTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    [Fact]
    public async Task CrossYardAuthorization_ReturnsForbid_AcrossAllHandlersForNonAssignedYard()
    {
        // Arrange: Entry belongs to Shep North; caller is Shep South persona
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.Add(new ReceivingLogEntry
        {
            Id = 501,
            JpKey = "251078C0501",
            PoNumber = "0501",
            VendorName = "Vendor",
            PackingSlipNumber = "PS-501",
            BolNumber = "BOL-501",
            YardName = "Shep North",
            Status = "Landed - Pending Inspection"
        });
        await db.SaveChangesAsync();

        var southModel = new ReceivingLogModel(db, null!, new UserPersonaService("shep-south"));

        // Act & Assert: Every mutating and JSON handler returns ForbidResult
        Assert.IsType<ForbidResult>(await southModel.OnPostApproveShipmentAsync(501, "251078", "Pipe", "Walkway", null));
        Assert.IsType<ForbidResult>(await southModel.OnPostStartInspectionAsync(501, "Elena"));
        Assert.IsType<ForbidResult>(await southModel.OnPostUpdateStagingAsync(501, "2W Pad"));
        Assert.IsType<ForbidResult>(await southModel.OnGetInspectionDataAsync(501, "Elena"));
        Assert.IsType<ForbidResult>(await southModel.OnPostSaveInspectionDraftAsync(new InspectionDraftRequest { EntryId = 501 }));
        Assert.IsType<ForbidResult>(await southModel.OnPostSubmitInspectionAsync(new InspectionSubmitRequest { EntryId = 501 }));
        Assert.IsType<ForbidResult>(await southModel.OnPostApproveInspectionAsync(501, null));
        Assert.IsType<ForbidResult>(await southModel.OnPostReturnInspectionAsync(501, "Reason"));
    }

    [Fact]
    public async Task OnGetInspectionDataAsync_IsStrictlyReadOnly_AndHydratesBolLinesWithoutFakeVistaFallback()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());

        var bolWithItems = new BillOfLading
        {
            Id = 777,
            BolNumber = "AO26.BOL777",
            JobNumber = "251078C",
            OriginYard = "Shep North",
            DestinationYard = "Shep South",
            LineItems = new List<BolLineItem>
            {
                new BolLineItem
                {
                    Id = 7701,
                    BillOfLadingId = 777,
                    BolNumber = "AO26.BOL777",
                    BomId = "VLV-777",
                    Description = "6\" Ball Valve",
                    Quantity = 6,
                    Unit = "EA",
                    HeatNumber = "HT-777"
                }
            }
        };
        var emptyBol = new BillOfLading
        {
            Id = 778,
            BolNumber = "AO26.BOL778",
            JobNumber = "251078C",
            OriginYard = "Shep North",
            DestinationYard = "Shep South"
        };
        db.BillsOfLading.AddRange(bolWithItems, emptyBol);

        db.ReceivingLogs.AddRange(
            new ReceivingLogEntry
            {
                Id = 601,
                JpKey = "251078C0435",
                PoNumber = "0435",
                VendorName = "Alstar Group - Shep North",
                PackingSlipNumber = "AO26.BOL777",
                BolNumber = "AO26.BOL777",
                YardName = "Shep South",
                OriginYard = "Shep North",
                SourceBolId = 777,
                StagingLocation = "1W Pad",
                Status = "Landed - Pending Inspection",
                ReceiveStartTime = null
            },
            new ReceivingLogEntry
            {
                Id = 602,
                JpKey = "251078C0435",
                PoNumber = "0435",
                VendorName = "Alstar Group - Shep North",
                PackingSlipNumber = "AO26.BOL778",
                BolNumber = "AO26.BOL778",
                YardName = "Shep South",
                OriginYard = "Shep North",
                SourceBolId = 778,
                StagingLocation = "Walkway",
                Status = "Landed - Pending Inspection"
            });
        await db.SaveChangesAsync();

        var model = new ReceivingLogModel(db, null!, new UserPersonaService("shep-south"));

        // Act
        var resWithItems = await model.OnGetInspectionDataAsync(601, "Elena");
        var resEmpty = await model.OnGetInspectionDataAsync(602, "Elena");

        // Assert 1: Strictly read-only (no status/timestamp mutation)
        var entryAfter = await db.ReceivingLogs.FindAsync(601);
        Assert.NotNull(entryAfter);
        Assert.Equal("Landed - Pending Inspection", entryAfter.Status);
        Assert.Null(entryAfter.ReceiveStartTime);

        // Assert 2: Inter-yard BOL hydrates directly from BolLineItems with SourceBolLineItemId
        var camelOpts = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var jsonWithItems = Assert.IsType<JsonResult>(resWithItems);
        using var doc1 = JsonDocument.Parse(JsonSerializer.Serialize(jsonWithItems.Value, camelOpts));
        var lines1 = doc1.RootElement.GetProperty("lines").EnumerateArray().ToList();
        Assert.Single(lines1);
        Assert.Equal("VLV-777", lines1[0].GetProperty("bomId").GetString());
        Assert.Equal(7701, lines1[0].GetProperty("sourceBolLineItemId").GetInt32());

        // Assert 3: Empty inter-yard BOL returns empty lines (never fake VISTA GEN-ITEM-01)
        var jsonEmpty = Assert.IsType<JsonResult>(resEmpty);
        using var doc2 = JsonDocument.Parse(JsonSerializer.Serialize(jsonEmpty.Value, camelOpts));
        var lines2 = doc2.RootElement.GetProperty("lines").EnumerateArray().ToList();
        Assert.Empty(lines2);
    }

    [Fact]
    public async Task OnPostApproveInspectionAsync_DoubleApproval_IsIdempotent_AndSetsWarning()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.Add(new ReceivingLogEntry
        {
            Id = 701,
            JpKey = "251078C0701",
            PoNumber = "0701",
            VendorName = "Vendor",
            PackingSlipNumber = "PS-701",
            BolNumber = "BOL-701",
            YardName = "Shep North",
            Status = "Pending Admin Approval"
        });
        db.InspectionLines.Add(new InspectionLineItem
        {
            ReceivingLogEntryId = 701,
            PoLineNumber = "1",
            ItemDescription = "2\" Elbow",
            QuantityOrdered = 5,
            QuantityDue = 5,
            QuantityReceivedThisShipment = 5,
            StorageLocation = "Warehouse Bin: 1A11",
            HasError = false
        });
        await db.SaveChangesAsync();

        var model = new ReceivingLogModel(db, null!, new UserPersonaService("shep-north"))
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new DummyTempDataProvider())
        };

        // Act
        await model.OnPostApproveInspectionAsync(701, "First approval");
        await model.OnPostApproveInspectionAsync(701, "Duplicate click");

        // Assert: Only 1 Rec row posted, and warning message set on second call
        var materials = await db.Materials.ToListAsync();
        Assert.Single(materials);
        Assert.NotNull(model.TempData["WarningMessage"]);
    }

    [Fact]
    public async Task OnPostApproveInspectionAsync_PartialInterYardReceipt_SplitsOutboundProportionally()
    {
        // Arrange: Shep North sent 6 EA of PIPE-600 on BOL 888 (BolLineItem Id 42)
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.Materials.Add(new MaterialItem
        {
            Id = 8801,
            JobNumber = "251078",
            PoNumber = "0435",
            Description = "6\" Seamless Pipe",
            BomId = "PIPE-600",
            QuantityShipped = 6,
            QuantityReceived = 6,
            TransactionType = "Outbound",
            Status = "In Transit",
            YardName = "Shep North",
            OriginYard = "Shep North",
            DestinationYard = "Shep South",
            BinLocation = "Walkway",
            LinkedBolId = 888,
            SourceBolLineItemId = 42,
            IsOutboundCleared = false
        });
        db.ReceivingLogs.Add(new ReceivingLogEntry
        {
            Id = 801,
            JpKey = "251078C0435",
            PoNumber = "0435",
            VendorName = "Alstar Group - Shep North",
            PackingSlipNumber = "AO26.BOL888",
            BolNumber = "AO26.BOL888",
            YardName = "Shep South",
            OriginYard = "Shep North",
            SourceBolId = 888,
            StagingLocation = "1W Pad",
            Status = "Pending Admin Approval"
        });
        db.InspectionLines.Add(new InspectionLineItem
        {
            ReceivingLogEntryId = 801,
            PoLineNumber = "1",
            BomId = "PIPE-600",
            ItemDescription = "6\" Seamless Pipe",
            QuantityOrdered = 6,
            QuantityDue = 6,
            QuantityReceivedThisShipment = 4, // Partial: 4 of 6
            StorageLocation = "1W Pad",
            SourceBolLineItemId = 42,
            HasError = false
        });
        await db.SaveChangesAsync();

        var southModel = new ReceivingLogModel(db, null!, new UserPersonaService("shep-south"));

        // Act
        await southModel.OnPostApproveInspectionAsync(801, "Partial 4 of 6 arrived");

        // Assert: Transfer In = 4 with SourceBolLineItemId = 42
        var transferIn = await db.Materials.SingleAsync(m => m.TransactionType == "Transfer In");
        Assert.Equal(4, transferIn.QuantityReceived);
        Assert.Equal(42, transferIn.SourceBolLineItemId);
        Assert.Equal("Shep South", transferIn.YardName);

        // Original Outbound split: 2 active in-transit, 4 cleared audit row
        var outboundRows = await db.Materials.Where(m => m.TransactionType == "Outbound").ToListAsync();
        Assert.Equal(2, outboundRows.Count);

        var remainingActive = Assert.Single(outboundRows, m => !m.IsOutboundCleared);
        Assert.Equal(2, remainingActive.QuantityReceived);
        Assert.Equal(2, remainingActive.QuantityShipped);
        Assert.Equal("Outbound - Partially Delivered", remainingActive.Status);

        var clearedPortion = Assert.Single(outboundRows, m => m.IsOutboundCleared);
        Assert.Equal(4, clearedPortion.QuantityReceived);
        Assert.Equal(4, clearedPortion.QuantityShipped);
        Assert.Equal(42, clearedPortion.SourceBolLineItemId);
        Assert.Equal("Delivered to Shep South", clearedPortion.Status);
    }

    [Fact]
    public async Task OnPostApproveInspectionAsync_PureQuantityShortage_PostsGoodUnitsToRec_NotQuarantine()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.Add(new ReceivingLogEntry
        {
            Id = 901,
            JpKey = "251078C0901",
            PoNumber = "0901",
            VendorName = "Comco",
            PackingSlipNumber = "PS-901",
            BolNumber = "BOL-901",
            LoadType = "SNG",
            YardName = "Shep North",
            StagingLocation = "Warehouse Bin: 1A11",
            Status = "Pending Admin Approval"
        });
        db.InspectionLines.Add(new InspectionLineItem
        {
            ReceivingLogEntryId = 901,
            PoLineNumber = "1",
            ItemDescription = "3/4\" Stud Bolt",
            QuantityOrdered = 100,
            QuantityDue = 100,
            QuantityReceivedThisShipment = 80,
            IsDescriptionMatched = true,
            StorageLocation = "Warehouse Bin: 1A11",
            HasError = true,
            Notes = "Short 20 EA"
        });
        db.InspectionErrors.Add(new InspectionError
        {
            ReceivingLogEntryId = 901,
            AffectedLineNumber = 1,
            ErrorType = "Quantity Shortage",
            YardName = "Shep North"
        });
        await db.SaveChangesAsync();

        var model = new ReceivingLogModel(db, null!, new UserPersonaService("shep-north"));

        // Act
        await model.OnPostApproveInspectionAsync(901, "80 good units received, 20 backordered");

        // Assert: 80 EA goes to Rec, 0 Quarantine rows created
        var rec = await db.Materials.SingleAsync(m => m.TransactionType == "Rec");
        Assert.Equal(80, rec.QuantityReceived);
        Assert.Equal("Warehouse Bin: 1A11", rec.BinLocation);
        Assert.Empty(await db.Materials.Where(m => m.TransactionType == "Quarantine").ToListAsync());
    }

    [Fact]
    public async Task SyncInspectionLinesAndErrors_UncheckingHasError_RemovesLinkedOrphanQuarantineRow()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.Add(new ReceivingLogEntry
        {
            Id = 950,
            JpKey = "251078C0950",
            PoNumber = "0950",
            VendorName = "Comco",
            PackingSlipNumber = "PS-950",
            BolNumber = "BOL-950",
            YardName = "Shep North",
            Status = "Inspecting"
        });
        var err = new InspectionError
        {
            Id = 955,
            ReceivingLogEntryId = 950,
            AffectedLineNumber = 1,
            ErrorType = "Damaged Goods",
            IsQuarantinedInInventory = true,
            QuarantineMaterialItemId = 956
        };
        db.InspectionErrors.Add(err);
        db.Materials.Add(new MaterialItem
        {
            Id = 956,
            JobNumber = "251078",
            Description = "Valve",
            TransactionType = "Quarantine",
            Status = "Quarantine",
            BinLocation = "Quarantine",
            YardName = "Shep North",
            LinkedErrorId = 955
        });
        await db.SaveChangesAsync();

        var model = new ReceivingLogModel(db, null!, new UserPersonaService("shep-north"));

        // Act: Re-save draft with HasError = false on line 1
        await model.OnPostSaveInspectionDraftAsync(new InspectionDraftRequest
        {
            EntryId = 950,
            Lines = new List<InspectionLineDto>
            {
                new InspectionLineDto
                {
                    PoLineNumber = "1",
                    ItemDescription = "Valve",
                    QuantityOrdered = 2,
                    QuantityDue = 2,
                    QuantityReceivedThisShipment = 2,
                    IsDescriptionMatched = true,
                    HasError = false
                }
            }
        });

        // Assert: Both InspectionError and linked Quarantine MaterialItem removed
        Assert.Empty(await db.InspectionErrors.Where(e => e.ReceivingLogEntryId == 950).ToListAsync());
        Assert.Empty(await db.Materials.Where(m => m.LinkedErrorId == 955).ToListAsync());
    }

    [Fact]
    public async Task OnPostApproveInspectionAsync_BlankStorageLocation_FallsBackToStagingLocation()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.Add(new ReceivingLogEntry
        {
            Id = 960,
            JpKey = "251078C0960",
            PoNumber = "0960",
            VendorName = "Comco",
            PackingSlipNumber = "PS-960",
            BolNumber = "BOL-960",
            YardName = "Fulton",
            StagingLocation = "2W Pad",
            Status = "Pending Admin Approval"
        });
        db.InspectionLines.Add(new InspectionLineItem
        {
            ReceivingLogEntryId = 960,
            PoLineNumber = "1",
            ItemDescription = "Gasket",
            QuantityOrdered = 5,
            QuantityDue = 5,
            QuantityReceivedThisShipment = 5,
            StorageLocation = "",
            HasError = false
        });
        await db.SaveChangesAsync();

        var model = new ReceivingLogModel(db, null!, new UserPersonaService("fulton"));

        // Act
        await model.OnPostApproveInspectionAsync(960, null);

        // Assert
        var mat = await db.Materials.SingleAsync(m => m.PoNumber == "0960");
        Assert.Equal("2W Pad", mat.BinLocation);
        Assert.Equal("Fulton", mat.YardName);
    }

    [Fact]
    public async Task OnGetAsync_ClientAndJobScope_FiltersReceivingQueuesAndKpis()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.AddRange(
            new ReceivingLogEntry { Id = 1001, JpKey = "251078C0101", JobNumber = "251078C", ClientName = "CNRL", PoNumber = "0101", VendorName = "V1", PackingSlipNumber = "PS1", BolNumber = "B1", YardName = "Shep North", IsAdminVerified = true, Status = "Landed - Pending Inspection", PalletCount = 2 },
            new ReceivingLogEntry { Id = 1002, JpKey = "251082C0102", JobNumber = "251082C", ClientName = "CNRL", PoNumber = "0102", VendorName = "V2", PackingSlipNumber = "PS2", BolNumber = "B2", YardName = "Shep North", IsAdminVerified = true, Status = "Pending Admin Approval", PalletCount = 3 },
            new ReceivingLogEntry { Id = 1003, JpKey = "261073C0103", JobNumber = "261073C", ClientName = "Cenovus", PoNumber = "0103", VendorName = "V3", PackingSlipNumber = "PS3", BolNumber = "B3", YardName = "Shep North", IsAdminVerified = true, Status = "Landed - Pending Inspection", PalletCount = 5 },
            new ReceivingLogEntry { Id = 1004, JpKey = "261073C0104", JobNumber = "261073C", ClientName = "Cenovus", PoNumber = "0104", VendorName = "V4", PackingSlipNumber = "PS4", BolNumber = "B4", YardName = "Shep North", IsAdminVerified = false, Status = "Pending Admin Verification" }
        );
        await db.SaveChangesAsync();

        // Act 1: Client-level scope = CNRL (all CNRL jobs: 251078C + 251082C)
        var cnrlModel = new ReceivingLogModel(db, null!, new UserPersonaService("dev-admin", true, activeClient: "CNRL", activeJob: null));
        await cnrlModel.OnGetAsync();

        Assert.Equal(2, cnrlModel.Items.Count);
        Assert.Equal(2, cnrlModel.TotalLandedCount);
        Assert.Equal(5, cnrlModel.TotalPalletsCount);
        Assert.Single(cnrlModel.AdminInspectionApprovalQueue);
        Assert.Empty(cnrlModel.AdminPendingShipments);
        Assert.All(cnrlModel.Items, i => Assert.Equal("CNRL", i.ClientName));

        // Act 2: Job-level scope = CNRL -> 251078C only
        var jobModel = new ReceivingLogModel(db, null!, new UserPersonaService("dev-admin", true, activeClient: "CNRL", activeJob: "251078C"));
        await jobModel.OnGetAsync();

        Assert.Single(jobModel.Items);
        Assert.Equal("251078C", jobModel.Items[0].JobNumber);
        Assert.Equal(1, jobModel.TotalLandedCount);
        Assert.Equal(2, jobModel.TotalPalletsCount);
        Assert.Empty(jobModel.AdminInspectionApprovalQueue);

        // Act 3: Client-level scope = Cenovus
        var cenovusModel = new ReceivingLogModel(db, null!, new UserPersonaService("dev-admin", true, activeClient: "Cenovus", activeJob: null));
        await cenovusModel.OnGetAsync();

        Assert.Single(cenovusModel.Items);
        Assert.Equal("261073C", cenovusModel.Items[0].JobNumber);
        Assert.Single(cenovusModel.AdminPendingShipments);
    }

    [Fact]
    public async Task OnGetAsync_ColumnHeaderSorting_TogglesAscAndDescAcrossColumns()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.AddRange(
            new ReceivingLogEntry { Id = 1101, JpKey = "251078C0002", JobNumber = "251078C", PoNumber = "0002", VendorName = "Bravo Supply", PackingSlipNumber = "PS-B", BolNumber = "BOL-2", PalletCount = 5, LoadType = "Pipe", StagingLocation = "Walkway", ArrivalDateTime = new DateTime(2026, 10, 2), YardName = "Shep North", IsAdminVerified = true, Status = "Inspecting" },
            new ReceivingLogEntry { Id = 1102, JpKey = "251078C0001", JobNumber = "251078C", PoNumber = "0001", VendorName = "Charlie Valves", PackingSlipNumber = "PS-C", BolNumber = "BOL-1", PalletCount = 1, LoadType = "Valves", StagingLocation = "Fabrication", ArrivalDateTime = new DateTime(2026, 10, 3), YardName = "Shep North", IsAdminVerified = true, Status = "Landed - Pending Inspection" },
            new ReceivingLogEntry { Id = 1103, JpKey = "251078C0003", JobNumber = "251078C", PoNumber = "0003", VendorName = "Alpha Pipe", PackingSlipNumber = "PS-A", BolNumber = "BOL-3", PalletCount = 3, LoadType = "SNG", StagingLocation = "1W Tent", ArrivalDateTime = new DateTime(2026, 10, 1), YardName = "Shep North", IsAdminVerified = true, Status = "Pending Admin Approval" }
        );
        await db.SaveChangesAsync();

        // Vendor ASC
        var vendorAsc = new ReceivingLogModel(db, null!, new UserPersonaService("dev-admin")) { SortBy = "vendor", SortDir = "asc" };
        await vendorAsc.OnGetAsync();
        Assert.Equal(new[] { "Alpha Pipe", "Bravo Supply", "Charlie Valves" }, vendorAsc.Items.Select(i => i.VendorName).ToArray());
        Assert.Equal("desc", vendorAsc.GetSortDirFor("vendor"));
        Assert.Equal(" ▲", vendorAsc.GetSortIndicator("vendor"));

        // Vendor DESC
        var vendorDesc = new ReceivingLogModel(db, null!, new UserPersonaService("dev-admin")) { SortBy = "vendor", SortDir = "desc" };
        await vendorDesc.OnGetAsync();
        Assert.Equal(new[] { "Charlie Valves", "Bravo Supply", "Alpha Pipe" }, vendorDesc.Items.Select(i => i.VendorName).ToArray());
        Assert.Equal("asc", vendorDesc.GetSortDirFor("vendor"));
        Assert.Equal(" ▼", vendorDesc.GetSortIndicator("vendor"));

        // Arrival DESC
        var arrivalDesc = new ReceivingLogModel(db, null!, new UserPersonaService("dev-admin")) { SortBy = "arrival", SortDir = "desc" };
        await arrivalDesc.OnGetAsync();
        Assert.Equal(new[] { 1102, 1101, 1103 }, arrivalDesc.Items.Select(i => i.Id).ToArray());

        // Packages ASC
        var pkgAsc = new ReceivingLogModel(db, null!, new UserPersonaService("dev-admin")) { SortBy = "packages", SortDir = "asc" };
        await pkgAsc.OnGetAsync();
        Assert.Equal(new[] { 1, 3, 5 }, pkgAsc.Items.Select(i => i.PalletCount).ToArray());
    }

    [Fact]
    public async Task OnPostApproveQaMtrAsync_TransitionsApprovedPendingQaToComplete_AndUpgradesInventoryRows()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.Add(new ReceivingLogEntry
        {
            Id = 1201,
            JpKey = "251078C1201",
            JobNumber = "251078C",
            PoNumber = "1201",
            VendorName = "Comco Pipe & Supply",
            PackingSlipNumber = "PS-1201",
            BolNumber = "BOL-1201",
            RecId = "REC-1201",
            YardName = "Shep North",
            Status = "Approved - Pending QA",
            QcMtrCheck = "Pending",
            MaterialsMtrCheck = "Pending"
        });
        db.Materials.AddRange(
            new MaterialItem
            {
                Id = 12011,
                JobNumber = "251078C",
                PoNumber = "1201",
                FormNumber = "PS-1201",
                ReceiverId = "REC-1201",
                Description = "2\" Gate Valve",
                YardName = "Shep North",
                Status = "Received - Pending QA",
                TransactionType = "Rec"
            },
            new MaterialItem
            {
                Id = 12012,
                JobNumber = "251078C",
                PoNumber = "1201",
                FormNumber = "PS-OTHER",
                ReceiverId = "REC-OTHER",
                Description = "Other Receipt Same PO",
                YardName = "Shep North",
                Status = "Received - Pending QA",
                TransactionType = "Rec"
            },
            new MaterialItem
            {
                Id = 12013,
                JobNumber = "251078C",
                PoNumber = "1201",
                FormNumber = "PS-1201",
                ReceiverId = "REC-1201",
                Description = "Different Yard Same Slip",
                YardName = "Shep South",
                Status = "Received - Pending QA",
                TransactionType = "Rec"
            });
        await db.SaveChangesAsync();

        var model = new ReceivingLogModel(db, null!, new UserPersonaService("shep-north"))
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new DummyTempDataProvider())
        };

        // Act
        var result = await model.OnPostApproveQaMtrAsync(1201, "MRR-251078-01");

        // Assert
        Assert.IsType<RedirectToPageResult>(result);
        var updatedEntry = await db.ReceivingLogs.FindAsync(1201);
        Assert.NotNull(updatedEntry);
        Assert.Equal("Complete", updatedEntry.Status);
        Assert.Equal("Complete", updatedEntry.QcMtrCheck);
        Assert.Equal("Complete", updatedEntry.MaterialsMtrCheck);
        Assert.Equal("MRR-251078-01", updatedEntry.MrrNumber);

        Assert.Equal("Received", (await db.Materials.FindAsync(12011))!.Status);
        Assert.Equal("Received - Pending QA", (await db.Materials.FindAsync(12012))!.Status);
        Assert.Equal("Received - Pending QA", (await db.Materials.FindAsync(12013))!.Status);
    }

    [Fact]
    public async Task OnPostApproveQaMtrAsync_CrossYardReturnsForbid_AndNonPendingQaReturnsWarning()
    {
        // Arrange
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.AddRange(
            new ReceivingLogEntry
            {
                Id = 1251,
                JpKey = "251078C1251",
                PoNumber = "1251",
                PackingSlipNumber = "PS-1251",
                YardName = "Shep North",
                Status = "Approved - Pending QA"
            },
            new ReceivingLogEntry
            {
                Id = 1252,
                JpKey = "251078C1252",
                PoNumber = "1252",
                PackingSlipNumber = "PS-1252",
                YardName = "Shep South",
                Status = "Complete"
            });
        await db.SaveChangesAsync();

        var southModel = new ReceivingLogModel(db, null!, new UserPersonaService("shep-south"))
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new DummyTempDataProvider())
        };

        // Cross-yard attempt returns ForbidResult
        Assert.IsType<ForbidResult>(await southModel.OnPostApproveQaMtrAsync(1251, "MRR-X"));

        // Already Complete entry sets WarningMessage and redirects cleanly
        var res = await southModel.OnPostApproveQaMtrAsync(1252, "MRR-Y");
        Assert.IsType<RedirectToPageResult>(res);
        Assert.NotNull(southModel.TempData["WarningMessage"]);
    }

    [Fact]
    public void ReceivingMockDataSeeder_CoversAll25ActiveJobs_AndAllFourYardsAcrossAllStatuses()
    {
        // Act
        var now = new DateTime(2026, 11, 29, 12, 0, 0);
        var bundles = ReceivingMockDataSeeder.BuildActiveJobsMockReceiving(now);

        // Assert: All 25 jobs covered + completed inter-yard BOL105 receipt
        Assert.Equal(ActiveJobsCatalog.Jobs.Count + 1, bundles.Count);
        var seededJobs = bundles.Select(b => b.Entry.JobNumber).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var job in ActiveJobsCatalog.Jobs)
        {
            Assert.Contains(job.JobNumber, seededJobs);
        }

        // Verify completed BOL105 inter-yard receipt bundle
        var completedTpl = ActiveJobsCatalog.GetInterYardTransferTemplates(now.ToString("yy")).First(t => t.IsCompleted);
        var bol105Bundle = Assert.Single(bundles, b => b.Entry.BolNumber == completedTpl.BolNumber);
        Assert.Equal("Suncor", bol105Bundle.Entry.ClientName);
        Assert.Equal("251071", bol105Bundle.Entry.JobNumber);
        Assert.Equal("Fulton", bol105Bundle.Entry.OriginYard);
        Assert.Equal("Shep North", bol105Bundle.Entry.YardName);
        Assert.Equal($"Alstar Yard Transfer ({completedTpl.OriginYard})", bol105Bundle.Entry.VendorName);
        Assert.Equal("Complete", bol105Bundle.Entry.Status);
        Assert.True(bol105Bundle.Entry.IsAdminVerified);
        Assert.Equal("Complete", bol105Bundle.Entry.MaterialsMtrCheck);
        Assert.Equal("Complete", bol105Bundle.Entry.QcMtrCheck);
        var bol105Line = Assert.Single(bol105Bundle.Lines);
        Assert.Equal(completedTpl.Quantity, bol105Line.QuantityOrdered);
        Assert.Equal(completedTpl.Quantity, bol105Line.QuantityPreviouslyReceived);
        Assert.Equal(0m, bol105Line.QuantityDue);
        Assert.Equal(completedTpl.Quantity, bol105Line.QuantityReceivedThisShipment);
        Assert.False(bol105Line.HasError);

        // Unset PK/FKs on seeded bundles so EF DbInitializer inserts cleanly
        Assert.All(bundles, b =>
        {
            Assert.Equal(0, b.Entry.Id);
            Assert.NotEmpty(b.Lines);
            Assert.All(b.Lines, l =>
            {
                Assert.Equal(0, l.Id);
                Assert.Equal(0, l.ReceivingLogEntryId);
            });
        });

        // Every yard has all 6 lifecycle statuses including mid-count In Inspection discrepancies with InspectionDraftJson
        var requiredStatuses = new[]
        {
            "Landed - Pending Inspection",
            "In Inspection",
            "Pending Admin Approval",
            "Approved - Pending QA",
            "Pending Admin Verification",
            "Complete"
        };

        foreach (var yard in UserPersonaService.AllYards)
        {
            var yardBundles = bundles.Where(b => b.Entry.YardName == yard).ToList();
            foreach (var status in requiredStatuses)
            {
                Assert.Contains(yardBundles, b => b.Entry.Status == status);
            }

            var inInsp = yardBundles.First(b => b.Entry.Status == "In Inspection");
            Assert.False(string.IsNullOrWhiteSpace(inInsp.Entry.InspectionDraftJson));
            Assert.Contains(inInsp.Lines, l => l.HasError);

            var pendingApproval = yardBundles.First(b => b.Entry.Status == "Pending Admin Approval");
            Assert.Contains(pendingApproval.Lines, l => l.HasError);
        }
    }

    [Fact]
    public async Task EndToEndWorkflow_SubmitApproveAndQaRelease_PreservesJobNumberAcrossActiveJobsAndAllFourYards()
    {
        // Arrange: 4 clients x 4 yards from ActiveJobsCatalog
        var scenarios = new[]
        {
            (EntryId: 2001, Persona: "shep-north", Yard: "Shep North", Client: "CNRL", Job: "251078C", Po: "5107", UseShortage: true),
            (EntryId: 2002, Persona: "shep-south", Yard: "Shep South", Client: "Cenovus", Job: "251079C", Po: "5104", UseShortage: false),
            (EntryId: 2003, Persona: "fulton", Yard: "Fulton", Client: "Enbridge", Job: "261030C", Po: "5101", UseShortage: true),
            (EntryId: 2004, Persona: "leduc", Yard: "Leduc", Client: "AltaGas", Job: "251048C", Po: "5109", UseShortage: false)
        };

        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        foreach (var s in scenarios)
        {
            db.ReceivingLogs.Add(new ReceivingLogEntry
            {
                Id = s.EntryId,
                JpKey = $"{s.Job}{s.Po}",
                JobNumber = s.Job,
                ClientName = s.Client,
                PoNumber = s.Po,
                VendorName = "Master Flo Valve",
                PackingSlipNumber = $"PS-{s.Job}-{s.Po}",
                BolNumber = $"BOL-{s.Po}",
                LoadType = "Valves",
                YardName = s.Yard,
                StagingLocation = "1W Pad",
                Status = "Landed - Pending Inspection",
                IsAdminVerified = true
            });
        }
        await db.SaveChangesAsync();

        // Act & Assert per yard/client/job
        foreach (var s in scenarios)
        {
            var model = new ReceivingLogModel(db, null!, new UserPersonaService(s.Persona, true, s.Client, s.Job))
            {
                TempData = new TempDataDictionary(new DefaultHttpContext(), new DummyTempDataProvider())
            };

            // 1. Read-only GET check preserves JobNumber and ClientName
            var getRes = await model.OnGetInspectionDataAsync(s.EntryId, "Inspector");
            var jsonGet = Assert.IsType<JsonResult>(getRes);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(jsonGet.Value)))
            {
                Assert.Equal(s.Job, doc.RootElement.GetProperty("jobNumber").GetString());
                Assert.Equal(s.Client, doc.RootElement.GetProperty("clientName").GetString());
            }

            // 2. Save draft + Submit with Line 1 clean and Line 2 flagged (shortage or damaged)
            var lines = new List<InspectionLineDto>
            {
                new()
                {
                    PoLineNumber = "1",
                    BomId = $"BOM-{s.Job}-1",
                    ItemDescription = "3\" 600# Ball Valve",
                    QuantityOrdered = 10,
                    QuantityDue = 10,
                    QuantityReceivedThisShipment = 10,
                    IsDescriptionMatched = true,
                    HeatNumber = $"HT-{s.Job}-1",
                    StorageLocation = "Warehouse Bin: 2B14",
                    HasError = false
                },
                new()
                {
                    PoLineNumber = "2",
                    BomId = $"BOM-{s.Job}-2",
                    ItemDescription = "3\" Spiral Wound Gasket",
                    QuantityOrdered = 10,
                    QuantityDue = 10,
                    QuantityReceivedThisShipment = s.UseShortage ? 8 : 10,
                    IsDescriptionMatched = true,
                    HeatNumber = $"HT-{s.Job}-2",
                    StorageLocation = s.UseShortage ? "Warehouse Bin: 1A11" : "Quarantine",
                    HasError = true,
                    Notes = s.UseShortage ? "Short 2 EA" : "Damaged sealing ring"
                }
            };

            await model.OnPostSaveInspectionDraftAsync(new InspectionDraftRequest
            {
                EntryId = s.EntryId,
                ReceiverName = "Yard Receiver",
                Lines = lines
            });

            await model.OnPostSubmitInspectionAsync(new InspectionSubmitRequest
            {
                EntryId = s.EntryId,
                ReceiverName = "Yard Receiver",
                Lines = lines
            });

            // 3. Admin audit approve
            await model.OnPostApproveInspectionAsync(s.EntryId, "Admin approved");

            // 4. QA MTR Release
            await model.OnPostApproveQaMtrAsync(s.EntryId, $"MRR-{s.Job}");

            var finalEntry = await db.ReceivingLogs.FindAsync(s.EntryId);
            Assert.NotNull(finalEntry);
            Assert.Equal("Complete", finalEntry.Status);
            Assert.Equal(s.Job, finalEntry.JobNumber);
            Assert.Equal(s.Client, finalEntry.ClientName);

            var err = await db.InspectionErrors.SingleAsync(e => e.ReceivingLogEntryId == s.EntryId);
            Assert.Equal(s.Job, err.JobNumber);
            Assert.Equal(s.Yard, err.YardName);

            var yardMats = await db.Materials.Where(m => m.PoNumber == s.Po && m.YardName == s.Yard).ToListAsync();
            Assert.All(yardMats, m => Assert.Equal(s.Job, m.JobNumber));

            if (s.UseShortage)
            {
                // Pure shortage: both clean line (10) and shortage line good pieces (8) posted to Rec -> Received
                Assert.Equal(2, yardMats.Count(m => m.TransactionType == "Rec" && m.Status == "Received"));
                Assert.DoesNotContain(yardMats, m => m.TransactionType == "Quarantine");
            }
            else
            {
                // Damaged line: clean line in Rec -> Received, damaged line in Quarantine
                Assert.Single(yardMats, m => m.TransactionType == "Rec" && m.Status == "Received");
                Assert.Single(yardMats, m => m.TransactionType == "Quarantine" && m.BinLocation == "Quarantine");
            }
        }
    }

    [Fact]
    public async Task EndToEndInterYardWorkflow_ConocoAndEnbridge_PreservesJobNumber_AndClearsOutboundCleanly()
    {
        // Arrange: CONOCO (261037C, Shep North -> Shep South, full 10/10) + Enbridge (261030C, Fulton -> Leduc, partial 4/6)
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.Materials.AddRange(
            new MaterialItem
            {
                Id = 3001,
                JobNumber = "261037C",
                PoNumber = "AO26.BOL101",
                BomId = "FLG2-1RFWNST350",
                Description = "2\" 150# RF Weld Neck Flange",
                QuantityShipped = 10,
                QuantityReceived = 10,
                TransactionType = "Outbound",
                Status = "In Transit",
                YardName = "Shep North",
                OriginYard = "Shep North",
                DestinationYard = "Shep South",
                LinkedBolId = 901,
                SourceBolLineItemId = 9001,
                IsOutboundCleared = false
            },
            new MaterialItem
            {
                Id = 3002,
                JobNumber = "261030C",
                PoNumber = "AO26.BOL102",
                BomId = "VLV3-600BALL-WCB-J01",
                Description = "3\" 600# Ball Valve",
                QuantityShipped = 6,
                QuantityReceived = 6,
                TransactionType = "Outbound",
                Status = "In Transit",
                YardName = "Fulton",
                OriginYard = "Fulton",
                DestinationYard = "Leduc",
                LinkedBolId = 902,
                SourceBolLineItemId = 9002,
                IsOutboundCleared = false
            });

        db.ReceivingLogs.AddRange(
            new ReceivingLogEntry
            {
                Id = 2101,
                JpKey = "261037CAO26.BOL101",
                JobNumber = "261037C",
                ClientName = "CONOCO",
                PoNumber = "AO26.BOL101",
                VendorName = "Alstar Group - Shep North",
                PackingSlipNumber = "AO26.BOL101",
                BolNumber = "AO26.BOL101",
                YardName = "Shep South",
                OriginYard = "Shep North",
                SourceBolId = 901,
                StagingLocation = "1W Pad",
                Status = "Pending Admin Approval"
            },
            new ReceivingLogEntry
            {
                Id = 2102,
                JpKey = "261030CAO26.BOL102",
                JobNumber = "261030C",
                ClientName = "Enbridge",
                PoNumber = "AO26.BOL102",
                VendorName = "Alstar Group - Fulton",
                PackingSlipNumber = "AO26.BOL102",
                BolNumber = "AO26.BOL102",
                YardName = "Leduc",
                OriginYard = "Fulton",
                SourceBolId = 902,
                StagingLocation = "2W Pad",
                Status = "Pending Admin Approval"
            });

        db.InspectionLines.AddRange(
            new InspectionLineItem
            {
                ReceivingLogEntryId = 2101,
                PoLineNumber = "1",
                BomId = "FLG2-1RFWNST350",
                ItemDescription = "2\" 150# RF Weld Neck Flange",
                QuantityOrdered = 10,
                QuantityDue = 10,
                QuantityReceivedThisShipment = 10,
                StorageLocation = "1W Pad",
                SourceBolLineItemId = 9001,
                HasError = false
            },
            new InspectionLineItem
            {
                ReceivingLogEntryId = 2102,
                PoLineNumber = "1",
                BomId = "VLV3-600BALL-WCB-J01",
                ItemDescription = "3\" 600# Ball Valve",
                QuantityOrdered = 6,
                QuantityDue = 6,
                QuantityReceivedThisShipment = 4,
                StorageLocation = "2W Pad",
                SourceBolLineItemId = 9002,
                HasError = false
            });
        await db.SaveChangesAsync();

        var southModel = new ReceivingLogModel(db, null!, new UserPersonaService("shep-south", true, "CONOCO", "261037C"));
        var leducModel = new ReceivingLogModel(db, null!, new UserPersonaService("leduc", true, "Enbridge", "261030C"));

        // Act
        await southModel.OnPostApproveInspectionAsync(2101, "CONOCO full shuttle");
        await leducModel.OnPostApproveInspectionAsync(2102, "Enbridge partial shuttle");

        // Assert CONOCO full receipt
        var conocoOutbound = await db.Materials.FindAsync(3001);
        Assert.NotNull(conocoOutbound);
        Assert.True(conocoOutbound.IsOutboundCleared);
        Assert.Equal("261037C", conocoOutbound.JobNumber);

        var conocoTransferIn = await db.Materials.SingleAsync(m => m.TransactionType == "Transfer In" && m.JobNumber == "261037C");
        Assert.Equal("Shep South", conocoTransferIn.YardName);
        Assert.Equal(10, conocoTransferIn.QuantityReceived);

        // Assert Enbridge partial receipt (4 cleared + 2 active in-transit)
        var enbridgeOutbounds = await db.Materials.Where(m => m.TransactionType == "Outbound" && m.JobNumber == "261030C").ToListAsync();
        Assert.Equal(2, enbridgeOutbounds.Count);
        Assert.Single(enbridgeOutbounds, m => !m.IsOutboundCleared && m.QuantityReceived == 2);
        Assert.Single(enbridgeOutbounds, m => m.IsOutboundCleared && m.QuantityReceived == 4);

        var enbridgeTransferIn = await db.Materials.SingleAsync(m => m.TransactionType == "Transfer In" && m.JobNumber == "261030C");
        Assert.Equal("Leduc", enbridgeTransferIn.YardName);
        Assert.Equal(4, enbridgeTransferIn.QuantityReceived);
    }

    [Fact]
    public async Task CanonicalYardLocations_RequireConditionalDetail_AndEnforce23LocationsAcrossStagingAndStorage()
    {
        // Verify exact 23 canonical locations
        Assert.Equal(23, YardLocationsCatalog.AllLocations.Count);

        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.AddRange(
            new ReceivingLogEntry
            {
                Id = 3001,
                JpKey = "251078C3001",
                JobNumber = "251078C",
                PoNumber = "3001",
                VendorName = "Comco",
                PackingSlipNumber = "PS-3001",
                BolNumber = "BOL-3001",
                YardName = "Shep North",
                StagingLocation = "Walkway",
                Status = "Landed - Pending Inspection",
                IsAdminVerified = true
            },
            new ReceivingLogEntry
            {
                Id = 3002,
                JpKey = "251078C3002",
                JobNumber = "251078C",
                PoNumber = "3002",
                VendorName = "Comco",
                PackingSlipNumber = "PS-3002",
                BolNumber = "BOL-3002",
                YardName = "Shep North",
                StagingLocation = "Walkway",
                Status = "Pending Admin Verification",
                IsAdminVerified = false
            });
        await db.SaveChangesAsync();

        var adminModel = new ReceivingLogModel(db, null!, new UserPersonaService("shep-north"))
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new DummyTempDataProvider())
        };

        // 1. UpdateStaging rejects Warehouse Floor / Warehouse Bin / Other without detail
        foreach (var detailReqLoc in new[] { "Warehouse Floor", "Warehouse Bin", "Other" })
        {
            await adminModel.OnPostUpdateStagingAsync(3001, detailReqLoc, null);
            Assert.NotNull(adminModel.TempData["WarningMessage"]);
            Assert.Equal("Walkway", (await db.ReceivingLogs.FindAsync(3001))!.StagingLocation);
            adminModel.TempData.Clear();
        }

        // UpdateStaging accepts Warehouse Bin + 1C23 -> "Warehouse Bin: 1C23"
        await adminModel.OnPostUpdateStagingAsync(3001, "Warehouse Bin", "1C23");
        Assert.Equal("Warehouse Bin: 1C23", (await db.ReceivingLogs.FindAsync(3001))!.StagingLocation);

        // 2. ApproveShipment rejects Other without detail, accepts with detail
        await adminModel.OnPostApproveShipmentAsync(3002, "251078C", "Pipe", "Other", null, "   ");
        Assert.NotNull(adminModel.TempData["WarningMessage"]);
        Assert.False((await db.ReceivingLogs.FindAsync(3002))!.IsAdminVerified);

        await adminModel.OnPostApproveShipmentAsync(3002, "251078C", "Pipe", "Other", null, "Stratus");
        var verifiedEntry = await db.ReceivingLogs.FindAsync(3002);
        Assert.True(verifiedEntry!.IsAdminVerified);
        Assert.Equal("Other: Stratus", verifiedEntry.StagingLocation);

        // 3. SubmitInspection rejects missing detail for Warehouse Bin, Warehouse Floor, Other AND rejects Quarantine on non-error line
        foreach (var badLoc in new[] { "Warehouse Floor", "Warehouse Bin", "Other", "Quarantine" })
        {
            var badSubmit = new InspectionSubmitRequest
            {
                EntryId = 3001,
                ReceiverName = "Priya Nair",
                Lines = new List<InspectionLineDto>
                {
                    new()
                    {
                        PoLineNumber = "1",
                        ItemDescription = "2\" Gate Valve",
                        QuantityOrdered = 5,
                        QuantityDue = 5,
                        QuantityReceivedThisShipment = 5,
                        IsDescriptionMatched = true,
                        StorageLocation = badLoc,
                        StorageLocationDetail = "",
                        HasError = false
                    }
                }
            };
            var badRes = await adminModel.OnPostSubmitInspectionAsync(badSubmit);
            Assert.IsType<BadRequestObjectResult>(badRes);
        }

        // SubmitInspection accepts Warehouse Bin + 1C23 and formats it canonically
        var goodSubmit = new InspectionSubmitRequest
        {
            EntryId = 3001,
            ReceiverName = "Priya Nair",
            Lines = new List<InspectionLineDto>
            {
                new()
                {
                    PoLineNumber = "1",
                    ItemDescription = "2\" Gate Valve",
                    QuantityOrdered = 5,
                    QuantityDue = 5,
                    QuantityReceivedThisShipment = 5,
                    IsDescriptionMatched = true,
                    StorageLocation = "Warehouse Bin",
                    StorageLocationDetail = "1C23",
                    HasError = false
                }
            }
        };
        var goodRes = await adminModel.OnPostSubmitInspectionAsync(goodSubmit);
        Assert.IsType<JsonResult>(goodRes);
        var savedLine = await db.InspectionLines.SingleAsync(l => l.ReceivingLogEntryId == 3001);
        Assert.Equal("Warehouse Bin: 1C23", savedLine.StorageLocation);

        // ApproveInspection posts canonical "Warehouse Bin: 1C23" to Materials
        await adminModel.OnPostApproveInspectionAsync(3001, null);
        var mat = await db.Materials.SingleAsync(m => m.PoNumber == "3001");
        Assert.Equal("Warehouse Bin: 1C23", mat.BinLocation);
    }

    [Fact]
    public async Task FloorVsAdminAuthorizationMatrix_AllowsFloorOpsForAllYardRoles_AndForbidsFloorRolesFromAdminExitActions()
    {
        // Arrange: Shep North entries in each stage
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.AddRange(
            new ReceivingLogEntry
            {
                Id = 4001,
                JpKey = "251078C4001",
                JobNumber = "251078C",
                PoNumber = "4001",
                VendorName = "Comco",
                PackingSlipNumber = "PS-4001",
                BolNumber = "BOL-4001",
                YardName = "Shep North",
                StagingLocation = "Walkway",
                Status = "Pending Admin Verification",
                IsAdminVerified = false
            },
            new ReceivingLogEntry
            {
                Id = 4002,
                JpKey = "251078C4002",
                JobNumber = "251078C",
                PoNumber = "4002",
                VendorName = "Comco",
                PackingSlipNumber = "PS-4002",
                BolNumber = "BOL-4002",
                YardName = "Shep North",
                StagingLocation = "Walkway",
                Status = "Landed - Pending Inspection",
                IsAdminVerified = true
            },
            new ReceivingLogEntry
            {
                Id = 4003,
                JpKey = "251078C4003",
                JobNumber = "251078C",
                PoNumber = "4003",
                VendorName = "Comco",
                PackingSlipNumber = "PS-4003",
                BolNumber = "BOL-4003",
                YardName = "Shep North",
                StagingLocation = "1W Pad",
                Status = "Approved - Pending QA",
                IsAdminVerified = true
            });
        db.InspectionLines.Add(new InspectionLineItem
        {
            ReceivingLogEntryId = 4002,
            PoLineNumber = "1",
            ItemDescription = "Flange",
            QuantityOrdered = 4,
            QuantityDue = 4,
            QuantityReceivedThisShipment = 4,
            StorageLocation = "1W Pad",
            HasError = false
        });
        await db.SaveChangesAsync();

        var floorPersonas = new[] { "shep-north-unloader", "shep-north-receiver", "shep-north-kitter" };

        foreach (var personaId in floorPersonas)
        {
            var floorModel = new ReceivingLogModel(db, null!, new UserPersonaService(personaId))
            {
                TempData = new TempDataDictionary(new DefaultHttpContext(), new DummyTempDataProvider())
            };

            // Floor Ops succeed for Unloader, Receiver, Kitter in Shep North
            Assert.IsType<JsonResult>(await floorModel.OnGetInspectionDataAsync(4002, "Worker"));
            Assert.IsType<RedirectToPageResult>(await floorModel.OnPostStartInspectionAsync(4002, "Worker"));
            Assert.IsType<RedirectToPageResult>(await floorModel.OnPostUpdateStagingAsync(4002, "1W Pad"));
            Assert.IsType<JsonResult>(await floorModel.OnPostSaveInspectionDraftAsync(new InspectionDraftRequest
            {
                EntryId = 4002,
                ReceiverName = "Worker",
                Lines = new List<InspectionLineDto>
                {
                    new() { PoLineNumber = "1", ItemDescription = "Flange", QuantityOrdered = 4, QuantityDue = 4, QuantityReceivedThisShipment = 4, StorageLocation = "1W Pad" }
                }
            }));
            Assert.IsType<JsonResult>(await floorModel.OnPostSubmitInspectionAsync(new InspectionSubmitRequest
            {
                EntryId = 4002,
                ReceiverName = "Worker",
                Lines = new List<InspectionLineDto>
                {
                    new() { PoLineNumber = "1", ItemDescription = "Flange", QuantityOrdered = 4, QuantityDue = 4, QuantityReceivedThisShipment = 4, StorageLocation = "1W Pad" }
                }
            }));

            // 403 Forbid on ALL Admin-Only Custody-Exit & QA Release handlers
            Assert.IsType<ForbidResult>(await floorModel.OnPostApproveShipmentAsync(4001, "251078C", "Pipe", "Walkway", null));
            Assert.IsType<ForbidResult>(await floorModel.OnPostApproveInspectionAsync(4002, "Attempted floor bypass"));
            Assert.IsType<ForbidResult>(await floorModel.OnPostReturnInspectionAsync(4002, "Attempted return"));
            Assert.IsType<ForbidResult>(await floorModel.OnPostApproveQaMtrAsync(4003, "MRR-BYPASS"));
        }

        // Yard Admin succeeds on ALL 4 Admin-Only handlers
        var adminModel = new ReceivingLogModel(db, null!, new UserPersonaService("shep-north"))
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new DummyTempDataProvider())
        };

        Assert.IsType<RedirectToPageResult>(await adminModel.OnPostApproveShipmentAsync(4001, "251078C", "Pipe", "Walkway", "Admin verified"));
        Assert.True((await db.ReceivingLogs.FindAsync(4001))!.IsAdminVerified);

        Assert.IsType<RedirectToPageResult>(await adminModel.OnPostReturnInspectionAsync(4002, "Verify heat number"));
        Assert.Equal("Inspecting", (await db.ReceivingLogs.FindAsync(4002))!.Status);

        Assert.IsType<RedirectToPageResult>(await adminModel.OnPostApproveInspectionAsync(4002, "Admin approved"));
        Assert.Equal("Approved - Pending QA", (await db.ReceivingLogs.FindAsync(4002))!.Status);

        Assert.IsType<RedirectToPageResult>(await adminModel.OnPostApproveQaMtrAsync(4003, "MRR-4003"));
        Assert.Equal("Complete", (await db.ReceivingLogs.FindAsync(4003))!.Status);
    }

    [Fact]
    public async Task OnPostSubmitInspectionAsync_WithBothCombinedStorageLocationAndDetail_FormatsCleanlyWithoutDoublePrefix()
    {
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.Add(new ReceivingLogEntry
        {
            Id = 4101,
            JpKey = "251078C4101",
            JobNumber = "251078C",
            PoNumber = "4101",
            VendorName = "Comco",
            PackingSlipNumber = "PS-4101",
            BolNumber = "BOL-4101",
            LoadType = "Valves",
            YardName = "Shep North",
            StagingLocation = "Walkway",
            IsAdminVerified = true,
            Status = "Landed - Pending Inspection"
        });
        await db.SaveChangesAsync();

        var model = new ReceivingLogModel(db, null!, new UserPersonaService("shep-north-receiver"))
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new DummyTempDataProvider())
        };

        var result = await model.OnPostSubmitInspectionAsync(new ReceivingLogModel.InspectionSubmitRequest
        {
            EntryId = 4101,
            ReceiverName = "Priya Nair",
            Lines = new List<InspectionLineDto>
            {
                new()
                {
                    PoLineNumber = "1",
                    BomId = "VLV-4101",
                    ItemDescription = "2\" Gate Valve",
                    QuantityOrdered = 5,
                    QuantityDue = 5,
                    QuantityReceivedThisShipment = 5,
                    IsDescriptionMatched = true,
                    StorageLocation = "Warehouse Bin: 1C23",
                    StorageLocationDetail = "1C23",
                    HasError = false
                }
            }
        });

        Assert.IsType<JsonResult>(result);
        var line = await db.InspectionLines.SingleAsync(l => l.ReceivingLogEntryId == 4101);
        Assert.Equal("Warehouse Bin: 1C23", line.StorageLocation);
    }

    [Fact]
    public async Task LoadVistaBomForJobAndPo_AndMultiLoadTypeFilter_RespectJobPoAndTokenBoundaries()
    {
        var importSvc = new ShipmentImportService();

        var job251078Lines = importSvc.LoadVistaBomForJobAndPo("251078", "1", "251078C0001", 99, includeFallback: false);
        Assert.NotEmpty(job251078Lines);
        Assert.All(job251078Lines, l => Assert.Equal("0001", l.PoNumber));

        var wrongJobSamePo = importSvc.LoadVistaBomForJobAndPo("260112", "0001", "260112C0001", 99, includeFallback: false);
        Assert.Empty(wrongJobSamePo);

        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.AddRange(
            new ReceivingLogEntry
            {
                Id = 4201,
                JpKey = "260112C0001",
                JobNumber = "260112",
                PoNumber = "0001",
                VendorName = "Vendor X",
                PackingSlipNumber = "PS-1",
                LoadType = "Pipe, Valves",
                YardName = "Shep North",
                StagingLocation = "Walkway",
                IsAdminVerified = true,
                Status = "Landed - Pending Inspection"
            },
            new ReceivingLogEntry
            {
                Id = 4202,
                JpKey = "260112C0002",
                JobNumber = "260112",
                PoNumber = "0002",
                VendorName = "Vendor Y",
                PackingSlipNumber = "PS-2",
                LoadType = "SNG",
                YardName = "Shep North",
                StagingLocation = "Walkway",
                IsAdminVerified = true,
                Status = "Landed - Pending Inspection"
            });
        await db.SaveChangesAsync();

        var model = new ReceivingLogModel(db, null!, new UserPersonaService("shep-north"))
        {
            LoadTypeFilter = "Valves"
        };
        await model.OnGetAsync();
        Assert.Single(model.Items);
        Assert.Equal(4201, model.Items[0].Id);
        Assert.Contains("Pipe", model.LoadTypeOptions);
        Assert.Contains("Valves", model.LoadTypeOptions);
        Assert.Contains("SNG", model.LoadTypeOptions);

        // InspectionData for 260112 PO 0001 must NOT hydrate 251078 PO 0001 lines
        var inspJson = Assert.IsType<JsonResult>(await model.OnGetInspectionDataAsync(4201, "Inspector"));
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(inspJson.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        var lines = doc.RootElement.GetProperty("lines").EnumerateArray().ToList();
        Assert.Single(lines);
        Assert.Equal("GEN-ITEM-01", lines[0].GetProperty("bomId").GetString());
    }
}
