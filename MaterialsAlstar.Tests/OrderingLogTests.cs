using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Pages;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace MaterialsAlstar.Tests;

public class OrderingLogTests
{
    private class DummyWebHostEnvironment : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = null!;
        public string ApplicationName { get; set; } = "MaterialsAlstar";
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
        public string ContentRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = "Development";
    }

    private class DummyTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private (OrderingLogModel model, AppDbContext db) CreateModel(string dbName)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;

        var db = new AppDbContext(options);
        var env = new DummyWebHostEnvironment();

        var httpContext = new DefaultHttpContext();
        var modelState = new ModelStateDictionary();
        var actionContext = new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), modelState);
        var modelMetadataProvider = new EmptyModelMetadataProvider();
        var viewData = new ViewDataDictionary(modelMetadataProvider, modelState);
        var tempData = new TempDataDictionary(httpContext, new DummyTempDataProvider());
        var pageContext = new PageContext(actionContext)
        {
            ViewData = viewData
        };

        var model = new OrderingLogModel(db, env)
        {
            PageContext = pageContext,
            TempData = tempData
        };

        return (model, db);
    }

    [Fact]
    public async Task ComputeBusinessDays_MondayReference_SkipsWeekendForYesterday()
    {
        var (model, db) = CreateModel(nameof(ComputeBusinessDays_MondayReference_SkipsWeekendForYesterday));
        await using var _ = db;

        // Monday Oct 5, 2026
        model.ReferenceDateStr = "2026-10-05";
        await model.OnGetAsync();

        Assert.Equal(DayOfWeek.Monday, model.ReferenceDate.DayOfWeek);
        Assert.Equal(new DateTime(2026, 10, 2), model.YesterdayBusinessDay); // Friday
        Assert.Equal(DayOfWeek.Friday, model.YesterdayBusinessDay.DayOfWeek);
        Assert.Equal(new DateTime(2026, 10, 6), model.TomorrowBusinessDay); // Tuesday
        Assert.Equal(new DateTime(2026, 10, 12), model.NextWeekMonday);
        Assert.Equal(new DateTime(2026, 10, 16), model.NextWeekFriday);
    }

    [Fact]
    public async Task ComputeBusinessDays_FridayReference_SkipsWeekendForTomorrow()
    {
        var (model, db) = CreateModel(nameof(ComputeBusinessDays_FridayReference_SkipsWeekendForTomorrow));
        await using var _ = db;

        // Friday Oct 9, 2026
        model.ReferenceDateStr = "2026-10-09";
        await model.OnGetAsync();

        Assert.Equal(DayOfWeek.Friday, model.ReferenceDate.DayOfWeek);
        Assert.True(model.IsThursdayOrFriday);
        Assert.Equal(new DateTime(2026, 10, 8), model.YesterdayBusinessDay); // Thursday
        Assert.Equal(new DateTime(2026, 10, 12), model.TomorrowBusinessDay); // Next Monday!
        Assert.Equal(DayOfWeek.Monday, model.TomorrowBusinessDay.DayOfWeek);
        Assert.Equal(new DateTime(2026, 10, 12), model.NextWeekMonday);
        Assert.Equal(new DateTime(2026, 10, 16), model.NextWeekFriday);
    }

    [Fact]
    public async Task OnGetAsync_FiltersThreeDayWindowAndExcludesStructuralAndReceived()
    {
        var (model, db) = CreateModel(nameof(OnGetAsync_FiltersThreeDayWindowAndExcludesStructuralAndReceived));
        await using var _ = db;

        // Reference: Monday Oct 5, 2026. Window: Oct 2 (Fri) - Oct 6 (Tue)
        model.ReferenceDateStr = "2026-10-05";
        model.ViewMode = "3day";

        // 1. Order in window (Friday Oct 2)
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0001",
            VendorName = "Vendor A",
            ExpectedDate = new DateTime(2026, 10, 2),
            ReceivingStatus = "Scheduled",
            IsStructural = false
        });

        // 2. Order in window (Monday Oct 5 - Today)
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0002",
            VendorName = "Vendor B",
            ExpectedDate = new DateTime(2026, 10, 5),
            ReceivingStatus = "Scheduled",
            IsStructural = false
        });

        // 3. Order in window (Tuesday Oct 6 - Tomorrow)
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0003",
            VendorName = "Vendor C",
            ExpectedDate = new DateTime(2026, 10, 6),
            ReceivingStatus = "Scheduled",
            IsStructural = false
        });

        // 4. Order out of window - Past Due (Sept 28)
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0004",
            VendorName = "Vendor D",
            ExpectedDate = new DateTime(2026, 9, 28),
            ReceivingStatus = "Scheduled",
            IsStructural = false
        });

        // 5. Order out of window - Next week (Oct 13)
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0005",
            VendorName = "Vendor E",
            ExpectedDate = new DateTime(2026, 10, 13),
            ReceivingStatus = "Scheduled",
            IsStructural = false
        });

        // 6. Structural Steel order in window (Must be excluded by domain invariant)
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0006",
            VendorName = "Steel Vendor",
            ExpectedDate = new DateTime(2026, 10, 5),
            ReceivingStatus = "Scheduled",
            IsStructural = true
        });

        // 7. Already fully received order in window (Must be excluded)
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0007",
            VendorName = "Vendor G",
            ExpectedDate = new DateTime(2026, 10, 5),
            ReceivingStatus = "Received",
            IsStructural = false
        });

        await db.SaveChangesAsync();

        await model.OnGetAsync();

        // Orders list should only contain the 3 valid non-structural open orders in window
        Assert.Equal(3, model.Orders.Count);
        Assert.Contains(model.Orders, o => o.PoNumber == "0001");
        Assert.Contains(model.Orders, o => o.PoNumber == "0002");
        Assert.Contains(model.Orders, o => o.PoNumber == "0003");

        // KPI assertions
        Assert.Equal(5, model.TotalOpenOrders); // PO 1 to 5 (excludes structural & received)
        Assert.Equal(3, model.TotalWindowOrders);
        Assert.Equal(1, model.PastDueCount); // PO 0004
        Assert.Equal(1, model.NextWeekCount); // PO 0005
    }

    [Fact]
    public async Task OnGetAsync_PastDueViewMode_ShowsOnlyUnlandedPastDueOrders()
    {
        var (model, db) = CreateModel(nameof(OnGetAsync_PastDueViewMode_ShowsOnlyUnlandedPastDueOrders));
        await using var _ = db;

        model.ReferenceDateStr = "2026-10-05";
        model.ViewMode = "pastdue";

        // Unlanded past due order
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0010",
            ExpectedDate = new DateTime(2026, 9, 25),
            HasLandedInYard = false,
            ReceivingStatus = "Past Due"
        });

        // Landed past due order (should be excluded from past due view and count)
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0011",
            ExpectedDate = new DateTime(2026, 9, 25),
            HasLandedInYard = true,
            YardStatus = "Landed in Yard",
            ReceivingStatus = "Pending Inspection"
        });

        await db.SaveChangesAsync();

        await model.OnGetAsync();

        Assert.Single(model.Orders);
        Assert.Equal("0010", model.Orders[0].PoNumber);
        Assert.Equal(1, model.PastDueCount);
        Assert.Equal(1, model.LandedInYardCount);
    }

    [Fact]
    public async Task OnGetAsync_GlobalJpSearch_FindsOrdersOutsideThreeDayWindow()
    {
        var (model, db) = CreateModel(nameof(OnGetAsync_GlobalJpSearch_FindsOrdersOutsideThreeDayWindow));
        await using var _ = db;

        model.ReferenceDateStr = "2026-10-05";
        model.ViewMode = "3day"; // Even if 3day view is active, SearchTerm overrides window
        model.SearchTerm = "251078C0435";

        // Order far in future (Nov 15) matching JpKey
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Comco Pipe",
            ExpectedDate = new DateTime(2026, 11, 15),
            ReceivingStatus = "Scheduled"
        });

        // Another order far in future not matching
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0999",
            VendorName = "Other Vendor",
            ExpectedDate = new DateTime(2026, 11, 15),
            ReceivingStatus = "Scheduled"
        });

        await db.SaveChangesAsync();

        await model.OnGetAsync();

        Assert.True(model.IsJpSearchActive);
        Assert.False(model.IsSearchNotFound);
        Assert.Single(model.Orders);
        Assert.Equal("0435", model.Orders[0].PoNumber);
    }

    [Fact]
    public async Task OnGetAsync_SearchNotFound_SetsFlagWhenNoMatch()
    {
        var (model, db) = CreateModel(nameof(OnGetAsync_SearchNotFound_SetsFlagWhenNoMatch));
        await using var _ = db;

        model.ReferenceDateStr = "2026-10-05";
        model.SearchTerm = "NONEXISTENT-PO";

        db.ExpectedOrders.Add(new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0435",
            ExpectedDate = new DateTime(2026, 10, 5),
            ReceivingStatus = "Scheduled"
        });

        await db.SaveChangesAsync();

        await model.OnGetAsync();

        Assert.True(model.IsJpSearchActive);
        Assert.True(model.IsSearchNotFound);
        Assert.Empty(model.Orders);
    }

    [Fact]
    public async Task OnPostAcceptShipmentAsync_TransitionsExpectedOrder_AndCreatesVerifiedReceivingEntry()
    {
        var (model, db) = CreateModel(nameof(OnPostAcceptShipmentAsync_TransitionsExpectedOrder_AndCreatesVerifiedReceivingEntry));
        await using var _ = db;

        var order = new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Comco Pipe & Supply",
            LoadType = "Valves",
            ClientName = "CNRL",
            ProjectManager = "PM Dave",
            ExpectedDate = new DateTime(2026, 10, 5),
            ReceivingStatus = "Scheduled",
            HasLandedInYard = false
        };
        db.ExpectedOrders.Add(order);
        await db.SaveChangesAsync();

        var result = await model.OnPostAcceptShipmentAsync(
            expectedOrderId: order.Id,
            packingSlipNumber: "PS-8899",
            bolNumber: "BOL-1234",
            palletCount: 2,
            crateCount: 1,
            boxCount: 5,
            selectedLoadType: "Valves",
            stagingLocation: "Yard Laydown B-2",
            shipmentPhoto: null,
            checkInNotes: "Gate check complete, intact pallets"
        );

        Assert.IsType<RedirectToPageResult>(result);

        // Verify ExpectedOrder transition
        var updatedOrder = await db.ExpectedOrders.FindAsync(order.Id);
        Assert.NotNull(updatedOrder);
        Assert.True(updatedOrder.HasLandedInYard);
        Assert.Equal("Landed in Yard", updatedOrder.YardStatus);
        Assert.Equal("Pending Inspection", updatedOrder.ReceivingStatus);
        Assert.Equal("PS-8899", updatedOrder.PackingSlipNumber);
        Assert.Equal("BOL-1234", updatedOrder.BolNumber);
        Assert.Equal("Yard Laydown B-2", updatedOrder.StagingLocation);
        Assert.Equal(2, updatedOrder.PalletCount);
        Assert.Equal(1, updatedOrder.CrateCount);
        Assert.Equal(5, updatedOrder.BoxCount);
        Assert.NotNull(updatedOrder.ActualArrivalDate);

        // Verify ReceivingLogEntry creation
        var receivingEntry = await db.ReceivingLogs.FirstOrDefaultAsync(r => r.ExpectedOrderId == order.Id);
        Assert.NotNull(receivingEntry);
        Assert.Equal("251078C0435", receivingEntry.JpKey);
        Assert.Equal("251078C", receivingEntry.JobNumber);
        Assert.Equal("0435", receivingEntry.PoNumber);
        Assert.Equal("Comco Pipe & Supply", receivingEntry.VendorName);
        Assert.Equal("PS-8899", receivingEntry.PackingSlipNumber);
        Assert.Equal("BOL-1234", receivingEntry.BolNumber);
        Assert.Equal(2, receivingEntry.PalletCount);
        Assert.Equal(1, receivingEntry.CrateCount);
        Assert.Equal(5, receivingEntry.BoxCount);
        Assert.Equal("Valves", receivingEntry.LoadType);
        Assert.Equal("Yard Laydown B-2", receivingEntry.StagingLocation);
        Assert.Equal("Landed - Pending Inspection", receivingEntry.Status);
        Assert.True(receivingEntry.IsAdminVerified);
        Assert.Equal("CNRL", receivingEntry.ClientName);
        Assert.Equal("PM Dave", receivingEntry.ProjectManager);
        Assert.Equal("Gate check complete, intact pallets", receivingEntry.Notes);

        // TempData verification
        Assert.NotNull(model.TempData["SuccessMessage"]);
        Assert.Equal(receivingEntry.Id, model.TempData["NewReceivingId"]);
    }

    [Fact]
    public async Task OnPostCreateNewShipmentAsync_CreatesUnscheduledReceivingEntry_PendingAdminVerification()
    {
        var (model, db) = CreateModel(nameof(OnPostCreateNewShipmentAsync_CreatesUnscheduledReceivingEntry_PendingAdminVerification));
        await using var _ = db;

        var result = await model.OnPostCreateNewShipmentAsync(
            vendorName: "Fastenal Canada",
            poNumber: "9912",
            jobNumber: "251078C",
            packingSlipNumber: "PS-FAST-01",
            bolNumber: "BOL-FAST-01",
            palletCount: 1,
            crateCount: 0,
            boxCount: 10,
            loadType: "Fasteners / Studs & Gaskets",
            stagingLocation: "Staging Bay 1",
            shipmentPhoto: null,
            notes: "Unscheduled arrival delivered by hotshot"
        );

        Assert.IsType<RedirectToPageResult>(result);

        var entry = await db.ReceivingLogs.FirstOrDefaultAsync(r => r.PoNumber == "9912");
        Assert.NotNull(entry);
        Assert.Equal("251078C9912", entry.JpKey);
        Assert.Equal("251078C", entry.JobNumber);
        Assert.Equal("9912", entry.PoNumber);
        Assert.Equal("Fastenal Canada", entry.VendorName);
        Assert.Equal("PS-FAST-01", entry.PackingSlipNumber);
        Assert.Equal("BOL-FAST-01", entry.BolNumber);
        Assert.Equal(1, entry.PalletCount);
        Assert.Equal(0, entry.CrateCount);
        Assert.Equal(10, entry.BoxCount);
        Assert.Equal("Fasteners / Studs & Gaskets", entry.LoadType);
        Assert.Equal("Staging Bay 1", entry.StagingLocation);
        Assert.Equal("Pending Admin Verification", entry.Status);
        Assert.False(entry.IsAdminVerified);
        Assert.Equal("Unscheduled arrival delivered by hotshot", entry.Notes);

        Assert.NotNull(model.TempData["WarningMessage"]);
        Assert.Equal(entry.Id, model.TempData["NewReceivingId"]);
    }

    [Fact]
    public async Task OnPostCreateNewShipmentAsync_WithNullJob_UsesUnknownPrefixForJpKey()
    {
        var (model, db) = CreateModel(nameof(OnPostCreateNewShipmentAsync_WithNullJob_UsesUnknownPrefixForJpKey));
        await using var _ = db;

        var result = await model.OnPostCreateNewShipmentAsync(
            vendorName: "Unknown Vendor",
            poNumber: "7777",
            jobNumber: null,
            packingSlipNumber: "PS-777",
            bolNumber: "BOL-777",
            palletCount: 1,
            crateCount: 0,
            boxCount: 0,
            loadType: "Miscellaneous",
            stagingLocation: "Yard Gate",
            shipmentPhoto: null,
            notes: "No job number listed on packing slip"
        );

        Assert.IsType<RedirectToPageResult>(result);

        var entry = await db.ReceivingLogs.FirstOrDefaultAsync(r => r.PoNumber == "7777");
        Assert.NotNull(entry);
        Assert.Equal("UNKNOWN-7777", entry.JpKey);
        Assert.Null(entry.JobNumber);
        Assert.False(entry.IsAdminVerified);
        Assert.Equal("Pending Admin Verification", entry.Status);
    }

    [Fact]
    public void Badges_ReturnExpectedClassesAndText()
    {
        var (model, db) = CreateModel(nameof(Badges_ReturnExpectedClassesAndText));

        model.ReferenceDate = new DateTime(2026, 10, 5);
        model.YesterdayBusinessDay = new DateTime(2026, 10, 2);
        model.TomorrowBusinessDay = new DateTime(2026, 10, 6);

        // Date badges
        Assert.Equal("Date Pending", model.GetRelativeDateBadge(null));
        Assert.Equal("Today", model.GetRelativeDateBadge(new DateTime(2026, 10, 5)));
        Assert.Equal("Yesterday", model.GetRelativeDateBadge(new DateTime(2026, 10, 2)));
        Assert.Equal("Tomorrow", model.GetRelativeDateBadge(new DateTime(2026, 10, 6)));
        Assert.Equal("2d past window", model.GetRelativeDateBadge(new DateTime(2026, 9, 30)));
        Assert.Equal("In 5d", model.GetRelativeDateBadge(new DateTime(2026, 10, 10)));

        // Load type badge classes
        Assert.Equal("badge-valves", model.GetLoadTypeBadgeClass("Valves"));
        Assert.Equal("badge-flanges", model.GetLoadTypeBadgeClass("Flanges & Fittings"));
        Assert.Equal("badge-pipe", model.GetLoadTypeBadgeClass("Pipe Spools"));
        Assert.Equal("badge-sng", model.GetLoadTypeBadgeClass("Studs and Gaskets"));
        Assert.Equal("badge-supports", model.GetLoadTypeBadgeClass("Pipe Supports"));
        Assert.Equal("badge-electrical", model.GetLoadTypeBadgeClass("Electrical"));
        Assert.Equal("badge-instrumentation", model.GetLoadTypeBadgeClass("Instrumentation"));
        Assert.Equal("badge-default", model.GetLoadTypeBadgeClass("Tools & Consumables"));
    }
}
