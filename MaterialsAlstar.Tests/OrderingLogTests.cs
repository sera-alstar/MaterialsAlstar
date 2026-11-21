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

    private (OrderingLogModel model, AppDbContext db) CreateModel(string dbName, string personaId = "dev-admin")
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;

        var db = new AppDbContext(options);
        return CreateModelWithDb(db, personaId);
    }

    private (OrderingLogModel model, AppDbContext db) CreateModelWithDb(AppDbContext db, string personaId = "dev-admin")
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

        var personaService = new UserPersonaService(personaId);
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
}
