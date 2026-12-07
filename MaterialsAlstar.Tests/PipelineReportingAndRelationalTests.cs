using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Pages;
using MaterialsAlstar.Services;
using Xunit;

namespace MaterialsAlstar.Tests;

public class PipelineReportingAndRelationalTests
{
    private class StubWebHostEnvironment : IWebHostEnvironment
    {
        public StubWebHostEnvironment(string webRoot) => WebRootPath = webRoot;
        public string WebRootPath { get; set; }
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "MaterialsAlstar";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public string EnvironmentName { get; set; } = "Development";
    }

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

    private static AppDbContext CreateDb(string name)
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"{name}_{Guid.NewGuid()}")
            .Options;
        return new AppDbContext(opts);
    }

    private static void AttachHttpContext(IMvcTestPage page)
    {
        var httpContext = new DefaultHttpContext();
        var descriptor = new PageActionDescriptor
        {
            RouteValues = new Dictionary<string, string?> { ["page"] = "/Test" }
        };
        var actionContext = new ActionContext(httpContext, new RouteData(), descriptor, new ModelStateDictionary());
        page.PageContext = new PageContext(actionContext);
        page.TempData = new TempDataDictionary(httpContext, new NoOpTempDataProvider());
        page.Url = new StubUrlHelper(actionContext);
    }

    private static DirectoryInfo FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MaterialsAlstar.csproj")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return dir!;
    }

    [Fact]
    public async Task AuditLog_UploadPdf_SavesFileAndLinksDirectlyToReceivingLogEntry_AndRejectsInvalidFiles()
    {
        await using var db = CreateDb("AuditPdfUpload");
        var tempRoot = Path.Combine(Path.GetTempPath(), $"AlstarPdfTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var entry = new ReceivingLogEntry
            {
                Id = 71,
                InspectionId = "INS-251078-AS-SN-0071",
                OrderId = "ORD-251078-AS-SN-0001",
                JpKey = "251078C0435",
                JobNumber = "251078C",
                PoNumber = "0435",
                VendorName = "Comco Pipe",
                PackingSlipNumber = "PS-71",
                BolNumber = "BOL-71",
                YardName = "Shep North",
                HasPressurizedMaterial = true,
                AuditStatus = "Pending Audit"
            };
            db.ReceivingLogs.Add(entry);
            await db.SaveChangesAsync();

            var env = new StubWebHostEnvironment(tempRoot);
            var qaSvc = new UserPersonaService("qa-lead");
            var auditPage = new AuditLogModel(db, qaSvc, env);
            AttachHttpContext(auditPage);

            // 1. Valid PDF upload (%PDF- header + .pdf extension)
            var validPdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<<>>\nendobj\n%%EOF");
            await using var pdfStream = new MemoryStream(validPdfBytes);
            IFormFile validFormFile = new FormFile(pdfStream, 0, validPdfBytes.Length, "auditPdf", "MTR_Packet_0435.pdf");

            var okRes = await auditPage.OnPostUploadAuditPdfAsync(71, validFormFile);
            Assert.IsType<RedirectToPageResult>(okRes);

            var updated = await db.ReceivingLogs.FindAsync(71);
            Assert.NotNull(updated);
            Assert.True(UrlSafetyHelper.IsSafeAuditPdfPath(updated!.AuditPdfPath));
            Assert.Equal("MTR_Packet_0435.pdf", updated.AuditPdfFileName);
            Assert.Equal("Devon Miller", updated.AuditPdfUploadedBy);
            Assert.NotNull(updated.AuditPdfUploadedAt);

            var physicalPath = Path.Combine(tempRoot, updated.AuditPdfPath!.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(physicalPath));

            // 2. Reject invalid extension (.exe)
            await using var exeStream = new MemoryStream(Encoding.ASCII.GetBytes("MZ-binary"));
            IFormFile exeFile = new FormFile(exeStream, 0, exeStream.Length, "auditPdf", "malware.exe");
            await auditPage.OnPostUploadAuditPdfAsync(71, exeFile);
            Assert.Contains("rejected", auditPage.TempData["WarningMessage"]?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);

            // 3. Reject disguised .pdf without %PDF- magic header
            await using var fakePdfStream = new MemoryStream(Encoding.ASCII.GetBytes("<script>alert(1)</script>"));
            IFormFile fakePdf = new FormFile(fakePdfStream, 0, fakePdfStream.Length, "auditPdf", "fake.pdf");
            await auditPage.OnPostUploadAuditPdfAsync(71, fakePdf);
            Assert.Equal("MTR_Packet_0435.pdf", (await db.ReceivingLogs.FindAsync(71))!.AuditPdfFileName);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public async Task CrossLog_OneToManyRelationalForeignKeys_LinkOrderToShipmentsToItemsErrorsAndKitting()
    {
        await using var db = CreateDb("RelationalForeignKeys");
        var tempRoot = Path.Combine(Path.GetTempPath(), $"AlstarRelTest_{Guid.NewGuid():N}");
        var env = new StubWebHostEnvironment(tempRoot);

        // 1 Order -> 2 Partial Shipments (ReceivingLogEntry)
        var order = new ExpectedOrder
        {
            OrderId = "ORD-251078-AS-SN-0001",
            JobNumber = "251078C",
            PoNumber = "0888",
            VendorName = "Comco Pipe",
            DestinationYard = "Shep North",
            ClientName = "CNRL",
            OrderStage = "Ordered",
            OrderLineItemsJson = ExpectedOrder.SerializeLineItems(new[]
            {
                new OrderRequestedLineDto { LineNumber = "1.00", BomId = "VLV-REL-1", Description = "2\" Gate Valve", Category = "Valves", QuantityOrdered = 10 },
                new OrderRequestedLineDto { LineNumber = "2.00", BomId = "SNG-REL-1", Description = "3/4\" Stud Bolts B7", Category = "SNG", QuantityOrdered = 20 }
            })
        };
        db.ExpectedOrders.Add(order);
        await db.SaveChangesAsync();

        var unloaderSvc = new UserPersonaService("shep-north-unloader");
        var ordLogPage = new OrderingLogModel(db, env, unloaderSvc);
        AttachHttpContext(ordLogPage);

        // Truck 1 accepts order -> Inspection 1
        await ordLogPage.OnPostAcceptShipmentAsync(order.Id, "PS-TRUCK-1", "BOL-TRUCK-1", 1, 0, 0, "Valves", "Walkway", null, "Partial truck 1");
        // Truck 2 accepts second partial delivery -> Inspection 2
        await ordLogPage.OnPostAcceptShipmentAsync(order.Id, "PS-TRUCK-2", "BOL-TRUCK-2", 1, 0, 0, "SNG", "Walkway", null, "Partial truck 2");

        var shipments = await db.ReceivingLogs.Where(r => r.ExpectedOrderId == order.Id).OrderBy(r => r.Id).ToListAsync();
        Assert.Equal(2, shipments.Count);
        Assert.All(shipments, s => Assert.Equal(order.OrderId, s.OrderId));

        // Submit Inspection 1 with 1 clean line & 1 damaged line
        var recPage = new ReceivingLogModel(db, env, new UserPersonaService("shep-north-receiver"));
        AttachHttpContext(recPage);
        var truck1 = shipments[0];

        await recPage.OnPostSubmitInspectionAsync(new ReceivingLogModel.InspectionSubmitRequest
        {
            EntryId = truck1.Id,
            ReceiverName = "Brandon",
            Lines =
            {
                new ReceivingLogModel.InspectionLineDto
                {
                    PoLineNumber = "1.00",
                    BomId = "VLV-REL-1",
                    ItemDescription = "2\" Gate Valve",
                    Category = "Valves",
                    QuantityOrdered = 10,
                    QuantityDue = 10,
                    QuantityReceivedThisShipment = 6,
                    HeatNumber = "HT-REL-01",
                    StorageLocation = "1W Pad",
                    HasError = false
                },
                new ReceivingLogModel.InspectionLineDto
                {
                    PoLineNumber = "2.00",
                    BomId = "SNG-REL-1",
                    ItemDescription = "3/4\" Stud Bolts B7",
                    Category = "SNG",
                    QuantityOrdered = 20,
                    QuantityDue = 20,
                    QuantityReceivedThisShipment = 4,
                    StorageLocation = "Quarantine",
                    Notes = "Damaged threads",
                    HasError = true
                }
            }
        });

        var inspLines = await db.InspectionLines.Where(l => l.ReceivingLogEntryId == truck1.Id).ToListAsync();
        Assert.Equal(2, inspLines.Count);

        var recMaterials = await db.Materials.Where(m => m.ReceivingLogEntryId == truck1.Id).ToListAsync();
        Assert.Equal(2, recMaterials.Count);
        Assert.All(recMaterials, m =>
        {
            Assert.Equal(order.Id, m.ExpectedOrderId);
            Assert.Equal(truck1.Id, m.ReceivingLogEntryId);
            Assert.NotNull(m.InspectionLineItemId);
            Assert.Equal(order.OrderId, m.OrderId);
            Assert.Equal(truck1.InspectionId, m.InspectionId);
        });

        var linkedError = await db.InspectionErrors.SingleAsync(e => e.ReceivingLogEntryId == truck1.Id);
        Assert.Equal(order.Id, linkedError.ExpectedOrderId);

        // QA Lead approves shipment -> unlocks VLV-REL-1 -> Create Pick List & Kit -> Staged row inherits FKs
        var auditPage = new AuditLogModel(db, new UserPersonaService("qa-lead"), env);
        AttachHttpContext(auditPage);
        await auditPage.OnPostApproveSubmissionAsync(truck1.Id, "QA passed");

        var stockRow = await db.Materials.SingleAsync(m => m.ReceivingLogEntryId == truck1.Id && m.BomId == "VLV-REL-1");
        Assert.True(stockRow.IsQaApproved);

        var shipSvc = new ShippingService(db);
        var syncSvc = new KittingSyncService(db, shipSvc);
        var kitterPersona = new UserPersonaService("shep-north-kitter");

        var (ok, err, bol, kEntry) = await syncSvc.CreatePickListAsync(new PickListCreateRequest
        {
            JobNumber = "251078C",
            OriginYard = "Shep North",
            DestinationDepartment = "Driver / External Client",
            ShipTo = "CNRL Site",
            Type = "Shiploose",
            Lines =
            {
                new PickListLineInput
                {
                    SourceMaterialItemId = stockRow.Id,
                    BomId = stockRow.BomId,
                    Description = stockRow.Description,
                    Quantity = 2m,
                    SourceLocation = stockRow.BinLocation
                }
            }
        }, kitterPersona);
        Assert.True(ok, err);

        var kLine = kEntry!.LineItems.Single();
        await syncSvc.UpdatePickProgressAsync(kEntry.Id, new List<KittingPickLineUpdate>
        {
            new()
            {
                KittingLineItemId = kLine.Id,
                QuantityPicked = 2m,
                KitContainerType = "Pallet",
                KitLocation = "Pallet 1",
                StageBaseLocation = "Walkway"
            }
        }, kitterPersona);

        var stagedChild = await db.Materials.SingleAsync(m => m.LinkedBolId == bol!.Id && m.TransactionType == "Staged");
        Assert.Equal(stockRow.Id, stagedChild.SourceMaterialItemId);
        Assert.Equal(order.Id, stagedChild.ExpectedOrderId);
        Assert.Equal(truck1.Id, stagedChild.ReceivingLogEntryId);
        Assert.Equal(stockRow.InspectionLineItemId, stagedChild.InspectionLineItemId);
    }

    [Fact]
    public void DbInitializer_BackfillsRelationalForeignKeysAcrossSeededLogs()
    {
        using var db = CreateDb("SeederFkBackfill");
        DbInitializer.Initialize(db);

        Assert.Contains(db.ReceivingLogs, r => r.ExpectedOrderId.HasValue);
        Assert.Contains(db.Materials, m => m.ExpectedOrderId.HasValue);
        Assert.Contains(db.Materials, m => m.ReceivingLogEntryId.HasValue);
        Assert.Contains(db.InspectionErrors, e => e.ExpectedOrderId.HasValue);
    }

    [Fact]
    public void PipelineHome_ContainsZeroStageCountExpressions_AndRendersSchemaKeysAndStakeholders()
    {
        var root = FindRepoRoot();
        var cshtml = File.ReadAllText(Path.Combine(root.FullName, "HUB.Modules.Materials", "Views", "Materials", "Index.cshtml"));

        Assert.DoesNotContain("Count", cshtml.Split('\n').Where(l => l.Contains("@Model.")));
        Assert.DoesNotContain("My Court", cshtml);
        Assert.Contains("/ReportingDashboard", cshtml);
        Assert.Contains("Responsible Page Manager", cshtml);
        Assert.Contains("Stakeholders", cshtml);
        Assert.Contains("Input Reliances", cshtml);
        Assert.Contains("Output Feed", cshtml);
        Assert.Contains("Unique ID Syntax", cshtml);
        Assert.Contains("Database Fields", cshtml);
    }

    [Fact]
    public async Task ReportingDashboard_ComputesModuleChartsAndHonorsPersonaYardAndJobScope()
    {
        await using var db = CreateDb("ReportingDashboardTest");
        db.ExpectedOrders.AddRange(
            new ExpectedOrder { OrderId = "ORD-251078-AS-SN-0001", JobNumber = "251078C", ClientName = "CNRL", DestinationYard = "Shep North", OrderStage = "Ordered", PoNumber = "0435" },
            new ExpectedOrder { OrderId = "ORD-261037-AS-SS-0001", JobNumber = "261037C", ClientName = "CONOCO", DestinationYard = "Shep South", OrderStage = "Requested", PoNumber = "0999" });

        db.ReceivingLogs.Add(new ReceivingLogEntry
        {
            InspectionId = "INS-251078-AS-SN-0001",
            JobNumber = "251078C",
            ClientName = "CNRL",
            YardName = "Shep North",
            PoNumber = "0435",
            Status = "In Inspection",
            AuditStatus = "Pending Audit",
            HasPressurizedMaterial = true,
            AuditPdfPath = "/uploads/audit-pdfs/sample.pdf"
        });

        db.Materials.Add(new MaterialItem
        {
            InventoryId = "INV-251078-AS-SN-0001",
            JobNumber = "251078C",
            YardName = "Shep North",
            BomId = "VLV-1",
            Description = "Gate Valve",
            TransactionType = "Rec",
            QuantityReceived = 5,
            IsPressurized = true
        });
        await db.SaveChangesAsync();

        var devReport = new ReportingDashboardModel(db, new UserPersonaService("dev-admin"));
        await devReport.OnGetAsync();

        Assert.Equal(8, devReport.ModuleCards.Count);
        Assert.Equal(4, devReport.YardWorkloads.Count);
        Assert.Equal(2, devReport.TotalActiveOrders);
        Assert.Equal(1, devReport.TotalAuditPdfsAttached);
        Assert.Equal(1, devReport.TotalAuditPending);

        var northReport = new ReportingDashboardModel(db, new UserPersonaService("shep-north"));
        await northReport.OnGetAsync();
        Assert.Equal(1, northReport.TotalActiveOrders);
        Assert.Single(northReport.YardWorkloads);
        Assert.Equal("Shep North", northReport.YardWorkloads[0].YardName);
    }

    [Fact]
    public void LandingPageAndNav_SetsReportingDashboardAsRoot_AndMovesPipelineBreakdownToDeveloperSection()
    {
        var root = FindRepoRoot();
        var programCs = File.ReadAllText(Path.Combine(root.FullName, "Program.cs"));
        var repCtrlCs = File.ReadAllText(Path.Combine(root.FullName, "HUB.Modules.Materials", "Controllers", "ReportingDashboardController.cs"));
        var matCtrlCs = File.ReadAllText(Path.Combine(root.FullName, "HUB.Modules.Materials", "Controllers", "MaterialsController.cs"));
        var indexCshtml = File.ReadAllText(Path.Combine(root.FullName, "HUB.Modules.Materials", "Views", "Materials", "Index.cshtml"));
        var layoutHtml = File.ReadAllText(Path.Combine(root.FullName, "Views", "Shared", "_Layout.cshtml"));

        Assert.Contains("{controller=HubHome}/{action=Index}", programCs);
        Assert.Contains("[Route(\"ReportingDashboard\")]", repCtrlCs);
        Assert.DoesNotContain("[HttpGet(\"/\")]", repCtrlCs);
        Assert.Contains("[HttpGet(\"/PipelineBreakdown\")]", matCtrlCs);
        Assert.DoesNotContain("[HttpGet(\"/\")]", matCtrlCs);
        Assert.Contains("Pipeline Breakdown", indexCshtml);
        Assert.Contains("EDUCATION &amp; ARCHITECTURE REFERENCE", indexCshtml);

        var modMenu = new HUB.Modules.Materials.MaterialsModule().GetMenuItems().ToList();
        Assert.Equal("ReportingDashboard", modMenu[0].Controller);

        var opsIdx = layoutHtml.IndexOf("OPERATIONS LOOP", StringComparison.Ordinal);
        var reportsIdx = layoutHtml.IndexOf("Reporting Dashboard", opsIdx, StringComparison.Ordinal);
        var orderingIdx = layoutHtml.IndexOf("Ordering Dashboard", opsIdx, StringComparison.Ordinal);
        var devIdx = layoutHtml.IndexOf("HUB GOVERNANCE", opsIdx, StringComparison.Ordinal);
        var pipelineBreakdownIdx = layoutHtml.IndexOf("Pipeline Breakdown", devIdx, StringComparison.Ordinal);

        Assert.True(opsIdx >= 0);
        Assert.True(reportsIdx > opsIdx && reportsIdx < orderingIdx);
        Assert.True(devIdx > orderingIdx);
        Assert.True(pipelineBreakdownIdx > devIdx);
        Assert.DoesNotContain("Pipeline Home", layoutHtml);
        Assert.Equal(-1, layoutHtml.IndexOf("Pipeline Breakdown", opsIdx, devIdx - opsIdx, StringComparison.Ordinal));
    }
}
