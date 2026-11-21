using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Pages;
using MaterialsAlstar.Services;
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
                    StorageLocation = "Pipeyard",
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
            StorageLocation = "Pipeyard",
            HasError = false
        };

        var damagedLine = new InspectionLineItem
        {
            ReceivingLogEntryId = 301,
            PoLineNumber = "2",
            ItemDescription = "6\" Sch 40 Pipe (Damaged Bevel)",
            BomId = "PIPE-601",
            QuantityOrdered = 2,
            QuantityDue = 2,
            QuantityReceivedThisShipment = 2,
            HeatNumber = "HT-PIPE-DMG",
            StorageLocation = "Pipeyard",
            HasError = true,
            Notes = "Damaged bevel in transit"
        };
        db.InspectionLines.AddRange(cleanLine, damagedLine);

        var transitError = new InspectionError
        {
            ReceivingLogEntryId = 301,
            AffectedLineNumber = "2",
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

        // 2. Clean received items in Shep South inventory as Transfer In at Pipeyard
        var transferIn = await db.Materials.FirstOrDefaultAsync(m =>
            m.TransactionType == "Transfer In" && m.YardName == "Shep South");
        Assert.NotNull(transferIn);
        Assert.Equal("Received", transferIn.Status);
        Assert.Equal("Pipeyard", transferIn.BinLocation);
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
            StagingLocation = "Pipeyard",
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
        Assert.Contains("Pipeyard", bins);
        Assert.Contains("1A11", bins);
        Assert.Contains("Quarantine", bins);
        Assert.DoesNotContain("SN-Custom-9", bins);
        Assert.DoesNotContain("FUL-Bay-4", bins);
    }
}
