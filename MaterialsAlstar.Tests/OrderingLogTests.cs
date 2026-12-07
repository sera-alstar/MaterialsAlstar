using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Pages;
using MaterialsAlstar.Services;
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

    private (OrderingLogModel model, AppDbContext db) CreateModel(
        string dbName,
        string personaId = "dev-admin",
        string? activeClient = null,
        string? activeJob = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;

        var db = new AppDbContext(options);
        return CreateModelWithDb(db, personaId, activeClient, activeJob);
    }

    private (OrderingLogModel model, AppDbContext db) CreateModelWithDb(
        AppDbContext db,
        string personaId = "dev-admin",
        string? activeClient = null,
        string? activeJob = null)
    {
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

        var personaService = new UserPersonaService(personaId, true, activeClient, activeJob);
        var model = new OrderingLogModel(db, env, personaService)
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
            stagingLocation: "1W Pad",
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
        Assert.Equal("1W Pad", updatedOrder.StagingLocation);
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
        Assert.Equal("1W Pad", receivingEntry.StagingLocation);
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
            stagingLocation: "2W Tent",
            shipmentPhoto: null,
            notes: "Unscheduled arrival delivered by hotshot"
        );

        Assert.IsType<RedirectToPageResult>(result);

        var entry = await db.ReceivingLogs.FirstOrDefaultAsync(r => r.PoNumber == "9912");
        Assert.NotNull(entry);
        Assert.Equal("251078C9912", entry.JpKey);
        Assert.Equal("251078", entry.JobNumber);
        Assert.Equal("C", entry.OrderSuffix);
        Assert.Equal("9912", entry.PoNumber);
        Assert.Equal("Fastenal Canada", entry.VendorName);
        Assert.Equal("PS-FAST-01", entry.PackingSlipNumber);
        Assert.Equal("BOL-FAST-01", entry.BolNumber);
        Assert.Equal(1, entry.PalletCount);
        Assert.Equal(0, entry.CrateCount);
        Assert.Equal(10, entry.BoxCount);
        Assert.Equal("Fasteners / Studs & Gaskets", entry.LoadType);
        Assert.Equal("2W Tent", entry.StagingLocation);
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
            stagingLocation: "Walkway",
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
        Assert.Equal("badge-default", model.GetLoadTypeBadgeClass(null));
    }

    [Fact]
    public async Task OnGetAsync_YardPersonaScoping_IsolatesYardsAcrossAllKpisAndSearch()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(nameof(OnGetAsync_YardPersonaScoping_IsolatesYardsAcrossAllKpisAndSearch))
            .Options;

        await using var db = new AppDbContext(options);

        db.ExpectedOrders.AddRange(
            new ExpectedOrder
            {
                JobNumber = "251078C",
                PoNumber = "1001",
                VendorName = "North Vendor",
                DestinationYard = "Shep North",
                ExpectedDate = new DateTime(2026, 10, 5),
                ReceivingStatus = "Not Received"
            },
            new ExpectedOrder
            {
                JobNumber = "251078C",
                PoNumber = "2001",
                VendorName = "South Vendor",
                DestinationYard = "Shep South",
                ExpectedDate = new DateTime(2026, 10, 5),
                ReceivingStatus = "Not Received"
            },
            new ExpectedOrder
            {
                JobNumber = "251078C",
                PoNumber = "2002",
                VendorName = "South Past Due Vendor",
                DestinationYard = "Shep South",
                ExpectedDate = new DateTime(2026, 9, 25),
                ReceivingStatus = "Not Received"
            },
            new ExpectedOrder
            {
                JobNumber = "251078C",
                PoNumber = "3001",
                VendorName = "Fulton Vendor",
                DestinationYard = "Fulton",
                ExpectedDate = new DateTime(2026, 10, 5),
                ReceivingStatus = "Not Received"
            },
            new ExpectedOrder
            {
                JobNumber = "251078C",
                PoNumber = "4001",
                VendorName = "Leduc Vendor",
                DestinationYard = "Leduc",
                ExpectedDate = new DateTime(2026, 10, 5),
                ReceivingStatus = "Not Received"
            }
        );
        await db.SaveChangesAsync();

        // 1. Shep South worker sees ONLY Shep South orders in KPIs and table
        var (southModel, _) = CreateModelWithDb(db, "shep-south");
        southModel.ReferenceDateStr = "2026-10-05";
        southModel.ViewMode = "3day";
        await southModel.OnGetAsync();

        Assert.False(southModel.IsDevAdmin);
        Assert.Equal("Shep South", southModel.CurrentPersona.AssignedYard);
        Assert.Equal(2, southModel.TotalOpenOrders);
        Assert.Equal(1, southModel.TotalWindowOrders);
        Assert.Equal(1, southModel.PastDueCount);
        Assert.Single(southModel.Orders);
        Assert.Equal("2001", southModel.Orders[0].PoNumber);

        // 2. Global JP Key search for a Shep North PO MUST NOT leak to Shep South worker
        var (southSearchModel, _) = CreateModelWithDb(db, "shep-south");
        southSearchModel.ReferenceDateStr = "2026-10-05";
        southSearchModel.SearchTerm = "251078C1001";
        await southSearchModel.OnGetAsync();

        Assert.True(southSearchModel.IsJpSearchActive);
        Assert.True(southSearchModel.IsSearchNotFound);
        Assert.Empty(southSearchModel.Orders);

        // 3. Fulton & Leduc personas stay isolated to their respective yards
        var (fultonModel, _) = CreateModelWithDb(db, "fulton");
        fultonModel.ReferenceDateStr = "2026-10-05";
        await fultonModel.OnGetAsync();
        Assert.Single(fultonModel.Orders);
        Assert.Equal("3001", fultonModel.Orders[0].PoNumber);

        var (leducModel, _) = CreateModelWithDb(db, "leduc");
        leducModel.ReferenceDateStr = "2026-10-05";
        await leducModel.OnGetAsync();
        Assert.Single(leducModel.Orders);
        Assert.Equal("4001", leducModel.Orders[0].PoNumber);
    }

    [Fact]
    public async Task OnGetAsync_DevAdmin_SeesAllFourYards_AndCanNarrowWithYardFilter()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(nameof(OnGetAsync_DevAdmin_SeesAllFourYards_AndCanNarrowWithYardFilter))
            .Options;

        await using var db = new AppDbContext(options);

        db.ExpectedOrders.AddRange(
            new ExpectedOrder { JobNumber = "251078C", PoNumber = "1001", DestinationYard = "Shep North", ExpectedDate = new DateTime(2026, 10, 5) },
            new ExpectedOrder { JobNumber = "251078C", PoNumber = "2001", DestinationYard = "Shep South", ExpectedDate = new DateTime(2026, 10, 5) },
            new ExpectedOrder { JobNumber = "251078C", PoNumber = "3001", DestinationYard = "Fulton", ExpectedDate = new DateTime(2026, 10, 5) },
            new ExpectedOrder { JobNumber = "251078C", PoNumber = "4001", DestinationYard = "Leduc", ExpectedDate = new DateTime(2026, 10, 5) }
        );
        await db.SaveChangesAsync();

        // Dev Admin without filter sees all 4 yards
        var (adminAll, _) = CreateModelWithDb(db, "dev-admin");
        adminAll.ReferenceDateStr = "2026-10-05";
        await adminAll.OnGetAsync();

        Assert.True(adminAll.IsDevAdmin);
        Assert.Equal(4, adminAll.YardOptions.Count);
        Assert.Equal(4, adminAll.TotalOpenOrders);
        Assert.Equal(4, adminAll.Orders.Count);

        // Dev Admin narrowed with YardFilter = "Fulton"
        var (adminFulton, _) = CreateModelWithDb(db, "dev-admin");
        adminFulton.ReferenceDateStr = "2026-10-05";
        adminFulton.YardFilter = "Fulton";
        await adminFulton.OnGetAsync();

        Assert.Equal(1, adminFulton.TotalOpenOrders);
        Assert.Single(adminFulton.Orders);
        Assert.Equal("3001", adminFulton.Orders[0].PoNumber);
    }

    [Fact]
    public async Task OnGetAsync_InterYardTransfer_AppearsImmediatelyInDestination3DayWindow_RegardlessOfReferenceDate()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(nameof(OnGetAsync_InterYardTransfer_AppearsImmediatelyInDestination3DayWindow_RegardlessOfReferenceDate))
            .Options;

        await using var db = new AppDbContext(options);

        var bol = new BillOfLading
        {
            BolNumber = "AO26.BOL501",
            JobNumber = "251078C",
            OriginYard = "Shep North",
            DestinationYard = "Shep South",
            Status = "Signed & Dispatched"
        };
        db.BillsOfLading.Add(bol);
        await db.SaveChangesAsync();

        // Newly signed inter-yard truck arrives Today (DateTime.Today), while demo ReferenceDate is Oct 5, 2026
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "AO26.BOL501",
            BolNumber = "AO26.BOL501",
            PackingSlipNumber = "AO26.BOL501",
            VendorName = "Alstar Yard Transfer (Shep North)",
            OriginYard = "Shep North",
            DestinationYard = "Shep South",
            SourceBolId = bol.Id,
            ShipmentNature = "Inter-Yard Transfer",
            ExpectedDate = DateTime.Today,
            HasLandedInYard = false,
            ReceivingStatus = "Not Received"
        });
        await db.SaveChangesAsync();

        // Shep South sees it immediately in 3-day window
        var (southModel, _) = CreateModelWithDb(db, "shep-south");
        southModel.ReferenceDateStr = "2026-10-05";
        southModel.ViewMode = "3day";
        await southModel.OnGetAsync();

        Assert.Equal(1, southModel.TotalWindowOrders);
        Assert.Single(southModel.Orders);
        Assert.True(southModel.Orders[0].IsInterYardTransfer);
        Assert.Equal("Shep North", southModel.Orders[0].OriginYard);
        Assert.Equal(bol.Id, southModel.Orders[0].SourceBolId);

        // Shep North (origin) does NOT see it as an incoming order in its Ordering Log
        var (northModel, _) = CreateModelWithDb(db, "shep-north");
        northModel.ReferenceDateStr = "2026-10-05";
        northModel.ViewMode = "3day";
        await northModel.OnGetAsync();
        Assert.Empty(northModel.Orders);
    }

    [Fact]
    public async Task OnPostAcceptShipmentAsync_InterYardOrder_CarriesYardMetadata_AndPreHydratesInspectionLinesFromBol()
    {
        var (model, db) = CreateModel(
            nameof(OnPostAcceptShipmentAsync_InterYardOrder_CarriesYardMetadata_AndPreHydratesInspectionLinesFromBol),
            "shep-south");
        await using var _ = db;

        var bol = new BillOfLading
        {
            BolNumber = "AO26.BOL777",
            JobNumber = "251078C",
            OriginYard = "Shep North",
            DestinationYard = "Shep South",
            Status = "Signed & Dispatched"
        };
        db.BillsOfLading.Add(bol);
        await db.SaveChangesAsync();

        var bolLine1 = new BolLineItem
        {
            BillOfLadingId = bol.Id,
            BolNumber = bol.BolNumber,
            BomId = "VLV-101",
            Description = "4\" 300# RF Gate Valve",
            Quantity = 3,
            Unit = "EA",
            HeatNumber = "HT-9981A",
            SerialOrTagNumber = "SN-4401",
            Notes = "Handle carefully"
        };
        var bolLine2 = new BolLineItem
        {
            BillOfLadingId = bol.Id,
            BolNumber = bol.BolNumber,
            BomId = "FLG-202",
            Description = "4\" 300# WN Flange",
            Quantity = 6,
            Unit = "EA",
            HeatNumber = "HT-5510B",
            SerialOrTagNumber = "",
            Notes = ""
        };
        db.BolLineItems.AddRange(bolLine1, bolLine2);

        var order = new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "AO26.BOL777",
            BolNumber = "AO26.BOL777",
            PackingSlipNumber = "AO26.BOL777",
            VendorName = "Alstar Yard Transfer (Shep North)",
            LoadType = "Valves & Flanges",
            OriginYard = "Shep North",
            DestinationYard = "Shep South",
            SourceBolId = bol.Id,
            ShipmentNature = "Inter-Yard Transfer",
            ExpectedDate = DateTime.Today,
            ReceivingStatus = "Not Received"
        };
        db.ExpectedOrders.Add(order);
        await db.SaveChangesAsync();

        // Blank stagingLocation should default to "Walkway"
        var result = await model.OnPostAcceptShipmentAsync(
            expectedOrderId: order.Id,
            packingSlipNumber: "AO26.BOL777",
            bolNumber: "AO26.BOL777",
            palletCount: 1,
            crateCount: 1,
            boxCount: 0,
            selectedLoadType: "Valves & Flanges",
            stagingLocation: "",
            shipmentPhoto: null,
            checkInNotes: "Unloaded at Shep South walkway");

        Assert.IsType<RedirectToPageResult>(result);

        var receivingEntry = await db.ReceivingLogs.FirstOrDefaultAsync(r => r.ExpectedOrderId == order.Id);
        Assert.NotNull(receivingEntry);
        Assert.Equal("Shep South", receivingEntry.YardName);
        Assert.Equal("Shep North", receivingEntry.OriginYard);
        Assert.Equal(bol.Id, receivingEntry.SourceBolId);
        Assert.Equal("Walkway", receivingEntry.StagingLocation);
        Assert.Equal("Landed - Pending Inspection", receivingEntry.Status);
        Assert.True(receivingEntry.IsAdminVerified);

        var inspectionLines = await db.InspectionLines
            .Where(l => l.ReceivingLogEntryId == receivingEntry.Id)
            .OrderBy(l => l.PoLineNumber)
            .ToListAsync();

        Assert.Equal(2, inspectionLines.Count);

        Assert.Equal("1.00", inspectionLines[0].PoLineNumber);
        Assert.Equal("VLV-101", inspectionLines[0].BomId);
        Assert.Equal("4\" 300# RF Gate Valve", inspectionLines[0].ItemDescription);
        Assert.Equal(3, inspectionLines[0].QuantityOrdered);
        Assert.Equal(3, inspectionLines[0].QuantityDue);
        Assert.Equal(3, inspectionLines[0].QuantityReceivedThisShipment);
        Assert.Equal("EA", inspectionLines[0].UnitOfMeasure);
        Assert.Equal("HT-9981A", inspectionLines[0].HeatNumber);
        Assert.Equal("SN-4401", inspectionLines[0].SerialNumber);
        Assert.Equal("Walkway", inspectionLines[0].StorageLocation);
        Assert.Equal(bolLine1.Id, inspectionLines[0].SourceBolLineItemId);
        Assert.Equal(order.JpKey, inspectionLines[0].JpKey);
        Assert.Equal(order.PoNumber, inspectionLines[0].PoNumber);

        Assert.Equal("2.00", inspectionLines[1].PoLineNumber);
        Assert.Equal("FLG-202", inspectionLines[1].BomId);
        Assert.Equal("HT-5510B", inspectionLines[1].HeatNumber);
        Assert.Equal(6, inspectionLines[1].QuantityDue);
        Assert.Equal(bolLine2.Id, inspectionLines[1].SourceBolLineItemId);
    }

    [Fact]
    public async Task OnPostCreateNewShipmentAsync_StampsDestinationYardFromParameterOrPersona()
    {
        var (southModel, southDb) = CreateModel(
            nameof(OnPostCreateNewShipmentAsync_StampsDestinationYardFromParameterOrPersona) + "_South",
            "shep-south");
        await using var _ = southDb;

        await southModel.OnPostCreateNewShipmentAsync(
            vendorName: "Unscheduled Pipe Co",
            poNumber: "8811",
            jobNumber: "251078C",
            packingSlipNumber: "PS-8811",
            bolNumber: "BOL-8811",
            palletCount: 1,
            crateCount: 0,
            boxCount: 0,
            loadType: "Pipe",
            stagingLocation: "Walkway",
            shipmentPhoto: null,
            notes: "Arrived at Shep South gate");

        var southEntry = await southDb.ReceivingLogs.FirstOrDefaultAsync(r => r.PoNumber == "8811");
        Assert.NotNull(southEntry);
        Assert.Equal("Shep South", southEntry.YardName);

        var (adminModel, adminDb) = CreateModel(
            nameof(OnPostCreateNewShipmentAsync_StampsDestinationYardFromParameterOrPersona) + "_Admin",
            "dev-admin");
        await using var __ = adminDb;

        await adminModel.OnPostCreateNewShipmentAsync(
            vendorName: "Leduc Supply Co",
            poNumber: "8822",
            jobNumber: "251078C",
            packingSlipNumber: "PS-8822",
            bolNumber: "BOL-8822",
            palletCount: 1,
            crateCount: 0,
            boxCount: 0,
            loadType: "Valves",
            stagingLocation: "Walkway",
            shipmentPhoto: null,
            notes: "Admin logged for Leduc",
            destinationYard: "Leduc");

        var leducEntry = await adminDb.ReceivingLogs.FirstOrDefaultAsync(r => r.PoNumber == "8822");
        Assert.NotNull(leducEntry);
        Assert.Equal("Leduc", leducEntry.YardName);
    }

    [Fact]
    public async Task OnPostAcceptShipmentAsync_CrossYardPersona_ReturnsForbid()
    {
        var (model, db) = CreateModel(nameof(OnPostAcceptShipmentAsync_CrossYardPersona_ReturnsForbid), "shep-north");
        await using var _ = db;

        var order = new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "9001",
            VendorName = "South Vendor",
            DestinationYard = "Shep South",
            ReceivingStatus = "Not Received"
        };
        db.ExpectedOrders.Add(order);
        await db.SaveChangesAsync();

        var result = await model.OnPostAcceptShipmentAsync(
            expectedOrderId: order.Id,
            packingSlipNumber: "PS-9001",
            bolNumber: "BOL-9001",
            palletCount: 1,
            crateCount: 0,
            boxCount: 0,
            selectedLoadType: "Valves",
            stagingLocation: "Walkway",
            shipmentPhoto: null,
            checkInNotes: null);

        Assert.IsType<ForbidResult>(result);
        Assert.Empty(await db.ReceivingLogs.ToListAsync());
    }

    [Fact]
    public async Task OnPostCreateNewShipmentAsync_NonAdminCrossYardOverride_ReturnsForbid()
    {
        var (model, db) = CreateModel(nameof(OnPostCreateNewShipmentAsync_NonAdminCrossYardOverride_ReturnsForbid), "shep-south");
        await using var _ = db;

        var result = await model.OnPostCreateNewShipmentAsync(
            vendorName: "Vendor X",
            poNumber: "9002",
            jobNumber: "251078C",
            packingSlipNumber: "PS-9002",
            bolNumber: "BOL-9002",
            palletCount: 1,
            crateCount: 0,
            boxCount: 0,
            loadType: "Pipe",
            stagingLocation: "Walkway",
            shipmentPhoto: null,
            notes: null,
            destinationYard: "Shep North");

        Assert.IsType<ForbidResult>(result);
        Assert.Empty(await db.ReceivingLogs.ToListAsync());
    }

    [Fact]
    public async Task OnPostAcceptShipmentAsync_PartialInterYardReceipt_PreHydratesOnlyRemainingDelta()
    {
        var (model, db) = CreateModel(
            nameof(OnPostAcceptShipmentAsync_PartialInterYardReceipt_PreHydratesOnlyRemainingDelta),
            "shep-south");
        await using var _ = db;

        var bol = new BillOfLading
        {
            BolNumber = "AO26.BOL888",
            JobNumber = "251078C",
            OriginYard = "Shep North",
            DestinationYard = "Shep South",
            Status = "Signed & Dispatched"
        };
        db.BillsOfLading.Add(bol);
        await db.SaveChangesAsync();

        var bolLine1 = new BolLineItem
        {
            BillOfLadingId = bol.Id,
            BolNumber = bol.BolNumber,
            BomId = "VLV-101",
            Description = "4\" Gate Valve",
            Quantity = 6,
            Unit = "EA",
            HeatNumber = "HT-111"
        };
        var bolLine2 = new BolLineItem
        {
            BillOfLadingId = bol.Id,
            BolNumber = bol.BolNumber,
            BomId = "FLG-202",
            Description = "4\" WN Flange",
            Quantity = 3,
            Unit = "EA",
            HeatNumber = "HT-222"
        };
        db.BolLineItems.AddRange(bolLine1, bolLine2);

        var order = new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "AO26.BOL888",
            BolNumber = "AO26.BOL888",
            VendorName = "Alstar Yard Transfer (Shep North)",
            OriginYard = "Shep North",
            DestinationYard = "Shep South",
            SourceBolId = bol.Id,
            HasLandedInYard = true,
            ReceivingStatus = "Partially Received"
        };
        db.ExpectedOrders.Add(order);

        // Prior receiving entry received 4 of 6 on line 1, and all 3 of 3 on line 2
        var priorRec = new ReceivingLogEntry
        {
            JpKey = "251078CAO26.BOL888",
            JobNumber = "251078C",
            PoNumber = "AO26.BOL888",
            VendorName = "Alstar Yard Transfer (Shep North)",
            PackingSlipNumber = "AO26.BOL888",
            BolNumber = "AO26.BOL888",
            YardName = "Shep South",
            OriginYard = "Shep North",
            SourceBolId = bol.Id,
            ExpectedOrderId = order.Id,
            Status = "Complete"
        };
        db.ReceivingLogs.Add(priorRec);
        await db.SaveChangesAsync();

        db.InspectionLines.AddRange(
            new InspectionLineItem
            {
                ReceivingLogEntryId = priorRec.Id,
                SourceBolLineItemId = bolLine1.Id,
                BomId = "VLV-101",
                QuantityOrdered = 6,
                QuantityPreviouslyReceived = 0,
                QuantityDue = 2,
                QuantityReceivedThisShipment = 4
            },
            new InspectionLineItem
            {
                ReceivingLogEntryId = priorRec.Id,
                SourceBolLineItemId = bolLine2.Id,
                BomId = "FLG-202",
                QuantityOrdered = 3,
                QuantityPreviouslyReceived = 0,
                QuantityDue = 0,
                QuantityReceivedThisShipment = 3
            });
        await db.SaveChangesAsync();

        // Second partial accept
        var result = await model.OnPostAcceptShipmentAsync(
            expectedOrderId: order.Id,
            packingSlipNumber: "AO26.BOL888-B",
            bolNumber: "AO26.BOL888",
            palletCount: 1,
            crateCount: 0,
            boxCount: 0,
            selectedLoadType: "Valves",
            stagingLocation: "Walkway",
            shipmentPhoto: null,
            checkInNotes: "Remaining 2 valves arrived");

        Assert.IsType<RedirectToPageResult>(result);

        var secondRec = await db.ReceivingLogs
            .OrderByDescending(r => r.Id)
            .FirstAsync(r => r.Id != priorRec.Id);

        var hydratedLines = await db.InspectionLines
            .Where(il => il.ReceivingLogEntryId == secondRec.Id)
            .ToListAsync();

        // Line 2 (remaining == 0) is skipped; only Line 1 remains with delta 2
        Assert.Single(hydratedLines);
        Assert.Equal(bolLine1.Id, hydratedLines[0].SourceBolLineItemId);
        Assert.Equal(6m, hydratedLines[0].QuantityOrdered);
        Assert.Equal(4m, hydratedLines[0].QuantityPreviouslyReceived);
        Assert.Equal(2m, hydratedLines[0].QuantityDue);
        Assert.Equal(2m, hydratedLines[0].QuantityReceivedThisShipment);
    }

    [Fact]
    public async Task SaveUploadedPhoto_RejectsSvgAndHtmlUploads()
    {
        var (model, db) = CreateModel(nameof(SaveUploadedPhoto_RejectsSvgAndHtmlUploads), "shep-north");
        await using var _ = db;

        var order = new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "9010",
            VendorName = "Comco",
            DestinationYard = "Shep North"
        };
        db.ExpectedOrders.Add(order);
        await db.SaveChangesAsync();

        await using var svgStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("<svg onload='alert(1)'></svg>"));
        var svgFile = new FormFile(svgStream, 0, svgStream.Length, "shipmentPhoto", "xss.svg");

        await model.OnPostAcceptShipmentAsync(
            expectedOrderId: order.Id,
            packingSlipNumber: "PS-9010",
            bolNumber: "BOL-9010",
            palletCount: 1,
            crateCount: 0,
            boxCount: 0,
            selectedLoadType: "Pipe",
            stagingLocation: "Walkway",
            shipmentPhoto: svgFile,
            checkInNotes: null);

        var recSvg = await db.ReceivingLogs.FirstAsync(r => r.ExpectedOrderId == order.Id);
        Assert.Null(recSvg.PhotoPath);
        Assert.Contains("only .jpg, .jpeg, .png, and .webp", model.TempData["WarningMessage"]?.ToString() ?? string.Empty);

        await using var htmlStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("<script>alert(1)</script>"));
        var htmlFile = new FormFile(htmlStream, 0, htmlStream.Length, "shipmentPhoto", "payload.html");

        await model.OnPostCreateNewShipmentAsync(
            vendorName: "Vendor Html",
            poNumber: "9011",
            jobNumber: "251078C",
            packingSlipNumber: "PS-9011",
            bolNumber: "BOL-9011",
            palletCount: 1,
            crateCount: 0,
            boxCount: 0,
            loadType: "Pipe",
            stagingLocation: "Walkway",
            shipmentPhoto: htmlFile,
            notes: null);

        var recHtml = await db.ReceivingLogs.FirstAsync(r => r.PoNumber == "9011");
        Assert.Null(recHtml.PhotoPath);
    }

    [Fact]
    public void GetSafeDriveLink_And_InterYardRelativeBadge_EnforceSafetyAndPolish()
    {
        var (model, _) = CreateModel(nameof(GetSafeDriveLink_And_InterYardRelativeBadge_EnforceSafetyAndPolish));

        // Safe HTTPS spreadsheet URL passes
        Assert.Equal(
            "https://docs.google.com/spreadsheets/d/abc123",
            model.GetSafeDriveLink("  https://docs.google.com/spreadsheets/d/abc123  "));

        // Unsafe URLs are blocked
        Assert.Null(model.GetSafeDriveLink("javascript:alert(1)"));
        Assert.Null(model.GetSafeDriveLink("http://docs.google.com/spreadsheets/d/abc123"));
        Assert.Null(model.GetSafeDriveLink("https://localhost/sheet"));
        Assert.Null(model.GetSafeDriveLink("file:///C:/secret.xlsx"));
        Assert.Null(model.GetSafeDriveLink(""));

        // Inter-yard relative badge shows "Inter-Yard Transit" instead of skewed day offsets
        model.ReferenceDate = new DateTime(2026, 10, 5);
        model.YesterdayBusinessDay = new DateTime(2026, 10, 2);
        model.TomorrowBusinessDay = new DateTime(2026, 10, 6);

        var unlandedInterYard = new ExpectedOrder
        {
            OriginYard = "Shep North",
            DestinationYard = "Shep South",
            ExpectedDate = new DateTime(2026, 11, 21),
            HasLandedInYard = false
        };
        Assert.Equal("Inter-Yard Transit", model.GetOrderRelativeDateBadge(unlandedInterYard));

        unlandedInterYard.HasLandedInYard = true;
        Assert.Equal("In 47d", model.GetOrderRelativeDateBadge(unlandedInterYard));
    }

    [Fact]
    public async Task OnGetAsync_ClientAndJobScope_FiltersOrdersAndKpisAtClientAndJobLevels()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(nameof(OnGetAsync_ClientAndJobScope_FiltersOrdersAndKpisAtClientAndJobLevels))
            .Options;

        await using var db = new AppDbContext(options);

        db.ExpectedOrders.AddRange(
            new ExpectedOrder
            {
                JobNumber = "251078C",
                PoNumber = "0100",
                ClientName = "CNRL",
                VendorName = "CNRL Job1 Vendor",
                DestinationYard = "Shep North",
                ExpectedDate = new DateTime(2026, 10, 5),
                ReceivingStatus = "Not Received"
            },
            new ExpectedOrder
            {
                JobNumber = "251082C",
                PoNumber = "0200",
                ClientName = "CNRL",
                VendorName = "CNRL Job2 Vendor",
                DestinationYard = "Shep North",
                ExpectedDate = new DateTime(2026, 10, 5),
                ReceivingStatus = "Not Received"
            },
            new ExpectedOrder
            {
                JobNumber = "251082C",
                PoNumber = "0201",
                ClientName = "CNRL",
                VendorName = "CNRL Job2 Past Due",
                DestinationYard = "Shep North",
                ExpectedDate = new DateTime(2026, 9, 25),
                ReceivingStatus = "Not Received"
            },
            new ExpectedOrder
            {
                JobNumber = "261073C",
                PoNumber = "0300",
                ClientName = "Cenovus",
                VendorName = "Cenovus Vendor",
                DestinationYard = "Shep North",
                ExpectedDate = new DateTime(2026, 10, 5),
                ReceivingStatus = "Not Received"
            }
        );
        await db.SaveChangesAsync();

        // 1. Client-level view ("CNRL", all jobs): sees 251078C & 251082C, excludes Cenovus (261073C)
        var (cnrlModel, _) = CreateModelWithDb(db, "dev-admin", activeClient: "CNRL", activeJob: null);
        cnrlModel.ReferenceDateStr = "2026-10-05";
        cnrlModel.ViewMode = "3day";
        await cnrlModel.OnGetAsync();

        Assert.Equal(3, cnrlModel.TotalOpenOrders);
        Assert.Equal(2, cnrlModel.TotalWindowOrders);
        Assert.Equal(1, cnrlModel.PastDueCount);
        Assert.Equal(2, cnrlModel.Orders.Count);
        Assert.DoesNotContain(cnrlModel.Orders, o => o.ClientName == "Cenovus");

        // 2. Job-level view ("CNRL" -> "251082C"): sees ONLY 251082C
        var (jobModel, _) = CreateModelWithDb(db, "dev-admin", activeClient: "CNRL", activeJob: "251082C");
        jobModel.ReferenceDateStr = "2026-10-05";
        jobModel.ViewMode = "3day";
        await jobModel.OnGetAsync();

        Assert.Equal(2, jobModel.TotalOpenOrders);
        Assert.Equal(1, jobModel.TotalWindowOrders);
        Assert.Equal(1, jobModel.PastDueCount);
        Assert.Single(jobModel.Orders);
        Assert.Equal("0200", jobModel.Orders[0].PoNumber);

        // 3. Cenovus client view: sees ONLY 261073C
        var (cenovusModel, _) = CreateModelWithDb(db, "dev-admin", activeClient: "Cenovus", activeJob: null);
        cenovusModel.ReferenceDateStr = "2026-10-05";
        cenovusModel.ViewMode = "3day";
        await cenovusModel.OnGetAsync();

        Assert.Equal(1, cenovusModel.TotalOpenOrders);
        Assert.Single(cenovusModel.Orders);
        Assert.Equal("0300", cenovusModel.Orders[0].PoNumber);
    }

    [Fact]
    public async Task OnGetAsync_ColumnHeaderSorting_TogglesAscAndDescAcrossColumns()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(nameof(OnGetAsync_ColumnHeaderSorting_TogglesAscAndDescAcrossColumns))
            .Options;

        await using var db = new AppDbContext(options);

        db.ExpectedOrders.AddRange(
            new ExpectedOrder
            {
                JobNumber = "251078C",
                PoNumber = "0300",
                VendorName = "Beta Supplies",
                PackingSlipNumber = "PS-20",
                LoadType = "Valves",
                ExpectedDate = new DateTime(2026, 10, 6),
                ReceivingStatus = "Pending Inspection",
                HasLandedInYard = true
            },
            new ExpectedOrder
            {
                JobNumber = "251078C",
                PoNumber = "0100",
                VendorName = "Alpha Pipe",
                PackingSlipNumber = "PS-30",
                LoadType = "Pipe",
                ExpectedDate = new DateTime(2026, 10, 2),
                ReceivingStatus = "Not Received",
                HasLandedInYard = false
            },
            new ExpectedOrder
            {
                JobNumber = "251078C",
                PoNumber = "0200",
                VendorName = "Gamma Flanges",
                PackingSlipNumber = "PS-10",
                LoadType = "Flanges",
                ExpectedDate = new DateTime(2026, 10, 5),
                ReceivingStatus = "Partially Received",
                HasLandedInYard = false
            }
        );
        await db.SaveChangesAsync();

        // 1. Sort by Vendor Asc
        var (vendorAsc, _) = CreateModelWithDb(db);
        vendorAsc.ReferenceDateStr = "2026-10-05";
        vendorAsc.SortBy = "vendor";
        vendorAsc.SortDir = "asc";
        await vendorAsc.OnGetAsync();

        Assert.Equal(new[] { "Alpha Pipe", "Beta Supplies", "Gamma Flanges" }, vendorAsc.Orders.Select(o => o.VendorName).ToArray());
        Assert.Equal("▲", vendorAsc.SortIndicator("vendor"));
        Assert.Equal("desc", vendorAsc.NextSortDir("vendor"));
        Assert.Equal("asc", vendorAsc.NextSortDir("po"));

        // 2. Sort by Vendor Desc
        var (vendorDesc, _) = CreateModelWithDb(db);
        vendorDesc.ReferenceDateStr = "2026-10-05";
        vendorDesc.SortBy = "vendor";
        vendorDesc.SortDir = "desc";
        await vendorDesc.OnGetAsync();

        Assert.Equal(new[] { "Gamma Flanges", "Beta Supplies", "Alpha Pipe" }, vendorDesc.Orders.Select(o => o.VendorName).ToArray());
        Assert.Equal("▼", vendorDesc.SortIndicator("vendor"));
        Assert.Equal("asc", vendorDesc.NextSortDir("vendor"));

        // 3. Sort by PO Desc
        var (poDesc, _) = CreateModelWithDb(db);
        poDesc.ReferenceDateStr = "2026-10-05";
        poDesc.SortBy = "po";
        poDesc.SortDir = "desc";
        await poDesc.OnGetAsync();

        Assert.Equal(new[] { "0300", "0200", "0100" }, poDesc.Orders.Select(o => o.PoNumber).ToArray());

        // 4. Sort by Expected Date Asc
        var (dateAsc, _) = CreateModelWithDb(db);
        dateAsc.ReferenceDateStr = "2026-10-05";
        dateAsc.SortBy = "expected";
        dateAsc.SortDir = "asc";
        await dateAsc.OnGetAsync();

        Assert.Equal(new[] { "0100", "0200", "0300" }, dateAsc.Orders.Select(o => o.PoNumber).ToArray());
    }

    [Fact]
    public void OrderingMockDataSeeder_CoversAll25Jobs4YardsAndActiveInterYardBols()
    {
        var refDate = new DateTime(2026, 10, 5);
        var templates = ActiveJobsCatalog.GetInterYardTransferTemplates("26");

        var seededBols = new List<BillOfLading>();
        int nextBolId = 100;
        foreach (var tpl in templates)
        {
            seededBols.Add(new BillOfLading
            {
                Id = nextBolId++,
                BolNumber = tpl.BolNumber,
                JobNumber = tpl.JobNumber,
                OriginYard = tpl.OriginYard,
                DestinationYard = tpl.DestinationYard,
                Type = "Shiploose",
                Status = "Signed & Dispatched",
                PalletCount = 1,
                CrateCount = 0,
                DateCreated = refDate
            });
        }

        // Draft / Ready-for-Driver / External BOLs MUST NOT generate incoming ExpectedOrders
        seededBols.Add(new BillOfLading
        {
            Id = 901,
            BolNumber = "AO26.BOL199",
            JobNumber = "261037C",
            OriginYard = "Shep North",
            DestinationYard = "Shep South",
            Status = "Ready for Driver",
            DateCreated = refDate
        });
        seededBols.Add(new BillOfLading
        {
            Id = 902,
            BolNumber = "AO26.BOL198",
            JobNumber = "261037C",
            OriginYard = "Shep North",
            DestinationYard = null,
            ShipTo = "CONOCO",
            Status = "Signed & Dispatched",
            DateCreated = refDate
        });

        var orders = OrderingMockDataSeeder.BuildActiveJobsMockOrders(seededBols, refDate);

        Assert.All(orders, o =>
        {
            Assert.Equal(0, o.Id);
            Assert.False(o.IsStructural);
        });

        // All 25 ActiveJobsCatalog jobs covered
        var seededJobs = orders.Select(o => o.JobNumber).Distinct(StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.All(ActiveJobsCatalog.Jobs, j => Assert.Contains(j.JobNumber, seededJobs));

        // All 4 yards covered
        foreach (var yard in UserPersonaService.AllYards)
        {
            Assert.Contains(orders, o => string.Equals(o.DestinationYard, yard, StringComparison.OrdinalIgnoreCase));
        }

        // Mix of statuses across vendor orders
        Assert.Contains(orders, o => !o.IsInterYardTransfer && !o.HasLandedInYard && o.ExpectedDate == refDate);
        Assert.Contains(orders, o => !o.IsInterYardTransfer && !o.HasLandedInYard && o.ExpectedDate < refDate.AddDays(-3));
        Assert.Contains(orders, o => !o.IsInterYardTransfer && !o.HasLandedInYard && o.ExpectedDate > refDate.AddDays(4));
        Assert.Contains(orders, o => !o.IsInterYardTransfer && o.HasLandedInYard && o.ReceivingStatus == "Pending Inspection");
        Assert.Contains(orders, o => !o.IsInterYardTransfer && o.HasLandedInYard && o.ReceivingStatus == "OS&D / Backorder");

        // Inter-yard BOLs: BOL101..BOL104 active In Transit, BOL105 Received, Draft/Ready/External excluded
        var interYardOrders = orders.Where(o => o.IsInterYardTransfer).ToList();
        Assert.Equal(5, interYardOrders.Count);
        Assert.DoesNotContain(interYardOrders, o => o.BolNumber == "AO26.BOL199");
        Assert.DoesNotContain(interYardOrders, o => o.BolNumber == "AO26.BOL198");

        var bol101Order = interYardOrders.Single(o => o.BolNumber == "BOL-261037-SN-SS-0001");
        Assert.False(bol101Order.HasLandedInYard);
        Assert.Equal("Not Received", bol101Order.ReceivingStatus);
        Assert.Equal("CONOCO", bol101Order.ClientName);
        Assert.Equal("Shep North", bol101Order.OriginYard);
        Assert.Equal("Shep South", bol101Order.DestinationYard);

        var bol105Order = interYardOrders.Single(o => o.BolNumber == "BOL-251071-F-SN-0001");
        Assert.True(bol105Order.HasLandedInYard);
        Assert.Equal("Landed in Yard", bol105Order.YardStatus);
        Assert.Equal("Received", bol105Order.ReceivingStatus);
        Assert.Equal("Suncor", bol105Order.ClientName);
    }

    [Fact]
    public async Task OnGetAsync_FiltersAcrossAll7ClientsAndAll4YardPersonas()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(nameof(OnGetAsync_FiltersAcrossAll7ClientsAndAll4YardPersonas))
            .Options;

        await using var db = new AppDbContext(options);

        var refDate = new DateTime(2026, 10, 5);
        var orders = OrderingMockDataSeeder.BuildActiveJobsMockOrders(Array.Empty<BillOfLading>(), refDate);
        db.ExpectedOrders.AddRange(orders);
        await db.SaveChangesAsync();

        // Verify all 7 clients filter strictly to their jobs
        var expectedClients = new[] { "CONOCO", "Enbridge", "CNRL", "Cenovus", "AltaGas", "AOC", "Suncor" };
        foreach (var client in expectedClients)
        {
            var (clientModel, _) = CreateModelWithDb(db, "dev-admin", activeClient: client, activeJob: null);
            clientModel.ReferenceDateStr = "2026-10-05";
            clientModel.ViewMode = "all";
            await clientModel.OnGetAsync();

            Assert.NotEmpty(clientModel.Orders);
            Assert.All(clientModel.Orders, o => Assert.Equal(client, o.ClientName, ignoreCase: true));
        }

        // Verify all 4 yard personas isolate to their own DestinationYard
        var personaYards = new (string PersonaId, string Yard)[]
        {
            ("shep-north", "Shep North"),
            ("shep-south", "Shep South"),
            ("fulton", "Fulton"),
            ("leduc", "Leduc")
        };

        foreach (var (personaId, yard) in personaYards)
        {
            var (yardModel, _) = CreateModelWithDb(db, personaId);
            yardModel.ReferenceDateStr = "2026-10-05";
            yardModel.ViewMode = "all";
            await yardModel.OnGetAsync();

            Assert.NotEmpty(yardModel.Orders);
            Assert.All(yardModel.Orders, o => Assert.Equal(yard, o.DestinationYard, ignoreCase: true));
        }
    }

    [Fact]
    public async Task OnPostAcceptShipmentAsync_NonCnrlConocoInterYardTransfer_CreatesReceivingEntryAndHydratesLines()
    {
        var (model, db) = CreateModel(
            nameof(OnPostAcceptShipmentAsync_NonCnrlConocoInterYardTransfer_CreatesReceivingEntryAndHydratesLines),
            "shep-south");
        await using var _ = db;

        var refDate = new DateTime(2026, 10, 5);
        var conocoTpl = ActiveJobsCatalog.GetInterYardTransferTemplates("26")
            .First(t => t.JobNumber == "261037" && t.ClientName == "CONOCO");

        var bol = new BillOfLading
        {
            BolNumber = conocoTpl.BolNumber,
            JobNumber = conocoTpl.JobNumber,
            OriginYard = conocoTpl.OriginYard,
            DestinationYard = conocoTpl.DestinationYard,
            Type = "Shiploose",
            Status = "Signed & Dispatched",
            PalletCount = 1,
            CrateCount = 0,
            DateCreated = refDate,
            LineItems =
            {
                new BolLineItem
                {
                    BolNumber = conocoTpl.BolNumber,
                    BomId = conocoTpl.BomId,
                    Description = conocoTpl.Description,
                    Category = conocoTpl.Category,
                    Quantity = conocoTpl.Quantity,
                    Unit = conocoTpl.Unit,
                    HeatNumber = conocoTpl.HeatNumber,
                    SourceLocation = conocoTpl.SourceLocation
                }
            }
        };
        db.BillsOfLading.Add(bol);
        await db.SaveChangesAsync();

        var seededOrders = OrderingMockDataSeeder.BuildActiveJobsMockOrders(new[] { bol }, refDate);
        var conocoOrder = seededOrders.Single(o => o.IsInterYardTransfer && o.SourceBolId == bol.Id);
        db.ExpectedOrders.Add(conocoOrder);
        await db.SaveChangesAsync();

        var bolLine = await db.BolLineItems.SingleAsync(li => li.BillOfLadingId == bol.Id);

        var result = await model.OnPostAcceptShipmentAsync(
            expectedOrderId: conocoOrder.Id,
            packingSlipNumber: conocoTpl.BolNumber,
            bolNumber: conocoTpl.BolNumber,
            palletCount: 1,
            crateCount: 0,
            boxCount: 0,
            selectedLoadType: "Shiploose",
            stagingLocation: "Walkway",
            shipmentPhoto: null,
            checkInNotes: "CONOCO shuttle arrived at Shep South");

        Assert.IsType<RedirectToPageResult>(result);

        var recEntry = await db.ReceivingLogs.SingleAsync(r => r.ExpectedOrderId == conocoOrder.Id);
        Assert.Equal("CONOCO", recEntry.ClientName);
        Assert.Equal("261037", recEntry.JobNumber);
        Assert.Equal("Shep North", recEntry.OriginYard);
        Assert.Equal("Shep South", recEntry.YardName);
        Assert.Equal(bol.Id, recEntry.SourceBolId);
        Assert.Equal("Landed - Pending Inspection", recEntry.Status);

        var line = await db.InspectionLines.SingleAsync(il => il.ReceivingLogEntryId == recEntry.Id);
        Assert.Equal(conocoTpl.BomId, line.BomId);
        Assert.Equal(conocoTpl.HeatNumber, line.HeatNumber);
        Assert.Equal(conocoTpl.Quantity, line.QuantityOrdered);
        Assert.Equal(conocoTpl.Quantity, line.QuantityDue);
        Assert.Equal(bolLine.Id, line.SourceBolLineItemId);
    }

    [Fact]
    public async Task CanonicalStagingLocations_SupportsAll23Locations_FormatsDetail_AndRejectsMissingDetail()
    {
        var (model, db) = CreateModel(
            nameof(CanonicalStagingLocations_SupportsAll23Locations_FormatsDetail_AndRejectsMissingDetail),
            "shep-north");
        await using var _ = db;

        // 1. Model exposes exact 23 canonical staging locations
        Assert.Equal(23, model.StandardStagingLocations.Count);
        Assert.Equal(YardLocationsCatalog.AllLocations, model.StandardStagingLocations);

        // 2. Reject Warehouse Floor / Warehouse Bin / Other with blank detail on AcceptShipment
        var order = new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "7001",
            VendorName = "Comco",
            DestinationYard = "Shep North",
            ReceivingStatus = "Not Received"
        };
        db.ExpectedOrders.Add(order);
        await db.SaveChangesAsync();

        foreach (var detailReqBase in new[] { "Warehouse Floor", "Warehouse Bin", "Other" })
        {
            model.TempData["WarningMessage"] = null;
            var rejectRes = await model.OnPostAcceptShipmentAsync(
                expectedOrderId: order.Id,
                packingSlipNumber: "PS-7001",
                bolNumber: "BOL-7001",
                palletCount: 1,
                crateCount: 0,
                boxCount: 0,
                selectedLoadType: "Pipe",
                stagingLocation: detailReqBase,
                shipmentPhoto: null,
                checkInNotes: null,
                stagingLocationDetail: "   ");

            Assert.IsType<RedirectToPageResult>(rejectRes);
            Assert.Contains("Additional detail is required", model.TempData["WarningMessage"]?.ToString() ?? string.Empty);
            Assert.Empty(await db.ReceivingLogs.ToListAsync());
        }

        // Also reject missing detail on CreateNewShipment
        model.TempData["WarningMessage"] = null;
        var rejectNewRes = await model.OnPostCreateNewShipmentAsync(
            vendorName: "Fastenal",
            poNumber: "7002",
            jobNumber: "251078C",
            packingSlipNumber: "PS-7002",
            bolNumber: "BOL-7002",
            palletCount: 1,
            crateCount: 0,
            boxCount: 0,
            loadType: "SNG",
            stagingLocation: "Warehouse Bin",
            shipmentPhoto: null,
            notes: null,
            destinationYard: "Shep North",
            stagingLocationDetail: null);
        Assert.IsType<RedirectToPageResult>(rejectNewRes);
        Assert.Contains("Additional detail is required", model.TempData["WarningMessage"]?.ToString() ?? string.Empty);
        Assert.Empty(await db.ReceivingLogs.ToListAsync());

        // 3. Accept Warehouse Bin + "1C23" -> "Warehouse Bin: 1C23"
        var acceptRes = await model.OnPostAcceptShipmentAsync(
            expectedOrderId: order.Id,
            packingSlipNumber: "PS-7001",
            bolNumber: "BOL-7001",
            palletCount: 1,
            crateCount: 0,
            boxCount: 0,
            selectedLoadType: "Pipe",
            stagingLocation: "Warehouse Bin",
            shipmentPhoto: null,
            checkInNotes: "Binned cleanly",
            stagingLocationDetail: "1C23");

        Assert.IsType<RedirectToPageResult>(acceptRes);
        var updatedOrder = await db.ExpectedOrders.FindAsync(order.Id);
        Assert.Equal("Warehouse Bin: 1C23", updatedOrder!.StagingLocation);
        var rec = await db.ReceivingLogs.SingleAsync(r => r.ExpectedOrderId == order.Id);
        Assert.Equal("Warehouse Bin: 1C23", rec.StagingLocation);

        // 4. Verify all 23 canonical locations succeed in CreateNewShipment (with sample detail for the 3 detail-required bases)
        int poIdx = 7100;
        foreach (var loc in YardLocationsCatalog.AllLocations)
        {
            string? detail = YardLocationsCatalog.RequiresDetail(loc) ? "Detail-01" : null;
            string po = (++poIdx).ToString();
            await model.OnPostCreateNewShipmentAsync(
                vendorName: "Canonical Vendor",
                poNumber: po,
                jobNumber: "251078C",
                packingSlipNumber: $"PS-{po}",
                bolNumber: $"BOL-{po}",
                palletCount: 1,
                crateCount: 0,
                boxCount: 0,
                loadType: "Pipe",
                stagingLocation: loc,
                shipmentPhoto: null,
                notes: null,
                destinationYard: "Shep North",
                stagingLocationDetail: detail);

            var created = await db.ReceivingLogs.SingleAsync(r => r.PoNumber == po);
            var expectedFormatted = detail == null ? loc : $"{loc}: {detail}";
            Assert.Equal(expectedFormatted, created.StagingLocation);
        }
    }

    [Fact]
    public async Task SeventeenPersonas_EqualFloorOpsOnOwnYard_ForbidCrossYard()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(nameof(SeventeenPersonas_EqualFloorOpsOnOwnYard_ForbidCrossYard))
            .Options;

        await using var db = new AppDbContext(options);

        // All 4 roles at Shep South (Unloader, Receiver, Kitter, Admin) can unload Shep South orders
        var southPersonas = new[] { "shep-south-unloader", "shep-south-receiver", "shep-south-kitter", "shep-south" };
        for (int i = 0; i < southPersonas.Length; i++)
        {
            var order = new ExpectedOrder
            {
                JobNumber = "251078C",
                PoNumber = $"80{i}",
                VendorName = "South Vendor",
                DestinationYard = "Shep South",
                ReceivingStatus = "Not Received"
            };
            db.ExpectedOrders.Add(order);
            await db.SaveChangesAsync();

            var (southModel, _) = CreateModelWithDb(db, southPersonas[i]);
            var okRes = await southModel.OnPostAcceptShipmentAsync(
                expectedOrderId: order.Id,
                packingSlipNumber: $"PS-80{i}",
                bolNumber: $"BOL-80{i}",
                palletCount: 1,
                crateCount: 0,
                boxCount: 0,
                selectedLoadType: "Pipe",
                stagingLocation: "Walkway",
                shipmentPhoto: null,
                checkInNotes: null);

            Assert.IsType<RedirectToPageResult>(okRes);
            Assert.True(await db.ReceivingLogs.AnyAsync(r => r.ExpectedOrderId == order.Id && r.YardName == "Shep South"));
        }

        // Cross-yard floor roles (Shep North Unloader, Fulton Receiver, Leduc Kitter, Fulton Admin) get ForbidResult on Shep South order
        var crossOrder = new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "8999",
            VendorName = "South Vendor",
            DestinationYard = "Shep South",
            ReceivingStatus = "Not Received"
        };
        db.ExpectedOrders.Add(crossOrder);
        await db.SaveChangesAsync();

        foreach (var crossPersona in new[] { "shep-north-unloader", "fulton-receiver", "leduc-kitter", "fulton" })
        {
            var (crossModel, _) = CreateModelWithDb(db, crossPersona);
            var forbidAccept = await crossModel.OnPostAcceptShipmentAsync(
                expectedOrderId: crossOrder.Id,
                packingSlipNumber: "PS-8999",
                bolNumber: "BOL-8999",
                palletCount: 1,
                crateCount: 0,
                boxCount: 0,
                selectedLoadType: "Pipe",
                stagingLocation: "Walkway",
                shipmentPhoto: null,
                checkInNotes: null);
            Assert.IsType<ForbidResult>(forbidAccept);

            var forbidNew = await crossModel.OnPostCreateNewShipmentAsync(
                vendorName: "Cross Vendor",
                poNumber: "8998",
                jobNumber: "251078C",
                packingSlipNumber: "PS-8998",
                bolNumber: "BOL-8998",
                palletCount: 1,
                crateCount: 0,
                boxCount: 0,
                loadType: "Pipe",
                stagingLocation: "Walkway",
                shipmentPhoto: null,
                notes: null,
                destinationYard: "Shep South");
            Assert.IsType<ForbidResult>(forbidNew);
        }
    }
}
