using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Pages;
using MaterialsAlstar.Services;
using Xunit;

namespace MaterialsAlstar.Tests;

public class ErrorLogTests
{
    private AppDbContext CreateInMemoryDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task Stage1_ErrorCreationAndDispositions_SavesCorrectly()
    {
        var dbName = $"Stage1_Test_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);
        var pageModel = new ErrorLogModel(db, service);

        // 1. Log "Failed Chem" discrepancy
        var result1 = await pageModel.OnPostCreateManualErrorAsync(
            jpKey: "251078C0435",
            poNumber: "0435",
            jobNumber: "251078C",
            vendorName: "Comco Pipe & Supply",
            packingSlipNumber: "PS-CHEM-01",
            inspectorName: "Aaron Victoria",
            errorType: "Failed Chem",
            errorDescription: "Carbon equivalent exceeds spec 0.43 CE limit on heat HT-CHEM-99",
            severity: "High",
            affectedLineNumber: "1.00",
            bomId: "VLV-100",
            itemDescription: "2\" 300# Flange Carbon Steel",
            heatNumber: "HT-CHEM-99",
            ballInCourt: "Materials / QA Admin",
            quantityOrdered: 10,
            quantityDue: 10,
            quantityReceived: 10,
            isQcChecked: true,
            isSubmittedToScm: false);

        Assert.IsType<RedirectToPageResult>(result1);

        // 2. Log "Not on Approved Manufacturer List (AML)" discrepancy
        var result2 = await pageModel.OnPostCreateManualErrorAsync(
            jpKey: "251078C0550",
            poNumber: "0550",
            jobNumber: "251078C",
            vendorName: "Westlund",
            packingSlipNumber: "PS-AML-02",
            inspectorName: "Aaron Victoria",
            errorType: "Not on Approved Manufacturer List (AML)",
            errorDescription: "Manufacturer 'Shandong Valve Co' not on CNRL approved vendor list",
            severity: "High",
            affectedLineNumber: "2.00",
            bomId: "VLV-200",
            itemDescription: "3\" 150# Ball Valve",
            heatNumber: "HT-AML-55",
            ballInCourt: "Project Manager",
            quantityOrdered: 5,
            quantityDue: 5,
            quantityReceived: 5,
            isQcChecked: false,
            isSubmittedToScm: false);

        Assert.IsType<RedirectToPageResult>(result2);

        var errors = await db.InspectionErrors.OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(2, errors.Count);

        var chemErr = errors[0];
        Assert.Equal("Failed Chem", chemErr.ErrorType);
        Assert.Equal("HT-CHEM-99", chemErr.HeatNumber);
        Assert.Equal("2\" 300# Flange Carbon Steel", chemErr.ItemDescription);
        Assert.Equal("Materials / QA Admin", chemErr.BallInCourt);
        Assert.True(chemErr.IsQuarantinedInInventory);
        Assert.NotNull(chemErr.QuarantineMaterialItemId);

        var amlErr = errors[1];
        Assert.Equal("Not on Approved Manufacturer List (AML)", amlErr.ErrorType);
        Assert.Equal("HT-AML-55", amlErr.HeatNumber);
        Assert.Equal("Project Manager", amlErr.BallInCourt);
        Assert.True(amlErr.IsQuarantinedInInventory);
        Assert.NotNull(amlErr.QuarantineMaterialItemId);

        // Verify initial routing history was generated for both
        var chemHistory = service.GetRoutingHistory(chemErr);
        Assert.Single(chemHistory);
        Assert.Equal("Recognized", chemHistory[0].FromStage);
        Assert.Equal("Materials / QA Admin", chemHistory[0].ToStage);

        var amlHistory = service.GetRoutingHistory(amlErr);
        Assert.Single(amlHistory);
        Assert.Equal("Recognized", amlHistory[0].FromStage);
        Assert.Equal("Project Manager", amlHistory[0].ToStage);
    }

    [Fact]
    public async Task Stage2_MultiHopHorizontalRouting_MaintainsAuditTrail()
    {
        var dbName = $"Stage2_Routing_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);
        var pageModel = new ErrorLogModel(db, service);

        var error = new InspectionError
        {
            JpKey = "251078C0100",
            PoNumber = "0100",
            VendorName = "Team Industrial",
            PackingSlipNumber = "PS-991",
            ErrorType = "Spec / Quality Issue",
            ErrorDescription = "Face finish serrations do not meet MSS SP-6",
            BallInCourt = "Materials / QA Admin",
            HeatNumber = "HT-ROUT-1",
            ItemDescription = "Flange",
            Status = "Open",
            IsResolved = false
        };
        service.AppendRoutingHistory(error, "Recognized", "Materials / QA Admin", "Receiver", "Initial receipt");
        db.InspectionErrors.Add(error);
        await db.SaveChangesAsync();

        // Hop 1: Materials / QA Admin -> Project Manager
        await pageModel.OnPostRouteErrorAsync(error.Id, "Project Manager", "Aaron Victoria", "Please review with engineering if deviation is permissible");

        // Hop 2: Project Manager -> Vendor
        await pageModel.OnPostRouteErrorAsync(error.Id, "Vendor", "PM Dave", "Forwarded to Team Industrial for machining disposition");

        // Hop 3: Vendor -> Client
        await pageModel.OnPostRouteErrorAsync(error.Id, "Client", "PM Dave", "Submitted to CNRL Materials Rep for site waiver assessment");

        // Hop 4: Client -> Project Manager
        await pageModel.OnPostRouteErrorAsync(error.Id, "Project Manager", "Client Inspector", "Client approved conditional deviation waiver #DW-104");

        var updatedError = await db.InspectionErrors.FindAsync(error.Id);
        Assert.NotNull(updatedError);
        Assert.Equal("Project Manager", updatedError.BallInCourt);

        var history = service.GetRoutingHistory(updatedError);
        Assert.Equal(5, history.Count); // Initial + 4 hops

        Assert.Equal("Recognized", history[0].FromStage);
        Assert.Equal("Materials / QA Admin", history[0].ToStage);

        Assert.Equal("Materials / QA Admin", history[1].FromStage);
        Assert.Equal("Project Manager", history[1].ToStage);
        Assert.Equal("Aaron Victoria", history[1].Actor);

        Assert.Equal("Project Manager", history[2].FromStage);
        Assert.Equal("Vendor", history[2].ToStage);

        Assert.Equal("Vendor", history[3].FromStage);
        Assert.Equal("Client", history[3].ToStage);

        Assert.Equal("Client", history[4].FromStage);
        Assert.Equal("Project Manager", history[4].ToStage);
        Assert.Contains("DW-104", history[4].Note);
    }

    [Fact]
    public async Task QuarantineSync_AutomaticCreationAndIdempotency()
    {
        var dbName = $"Quarantine_Sync_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);

        // Create ReceivingLogEntry and InspectionLineItem with HasError
        var recLog = new ReceivingLogEntry
        {
            Id = 1,
            JpKey = "251078C0777",
            JobNumber = "251078C",
            PoNumber = "0777",
            VendorName = "Wolseley Industrial",
            PackingSlipNumber = "PS-WOL-777",
            ReceiverName = "Aaron Victoria",
            ArrivalDateTime = DateTime.Now
        };
        db.ReceivingLogs.Add(recLog);

        var flaggedLine = new InspectionLineItem
        {
            Id = 10,
            ReceivingLogEntryId = 1,
            JpKey = "251078C0777",
            PoNumber = "0777",
            PoLineNumber = "1.00",
            ItemDescription = "4\" 300# Check Valve",
            BomId = "VLV-400",
            QuantityOrdered = 2,
            QuantityDue = 2,
            QuantityReceivedThisShipment = 2,
            HeatNumber = "HT-VALVE-777",
            HasError = true,
            Notes = "Seat leaking on visual inspection"
        };
        db.InspectionLines.Add(flaggedLine);

        // Also add a shortage line with 0 physical received
        var zeroShortageLine = new InspectionLineItem
        {
            Id = 11,
            ReceivingLogEntryId = 1,
            JpKey = "251078C0777",
            PoNumber = "0777",
            PoLineNumber = "2.00",
            ItemDescription = "2\" Stud Bolts",
            BomId = "FST-100",
            QuantityOrdered = 50,
            QuantityDue = 50,
            QuantityReceivedThisShipment = 0,
            HasError = true,
            Notes = "Not shipped by vendor (backorder)"
        };
        db.InspectionLines.Add(zeroShortageLine);

        await db.SaveChangesAsync();

        // Run reconciliation 1st time
        await service.ReconcileErrorsWithInspectionLinesAsync();

        var errors = await db.InspectionErrors.ToListAsync();
        Assert.Equal(2, errors.Count);

        var valveErr = errors.First(e => e.AffectedLineNumber == "1.00");
        Assert.Equal("HT-VALVE-777", valveErr.HeatNumber);
        Assert.Equal("4\" 300# Check Valve", valveErr.ItemDescription);
        Assert.True(valveErr.IsQuarantinedInInventory);
        Assert.NotNull(valveErr.QuarantineMaterialItemId);

        var shortageErr = errors.First(e => e.AffectedLineNumber == "2.00");
        Assert.Equal("Quantity Shortage", shortageErr.ErrorType);
        // Shortage with 0 received should not create quarantine material
        Assert.False(shortageErr.IsQuarantinedInInventory);
        Assert.Null(shortageErr.QuarantineMaterialItemId);

        // Check Materials table in DB
        var quarantineMaterials = await db.Materials.Where(m => m.TransactionType == "Quarantine").ToListAsync();
        Assert.Single(quarantineMaterials);
        Assert.Equal("HT-VALVE-777", quarantineMaterials[0].HeatNumber);
        Assert.Equal("Quarantine", quarantineMaterials[0].BinLocation);
        Assert.Equal(valveErr.Id, quarantineMaterials[0].LinkedErrorId);

        // Run reconciliation 2nd time (IDEMPOTENCY CHECK)
        await service.ReconcileErrorsWithInspectionLinesAsync();

        // Must still have exactly 1 quarantine material and 2 inspection errors (no duplicate!)
        var errorsAfter = await db.InspectionErrors.ToListAsync();
        Assert.Equal(2, errorsAfter.Count);

        var quarantineMaterialsAfter = await db.Materials.Where(m => m.TransactionType == "Quarantine").ToListAsync();
        Assert.Single(quarantineMaterialsAfter);
        Assert.Equal(quarantineMaterials[0].Id, quarantineMaterialsAfter[0].Id);
    }

    [Fact]
    public async Task Stage3_Resolution_ReleasesQuarantineMaterialToRec()
    {
        var dbName = $"Stage3_Resolution_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);
        var pageModel = new ErrorLogModel(db, service);

        // Create error with quarantined material
        var error = new InspectionError
        {
            JpKey = "251078C0888",
            PoNumber = "0888",
            VendorName = "Shawcor",
            PackingSlipNumber = "PS-SHAW-888",
            ErrorType = "Spec / Quality Issue",
            ErrorDescription = "Coating mil thickness under spec",
            BallInCourt = "Project Manager",
            ItemDescription = "6\" Coated Pipe Spool",
            HeatNumber = "HT-PIPE-888",
            Status = "Open",
            IsResolved = false
        };
        db.InspectionErrors.Add(error);
        await db.SaveChangesAsync();

        await service.SyncQuarantineInventoryAsync(error);
        Assert.True(error.IsQuarantinedInInventory);
        Assert.NotNull(error.QuarantineMaterialItemId);

        var matBefore = await db.Materials.FindAsync(error.QuarantineMaterialItemId.Value);
        Assert.NotNull(matBefore);
        Assert.Equal("Quarantine", matBefore.TransactionType);
        Assert.Equal("Quarantine", matBefore.BinLocation);

        // Resolve error with "Approved for Use" and releaseBin "Bay 3 - Walkway"
        var resolveResult = await pageModel.OnPostResolveErrorAsync(
            errorId: error.Id,
            resolutionAction: "Approved for Use",
            resolutionNotes: "Engineering accepted coating variance under concession #CON-888",
            resolvedBy: "Aaron Victoria",
            markQcChecked: true,
            qcNotes: "QA accepted",
            markScmSubmitted: true,
            scmSubmittedAt: DateTime.Now,
            scmNotes: "Line cleared",
            releaseBin: "Bay 3 - Walkway");

        Assert.IsType<RedirectToPageResult>(resolveResult);

        var resolvedError = await db.InspectionErrors.FindAsync(error.Id);
        Assert.NotNull(resolvedError);
        Assert.True(resolvedError.IsResolved);
        Assert.Equal("Resolved", resolvedError.Status);
        Assert.Equal("Resolved", resolvedError.BallInCourt);
        Assert.False(resolvedError.IsQuarantinedInInventory);
        Assert.NotNull(resolvedError.QuarantineMaterialItemId);

        var matAfter = await db.Materials.FindAsync(resolvedError.QuarantineMaterialItemId.Value);
        Assert.NotNull(matAfter);
        Assert.Equal("Rec", matAfter.TransactionType);
        Assert.Equal("Released from Quarantine", matAfter.Status);
        Assert.Equal("Bay 3 - Walkway", matAfter.BinLocation);
        Assert.Contains("Approved for Use", matAfter.Notes);

        // Verify routing history recorded final resolution
        var history = service.GetRoutingHistory(resolvedError);
        Assert.NotEmpty(history);
        var finalStep = history.Last();
        Assert.Equal("Resolved", finalStep.ToStage);
        Assert.Equal("Aaron Victoria", finalStep.Actor);
        Assert.Contains("Approved for Use", finalStep.Note);
    }
}
