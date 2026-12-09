using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Pages;
using MaterialsAlstar.Services;
using Xunit;

namespace MaterialsAlstar.Tests;

public class AuditLogAndPressureTests
{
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

    private static void AttachHttpContext(IMvcTestPage page)
    {
        var httpContext = new DefaultHttpContext();
        var actionDescriptor = new PageActionDescriptor
        {
            RouteValues = new Dictionary<string, string?> { ["page"] = "/Test" }
        };
        var actionContext = new ActionContext(httpContext, new RouteData(), actionDescriptor, new ModelStateDictionary());
        page.PageContext = new PageContext(actionContext);
        page.TempData = new TempDataDictionary(httpContext, new NoOpTempDataProvider());
        page.Url = new StubUrlHelper(actionContext);
    }

    private AppDbContext CreateInMemoryDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public void PressureClassificationService_CategorizesCorrectly()
    {
        // Pressurized Categories / Descriptions
        Assert.True(PressureClassificationService.IsPressurized("Pipe", null));
        Assert.True(PressureClassificationService.IsPressurized("Flanges", null));
        Assert.True(PressureClassificationService.IsPressurized("Fittings", null));
        Assert.True(PressureClassificationService.IsPressurized("Flanges & Fittings", null));
        Assert.True(PressureClassificationService.IsPressurized("Valves", null));
        Assert.True(PressureClassificationService.IsPressurized(null, "6\" Carbon Steel Seamless Pipe"));
        Assert.True(PressureClassificationService.IsPressurized(null, "2\" 600# Flanged Ball Valve"));
        Assert.True(PressureClassificationService.IsPressurized(null, "Weld Neck Flange Class 300"));
        Assert.True(PressureClassificationService.IsPressurized(null, "90 Deg LR Elbow Fitting"));

        // Non-Pressurized Categories / Descriptions
        Assert.False(PressureClassificationService.IsPressurized("SNG", null));
        Assert.False(PressureClassificationService.IsPressurized("Studs, Nuts, & Gaskets", null));
        Assert.False(PressureClassificationService.IsPressurized("Supports", null));
        Assert.False(PressureClassificationService.IsPressurized("Covers", null));
        Assert.False(PressureClassificationService.IsPressurized("Electrical", null));
        Assert.False(PressureClassificationService.IsPressurized("Instrumentation", null));
        Assert.False(PressureClassificationService.IsPressurized("Misc", null));
        Assert.False(PressureClassificationService.IsPressurized(null, "3/4\" Stud Bolt B7 with 2H Nuts"));
        Assert.False(PressureClassificationService.IsPressurized(null, "Spiral Wound Gasket 150#"));
        Assert.False(PressureClassificationService.IsPressurized(null, "Pipe Shoe Support"));

        // Null / empty safely non-pressurized
        Assert.False(PressureClassificationService.IsPressurized(null, null));
        Assert.False(PressureClassificationService.IsPressurized("", ""));
    }

    [Fact]
    public async Task InspectionSubmission_PressurizedLines_CreatesPendingQaInventory_AndSetsHasPressurizedMaterial()
    {
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        var entry = new ReceivingLogEntry
        {
            Id = 1,
            JpKey = "251078C0435",
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Comco Pipe & Supply",
            PackingSlipNumber = "PS-1001",
            BolNumber = "BOL-1001",
            LoadType = "Pipe",
            Status = "Landed - Pending Inspection",
            YardName = "Shep North"
        };
        db.ReceivingLogs.Add(entry);
        await db.SaveChangesAsync();

        var pageModel = new ReceivingLogModel(db, null!, new UserPersonaService("shep-north"));
        AttachHttpContext(pageModel);

        var request = new ReceivingLogModel.InspectionSubmitRequest
        {
            EntryId = 1,
            ReceiverName = "Marcus Vance",
            InspectionNotes = "Clean shipment",
            Lines = new List<ReceivingLogModel.InspectionLineDto>
            {
                new ReceivingLogModel.InspectionLineDto
                {
                    PoLineNumber = "1",
                    ItemDescription = "6\" Sch 40 Seamless Pipe",
                    Category = "Pipe",
                    QuantityOrdered = 10,
                    QuantityReceivedThisShipment = 10,
                    HeatNumber = "H12345",
                    StorageLocation = "Walkway"
                },
                new ReceivingLogModel.InspectionLineDto
                {
                    PoLineNumber = "2",
                    ItemDescription = "3/4\" Stud Bolts B7",
                    Category = "SNG",
                    QuantityOrdered = 20,
                    QuantityReceivedThisShipment = 20,
                    StorageLocation = "Walkway"
                }
            }
        };

        var result = await pageModel.OnPostSubmitInspectionAsync(request);
        Assert.IsType<JsonResult>(result);

        var updatedEntry = await db.ReceivingLogs.FindAsync(1);
        Assert.NotNull(updatedEntry);
        Assert.True(updatedEntry.HasPressurizedMaterial);
        Assert.Equal("Pending Audit", updatedEntry.AuditStatus);
        Assert.Equal("Pending Admin Approval", updatedEntry.Status);

        // Verify inventory items created
        var items = await db.Materials.Where(m => m.PoNumber == "0435").ToListAsync();
        Assert.Equal(2, items.Count);

        var pipeItem = items.First(m => m.Description.Contains("Pipe"));
        Assert.True(pipeItem.IsPressurized);
        Assert.False(pipeItem.IsQaApproved);
        Assert.Equal("Received - Pending QA", pipeItem.Status);

        var studsItem = items.First(m => m.Description.Contains("Stud Bolts"));
        Assert.False(studsItem.IsPressurized);
        Assert.True(studsItem.IsQaApproved);
        Assert.Equal("Received", studsItem.Status);
    }

    [Fact]
    public async Task InspectionSubmission_NonPressurizedLinesOnly_SetsHasPressurizedMaterialFalse_AndAutoApprovesInventory()
    {
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        var entry = new ReceivingLogEntry
        {
            Id = 2,
            JpKey = "251078C0436",
            JobNumber = "251078C",
            PoNumber = "0436",
            VendorName = "Fastenal",
            PackingSlipNumber = "PS-1002",
            BolNumber = "BOL-1002",
            LoadType = "SNG",
            Status = "Landed - Pending Inspection",
            YardName = "Shep North"
        };
        db.ReceivingLogs.Add(entry);
        await db.SaveChangesAsync();

        var pageModel = new ReceivingLogModel(db, null!, new UserPersonaService("shep-north"));
        AttachHttpContext(pageModel);

        var request = new ReceivingLogModel.InspectionSubmitRequest
        {
            EntryId = 2,
            ReceiverName = "Marcus Vance",
            InspectionNotes = "Fasteners verified",
            Lines = new List<ReceivingLogModel.InspectionLineDto>
            {
                new ReceivingLogModel.InspectionLineDto
                {
                    PoLineNumber = "1",
                    ItemDescription = "Spiral Wound Gasket 150#",
                    Category = "SNG",
                    QuantityOrdered = 15,
                    QuantityReceivedThisShipment = 15,
                    StorageLocation = "Walkway"
                }
            }
        };

        var result = await pageModel.OnPostSubmitInspectionAsync(request);
        Assert.IsType<JsonResult>(result);

        var updatedEntry = await db.ReceivingLogs.FindAsync(2);
        Assert.NotNull(updatedEntry);
        Assert.False(updatedEntry.HasPressurizedMaterial);
        Assert.Equal("Pending Audit", updatedEntry.AuditStatus);

        var items = await db.Materials.Where(m => m.PoNumber == "0436").ToListAsync();
        Assert.Single(items);
        Assert.False(items[0].IsPressurized);
        Assert.True(items[0].IsQaApproved);
        Assert.Equal("Received", items[0].Status);
    }

    [Fact]
    public async Task AuditLog_NonPressurizedShipment_CanBeApprovedByMaterialsAdmin()
    {
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        var entry = new ReceivingLogEntry
        {
            Id = 10,
            JpKey = "251078C0437",
            JobNumber = "251078C",
            PoNumber = "0437",
            VendorName = "Fastenal",
            PackingSlipNumber = "PS-1003",
            BolNumber = "BOL-1003",
            HasPressurizedMaterial = false,
            AuditStatus = "Pending Audit",
            Status = "Pending Audit",
            YardName = "Shep North"
        };
        db.ReceivingLogs.Add(entry);
        await db.SaveChangesAsync();

        var personaSvc = new UserPersonaService("shep-north"); // Materials Admin
        var auditPage = new AuditLogModel(db, personaSvc);
        AttachHttpContext(auditPage);

        var result = await auditPage.OnPostApproveSubmissionAsync(10, auditNotes: null);
        Assert.IsType<RedirectToPageResult>(result);

        var updated = await db.ReceivingLogs.FindAsync(10);
        Assert.NotNull(updated);
        Assert.Equal("Approved for VISTA", updated.AuditStatus);
        Assert.Equal("Approved for VISTA", updated.Status);
        Assert.Equal("Marcus Vance", updated.AuditReviewedBy);
        Assert.NotNull(updated.AuditReviewedAt);
    }

    [Fact]
    public async Task AuditLog_PressurizedShipment_RequiresQaLead()
    {
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        var entry = new ReceivingLogEntry
        {
            Id = 20,
            JpKey = "251078C0438",
            JobNumber = "251078C",
            PoNumber = "0438",
            VendorName = "Comco Pipe",
            PackingSlipNumber = "PS-1004",
            BolNumber = "BOL-1004",
            HasPressurizedMaterial = true,
            AuditStatus = "Pending Audit",
            Status = "Pending Audit",
            YardName = "Shep North"
        };
        db.ReceivingLogs.Add(entry);

        // Add a pending pressurized material item
        var mat = new MaterialItem
        {
            Id = 101,
            JobNumber = "251078C",
            PoNumber = "0438",
            FormNumber = "PS-1004",
            Description = "4\" 300# Flanged Gate Valve",
            YardName = "Shep North",
            IsPressurized = true,
            IsQaApproved = false,
            Status = "Received - Pending QA",
            TransactionType = "Rec",
            QuantityReceived = 4
        };
        db.Materials.Add(mat);
        await db.SaveChangesAsync();

        // 1. Attempt approval as Materials Admin -> Should be forbidden/rejected
        var adminPersonaSvc = new UserPersonaService("shep-north");
        var adminAuditPage = new AuditLogModel(db, adminPersonaSvc);
        AttachHttpContext(adminAuditPage);

        var adminResult = await adminAuditPage.OnPostApproveSubmissionAsync(20, auditNotes: null);
        var unapprovedEntry = await db.ReceivingLogs.FindAsync(20);
        Assert.Equal("Pending Audit", unapprovedEntry!.AuditStatus);

        // 2. Approve as QA Lead -> Should succeed
        var qaPersonaSvc = new UserPersonaService("qa-lead");
        var qaAuditPage = new AuditLogModel(db, qaPersonaSvc);
        AttachHttpContext(qaAuditPage);

        var qaResult = await qaAuditPage.OnPostApproveSubmissionAsync(20, auditNotes: null);
        Assert.IsType<RedirectToPageResult>(qaResult);

        var approvedEntry = await db.ReceivingLogs.FindAsync(20);
        Assert.Equal("Approved for VISTA", approvedEntry!.AuditStatus);
        Assert.Equal("Devon Miller", approvedEntry.AuditReviewedBy);

        // Check that inventory item was released
        var updatedMat = await db.Materials.FindAsync(101);
        Assert.True(updatedMat!.IsQaApproved);
        Assert.Equal("Received", updatedMat.Status);
    }

    [Fact]
    public async Task InventoryLog_PressurizedMaterial_BlocksKittingUntilQaApproved()
    {
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        var mat = new MaterialItem
        {
            Id = 201,
            JobNumber = "251078C",
            PoNumber = "0439",
            Description = "3\" Welded Ball Valve",
            YardName = "Shep North",
            IsPressurized = true,
            IsQaApproved = false,
            Status = "Received - Pending QA",
            TransactionType = "Rec",
            QuantityReceived = 10
        };
        db.Materials.Add(mat);
        await db.SaveChangesAsync();

        var adminSvc = new UserPersonaService("shep-north");
        var inventoryPage = new InventoryLogModel(db, adminSvc);
        AttachHttpContext(inventoryPage);

        // Try to kit unapproved pressurized material
        var result = await inventoryPage.OnPostLogKittingAsync(
            sourceMaterialItemId: 201,
            quantity: 2,
            kittingType: "Fabrication",
            controlNumber: "10101A",
            priority: "101",
            kitter: "Marcus Vance",
            heatNumber: null,
            notes: "Test kitting unapproved");

        // Verify it was blocked and warning recorded in TempData
        Assert.True(inventoryPage.TempData.ContainsKey("WarningMessage"));
        var reloadedMat = await db.Materials.FindAsync(201);
        Assert.Equal(10, reloadedMat!.QuantityReceived);
        // Verify no child kitted row was created
        var childRows = await db.Materials.Where(m => m.TransactionType.Contains("Kitted")).ToListAsync();
        Assert.Empty(childRows);
    }

    [Fact]
    public async Task InventoryLog_AdminPressureOverride_ReleasesMaterialForKitting()
    {
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        var mat = new MaterialItem
        {
            Id = 301,
            JobNumber = "251078C",
            PoNumber = "0440",
            Description = "2\" Threaded Valve for Site",
            YardName = "Shep North",
            IsPressurized = true,
            IsQaApproved = false,
            Status = "Received - Pending QA",
            TransactionType = "Rec",
            QuantityReceived = 5
        };
        db.Materials.Add(mat);
        await db.SaveChangesAsync();

        // 1. Non-admin kitter tries to toggle override -> blocked
        var kitterSvc = new UserPersonaService("shep-north-kitter");
        var kitterPage = new InventoryLogModel(db, kitterSvc);
        AttachHttpContext(kitterPage);

        await kitterPage.OnPostTogglePressureOverrideAsync(301, false, "Kitter trying override");
        var unchangedMat = await db.Materials.FindAsync(301);
        Assert.True(unchangedMat!.IsPressurized);
        Assert.False(unchangedMat.IsPressureOverridden);

        // 2. Yard Admin toggles override -> succeeds
        var adminSvc = new UserPersonaService("shep-north");
        var adminPage = new InventoryLogModel(db, adminSvc);
        AttachHttpContext(adminPage);

        await adminPage.OnPostTogglePressureOverrideAsync(301, false, "Pre-approved by client for direct site shipment");
        var overriddenMat = await db.Materials.FindAsync(301);
        Assert.False(overriddenMat!.IsPressurized);
        Assert.True(overriddenMat.IsPressureOverridden);
        Assert.True(overriddenMat.IsQaApproved);
        Assert.Equal("Received", overriddenMat.Status);
        Assert.Equal("Marcus Vance", overriddenMat.PressureOverrideBy);
    }

    [Fact]
    public async Task AuditLog_RaiseQaError_PlacesShipmentOnQaHold_AndCreatesInspectionError()
    {
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        var entry = new ReceivingLogEntry
        {
            Id = 40,
            JpKey = "251078C0441",
            JobNumber = "251078C",
            PoNumber = "0441",
            VendorName = "Comco Pipe",
            PackingSlipNumber = "PS-1005",
            BolNumber = "BOL-1005",
            HasPressurizedMaterial = true,
            AuditStatus = "Pending Audit",
            Status = "Pending Audit",
            YardName = "Shep North"
        };
        db.ReceivingLogs.Add(entry);
        await db.SaveChangesAsync();

        var qaSvc = new UserPersonaService("qa-lead");
        var auditPage = new AuditLogModel(db, qaSvc);
        AttachHttpContext(auditPage);

        var result = await auditPage.OnPostRaiseQaErrorAsync(
            entryId: 40,
            affectedLineNumber: 1,
            errorType: "Missing MTR / Paperwork",
            description: "MTR missing for heat H99901",
            severity: "High",
            rootCause: "Vendor omitted certs with physical shipment");

        Assert.IsType<RedirectToPageResult>(result);

        // Check shipment put on QA Hold
        var updatedEntry = await db.ReceivingLogs.FindAsync(40);
        Assert.Equal("QA Hold", updatedEntry!.AuditStatus);
        Assert.Equal("QA Hold", updatedEntry.Status);

        // Check error logged in Error Log
        var loggedError = await db.InspectionErrors.FirstOrDefaultAsync(e => e.ReceivingLogEntryId == 40);
        Assert.NotNull(loggedError);
        Assert.StartsWith("ERR-", loggedError.ErrorId);
        Assert.Equal(1, loggedError.AffectedLineNumber);
        Assert.Equal("Missing MTR / Paperwork", loggedError.ErrorType);
        Assert.Equal("MTR missing for heat H99901", loggedError.ErrorDescription);
        Assert.Equal("Devon Miller", loggedError.InspectorName);
    }

    [Fact]
    public async Task AuditLog_ExportToVista_CreatesBatchId_AndSetsTimestamps()
    {
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        var entry1 = new ReceivingLogEntry
        {
            Id = 51,
            JpKey = "251078C0442",
            JobNumber = "251078C",
            PoNumber = "0442",
            VendorName = "Vendor A",
            AuditStatus = "Approved for VISTA",
            YardName = "Shep North"
        };
        var entry2 = new ReceivingLogEntry
        {
            Id = 52,
            JpKey = "251078C0443",
            JobNumber = "251078C",
            PoNumber = "0443",
            VendorName = "Vendor B",
            AuditStatus = "Approved for VISTA",
            YardName = "Shep North"
        };
        db.ReceivingLogs.AddRange(entry1, entry2);
        await db.SaveChangesAsync();

        var adminSvc = new UserPersonaService("shep-north");
        var auditPage = new AuditLogModel(db, adminSvc);
        AttachHttpContext(auditPage);

        var result = await auditPage.OnPostExportToVistaAsync(new List<int> { 51, 52 });
        Assert.IsType<RedirectToPageResult>(result);

        var updated1 = await db.ReceivingLogs.FindAsync(51);
        var updated2 = await db.ReceivingLogs.FindAsync(52);

        Assert.NotNull(updated1!.VistaExportBatch);
        Assert.StartsWith("VISTA-", updated1.VistaExportBatch);
        Assert.Equal(updated1.VistaExportBatch, updated2!.VistaExportBatch);
        Assert.NotNull(updated1.VistaExportedAt);
        Assert.Equal("Marcus Vance", updated1.VistaExportedBy);
    }

    [Fact]
    public void AuditLogMarkup_HasNoModalsInsideTableBody_AndLinksResponsiveStylesheet()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MaterialsAlstar.csproj")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);

        var cshtml = File.ReadAllText(Path.Combine(dir!.FullName, "HUB.Modules.Materials", "Views", "AuditLog", "Index.cshtml"));
        var css = File.ReadAllText(Path.Combine(dir.FullName, "wwwroot", "css", "audit-log.css"));

        Assert.Contains("audit-log.css", cshtml);

        int tbodyStart = cshtml.IndexOf("<tbody>", StringComparison.OrdinalIgnoreCase);
        Assert.True(tbodyStart >= 0, "Expected main table <tbody> in AuditLog.cshtml.");
        int tbodyEnd = cshtml.IndexOf("</tbody>", tbodyStart, StringComparison.OrdinalIgnoreCase);
        Assert.True(tbodyEnd > tbodyStart, "Expected closing </tbody> in AuditLog.cshtml.");

        var tbodySlice = cshtml.Substring(tbodyStart, tbodyEnd - tbodyStart);
        Assert.DoesNotContain("<div class=\"modal", tbodySlice, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("alstar-table-responsive", cshtml);

        Assert.Contains("1279.98px", css);
        Assert.Contains("767.98px", css);
    }

    [Fact]
    public async Task AuditLog_OnGet_KeepsQaHoldVisible_AndSupportsSortingAndPendingFilter()
    {
        using var db = CreateInMemoryDbContext(Guid.NewGuid().ToString());
        db.ReceivingLogs.AddRange(
            new ReceivingLogEntry
            {
                Id = 61,
                JpKey = "251078C0502",
                JobNumber = "251078C",
                PoNumber = "0502",
                VendorName = "Beta Pipe",
                HasPressurizedMaterial = true,
                AuditStatus = "Pending Audit",
                Status = "Approved - Pending QA",
                YardName = "Shep North",
                ArrivalDateTime = DateTime.Now.AddHours(-1)
            },
            new ReceivingLogEntry
            {
                Id = 62,
                JpKey = "251078C0501",
                JobNumber = "251078C",
                PoNumber = "0501",
                VendorName = "Alpha Valves",
                HasPressurizedMaterial = true,
                AuditStatus = "QA Hold",
                Status = "QA Hold",
                YardName = "Shep North",
                ArrivalDateTime = DateTime.Now.AddHours(-2)
            },
            new ReceivingLogEntry
            {
                Id = 63,
                JpKey = "251078C0503",
                JobNumber = "251078C",
                PoNumber = "0503",
                VendorName = "Gamma Gaskets",
                HasPressurizedMaterial = false,
                AuditStatus = "Approved for VISTA",
                Status = "Approved for VISTA",
                YardName = "Shep North",
                ArrivalDateTime = DateTime.Now
            });
        await db.SaveChangesAsync();

        var qaSvc = new UserPersonaService("qa-lead");

        var allPage = new AuditLogModel(db, qaSvc) { ActiveTab = "all", SortBy = "po", SortDir = "asc" };
        AttachHttpContext(allPage);
        await allPage.OnGetAsync();
        Assert.Equal(3, allPage.Entries.Count);
        Assert.Equal(1, allPage.QaHoldCount);
        Assert.Equal("0501", allPage.Entries[0].Entry.PoNumber);
        Assert.Equal("0502", allPage.Entries[1].Entry.PoNumber);
        Assert.Equal("0503", allPage.Entries[2].Entry.PoNumber);

        var pendingPage = new AuditLogModel(db, qaSvc) { ActiveTab = "pending" };
        AttachHttpContext(pendingPage);
        await pendingPage.OnGetAsync();
        Assert.Equal(2, pendingPage.Entries.Count);
        Assert.Contains(pendingPage.Entries, e => e.Entry.PoNumber == "0501");
        Assert.Contains(pendingPage.Entries, e => e.Entry.PoNumber == "0502");

        var qaPendingPage = new AuditLogModel(db, qaSvc) { ActiveTab = "pending-qa" };
        AttachHttpContext(qaPendingPage);
        await qaPendingPage.OnGetAsync();
        Assert.Equal(2, qaPendingPage.Entries.Count);
    }
}
