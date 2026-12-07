using System.Text;
using System.Text.RegularExpressions;
using HUB.Core.Data;
using HUB.Core.Models;
using HUB.Core.Services;
using MaterialsAlstar.Controllers;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;
using MaterialsAlstar.ViewModels;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace MaterialsAlstar.Tests;

public sealed class HubGlobalLogsAndCsvValidationTests : IDisposable
{
    private readonly string _tempDir;

    public HubGlobalLogsAndCsvValidationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"HubGlobalTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class NullTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private static AppDbContext CreateAppDb(string name)
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(name)
            .Options;
        return new AppDbContext(opts);
    }

    private static HubDbContext CreateHubDb(string name)
    {
        var opts = new DbContextOptionsBuilder<HubDbContext>()
            .UseInMemoryDatabase(name)
            .Options;
        return new HubDbContext(opts);
    }

    private static void AttachHttpContext(Controller controller)
    {
        var httpContext = new DefaultHttpContext();
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        controller.TempData = new TempDataDictionary(httpContext, new NullTempDataProvider());
    }

    [Theory]
    [InlineData("251078C", true, "251078", "C")]
    [InlineData("251078L", true, "251078", "L")]
    [InlineData("241079B", true, "241079", "B")]
    [InlineData("251078S", true, "251078", "S")]
    [InlineData("251078U", true, "251078", "U")]
    [InlineData("100132Z", true, "100132", "Z")]
    [InlineData("Job #251078-C", true, "251078", "C")]
    [InlineData("#REF!", false, "", null)]
    [InlineData("12AB", false, "", null)]
    public void JobNumberNormalizer_TryParseJobAndSuffix_DecouplesSixDigitsFromSuffixes(
        string raw, bool expectedOk, string expectedJob6, string? expectedSuffix)
    {
        bool ok = JobNumberNormalizer.TryParseJobAndSuffix(raw, out var job6, out var suffix);
        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedJob6, job6);
        Assert.Equal(expectedSuffix, suffix);
    }

    [Fact]
    public void JobNumberNormalizer_ResolvesYardAndProvinceSuffixes_CleansPoAndLoadType()
    {
        Assert.Equal("C", JobNumberNormalizer.ResolveOrderSuffix(null, "Shep North"));
        Assert.Equal("C", JobNumberNormalizer.ResolveOrderSuffix(null, "Shep South"));
        Assert.Equal("C", JobNumberNormalizer.ResolveOrderSuffix(null, "Fulton"));
        Assert.Equal("L", JobNumberNormalizer.ResolveOrderSuffix(null, "Leduc"));
        Assert.Equal("A", JobNumberNormalizer.ResolveOrderSuffix(null, "Direct to Site", "A"));
        Assert.Equal("B", JobNumberNormalizer.ResolveOrderSuffix(null, "Direct to Site", "B"));
        Assert.Equal("S", JobNumberNormalizer.ResolveOrderSuffix(null, "Direct to Site", "S"));
        Assert.Equal("U", JobNumberNormalizer.ResolveOrderSuffix(null, "Direct to Site", "U"));

        Assert.Equal(("BC", "B"), JobNumberNormalizer.NormalizeRegion("BC"));
        Assert.Equal(("Saskatchewan", "S"), JobNumberNormalizer.NormalizeRegion("SK"));
        Assert.Equal(("United States", "U"), JobNumberNormalizer.NormalizeRegion("USA"));
        Assert.Equal(("Alberta", "A"), JobNumberNormalizer.NormalizeRegion("Alberta"));

        Assert.Equal("0435", JobNumberNormalizer.NormalizePoNumber("251078C0435", "251078", out var s1));
        Assert.Equal("C", s1);
        Assert.Equal("0088", JobNumberNormalizer.NormalizePoNumber("L0088", "251078", out var s2));
        Assert.Equal("L", s2);
        Assert.Equal("PO-CF-101", JobNumberNormalizer.NormalizePoNumber("PO-CF-101", "251078", out _));
        Assert.Equal(string.Empty, JobNumberNormalizer.NormalizePoNumber("#REF!", "251078", out _));

        Assert.Equal("251078L0088", JobNumberNormalizer.BuildJpKey("251078", "L", "0088"));
        Assert.Equal("251078C0435", JobNumberNormalizer.BuildJpKey("251078", "C", "0435"));

        Assert.Equal("Flanges & Fittings", JobNumberNormalizer.StandardizeLoadType("P&F"));
        Assert.Equal("Valves", JobNumberNormalizer.StandardizeLoadType("Bulk, Valves"));
        Assert.Equal(string.Empty, JobNumberNormalizer.StandardizeLoadType("40:34:00"));
        Assert.Equal(string.Empty, JobNumberNormalizer.CleanOptionalText("#REF!"));
        Assert.True(JobNumberNormalizer.IsStructuralLoadOrCategory("Structural", null));
    }

    [Fact]
    public async Task SeededAppAndHubDatabases_EnforceStrictlySixDigitJobNumbers_AndYardSuffixes()
    {
        await using var appDb = CreateAppDb($"SixDigitApp_{Guid.NewGuid():N}");
        await using var hubDb = CreateHubDb($"SixDigitHub_{Guid.NewGuid():N}");

        DbInitializer.Initialize(appDb);
        HubDbInitializer.Initialize(hubDb);

        var sixDigitRegex = new Regex(@"^\d{6}$", RegexOptions.Compiled);
        void AssertSixDigitOrUnknown(string? jobNumber, string source)
        {
            Assert.False(string.IsNullOrWhiteSpace(jobNumber), $"{source} has blank JobNumber");
            if (!string.Equals(jobNumber, "UNKN", StringComparison.OrdinalIgnoreCase))
            {
                Assert.True(sixDigitRegex.IsMatch(jobNumber!), $"{source} had non-6-digit JobNumber '{jobNumber}'");
            }
        }

        var hubJobs = await hubDb.HubJobs.AsNoTracking().ToListAsync();
        Assert.NotEmpty(hubJobs);
        Assert.All(hubJobs, j => AssertSixDigitOrUnknown(j.JobNumber, "HubJobs"));

        var expectedOrders = await appDb.ExpectedOrders.AsNoTracking().ToListAsync();
        Assert.NotEmpty(expectedOrders);
        Assert.All(expectedOrders, o => AssertSixDigitOrUnknown(o.JobNumber, "ExpectedOrders"));

        Assert.Contains(expectedOrders, o => o.DestinationYard == "Leduc" && o.OrderSuffix == "L");
        Assert.Contains(expectedOrders, o => o.DestinationYard == "Shep North" && o.OrderSuffix == "C");

        var recs = await appDb.ReceivingLogs.AsNoTracking().ToListAsync();
        Assert.NotEmpty(recs);
        Assert.All(recs, r => AssertSixDigitOrUnknown(r.JobNumber, "ReceivingLogs"));

        var errors = await appDb.InspectionErrors.AsNoTracking().ToListAsync();
        Assert.NotEmpty(errors);
        Assert.All(errors, e => AssertSixDigitOrUnknown(e.JobNumber, "InspectionErrors"));

        var mats = await appDb.Materials.AsNoTracking().ToListAsync();
        Assert.NotEmpty(mats);
        Assert.All(mats, m => AssertSixDigitOrUnknown(m.JobNumber, "Materials"));

        var bols = await appDb.BillsOfLading.AsNoTracking().ToListAsync();
        Assert.NotEmpty(bols);
        Assert.All(bols, b => AssertSixDigitOrUnknown(b.JobNumber, "BillsOfLading"));

        var kits = await appDb.KittingLogs.AsNoTracking().ToListAsync();
        Assert.NotEmpty(kits);
        Assert.All(kits, k => AssertSixDigitOrUnknown(k.JobNumber, "KittingLogs"));
    }

    [Fact]
    public async Task SpreadsheetImportEngine_RejectsIncompleteExpectedOrders_SkipsTrailingFalseRows_AndAutoCleansDirtySyntax()
    {
        await using var db = CreateAppDb($"CsvClean_{Guid.NewGuid():N}");
        var engine = new SpreadsheetImportEngine(new MemoryCache(new MemoryCacheOptions()), new DatabaseSchemaCatalog());

        var csv = new StringBuilder();
        csv.AppendLine("Job #,PO #,Vendor Name,Load Type,Order Stage,Purchased by,Expected Arrival,PO Recieved");
        // 1. Valid dirty row requiring auto-clean (251078C -> 251078 + C, 251078C0440 -> 0440, P&F -> Flanges & Fittings)
        csv.AppendLine("251078C,251078C0440,Spartan Controls,P&F,Ordered,AS,Dec 20 2026,FALSE");
        // 2. Valid Requested stage row (allowed blank PO#)
        csv.AppendLine("251078,,Comco Pipe,Valves,Requested,CS,,FALSE");
        // 3. Incomplete: Missing Job #
        csv.AppendLine(",0441,Westlund,Pipe,Ordered,AS,,FALSE");
        // 4. Incomplete: Missing PO # while Ordered
        csv.AppendLine("251078,,Westlund,Pipe,Ordered,AS,,FALSE");
        // 5. Incomplete: Missing Vendor Name
        csv.AppendLine("251078,0442,,Pipe,Ordered,AS,,FALSE");
        // 6. Incomplete: Missing Load Type
        csv.AppendLine("251078,0443,Westlund,,Ordered,AS,,FALSE");
        // 7. Excluded Structural Steel load
        csv.AppendLine("251078,0444,Supreme Steel,Structural,Ordered,AS,,FALSE");
        // 8-9. Trailing Google Sheet checkbox blank rows -> must be silently skipped!
        csv.AppendLine(",,,,,,,FALSE");
        csv.AppendLine(",,,,,,,FALSE");

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv.ToString()));
        var session = engine.ParseAndCreateSession("mml_expected.csv", stream);

        var req = new ImportExecutionRequest
        {
            SessionId = session.SessionId,
            HeaderRow1Based = 1,
            StartRow1Based = 2,
            EndRow1Based = session.RowCount,
            StartCol1Based = 1,
            EndCol1Based = 8,
            DefaultYard = "Shep North",
            Mappings = new List<ColumnMappingDto>
            {
                new() { SourceCol1Based = 1, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "JobNumber" } } },
                new() { SourceCol1Based = 2, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "PoNumber" } } },
                new() { SourceCol1Based = 3, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "VendorName" } } },
                new() { SourceCol1Based = 4, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "LoadType" } } },
                new() { SourceCol1Based = 5, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "OrderStage" } } },
                new() { SourceCol1Based = 6, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "PurchaserType" } } },
                new() { SourceCol1Based = 7, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "ExpectedArrivalDate" } } }
            }
        };

        var dupCheck = await engine.CheckDuplicatesAsync(db, session.SessionId, req);
        Assert.True(dupCheck.Success, dupCheck.ErrorMessage);
        Assert.Equal(7, dupCheck.TotalCandidateRows); // 2 trailing blank FALSE rows ignored
        Assert.Equal(5, dupCheck.RejectedRowCount);   // 4 missing required fields + 1 Structural
        Assert.Equal(2, dupCheck.CleanRowCount);
        Assert.True(dupCheck.AutoCleanedValuesCount > 0);

        var exec = await engine.ExecuteImportAsync(db, session.SessionId, req, persistLiveSnapshot: false);
        Assert.True(exec.Success, exec.ErrorMessage);
        Assert.Equal(2, exec.RowsCreatedByTable["ExpectedOrders"]);
        Assert.Equal(5, exec.RejectedRowCount);
        Assert.Equal(5, exec.RejectedRows.Count);
        Assert.True(exec.AutoCleanedValuesCount > 0);

        var imported = await db.ExpectedOrders.OrderBy(o => o.Id).ToListAsync();
        Assert.Equal(2, imported.Count);
        Assert.Equal("251078", imported[0].JobNumber);
        Assert.Equal("C", imported[0].OrderSuffix);
        Assert.Equal("0440", imported[0].PoNumber);
        Assert.Equal("251078C0440", imported[0].JpKey);
        Assert.Equal("Flanges & Fittings", imported[0].LoadType);

        Assert.Equal("Requested", imported[1].OrderStage);
        Assert.Equal("251078", imported[1].JobNumber);
    }

    [Fact]
    public async Task SpreadsheetImportEngine_HubJobsImport_DetectsRow2Headers_AndMergesShopFieldContractPairs()
    {
        await using var appDb = CreateAppDb($"JobBoardApp_{Guid.NewGuid():N}");
        await using var hubDb = CreateHubDb($"JobBoardHub_{Guid.NewGuid():N}");
        var engine = new SpreadsheetImportEngine(new MemoryCache(new MemoryCacheOptions()), new DatabaseSchemaCatalog());

        // Matches ALSTAR JOB BOARD (ACTIVE) - JOB BOARD DATA.csv banner + row 2 headers + Shop/Field pair
        var csv = new StringBuilder();
        csv.AppendLine("ALSTAR JOB BOARD ACTIVE EXPORT,,,,,,,,,,,,");
        csv.AppendLine("PROJECT NUMBER,CLIENT,PROJECT NAME,STATUS,PROJECT PM,PROJECT LOCATION,PROJECT WORK TYPE,JOB BOARD 'TYPE',LSD,SUPERVISOR,CONTRACT NUMBER,Shop Charge Type,Field Charge Type");
        csv.AppendLine("251078C,CNRL,Kirby North Expansion,Active,Ryan Kallis,Shop Calgary,Mod Fab,Shop,09-10-074-07W4,,251078,Lump Sum,");
        csv.AppendLine("251078B,CNRL,Kirby North Field Tie-In,Active,Ryan Kallis,Field BC,Facility,Field,09-10-074-07W4,Jordan P,251078,,T&M");

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv.ToString()));
        var session = engine.ParseAndCreateSession("ALSTAR JOB BOARD (ACTIVE) - JOB BOARD DATA.csv", stream);

        Assert.Equal(2, session.SuggestedHeaderRow);
        var scanned = engine.ScanHeaderRow(session.SessionId, session.SuggestedHeaderRow, 3, 4, 1, 13);
        Assert.Equal("HubJobs", scanned[0].SuggestedTableKey);

        var req = new ImportExecutionRequest
        {
            SessionId = session.SessionId,
            HeaderRow1Based = 2,
            StartRow1Based = 3,
            EndRow1Based = 4,
            StartCol1Based = 1,
            EndCol1Based = 13,
            DefaultYard = "Shep North",
            Mappings = scanned
                .Where(c => !string.IsNullOrWhiteSpace(c.SuggestedTableKey) && !string.IsNullOrWhiteSpace(c.SuggestedFieldName))
                .Select(c => new ColumnMappingDto
                {
                    SourceCol1Based = c.ColIndex1Based,
                    Targets = { new() { TableKey = c.SuggestedTableKey!, FieldName = c.SuggestedFieldName! } }
                })
                .ToList()
        };

        var exec = await engine.ExecuteImportAsync(appDb, session.SessionId, req, persistLiveSnapshot: false, hubDb: hubDb);
        Assert.True(exec.Success, exec.ErrorMessage);

        var job = await hubDb.HubJobs.SingleAsync();
        Assert.Equal("251078", job.JobNumber);
        Assert.Equal("CNRL", job.ClientName);
        Assert.Contains("C", job.ActiveSuffixes);
        Assert.Contains("B", job.ActiveSuffixes);
        Assert.Equal("Lump Sum", job.ShopChargeType);
        Assert.Equal("T&M", job.FieldChargeType);
    }

    [Fact]
    public void HubDbContext_MapsHubPrefixedSnakeCaseTables_SeparateFromMaterialsAppDbContext()
    {
        using var hubDb = CreateHubDb($"HubMap_{Guid.NewGuid():N}");
        var tableNames = hubDb.Model.GetEntityTypes()
            .Select(e => e.GetTableName())
            .OrderBy(n => n)
            .ToList();

        Assert.Equal(new[] { "hub_jobs", "hub_users" }, tableNames);

        using var appDb = CreateAppDb($"AppMap_{Guid.NewGuid():N}");
        Assert.All(appDb.Model.GetEntityTypes(), e =>
        {
            var tableName = e.GetTableName();
            Assert.NotNull(tableName);
            Assert.StartsWith("materials_", tableName);
        });
    }

    [Fact]
    public async Task GlobalHubControllers_AndDataStudio_EnforceRolePermissions_AndSixDigitValidation()
    {
        await using var appDb = CreateAppDb($"RbacApp_{Guid.NewGuid():N}");
        await using var hubDb = CreateHubDb($"RbacHub_{Guid.NewGuid():N}");
        HubDbInitializer.Initialize(hubDb);

        var modeSvc = new DatabaseModeService(_tempDir, DatabaseMode.Test);
        var persistence = new LiveDatabasePersistenceService(modeSvc);
        var catalog = new DatabaseSchemaCatalog(modeSvc, Path.Combine(_tempDir, "custom.json"));
        var engine = new SpreadsheetImportEngine(new MemoryCache(new MemoryCacheOptions()), catalog);

        // 1. HubJobsController: Readable by all roles; editable ONLY by PM/SCM/Admin/Estimating/IT/DevAdmin
        var unloaderJobs = new HubJobsController(hubDb, new UserPersonaService("shep-north-unloader"), modeSvc);
        AttachHttpContext(unloaderJobs);
        Assert.IsType<ViewResult>(await unloaderJobs.Index());
        Assert.IsType<ForbidResult>(await unloaderJobs.Create(new HubJobFormInput { JobNumber = "259991", ClientName = "CNRL" }));

        var hrJobs = new HubJobsController(hubDb, new UserPersonaService("hr-specialist"), modeSvc);
        AttachHttpContext(hrJobs);
        Assert.IsType<ViewResult>(await hrJobs.Index());
        Assert.IsType<ForbidResult>(await hrJobs.Create(new HubJobFormInput { JobNumber = "259992", ClientName = "CNRL" }));

        var scmJobs = new HubJobsController(hubDb, new UserPersonaService("scm-lead"), modeSvc);
        AttachHttpContext(scmJobs);
        Assert.IsType<RedirectToActionResult>(await scmJobs.Create(new HubJobFormInput
        {
            JobNumber = "259999L",
            ClientName = "Pembina",
            ProvinceOrCountry = "BC",
            PrimaryYard = "Leduc"
        }));
        var savedJob = await hubDb.HubJobs.SingleAsync(j => j.JobNumber == "259999");
        Assert.Equal("B", savedJob.RegionSuffix);
        Assert.Contains("L", savedJob.ActiveSuffixes);

        // Reject invalid non-6-digit Job #
        await scmJobs.Create(new HubJobFormInput { JobNumber = "12AB", ClientName = "BadClient" });
        Assert.False(await hubDb.HubJobs.AnyAsync(j => j.ClientName == "BadClient"));

        // 2. HubUsersController: Strictly HR, IT & DevAdmin
        foreach (var deniedPersona in new[] { "scm-lead", "pm-lead", "shep-north", "shep-north-unloader" })
        {
            var deniedCtrl = new HubUsersController(hubDb, new UserPersonaService(deniedPersona), modeSvc);
            AttachHttpContext(deniedCtrl);
            Assert.IsType<ForbidResult>(await deniedCtrl.Index());
            Assert.IsType<ForbidResult>(await deniedCtrl.Create(new HubUserFormInput
            {
                DisplayName = "Denied User",
                Email = "denied@alstar.ca",
                RoleCategory = "Unloader"
            }));
        }

        foreach (var allowedPersona in new[] { "hr-specialist", "it-admin", "dev-admin" })
        {
            var allowedCtrl = new HubUsersController(hubDb, new UserPersonaService(allowedPersona), modeSvc);
            AttachHttpContext(allowedCtrl);
            Assert.IsType<ViewResult>(await allowedCtrl.Index());
        }

        var hrUsers = new HubUsersController(hubDb, new UserPersonaService("hr-specialist"), modeSvc);
        AttachHttpContext(hrUsers);
        var createRes = await hrUsers.Create(new HubUserFormInput
        {
            DisplayName = "Morgan Ellis",
            Email = "morgan.ellis@alstar.ca",
            RoleCategory = "Kitter",
            AssignedYard = "Leduc",
            SelectedModules = new[] { "materials" }
        });
        Assert.IsType<RedirectToActionResult>(createRes);
        Assert.True(await hubDb.HubUsers.AnyAsync(u => u.Email == "morgan.ellis@alstar.ca" && u.AssignedYard == "Leduc"));

        // 3. DeveloperDatabaseController (/DataStudio): Strictly IT & DevAdmin
        foreach (var deniedStudio in new[] { "hr-specialist", "scm-lead", "shep-north" })
        {
            var studioDenied = new DeveloperDatabaseController(
                appDb, modeSvc, persistence, catalog, engine,
                new UserPersonaService(deniedStudio), hubContext: hubDb);
            AttachHttpContext(studioDenied);
            Assert.IsType<ForbidResult>(await studioDenied.Index());
        }

        foreach (var allowedStudio in new[] { "it-admin", "dev-admin" })
        {
            var studioAllowed = new DeveloperDatabaseController(
                appDb, modeSvc, persistence, catalog, engine,
                new UserPersonaService(allowedStudio), hubContext: hubDb);
            AttachHttpContext(studioAllowed);
            Assert.IsType<ViewResult>(await studioAllowed.Index("HubJobs"));
        }
    }

    private sealed class StubWebHostEnv : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "MaterialsAlstar";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
        public string EnvironmentName { get; set; } = "Development";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = Directory.GetCurrentDirectory();
    }

    [Fact]
    public async Task LiveMode_SeedsProtectedDevUser_HidesMockPersonas_AndIgnoresStaleMockCookie()
    {
        var liveModeSvc = new DatabaseModeService(_tempDir, DatabaseMode.Live);
        var persistence = new LiveDatabasePersistenceService(liveModeSvc);

        await using var hubLiveDb = CreateHubDb($"LivePersonaHub_{Guid.NewGuid():N}");
        persistence.LoadIntoHubLiveContext(hubLiveDb);

        // 1. Live DB immediately contains Aaron Victoria (dev-admin) and persists it in live_database.json
        var devRecord = await hubLiveDb.HubUsers.SingleAsync();
        Assert.Equal(HubDbInitializer.ProtectedDevUserKey, devRecord.UserKey);
        Assert.Equal("Aaron Victoria", devRecord.DisplayName);
        Assert.Equal("DevAdmin", devRecord.RoleCategory);
        Assert.True(devRecord.IsActive);
        Assert.True(persistence.SnapshotExists);

        // 2. In Live DB mode, mock personas (Marcus Vance, Cole Mercer, scm-lead, hr-specialist) are completely hidden
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers.Cookie = $"{UserPersonaService.PersonaCookieName}=shep-north-kitter";
        var httpAccessor = new HttpContextAccessor { HttpContext = httpContext };
        var personaSvc = new UserPersonaService(httpAccessor, new StubWebHostEnv(), hubLiveDb, liveModeSvc);

        var livePersonas = personaSvc.AvailablePersonas;
        var onlyUser = Assert.Single(livePersonas);
        Assert.Equal("dev-admin", onlyUser.Id);
        Assert.DoesNotContain(livePersonas, p => p.Id == "shep-north-kitter" || p.DisplayName == "Marcus Vance");

        // Stale mock cookie falls back safely to protected dev-admin in Live mode
        Assert.False(personaSvc.IsEffectivePersonaId("shep-north-kitter"));
        Assert.Equal("dev-admin", personaSvc.CurrentPersona.Id);

        // 3. Adding a real Live employee surfaces them cleanly alongside dev-admin
        hubLiveDb.HubUsers.Add(new HubUserRecord
        {
            UserKey = "alex-live-kitter",
            EmployeeCode = "ALS-2001",
            DisplayName = "Alex Live",
            Email = "alex.live@alstargroup.ca",
            Initials = "AL",
            RoleTitle = "Yard Kitter",
            RoleCategory = "Kitter",
            Department = "Materials & Logistics",
            AssignedYard = "Leduc",
            IsActive = true
        });
        await hubLiveDb.SaveChangesAsync();

        Assert.Equal(2, personaSvc.AvailablePersonas.Count);
        Assert.True(personaSvc.IsEffectivePersonaId("alex-live-kitter"));
        Assert.Equal("Alex Live", personaSvc.ResolveEffectivePersona("alex-live-kitter").DisplayName);

        // Disabling a Live employee immediately removes them from AvailablePersonas
        var alexEntity = await hubLiveDb.HubUsers.SingleAsync(u => u.UserKey == "alex-live-kitter");
        alexEntity.IsActive = false;
        await hubLiveDb.SaveChangesAsync();
        Assert.Single(personaSvc.AvailablePersonas);

        // 4. Switching to Test DB mode binds HubDbContext to the seeded Test store (27 seeded HubUsers)
        liveModeSvc.SetMode(DatabaseMode.Test);
        await using var hubTestDb = CreateHubDb($"TestPersonaHub_{Guid.NewGuid():N}");
        HubDbInitializer.Initialize(hubTestDb);
        var testPersonaSvc = new UserPersonaService(new HttpContextAccessor { HttpContext = new DefaultHttpContext() }, new StubWebHostEnv(), hubTestDb, liveModeSvc);
        Assert.Equal(27, testPersonaSvc.AvailablePersonas.Count);
        Assert.Contains(testPersonaSvc.AvailablePersonas, p => p.Id == "shep-north-kitter");

        // Verify _Layout.cshtml keeps original topbar styling without extra Job Log / User Log topbar pills
        var root = Directory.GetParent(AppContext.BaseDirectory)!.Parent!.Parent!.Parent!.Parent!.FullName;
        var layoutHtml = File.ReadAllText(Path.Combine(root, "Views", "Shared", "_Layout.cshtml"));
        Assert.Contains("Switch User (Testing Only)", layoutHtml);
        Assert.DoesNotContain("<span>Job Log</span>", layoutHtml);
        Assert.DoesNotContain("<span>User Log</span>", layoutHtml);
    }

    [Fact]
    public async Task ProtectedDevUser_SurvivesClearLiveDatabase_DeleteRow_UpdateCell_AndToggleActive()
    {
        var liveModeSvc = new DatabaseModeService(_tempDir, DatabaseMode.Live);
        var persistence = new LiveDatabasePersistenceService(liveModeSvc);
        var catalog = new DatabaseSchemaCatalog(liveModeSvc, Path.Combine(_tempDir, "custom_prot.json"));
        var engine = new SpreadsheetImportEngine(new MemoryCache(new MemoryCacheOptions()), catalog);

        await using var liveAppDb = CreateAppDb($"LiveClearApp_{Guid.NewGuid():N}");
        await using var hubLiveDb = CreateHubDb($"LiveClearHub_{Guid.NewGuid():N}");

        persistence.LoadIntoLiveContext(liveAppDb);
        persistence.LoadIntoHubLiveContext(hubLiveDb);

        liveAppDb.ExpectedOrders.Add(new ExpectedOrder
        {
            JobNumber = "251078",
            OrderSuffix = "C",
            PoNumber = "0435",
            VendorName = "Comco Pipe",
            LoadType = "Pipe",
            DestinationYard = "Shep North"
        });
        await liveAppDb.SaveChangesAsync();

        hubLiveDb.HubJobs.Add(new HubJobRecord { JobNumber = "251078", ClientName = "CNRL" });
        hubLiveDb.HubUsers.Add(new HubUserRecord
        {
            UserKey = "temp-live-user",
            DisplayName = "Temp User",
            Email = "temp@alstargroup.ca",
            RoleCategory = "Unloader",
            IsActive = true
        });
        await hubLiveDb.SaveChangesAsync();
        await persistence.SaveFromLiveContextAsync(liveAppDb, hubLiveDb);

        // 1. Wipe entire Live DB ("all") -> operational data and non-protected HubUsers/HubJobs are wiped, dev-admin remains!
        await persistence.ClearLiveDatabaseAsync(liveAppDb, "all", hubLiveDb);
        Assert.Equal(0, await liveAppDb.ExpectedOrders.CountAsync());
        Assert.Equal(0, await hubLiveDb.HubJobs.CountAsync());
        var survivingAfterAll = await hubLiveDb.HubUsers.SingleAsync();
        Assert.Equal(HubDbInitializer.ProtectedDevUserKey, survivingAfterAll.UserKey);
        Assert.True(survivingAfterAll.IsActive);

        // Verify persisted snapshot also retains dev-admin on fresh reload
        await using (var reloadedHub = CreateHubDb($"ReloadHub_{Guid.NewGuid():N}"))
        {
            persistence.LoadIntoHubLiveContext(reloadedHub);
            var reloadedDev = await reloadedHub.HubUsers.SingleAsync();
            Assert.Equal(HubDbInitializer.ProtectedDevUserKey, reloadedDev.UserKey);
        }

        // 2. Wipe specifically HubUsers -> dev-admin still survives while temp user is deleted
        hubLiveDb.HubUsers.Add(new HubUserRecord
        {
            UserKey = "another-temp",
            DisplayName = "Another Temp",
            Email = "another@alstargroup.ca",
            RoleCategory = "Receiver",
            IsActive = true
        });
        await hubLiveDb.SaveChangesAsync();
        await persistence.ClearLiveDatabaseAsync(liveAppDb, "HubUsers", hubLiveDb);
        Assert.Equal(HubDbInitializer.ProtectedDevUserKey, (await hubLiveDb.HubUsers.SingleAsync()).UserKey);

        // 3. Data Studio DeleteRow & UpdateCell block deleting or disabling/demoting dev-admin
        var studioCtrl = new DeveloperDatabaseController(
            liveAppDb, liveModeSvc, persistence, catalog, engine,
            new UserPersonaService("dev-admin"), hubContext: hubLiveDb);
        AttachHttpContext(studioCtrl);

        await studioCtrl.DeleteRow("HubUsers", survivingAfterAll.Id);
        Assert.Single(await hubLiveDb.HubUsers.ToListAsync());

        var disableCellRes = await studioCtrl.UpdateCell(new DeveloperDatabaseController.UpdateCellRequest
        {
            TableKey = "HubUsers",
            Id = survivingAfterAll.Id,
            FieldName = "IsActive",
            Value = "false"
        });
        Assert.IsType<BadRequestObjectResult>(disableCellRes);

        var demoteCellRes = await studioCtrl.UpdateCell(new DeveloperDatabaseController.UpdateCellRequest
        {
            TableKey = "HubUsers",
            Id = survivingAfterAll.Id,
            FieldName = "RoleCategory",
            Value = "Unloader"
        });
        Assert.IsType<BadRequestObjectResult>(demoteCellRes);

        // 4. Global User Log ToggleActive cannot disable dev-admin
        var usersCtrl = new HubUsersController(hubLiveDb, new UserPersonaService("hr-specialist"), liveModeSvc);
        AttachHttpContext(usersCtrl);
        await usersCtrl.ToggleActive(survivingAfterAll.Id);
        Assert.True((await hubLiveDb.HubUsers.SingleAsync()).IsActive);
    }
}
