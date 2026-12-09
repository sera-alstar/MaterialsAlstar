using System.Text.Json;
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
            affectedLineNumber: 1,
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
            affectedLineNumber: 2,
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
            Status = "Approved - Pending QA",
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

        var valveErr = errors.First(e => e.AffectedLineNumber == 1);
        Assert.Equal("HT-VALVE-777", valveErr.HeatNumber);
        Assert.Equal("4\" 300# Check Valve", valveErr.ItemDescription);
        Assert.True(valveErr.IsQuarantinedInInventory);
        Assert.NotNull(valveErr.QuarantineMaterialItemId);

        var shortageErr = errors.First(e => e.AffectedLineNumber == 2);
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

        // Resolve error with "Approved for Use" and canonical releaseBin "Warehouse Bin: 1C23"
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
            releaseBin: "Warehouse Bin",
            releaseBinDetail: "1C23");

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
        Assert.Equal("Warehouse Bin: 1C23", matAfter.BinLocation);
        Assert.Contains("Approved for Use", matAfter.Notes);

        // Verify routing history recorded final resolution
        var history = service.GetRoutingHistory(resolvedError);
        Assert.NotEmpty(history);
        var finalStep = history.Last();
        Assert.Equal("Resolved", finalStep.ToStage);
        Assert.Equal("Aaron Victoria", finalStep.Actor);
        Assert.Contains("Approved for Use", finalStep.Note);
    }

    [Fact]
    public async Task MultiYard_InterYardErrorVisibility_BiDirectionalAcrossPersonas()
    {
        var dbName = $"MultiYard_Visibility_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);

        // Seed 1 Inter-Yard Transfer Error (OriginYard = "Shep North", YardName = "Shep South")
        var interYardError = new InspectionError
        {
            JpKey = "251078C-XFER-01",
            PoNumber = "AO26.BOL004",
            VendorName = "Alstar Yard Transfer (Shep North)",
            PackingSlipNumber = "AO26.BOL004",
            ErrorType = "Damaged Goods",
            ErrorDescription = "Transit flange gouge observed on arrival at Shep South",
            YardName = "Shep South",
            OriginYard = "Shep North",
            SourceBolId = 4,
            BallInCourt = "Materials / QA Admin",
            Status = "Open",
            IsResolved = false
        };

        // Seed 1 Fulton-only error
        var fultonError = new InspectionError
        {
            JpKey = "251078C0901",
            PoNumber = "0901",
            VendorName = "MRC Global",
            PackingSlipNumber = "PS-FUL-901",
            ErrorType = "Missing MTR / Paperwork",
            ErrorDescription = "Missing MTR for Fulton stock",
            YardName = "Fulton",
            OriginYard = null,
            BallInCourt = "Materials / QA Admin",
            Status = "Open",
            IsResolved = false
        };

        db.InspectionErrors.AddRange(interYardError, fultonError);
        await db.SaveChangesAsync();

        // 1. Shep North (sending yard) sees interYardError, does NOT see fultonError
        var shepNorthPage = new ErrorLogModel(db, service, new UserPersonaService("shep-north"));
        await shepNorthPage.OnGetAsync();
        Assert.Single(shepNorthPage.Errors);
        Assert.Equal("251078C-XFER-01", shepNorthPage.Errors[0].JpKey);
        Assert.Equal(1, shepNorthPage.TotalErrorsCount);

        // 2. Shep South (receiving yard) ALSO sees interYardError, does NOT see fultonError
        var shepSouthPage = new ErrorLogModel(db, service, new UserPersonaService("shep-south"));
        await shepSouthPage.OnGetAsync();
        Assert.Single(shepSouthPage.Errors);
        Assert.Equal("251078C-XFER-01", shepSouthPage.Errors[0].JpKey);

        // 3. Fulton sees ONLY fultonError, does NOT see interYardError
        var fultonPage = new ErrorLogModel(db, service, new UserPersonaService("fulton"));
        await fultonPage.OnGetAsync();
        Assert.Single(fultonPage.Errors);
        Assert.Equal("251078C0901", fultonPage.Errors[0].JpKey);

        // 4. Leduc sees NEITHER error
        var leducPage = new ErrorLogModel(db, service, new UserPersonaService("leduc"));
        await leducPage.OnGetAsync();
        Assert.Empty(leducPage.Errors);
        Assert.Equal(0, leducPage.TotalErrorsCount);

        // Leduc cannot mutate Shep South/North inter-yard error
        var forbidResult = await leducPage.OnPostRouteErrorAsync(interYardError.Id, "Project Manager", "Tasha Sterling", "Unauthorized attempt");
        Assert.IsType<ForbidResult>(forbidResult);

        // 5. Dev Admin sees BOTH errors and can filter by YardFilter (matching OriginYard OR YardName)
        var devAdminAll = new ErrorLogModel(db, service, new UserPersonaService("dev-admin"));
        await devAdminAll.OnGetAsync();
        Assert.Equal(2, devAdminAll.Errors.Count);

        var devAdminFilterNorth = new ErrorLogModel(db, service, new UserPersonaService("dev-admin")) { YardFilter = "Shep North" };
        await devAdminFilterNorth.OnGetAsync();
        Assert.Single(devAdminFilterNorth.Errors);
        Assert.Equal("251078C-XFER-01", devAdminFilterNorth.Errors[0].JpKey);
    }

    [Fact]
    public async Task MultiYard_QuarantineScopedToErrorYard_AndReleasesWithoutLeakingToShepNorth()
    {
        var dbName = $"MultiYard_Quarantine_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);

        // Seed existing clean Shep North material with same "Walkway" / "Quarantine" concept to ensure zero leakage
        db.Materials.Add(new MaterialItem
        {
            JobNumber = "251078",
            PoNumber = "0111",
            Description = "Shep North Existing Stock",
            BomId = "SN-ONLY-1",
            QuantityReceived = 10,
            BinLocation = "Quarantine",
            TransactionType = "Quarantine",
            Status = "Quarantine",
            YardName = "Shep North"
        });
        await db.SaveChangesAsync();

        // Create manual error as Shep South persona without passing yardName explicitly (should default to "Shep South")
        var shepSouthPage = new ErrorLogModel(db, service, new UserPersonaService("shep-south"));
        var createResult = await shepSouthPage.OnPostCreateManualErrorAsync(
            jpKey: "251078C0955",
            poNumber: "0955",
            jobNumber: "251078C",
            vendorName: "Apex Valves",
            packingSlipNumber: "PS-SS-955",
            inspectorName: null,
            errorType: "Failed Chem",
            errorDescription: "Spectrometer alloy check failed at Shep South",
            severity: "High",
            affectedLineNumber: 1,
            bomId: "VLV-SS-955",
            itemDescription: "4\" Gate Valve 300#",
            heatNumber: "HT-SS-955",
            ballInCourt: "Materials / QA Admin",
            quantityOrdered: 3,
            quantityDue: 3,
            quantityReceived: 3,
            isQcChecked: true,
            isSubmittedToScm: false);

        Assert.IsType<RedirectToPageResult>(createResult);

        var createdErr = await db.InspectionErrors.SingleAsync(e => e.JpKey == "251078C0955");
        Assert.Equal("Shep South", createdErr.YardName);
        Assert.True(createdErr.IsQuarantinedInInventory);
        Assert.NotNull(createdErr.QuarantineMaterialItemId);

        var ssQuarantineMat = await db.Materials.FindAsync(createdErr.QuarantineMaterialItemId.Value);
        Assert.NotNull(ssQuarantineMat);
        Assert.Equal("Shep South", ssQuarantineMat!.YardName);
        Assert.Equal("Quarantine", ssQuarantineMat.BinLocation);
        Assert.Equal("Quarantine", ssQuarantineMat.TransactionType);

        // Resolve as "Approved for Use" -> releases into Shep South ("Walkway"), leaving Shep North untouched
        await shepSouthPage.OnPostResolveErrorAsync(
            errorId: createdErr.Id,
            resolutionAction: "Approved for Use",
            resolutionNotes: "QA verified mill test report re-test",
            resolvedBy: null,
            markQcChecked: true,
            qcNotes: "Passed",
            markScmSubmitted: false,
            scmSubmittedAt: null,
            scmNotes: null,
            releaseBin: "Walkway");

        var releasedMat = await db.Materials.FindAsync(createdErr.QuarantineMaterialItemId.Value);
        Assert.NotNull(releasedMat);
        Assert.Equal("Rec", releasedMat!.TransactionType);
        Assert.Equal("Released from Quarantine", releasedMat.Status);
        Assert.Equal("Shep South", releasedMat.YardName);
        Assert.Equal("Walkway", releasedMat.BinLocation);

        // Verify Shep North material remained untouched
        var shepNorthMat = await db.Materials.SingleAsync(m => m.BomId == "SN-ONLY-1");
        Assert.Equal("Shep North", shepNorthMat.YardName);
        Assert.Equal("Quarantine", shepNorthMat.TransactionType);
        Assert.Equal("Quarantine", shepNorthMat.BinLocation);
    }

    [Fact]
    public async Task ReconcileErrors_CopiesMultiYardMetadataFromReceivingLogEntry()
    {
        var dbName = $"Reconcile_MultiYard_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);

        var entry = new ReceivingLogEntry
        {
            Id = 77,
            JpKey = "251078C-XFER-77",
            JobNumber = "251078C",
            PoNumber = "AO26.BOL077",
            VendorName = "Alstar Yard Transfer (Fulton)",
            PackingSlipNumber = "AO26.BOL077",
            ReceiverName = "Tasha Sterling",
            YardName = "Leduc",
            OriginYard = "Fulton",
            SourceBolId = 77,
            Status = "Approved - Pending QA",
            ArrivalDateTime = DateTime.Now
        };
        db.ReceivingLogs.Add(entry);

        db.InspectionLines.Add(new InspectionLineItem
        {
            Id = 770,
            ReceivingLogEntryId = 77,
            JpKey = "251078C-XFER-77",
            PoNumber = "AO26.BOL077",
            PoLineNumber = "1.00",
            ItemDescription = "6\" Elbow 90 LR",
            BomId = "ELB-600",
            QuantityOrdered = 4,
            QuantityDue = 4,
            QuantityReceivedThisShipment = 4,
            HeatNumber = "HT-FUL-77",
            HasError = true,
            Notes = "Bevel damage on transit"
        });
        await db.SaveChangesAsync();

        await service.ReconcileErrorsWithInspectionLinesAsync();

        var err = await db.InspectionErrors.SingleAsync(e => e.ReceivingLogEntryId == 77);
        Assert.Equal("Leduc", err.YardName);
        Assert.Equal("Fulton", err.OriginYard);
        Assert.Equal(77, err.SourceBolId);
        Assert.True(err.IsQuarantinedInInventory);

        var qMat = await db.Materials.SingleAsync(m => m.LinkedErrorId == err.Id);
        Assert.Equal("Leduc", qMat.YardName);
        Assert.Equal("Fulton", qMat.OriginYard);
        Assert.Equal("Quarantine", qMat.TransactionType);
    }

    [Fact]
    public async Task CarbonAudit_StrictYardMutationAuth_AllowsRouteButForbidsCrossYardQuarantineMutation()
    {
        var dbName = $"Audit_YardAuth_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);

        var interYardError = new InspectionError
        {
            JpKey = "251078C-XFER-99",
            PoNumber = "AO26.BOL099",
            VendorName = "Alstar Yard Transfer (Shep North)",
            PackingSlipNumber = "AO26.BOL099",
            ErrorType = "Damaged Goods",
            ErrorDescription = "Damage on arrival at Shep South",
            YardName = "Shep South",
            OriginYard = "Shep North",
            BallInCourt = "Materials / QA Admin",
            Status = "Open",
            IsResolved = false
        };
        db.InspectionErrors.Add(interYardError);
        await db.SaveChangesAsync();
        await service.SyncQuarantineInventoryAsync(interYardError);

        var shepNorthPage = new ErrorLogModel(db, service, new UserPersonaService("shep-north"));

        // 1. Shep North CAN view the Shep North -> Shep South error, but gets Forbid() trying to route or resolve Shep South's error
        await shepNorthPage.OnGetAsync();
        Assert.Single(shepNorthPage.Errors);

        var routeForbid = await shepNorthPage.OnPostRouteErrorAsync(interYardError.Id, "Project Manager", "Marcus Vance", "Non-owning origin yard routing blocked");
        Assert.IsType<ForbidResult>(routeForbid);
        Assert.Equal("Materials / QA Admin", (await db.InspectionErrors.FindAsync(interYardError.Id))!.BallInCourt);

        // Owning yard Admin (shep-south) CAN route the error
        var shepSouthPage = new ErrorLogModel(db, service, new UserPersonaService("shep-south"));
        var routeAllowed = await shepSouthPage.OnPostRouteErrorAsync(interYardError.Id, "Project Manager", "Elena Rostova", "Receiving yard routing to PM");
        Assert.IsType<RedirectToPageResult>(routeAllowed);
        Assert.Equal("Project Manager", (await db.InspectionErrors.FindAsync(interYardError.Id))!.BallInCourt);

        // 2. Shep North gets Forbid() trying to resolve/release Shep South's quarantine
        var resolveForbid = await shepNorthPage.OnPostResolveErrorAsync(
            interYardError.Id, "Approved for Use", "Unauthorized release", "Marcus Vance",
            true, null, false, null, null, "Walkway");
        Assert.IsType<ForbidResult>(resolveForbid);

        // 3. Shep North gets Forbid() trying to create a manual error targeting Leduc (even if claiming OriginYard = Shep North)
        var manualForbid = await shepNorthPage.OnPostCreateManualErrorAsync(
            "251078C0999", "0999", "251078C", "Vendor", "PS-999", "Marcus Vance",
            "Failed Chem", "Cross-yard injection attempt", "High", 1, "BOM-1",
            "Valve", "HT-999", "Materials / QA Admin", 1, 1, 1, false, false,
            yardName: "Leduc", originYard: "Shep North");
        Assert.IsType<ForbidResult>(manualForbid);
        Assert.False(await db.InspectionErrors.AnyAsync(e => e.JpKey == "251078C0999"));
    }

    [Fact]
    public async Task CarbonAudit_PureQuantityShortage_WithReceivedGoodUnits_DoesNotCreateQuarantine()
    {
        var dbName = $"Audit_ShortageNoQuar_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);
        var pageModel = new ErrorLogModel(db, service, new UserPersonaService("shep-north"));

        await pageModel.OnPostCreateManualErrorAsync(
            jpKey: "251078C0501",
            poNumber: "0501",
            jobNumber: "251078C",
            vendorName: "Comco Pipe",
            packingSlipNumber: "PS-501",
            inspectorName: "Marcus Vance",
            errorType: "Quantity Shortage",
            errorDescription: "Ordered 100, received 80 good units (20 short)",
            severity: "High",
            affectedLineNumber: 1,
            bomId: "STUD-501",
            itemDescription: "3/4\" Stud Bolts",
            heatNumber: "HT-501",
            ballInCourt: "Materials / QA Admin",
            quantityOrdered: 100,
            quantityDue: 100,
            quantityReceived: 80,
            isQcChecked: true,
            isSubmittedToScm: false);

        var err = await db.InspectionErrors.SingleAsync(e => e.JpKey == "251078C0501");
        Assert.False(err.IsQuarantinedInInventory);
        Assert.Null(err.QuarantineMaterialItemId);
        Assert.Empty(await db.Materials.Where(m => m.TransactionType == "Quarantine").ToListAsync());
    }

    [Fact]
    public async Task CarbonAudit_UnapprovedReceivingInspection_DoesNotPrematurelyQuarantine_AndClearsOrphans()
    {
        var dbName = $"Audit_UnapprovedNoQuar_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);

        var entry = new ReceivingLogEntry
        {
            Id = 55,
            JpKey = "251078C0555",
            JobNumber = "251078C",
            PoNumber = "0555",
            VendorName = "Westlund",
            PackingSlipNumber = "PS-555",
            ReceiverName = "Marcus Vance",
            YardName = "Shep North",
            Status = "Inspecting" // Still unapproved!
        };
        db.ReceivingLogs.Add(entry);

        var line = new InspectionLineItem
        {
            Id = 550,
            ReceivingLogEntryId = 55,
            JpKey = "251078C0555",
            PoNumber = "0555",
            PoLineNumber = "1.00",
            ItemDescription = "2\" Ball Valve",
            BomId = "VLV-555",
            QuantityOrdered = 4,
            QuantityDue = 4,
            QuantityReceivedThisShipment = 4,
            HeatNumber = "HT-555",
            HasError = true,
            Notes = "Missing MTR"
        };
        db.InspectionLines.Add(line);
        await db.SaveChangesAsync();

        // 1. While Inspecting (unapproved), Reconcile creates the InspectionError but NOT a Quarantine MaterialItem
        await service.ReconcileErrorsWithInspectionLinesAsync();
        var err = await db.InspectionErrors.SingleAsync(e => e.ReceivingLogEntryId == 55);
        Assert.False(err.IsQuarantinedInInventory);
        Assert.Null(err.QuarantineMaterialItemId);
        Assert.Empty(await db.Materials.ToListAsync());

        // 2. Once Approved, Reconcile materializes the Quarantine MaterialItem
        entry.Status = "Approved - Pending QA";
        await db.SaveChangesAsync();
        await service.ReconcileErrorsWithInspectionLinesAsync();

        err = await db.InspectionErrors.SingleAsync(e => e.ReceivingLogEntryId == 55);
        Assert.True(err.IsQuarantinedInInventory);
        Assert.Single(await db.Materials.Where(m => m.LinkedErrorId == err.Id && m.TransactionType == "Quarantine").ToListAsync());

        // 3. Clearing HasError removes BOTH the obsolete error AND its linked Quarantine MaterialItem
        line.HasError = false;
        await db.SaveChangesAsync();
        await service.ReconcileErrorsWithInspectionLinesAsync();

        Assert.Empty(await db.InspectionErrors.Where(e => e.ReceivingLogEntryId == 55).ToListAsync());
        Assert.Empty(await db.Materials.Where(m => m.TransactionType == "Quarantine").ToListAsync());
    }

    [Fact]
    public async Task CarbonAudit_AcceptedAsIsReleasesToRec_AndTerminalRmaRetiresQuarantineToTransferOut()
    {
        var dbName = $"Audit_Dispositions_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);
        var pageModel = new ErrorLogModel(db, service, new UserPersonaService("shep-north"));

        var acceptAsIsErr = new InspectionError
        {
            JpKey = "251078C0601",
            PoNumber = "0601",
            VendorName = "Vendor A",
            PackingSlipNumber = "PS-601",
            ErrorType = "Spec / Quality Issue",
            ErrorDescription = "Minor surface scratch",
            YardName = "Shep North",
            BomId = "FLG-601",
            ItemDescription = "Flange 601",
            QuantityReceived = 2
        };
        var rmaErr = new InspectionError
        {
            JpKey = "251078C0602",
            PoNumber = "0602",
            VendorName = "Vendor B",
            PackingSlipNumber = "PS-602",
            ErrorType = "Failed Chem",
            ErrorDescription = "Failed chemistry test",
            YardName = "Shep North",
            BomId = "FLG-602",
            ItemDescription = "Flange 602",
            QuantityReceived = 3
        };
        db.InspectionErrors.AddRange(acceptAsIsErr, rmaErr);
        await db.SaveChangesAsync();

        await service.SyncQuarantineInventoryAsync(acceptAsIsErr);
        await service.SyncQuarantineInventoryAsync(rmaErr);
        Assert.Equal(2, await db.Materials.CountAsync(m => m.TransactionType == "Quarantine"));

        // 1. Resolve with "Accepted As-Is (Minor Discrepancy)" -> releases to canonical "1W Pad"
        await pageModel.OnPostResolveErrorAsync(
            acceptAsIsErr.Id, "Accepted As-Is (Minor Discrepancy)", "Minor cosmetic", "Aaron Victoria",
            true, null, false, null, null, "1W Pad");

        var mat1 = await db.Materials.SingleAsync(m => m.LinkedErrorId == acceptAsIsErr.Id);
        Assert.Equal("Rec", mat1.TransactionType);
        Assert.Equal("Released from Quarantine", mat1.Status);
        Assert.Equal("1W Pad", mat1.BinLocation);
        Assert.False((await db.InspectionErrors.FindAsync(acceptAsIsErr.Id))!.IsQuarantinedInInventory);

        // 2. Resolve with "Return to Vendor (RMA)" -> retires Quarantine to Transfer Out
        await pageModel.OnPostResolveErrorAsync(
            rmaErr.Id, "Return to Vendor (RMA)", "RMA #9910 issued", "Aaron Victoria",
            true, null, true, DateTime.Now, "RMA", null);

        var mat2 = await db.Materials.SingleAsync(m => m.LinkedErrorId == rmaErr.Id);
        Assert.Equal("Transfer Out", mat2.TransactionType);
        Assert.Equal("Return to Vendor (RMA)", mat2.Status);
        Assert.False((await db.InspectionErrors.FindAsync(rmaErr.Id))!.IsQuarantinedInInventory);

        // Zero active Quarantine rows remain
        Assert.Equal(0, await db.Materials.CountAsync(m => m.TransactionType == "Quarantine"));
    }

    [Fact]
    public async Task CarbonAudit_ReopenAfterReleasedStockWasKitted_DoesNotDriveAvailableOnHandNegative()
    {
        var dbName = $"Audit_ReopenConsumed_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);
        var pageModel = new ErrorLogModel(db, service, new UserPersonaService("shep-north"));

        var error = new InspectionError
        {
            JpKey = "251078C0701",
            PoNumber = "0701",
            VendorName = "Comco",
            PackingSlipNumber = "PS-701",
            ErrorType = "Missing MTR / Paperwork",
            ErrorDescription = "Missing MTR",
            YardName = "Shep North",
            BomId = "VLV-701",
            ItemDescription = "2\" Valve",
            QuantityReceived = 5
        };
        db.InspectionErrors.Add(error);
        await db.SaveChangesAsync();

        await service.SyncQuarantineInventoryAsync(error);
        await pageModel.OnPostResolveErrorAsync(
            error.Id, "Approved for Use", "MTR received", "Marcus Vance",
            true, null, false, null, null, "Walkway");

        // Simulate 3 EA kitted/issued from the released 5 EA (leaving 2 EA AvailableOnHand)
        db.Materials.Add(new MaterialItem
        {
            JobNumber = "251078",
            PoNumber = "0701",
            BomId = "VLV-701",
            Description = "2\" Valve",
            YardName = "Shep North",
            TransactionType = "Kitted // Issued",
            QuantityReceived = 3,
            BinLocation = "Walkway"
        });
        await db.SaveChangesAsync();

        // Reopen the error: since AvailableOnHand (2) < linkedQty (5), must NOT flip Rec back to Quarantine
        await pageModel.OnPostReopenErrorAsync(error.Id, "Audit flagged missing heat cert page 2");

        var reopened = await db.InspectionErrors.FindAsync(error.Id);
        Assert.NotNull(reopened);
        Assert.False(reopened!.IsResolved);
        Assert.False(reopened.IsQuarantinedInInventory);
        Assert.Contains("cannot re-quarantine", reopened.ResolutionNotes, StringComparison.OrdinalIgnoreCase);

        var releasedMat = await db.Materials.FindAsync(reopened.QuarantineMaterialItemId!.Value);
        Assert.Equal("Rec", releasedMat!.TransactionType); // Remains Rec so AvailableOnHand stays +2 (not -3)
    }

    [Fact]
    public async Task ClientJobScope_FiltersErrorsAndKpis_AtClientAndJobLevels()
    {
        var dbName = $"ClientJobScope_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);

        db.InspectionErrors.AddRange(
            new InspectionError
            {
                JpKey = "251078C0101",
                JobNumber = "251078C", // CNRL job 1
                PoNumber = "0101",
                VendorName = "Comco Pipe",
                PackingSlipNumber = "PS-101",
                ErrorType = "Failed Chem",
                ErrorDescription = "CNRL 251078C error",
                YardName = "Shep North",
                BallInCourt = "Materials / QA Admin",
                Status = "Open",
                IsResolved = false
            },
            new InspectionError
            {
                JpKey = "251082C0202",
                JobNumber = "251082", // CNRL job 2 (without trailing 'C' to verify NormalizeJobBase)
                PoNumber = "0202",
                VendorName = "Westlund",
                PackingSlipNumber = "PS-202",
                ErrorType = "Damaged Goods",
                ErrorDescription = "CNRL 251082 error",
                YardName = "Shep North",
                BallInCourt = "Project Manager",
                Status = "Open",
                IsResolved = false
            },
            new InspectionError
            {
                JpKey = "261073C0303",
                JobNumber = "261073C", // Cenovus job
                PoNumber = "0303",
                VendorName = "MRC Global",
                PackingSlipNumber = "PS-303",
                ErrorType = "Missing MTR / Paperwork",
                ErrorDescription = "Cenovus 261073C error",
                YardName = "Shep North",
                BallInCourt = "Vendor",
                Status = "Resolved",
                IsResolved = true
            }
        );
        await db.SaveChangesAsync();

        // 1. All Clients / All Jobs -> all 3 errors visible
        var globalPage = new ErrorLogModel(db, service, new UserPersonaService("dev-admin", true, activeClient: null, activeJob: null));
        await globalPage.OnGetAsync();
        Assert.Equal(3, globalPage.TotalErrorsCount);
        Assert.Equal(3, globalPage.Errors.Count);

        // 2. Client-level filter: CNRL (all CNRL jobs) -> 2 errors (251078C + 251082), KPIs scoped to 2
        var cnrlClientPage = new ErrorLogModel(db, service, new UserPersonaService("dev-admin", true, activeClient: "CNRL", activeJob: null));
        await cnrlClientPage.OnGetAsync();
        Assert.Equal("CNRL", cnrlClientPage.ActiveClient);
        Assert.Null(cnrlClientPage.ActiveJob);
        Assert.Equal(2, cnrlClientPage.TotalErrorsCount);
        Assert.Equal(2, cnrlClientPage.OpenErrorsCount);
        Assert.Equal(0, cnrlClientPage.ResolvedErrorsCount);
        Assert.Equal(1, cnrlClientPage.BicQaCount);
        Assert.Equal(1, cnrlClientPage.BicPmCount);
        Assert.Equal(2, cnrlClientPage.Errors.Count);
        Assert.All(cnrlClientPage.Errors, e => Assert.NotEqual("261073C0303", e.JpKey));

        // 3. Job-level filter: CNRL -> 251078C (normalized to 251078) -> only 1 error
        var cnrlJobPage = new ErrorLogModel(db, service, new UserPersonaService("dev-admin", true, activeClient: "CNRL", activeJob: "251078C"));
        await cnrlJobPage.OnGetAsync();
        Assert.Equal("CNRL", cnrlJobPage.ActiveClient);
        Assert.Equal("251078", cnrlJobPage.ActiveJob);
        Assert.Equal(1, cnrlJobPage.TotalErrorsCount);
        Assert.Single(cnrlJobPage.Errors);
        Assert.Equal("251078C0101", cnrlJobPage.Errors[0].JpKey);

        // 4. Client-level filter: Cenovus -> only 261073C0303
        var cenovusPage = new ErrorLogModel(db, service, new UserPersonaService("dev-admin", true, activeClient: "Cenovus", activeJob: null));
        await cenovusPage.OnGetAsync();
        Assert.Equal(1, cenovusPage.TotalErrorsCount);
        Assert.Equal(1, cenovusPage.ResolvedErrorsCount);
        Assert.Single(cenovusPage.Errors);
        Assert.Equal("261073C0303", cenovusPage.Errors[0].JpKey);
    }

    [Fact]
    public async Task ColumnHeaderSorting_TogglesAscAndDescAcrossColumns()
    {
        var dbName = $"ColumnSort_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);

        db.InspectionErrors.AddRange(
            new InspectionError
            {
                JpKey = "251078C0300",
                JobNumber = "251078C",
                PoNumber = "0300",
                VendorName = "Zeta Valves",
                PackingSlipNumber = "PS-B",
                ItemDescription = "Gate Valve",
                ErrorType = "Spec / Quality Issue",
                ErrorDescription = "Err C",
                BallInCourt = "Vendor",
                Status = "Open",
                IsResolved = false,
                IsQcChecked = false,
                CreatedAt = new DateTime(2026, 10, 1)
            },
            new InspectionError
            {
                JpKey = "251078C0100",
                JobNumber = "251078C",
                PoNumber = "0100",
                VendorName = "Alpha Pipe",
                PackingSlipNumber = "PS-A",
                ItemDescription = "Elbow 90",
                ErrorType = "Damaged Goods",
                ErrorDescription = "Err A",
                BallInCourt = "Client",
                Status = "Resolved",
                IsResolved = true,
                IsQcChecked = true,
                CreatedAt = new DateTime(2026, 10, 3)
            },
            new InspectionError
            {
                JpKey = "251078C0200",
                JobNumber = "251078C",
                PoNumber = "0200",
                VendorName = "Midwest Supply",
                PackingSlipNumber = "PS-C",
                ItemDescription = "Bolts",
                ErrorType = "Failed Chem",
                ErrorDescription = "Err B",
                BallInCourt = "Materials / QA Admin",
                Status = "In Review",
                IsResolved = false,
                IsQcChecked = true,
                CreatedAt = new DateTime(2026, 10, 2)
            }
        );
        await db.SaveChangesAsync();

        // 1. Sort by JpKey ASC
        var jpkeyAsc = new ErrorLogModel(db, service, new UserPersonaService("dev-admin")) { SortBy = "jpkey", SortDir = "asc" };
        await jpkeyAsc.OnGetAsync();
        Assert.Equal(new[] { "251078C0100", "251078C0200", "251078C0300" }, jpkeyAsc.Errors.Select(e => e.JpKey).ToArray());
        Assert.Equal("desc", jpkeyAsc.NextSortDir("jpkey"));
        Assert.Equal("▲", jpkeyAsc.SortIndicator("jpkey"));
        Assert.Equal("asc", jpkeyAsc.NextSortDir("vendor"));
        Assert.Equal("", jpkeyAsc.SortIndicator("vendor"));

        // 2. Sort by JpKey DESC
        var jpkeyDesc = new ErrorLogModel(db, service, new UserPersonaService("dev-admin")) { SortBy = "jpkey", SortDir = "desc" };
        await jpkeyDesc.OnGetAsync();
        Assert.Equal(new[] { "251078C0300", "251078C0200", "251078C0100" }, jpkeyDesc.Errors.Select(e => e.JpKey).ToArray());
        Assert.Equal("asc", jpkeyDesc.NextSortDir("jpkey"));
        Assert.Equal("▼", jpkeyDesc.SortIndicator("jpkey"));

        // 3. Sort by Vendor ASC & DESC
        var vendorAsc = new ErrorLogModel(db, service, new UserPersonaService("dev-admin")) { SortBy = "vendor", SortDir = "asc" };
        await vendorAsc.OnGetAsync();
        Assert.Equal(new[] { "Alpha Pipe", "Midwest Supply", "Zeta Valves" }, vendorAsc.Errors.Select(e => e.VendorName).ToArray());

        var vendorDesc = new ErrorLogModel(db, service, new UserPersonaService("dev-admin")) { SortBy = "vendor", SortDir = "desc" };
        await vendorDesc.OnGetAsync();
        Assert.Equal(new[] { "Zeta Valves", "Midwest Supply", "Alpha Pipe" }, vendorDesc.Errors.Select(e => e.VendorName).ToArray());

        // 4. Sort by Status ASC (Open -> In Review -> Resolved) & DESC (Resolved -> In Review -> Open)
        var statusAsc = new ErrorLogModel(db, service, new UserPersonaService("dev-admin")) { SortBy = "status", SortDir = "asc" };
        await statusAsc.OnGetAsync();
        Assert.Equal(new[] { "Open", "In Review", "Resolved" }, statusAsc.Errors.Select(e => e.Status).ToArray());

        var statusDesc = new ErrorLogModel(db, service, new UserPersonaService("dev-admin")) { SortBy = "status", SortDir = "desc" };
        await statusDesc.OnGetAsync();
        Assert.Equal(new[] { "Resolved", "In Review", "Open" }, statusDesc.Errors.Select(e => e.Status).ToArray());
    }

    [Fact]
    public async Task MockDataSeeder_CoversAllNonBaselineJobs_AllYards_AllBallInCourtStages_AndLinksQuarantine()
    {
        var dbName = $"Seeder_Coverage_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var now = new DateTime(2026, 11, 29, 10, 0, 0);

        var rec251078 = new ReceivingLogEntry
        {
            JpKey = "251078C0435",
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Baseline Vendor",
            PackingSlipNumber = "PS-BASE",
            YardName = "Shep North",
            Status = "In Inspection",
            Notes = "Baseline error should not be duplicated by seeder"
        };
        var recConoco = new ReceivingLogEntry
        {
            JpKey = "261037C5100",
            JobNumber = "261037C",
            PoNumber = "5100",
            VendorName = "Comco Pipe and Supply Company",
            PackingSlipNumber = "PS-CONOCO-5100",
            LoadType = "Flanges & Fittings",
            YardName = "Shep North",
            Status = "Pending Admin Approval",
            InspectionNotes = "Failed chem check on flange heat"
        };
        var recEnbridge = new ReceivingLogEntry
        {
            JpKey = "261030C5101",
            JobNumber = "261030C",
            PoNumber = "5101",
            VendorName = "Master Flo Valve",
            PackingSlipNumber = "PS-ENB-5101",
            LoadType = "Valves",
            YardName = "Shep South",
            Status = "In Inspection",
            Notes = "Physical valve body damage reported"
        };
        db.ReceivingLogs.AddRange(rec251078, recConoco, recEnbridge);

        var qConoco = new MaterialItem
        {
            JobNumber = "261037C",
            PoNumber = "5100",
            FormNumber = "PS-CONOCO-5100",
            BomId = "FLG2-1RFWNST350",
            Description = "2\" 150# RF Weld Neck Flange",
            HeatNumber = "HT-261037C-01-Q",
            YardName = "Shep North",
            BinLocation = "Quarantine",
            TransactionType = "Quarantine",
            Status = "Quarantine",
            QuantityReceived = 4m
        };
        var qEnbridge = new MaterialItem
        {
            JobNumber = "261030C",
            PoNumber = "5101",
            FormNumber = "PS-ENB-5101",
            BomId = "VLV3-600BALL-WCB-J01",
            Description = "3\" 600# Ball Valve",
            HeatNumber = "HT-261030C-02-Q",
            YardName = "Shep South",
            BinLocation = "Quarantine",
            TransactionType = "Quarantine",
            Status = "Quarantine",
            QuantityReceived = 2m
        };
        var qLeducXfer = new MaterialItem
        {
            JobNumber = "251048C",
            PoNumber = "251048CQ103",
            FormNumber = "PS-ALG-Q103",
            BomId = "TEE6-STDWPHY52-J09",
            Description = "6\" STD Seamless Tee WPHY-52",
            HeatNumber = "HT-251048C-10-Q1",
            YardName = "Leduc",
            OriginYard = "Shep South",
            BinLocation = "Quarantine",
            TransactionType = "Quarantine",
            Status = "Quarantine",
            QuantityReceived = 2m
        };
        db.Materials.AddRange(qConoco, qEnbridge, qLeducXfer);
        await db.SaveChangesAsync();

        var seededErrors = ErrorLogMockDataSeeder.BuildActiveJobsMockErrors(
            await db.ReceivingLogs.ToListAsync(),
            await db.Materials.ToListAsync(),
            now);

        Assert.NotEmpty(seededErrors);

        // 1. Must NOT duplicate baseline 251078 errors
        Assert.DoesNotContain(seededErrors, e => string.Equals(e.JobNumber, "251078", StringComparison.OrdinalIgnoreCase) || string.Equals(e.JobNumber, "251078C", StringComparison.OrdinalIgnoreCase));

        // 2. Every other ActiveJobsCatalog job is represented
        var expectedNonBaselineJobs = ActiveJobsCatalog.Jobs
            .Where(j => !string.Equals(j.JobNumber, "251078", StringComparison.OrdinalIgnoreCase))
            .Select(j => j.JobNumber)
            .ToList();
        foreach (var jobNum in expectedNonBaselineJobs)
        {
            Assert.Contains(seededErrors, e => string.Equals(e.JobNumber, jobNum, StringComparison.OrdinalIgnoreCase));
        }

        // 3. Dynamically linked to ReceivingLogEntry + Quarantine MaterialItem + Line 2 fallback
        var conocoErr = seededErrors.Single(e => e.JpKey == "261037C5100");
        Assert.Equal(recConoco.Id, conocoErr.ReceivingLogEntryId);
        Assert.Equal(2, conocoErr.AffectedLineNumber);
        Assert.True(conocoErr.IsQuarantinedInInventory);
        Assert.Equal(qConoco.Id, conocoErr.QuarantineMaterialItemId);
        Assert.Equal("HT-261037C-01-Q", conocoErr.HeatNumber);

        // 4. All 6 BallInCourt stages represented with valid RoutingHistoryJson
        foreach (var stage in new[] { "Recognized", "Materials / QA Admin", "Project Manager", "Vendor", "Client", "Resolved" })
        {
            Assert.Contains(seededErrors, e => string.Equals(e.BallInCourt, stage, StringComparison.OrdinalIgnoreCase));
        }
        Assert.All(seededErrors, e => Assert.False(string.IsNullOrWhiteSpace(e.RoutingHistoryJson)));

        // 5. All 4 yards represented, landed inter-yard transfers present, and ZERO premature errors on unlanded BOL101..BOL104
        foreach (var yard in UserPersonaService.AllYards)
        {
            Assert.Contains(seededErrors, e => string.Equals(e.YardName, yard, StringComparison.OrdinalIgnoreCase));
        }
        var interYardErrors = seededErrors.Where(e => !string.IsNullOrWhiteSpace(e.OriginYard) && e.OriginYard != e.YardName && !e.IsResolved).ToList();
        Assert.Contains(interYardErrors, e => e.OriginYard == "Fulton" && e.YardName == "Shep North"); // Landed BOL105
        Assert.Contains(interYardErrors, e => e.OriginYard == "Shep South" && e.YardName == "Leduc"); // Landed PS-ALG-Q103
        Assert.DoesNotContain(seededErrors, e => e.PoNumber.EndsWith(".BOL101") || e.PoNumber.EndsWith(".BOL102") || e.PoNumber.EndsWith(".BOL103") || e.PoNumber.EndsWith(".BOL104"));
    }

    [Fact]
    public async Task ActiveJobsCatalog_MultiClientAndJobFiltering_AcrossAllSevenClients()
    {
        var dbName = $"ActiveJobs_ClientFilter_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);

        var mockErrors = ErrorLogMockDataSeeder.BuildActiveJobsMockErrors(
            Array.Empty<ReceivingLogEntry>(),
            Array.Empty<MaterialItem>(),
            new DateTime(2026, 11, 29, 10, 0, 0));
        db.InspectionErrors.AddRange(mockErrors);
        await db.SaveChangesAsync();

        foreach (var client in new[] { "CONOCO", "Enbridge", "Cenovus", "AltaGas", "AOC", "Suncor" })
        {
            var clientJobs = ActiveJobsCatalog.GetJobsForClient(client)
                .Select(j => j.JobNumber)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var clientPage = new ErrorLogModel(db, service, new UserPersonaService("dev-admin", true, activeClient: client, activeJob: null));
            await clientPage.OnGetAsync();

            Assert.NotEmpty(clientPage.Errors);
            Assert.Equal(clientPage.TotalErrorsCount, clientPage.Errors.Count);
            Assert.All(clientPage.Errors, e => Assert.Contains(e.JobNumber!, clientJobs));

            // Also verify job-level drilldown for the first job of this client
            var firstJob = clientJobs.First();
            var jobPage = new ErrorLogModel(db, service, new UserPersonaService("dev-admin", true, activeClient: client, activeJob: firstJob));
            await jobPage.OnGetAsync();
            Assert.NotEmpty(jobPage.Errors);
            Assert.All(jobPage.Errors, e => Assert.Equal(firstJob, e.JobNumber, StringComparer.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task ActiveJobsCatalog_BiDirectionalInterYardRouting_AndQuarantineReleaseVsTransferOut()
    {
        var dbName = $"ActiveJobs_InterYard_And_Disposal_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);

        var now = new DateTime(2026, 11, 29, 10, 0, 0);
        var qLeduc = new MaterialItem
        {
            JobNumber = "251048C",
            PoNumber = "251048CQ103",
            FormNumber = "PS-ALG-Q103",
            BomId = "TEE6-STDWPHY52-J09",
            Description = "6\" STD Seamless Tee WPHY-52",
            HeatNumber = "HT-251048C-10-Q1",
            YardName = "Leduc",
            OriginYard = "Shep South",
            BinLocation = "Quarantine",
            TransactionType = "Quarantine",
            Status = "Quarantine",
            QuantityReceived = 2m
        };
        var qFulton = new MaterialItem
        {
            JobNumber = "261072C",
            PoNumber = "261072CQ104",
            FormNumber = "PS-CEN-Q104",
            BomId = "ELB3-90LRSTD-Y52-J15",
            Description = "3\" 90 Deg LR Elbow STD WPHY-52",
            HeatNumber = "HT-261072C-16-Q1",
            YardName = "Fulton",
            BinLocation = "Quarantine",
            TransactionType = "Quarantine",
            Status = "Quarantine",
            QuantityReceived = 1m
        };
        db.Materials.AddRange(qLeduc, qFulton);
        await db.SaveChangesAsync();

        var seeded = ErrorLogMockDataSeeder.BuildActiveJobsMockErrors(
            Array.Empty<ReceivingLogEntry>(),
            await db.Materials.ToListAsync(),
            now);
        db.InspectionErrors.AddRange(seeded);
        await db.SaveChangesAsync();

        // 1. Shep South (OriginYard) -> Leduc (YardName) AltaGas 251048 landed inter-yard quarantine error
        var algXfer = await db.InspectionErrors.SingleAsync(e =>
            e.JobNumber == "251048" && e.OriginYard == "Shep South" && e.YardName == "Leduc");

        // Shep South (non-owning origin yard) sees it, but gets Forbid() trying to route or resolve Leduc's quarantine
        var shepSouthPage = new ErrorLogModel(db, service, new UserPersonaService("shep-south"));
        await shepSouthPage.OnGetAsync();
        Assert.Contains(shepSouthPage.Errors, e => e.Id == algXfer.Id);

        var forbidRoute = await shepSouthPage.OnPostRouteErrorAsync(algXfer.Id, "Client", "Elena Rostova", "Non-owning origin yard attempt");
        Assert.IsType<ForbidResult>(forbidRoute);

        var forbidResolve = await shepSouthPage.OnPostResolveErrorAsync(
            algXfer.Id, "Approved for Use", "Unauthorized", "Elena Rostova", true, null, false, null, null, "Walkway");
        Assert.IsType<ForbidResult>(forbidResolve);

        // Leduc (owning receiving yard Admin) CAN route externally and resolve as "Approved for Use" -> releases Quarantine back to Rec inside Leduc
        var leducPage = new ErrorLogModel(db, service, new UserPersonaService("leduc"));
        var routeRes = await leducPage.OnPostRouteErrorAsync(algXfer.Id, "Client", "Tasha Sterling", "Escalating AltaGas inter-yard damage to Client");
        Assert.IsType<RedirectToPageResult>(routeRes);
        Assert.Equal("Client", (await db.InspectionErrors.FindAsync(algXfer.Id))!.BallInCourt);

        await leducPage.OnPostResolveErrorAsync(
            algXfer.Id, "Approved for Use", "AltaGas client approved re-machined threads", "Tasha Sterling",
            true, "QA released", false, null, null, "Warehouse Bin", "B2");

        var leducReleased = await db.Materials.FindAsync(qLeduc.Id);
        Assert.NotNull(leducReleased);
        Assert.Equal("Rec", leducReleased!.TransactionType);
        Assert.Equal("Released from Quarantine", leducReleased.Status);
        Assert.Equal("Leduc", leducReleased.YardName);
        Assert.Equal("Warehouse Bin: B2", leducReleased.BinLocation);

        // 2. Fulton Cenovus 261072 quarantine error disposed via RMA -> Transfer Out
        var cenovusErr = await db.InspectionErrors.SingleAsync(e =>
            e.JobNumber == "261072" && e.QuarantineMaterialItemId == qFulton.Id);
        var fultonPage = new ErrorLogModel(db, service, new UserPersonaService("fulton"));

        await fultonPage.OnPostResolveErrorAsync(
            cenovusErr.Id, "Return to Vendor (RMA)", "RMA #CNV-4410", "Devon Brooks",
            true, null, true, now, "SCM RMA", null);

        var fultonRetired = await db.Materials.FindAsync(qFulton.Id);
        Assert.NotNull(fultonRetired);
        Assert.Equal("Transfer Out", fultonRetired!.TransactionType);
        Assert.Equal("Return to Vendor (RMA)", fultonRetired.Status);
        Assert.False((await db.InspectionErrors.FindAsync(cenovusErr.Id))!.IsQuarantinedInInventory);
    }

    [Fact]
    public async Task CarbonAudit_FirstGetErrorLog_WithReceivingAndInventorySeeders_CreatesZeroDuplicateErrors_AndClaimsAllQuarantines()
    {
        var dbName = $"Audit_NoDupes_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);
        var now = new DateTime(2026, 11, 29, 10, 0, 0);

        // 1. Seed BOLs + Inventory (including all 4 Quarantine showcases) + Receiving bundles
        var bols = ShippingMockDataSeeder.BuildActiveJobsMockBols(now);
        db.BillsOfLading.AddRange(bols);
        await db.SaveChangesAsync();

        var materials = InventoryMockDataSeeder.BuildActiveJobsMockMaterials(bols, now);
        db.Materials.AddRange(materials);
        await db.SaveChangesAsync();

        var recBundles = ReceivingMockDataSeeder.BuildActiveJobsMockReceiving(now);
        db.ReceivingLogs.AddRange(recBundles.Select(b => b.Entry));
        await db.SaveChangesAsync();

        foreach (var b in recBundles)
        {
            foreach (var l in b.Lines)
            {
                l.Id = 0;
                l.ReceivingLogEntryId = b.Entry.Id;
            }
            db.InspectionLines.AddRange(b.Lines);
        }
        await db.SaveChangesAsync();

        // 2. Seed ErrorLogMockDataSeeder (excluding baseline 251078 lines which DbInitializer handles separately)
        var nonBaselineEntries = await db.ReceivingLogs.Where(r => r.JobNumber != "251078" && r.JobNumber != "251078C").ToListAsync();
        var quarantineMats = await db.Materials.Where(m => m.TransactionType == "Quarantine").ToListAsync();

        var seededErrors = ErrorLogMockDataSeeder.BuildActiveJobsMockErrors(nonBaselineEntries, quarantineMats, now);
        db.InspectionErrors.AddRange(seededErrors);
        await db.SaveChangesAsync();

        // Remove 251078 HasError line so OnGetAsync reconcile tests only the non-baseline ReceivingMockDataSeeder entries
        var baselineLines = await db.InspectionLines.Where(l => l.JpKey.StartsWith("251078")).ToListAsync();
        db.InspectionLines.RemoveRange(baselineLines);
        await db.SaveChangesAsync();

        int countBeforeGet = await db.InspectionErrors.CountAsync();

        // 3. First GET /ErrorLog runs ReconcileErrorsWithInspectionLinesAsync
        var page = new ErrorLogModel(db, service, new UserPersonaService("dev-admin"));
        await page.OnGetAsync();

        int countAfterGet = await db.InspectionErrors.CountAsync();
        Assert.Equal(countBeforeGet, countAfterGet);

        // 4. Verify ALL seeded Quarantine MaterialItem rows are claimed by an InspectionError
        var linkedQuarantineIds = await db.InspectionErrors
            .Where(e => e.QuarantineMaterialItemId.HasValue)
            .Select(e => e.QuarantineMaterialItemId!.Value)
            .ToListAsync();
        foreach (var q in quarantineMats)
        {
            Assert.Contains(q.Id, linkedQuarantineIds);
        }
    }

    [Fact]
    public async Task CarbonAudit_ReopenJobA_DoesNotBorrowAvailableStockFromJobB_SharingSameBomAndYard()
    {
        var dbName = $"Audit_JobScopedAvailable_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);
        var page = new ErrorLogModel(db, service, new UserPersonaService("shep-north"));

        // Seed Job B (261037C) with 50 EA plenty of stock for the exact same BomId in Shep North
        db.Materials.Add(new MaterialItem
        {
            JobNumber = "261037C",
            PoNumber = "5100",
            BomId = "SHARED-FLG-100",
            Description = "2\" 150# RF Flange",
            YardName = "Shep North",
            TransactionType = "Rec",
            QuantityReceived = 50m,
            BinLocation = "1A11"
        });

        // Seed Job A (251078C) error with 5 EA quarantined -> resolved -> then 3 EA kitted (leaving only 2 EA on Job A!)
        var jobAError = new InspectionError
        {
            JpKey = "251078C0801",
            JobNumber = "251078C",
            PoNumber = "0801",
            VendorName = "Comco",
            PackingSlipNumber = "PS-801",
            ErrorType = "Missing MTR / Paperwork",
            ErrorDescription = "Missing MTR",
            YardName = "Shep North",
            BomId = "SHARED-FLG-100",
            ItemDescription = "2\" 150# RF Flange",
            QuantityReceived = 5m
        };
        db.InspectionErrors.Add(jobAError);
        await db.SaveChangesAsync();

        await service.SyncQuarantineInventoryAsync(jobAError);
        await page.OnPostResolveErrorAsync(
            jobAError.Id, "Approved for Use", "MTR received", "Marcus Vance",
            true, null, false, null, null, "Walkway");

        db.Materials.Add(new MaterialItem
        {
            JobNumber = "251078C",
            PoNumber = "0801",
            BomId = "SHARED-FLG-100",
            Description = "2\" 150# RF Flange",
            YardName = "Shep North",
            TransactionType = "Kitted // Issued",
            QuantityReceived = 3m,
            BinLocation = "Walkway"
        });
        await db.SaveChangesAsync();

        // Reopen Job A's error: AvailableOnHand for Job A is 2 < 5, so MUST NOT borrow Job B's 50 EA or re-quarantine!
        await page.OnPostReopenErrorAsync(jobAError.Id, "Re-audit");

        var reopened = await db.InspectionErrors.FindAsync(jobAError.Id);
        Assert.NotNull(reopened);
        Assert.False(reopened!.IsQuarantinedInInventory);
        Assert.Contains("cannot re-quarantine", reopened.ResolutionNotes, StringComparison.OrdinalIgnoreCase);

        var jobAMat = await db.Materials.FindAsync(reopened.QuarantineMaterialItemId!.Value);
        Assert.Equal("Rec", jobAMat!.TransactionType);
    }

    [Fact]
    public async Task FloorTeam_EqualRecognitionLockedInternal_And_403ForbidOnExternalCustodyMutations()
    {
        var dbName = $"FloorVsAdmin_ErrorLog_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);

        // Test all 3 floor roles at Shep North: Unloader, Receiver, Kitter
        var floorPersonaIds = new[] { "shep-north-unloader", "shep-north-receiver", "shep-north-kitter" };
        for (int i = 0; i < floorPersonaIds.Length; i++)
        {
            var floorPage = new ErrorLogModel(db, service, new UserPersonaService(floorPersonaIds[i]));
            Assert.False(floorPage.IsYardOrDevAdmin);
            Assert.False(floorPage.CanApproveDepartmentExit("Shep North"));

            // Floor worker CAN log manual discrepancy, even attempting to supply external BallInCourt/QC/SCM flags
            var createResult = await floorPage.OnPostCreateManualErrorAsync(
                jpKey: $"251078C09{i}1",
                poNumber: $"09{i}1",
                jobNumber: "251078C",
                vendorName: "Comco Pipe",
                packingSlipNumber: $"PS-FLR-{i}",
                inspectorName: null,
                errorType: "Damaged Goods",
                errorDescription: "Floor worker flagged damage",
                severity: "High",
                affectedLineNumber: 1,
                bomId: $"BOM-FLR-{i}",
                itemDescription: "2\" Flange",
                heatNumber: $"HT-FLR-{i}",
                ballInCourt: "Vendor", // Must be ignored/locked to Materials / QA Admin!
                quantityOrdered: 4,
                quantityDue: 4,
                quantityReceived: 4,
                isQcChecked: true,       // Must be ignored!
                isSubmittedToScm: true,  // Must be ignored!
                yardName: "Shep North");

            Assert.IsType<RedirectToPageResult>(createResult);
            var created = await db.InspectionErrors.SingleAsync(e => e.JpKey == $"251078C09{i}1");
            Assert.Equal("Materials / QA Admin", created.BallInCourt);
            Assert.False(created.IsQcChecked);
            Assert.False(created.IsSubmittedToScm);

            // Floor worker CAN view the yard error
            await floorPage.OnGetAsync();
            Assert.Contains(floorPage.Errors, e => e.Id == created.Id);

            // Floor worker gets 403 Forbid on RouteError, UpdateScmStatus, ResolveError, and ReopenError
            Assert.IsType<ForbidResult>(await floorPage.OnPostRouteErrorAsync(created.Id, "Vendor", "Floor", "Bypass attempt"));
            Assert.IsType<ForbidResult>(await floorPage.OnPostUpdateScmStatusAsync(created.Id, true, DateTime.Now, "Bypass SCM"));
            Assert.IsType<ForbidResult>(await floorPage.OnPostResolveErrorAsync(
                created.Id, "Approved for Use", "Bypass resolve", "Floor", true, null, false, null, null, "Walkway"));
            Assert.IsType<ForbidResult>(await floorPage.OnPostReopenErrorAsync(created.Id, "Bypass reopen"));
        }

        // Now verify Shep North Admin succeeds across Route, UpdateScm, Resolve, and Reopen with custody audit trail
        var adminPage = new ErrorLogModel(db, service, new UserPersonaService("shep-north"));
        Assert.True(adminPage.IsYardOrDevAdmin);
        Assert.True(adminPage.CanApproveDepartmentExit("Shep North"));

        var targetErr = await db.InspectionErrors.FirstAsync(e => e.JpKey == "251078C0901");
        Assert.IsType<RedirectToPageResult>(await adminPage.OnPostRouteErrorAsync(targetErr.Id, "Vendor", "Marcus Vance", "Sent NCR to vendor"));
        Assert.IsType<RedirectToPageResult>(await adminPage.OnPostUpdateScmStatusAsync(targetErr.Id, true, DateTime.Now, "SCM claim logged"));
        Assert.IsType<RedirectToPageResult>(await adminPage.OnPostResolveErrorAsync(
            targetErr.Id, "Approved for Use", "Admin approved release", "Marcus Vance",
            true, "QA verified", true, DateTime.Now, "SCM closed", "Walkway"));

        var resolved = await db.InspectionErrors.FindAsync(targetErr.Id);
        Assert.True(resolved!.IsResolved);
        Assert.Equal("Resolved", resolved.BallInCourt);
        var history = service.GetRoutingHistory(resolved);
        Assert.Contains(history, h => h.ToStage == "Vendor" && h.Actor == "Marcus Vance");
        Assert.Contains(history, h => h.ToStage == "Resolved" && h.Actor == "Marcus Vance");

        Assert.IsType<RedirectToPageResult>(await adminPage.OnPostReopenErrorAsync(targetErr.Id, "Audit review"));
        Assert.False((await db.InspectionErrors.FindAsync(targetErr.Id))!.IsResolved);
    }

    [Fact]
    public async Task QuarantineRelease_Enforces23CanonicalLocations_AndConditionalDetail()
    {
        var dbName = $"CanonicalLocations_Release_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDbContext(dbName);
        var service = new ErrorLogService(db);
        var adminPage = new ErrorLogModel(db, service, new UserPersonaService("shep-north"));

        var err = new InspectionError
        {
            JpKey = "251078C0995",
            JobNumber = "251078C",
            PoNumber = "0995",
            VendorName = "Comco Pipe",
            PackingSlipNumber = "PS-LOC-995",
            ErrorType = "Spec / Quality Issue",
            ErrorDescription = "Coating check",
            YardName = "Shep North",
            BomId = "FLG-LOC-995",
            ItemDescription = "2\" Flange",
            QuantityReceived = 4m
        };
        db.InspectionErrors.Add(err);
        await db.SaveChangesAsync();
        await service.SyncQuarantineInventoryAsync(err);

        // 1. Warehouse Bin without detail MUST be rejected cleanly (stays unresolved & Quarantined)
        await adminPage.OnPostResolveErrorAsync(
            err.Id, "Approved for Use", "Missing bin code", "Marcus Vance",
            true, null, false, null, null, releaseBin: "Warehouse Bin", releaseBinDetail: null);
        Assert.False((await db.InspectionErrors.FindAsync(err.Id))!.IsResolved);
        Assert.Equal("Quarantine", (await db.Materials.FindAsync(err.QuarantineMaterialItemId!.Value))!.TransactionType);

        // 2. Warehouse Floor without detail & Other without detail & non-canonical bin MUST be rejected
        await adminPage.OnPostResolveErrorAsync(
            err.Id, "Approved for Use", "Missing aisle", "Marcus Vance",
            true, null, false, null, null, releaseBin: "Warehouse Floor", releaseBinDetail: "");
        Assert.False((await db.InspectionErrors.FindAsync(err.Id))!.IsResolved);

        await adminPage.OnPostResolveErrorAsync(
            err.Id, "Approved for Use", "Missing other detail", "Marcus Vance",
            true, null, false, null, null, releaseBin: "Other", releaseBinDetail: "   ");
        Assert.False((await db.InspectionErrors.FindAsync(err.Id))!.IsResolved);

        await adminPage.OnPostResolveErrorAsync(
            err.Id, "Approved for Use", "Non-canonical bay", "Marcus Vance",
            true, null, false, null, null, releaseBin: "InvalidBay99", releaseBinDetail: null);
        Assert.False((await db.InspectionErrors.FindAsync(err.Id))!.IsResolved);

        // 3. Warehouse Bin WITH detail ("1C23") MUST succeed and format as "Warehouse Bin: 1C23"
        await adminPage.OnPostResolveErrorAsync(
            err.Id, "Approved for Use", "Released to Warehouse Bin 1C23", "Marcus Vance",
            true, null, false, null, null, releaseBin: "Warehouse Bin", releaseBinDetail: "1C23");

        var resolvedErr = await db.InspectionErrors.FindAsync(err.Id);
        Assert.True(resolvedErr!.IsResolved);
        Assert.False(resolvedErr.IsQuarantinedInInventory);

        var releasedMat = await db.Materials.FindAsync(resolvedErr.QuarantineMaterialItemId!.Value);
        Assert.Equal("Rec", releasedMat!.TransactionType);
        Assert.Equal("Warehouse Bin: 1C23", releasedMat.BinLocation);
    }

    [Fact]
    public void AffectedLineNumber_IntNullableParsing_AndLegacyJsonRoundTrip_WorkCleanly()
    {
        Assert.Equal(1, InspectionError.ParseLineNumber("1"));
        Assert.Equal(2, InspectionError.ParseLineNumber("2.00"));
        Assert.Equal(10, InspectionError.ParseLineNumber(" 10.50 "));
        Assert.Null(InspectionError.ParseLineNumber(null));
        Assert.Null(InspectionError.ParseLineNumber(""));
        Assert.Null(InspectionError.ParseLineNumber("0"));
        Assert.Null(InspectionError.ParseLineNumber("Whole Shipment"));

        // Deserializes legacy string ("1.00"), integer (3), and null (whole shipment)
        var fromLegacyString = JsonSerializer.Deserialize<InspectionError>("""{"AffectedLineNumber":"1.00"}""");
        var fromInt = JsonSerializer.Deserialize<InspectionError>("""{"AffectedLineNumber":3}""");
        var fromNull = JsonSerializer.Deserialize<InspectionError>("""{"AffectedLineNumber":null}""");

        Assert.Equal(1, fromLegacyString!.AffectedLineNumber);
        Assert.Equal(3, fromInt!.AffectedLineNumber);
        Assert.Null(fromNull!.AffectedLineNumber);

        // Serializes as numeric JSON int or null
        var serializedInt = JsonSerializer.Serialize(new InspectionError { AffectedLineNumber = 4 });
        var serializedNull = JsonSerializer.Serialize(new InspectionError { AffectedLineNumber = null });
        Assert.Contains("\"AffectedLineNumber\":4", serializedInt);
        Assert.Contains("\"AffectedLineNumber\":null", serializedNull);
    }
}
