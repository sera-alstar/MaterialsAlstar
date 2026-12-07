using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Xunit;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Pages;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Tests;

public class GoogleSheetsAndCustomFieldsTests : IDisposable
{
    private readonly string _tempDir;

    public GoogleSheetsAndCustomFieldsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"MaterialsAlstar_GsheetTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    private sealed class StubWebHostEnvironment : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = Path.Combine(Path.GetTempPath(), "MaterialsAlstarTestRoot");
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "MaterialsAlstar";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public string EnvironmentName { get; set; } = "Development";
    }

    private sealed class NoOpTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object?> LoadTempData(HttpContext context) => new Dictionary<string, object?>();
        public void SaveTempData(HttpContext context, IDictionary<string, object?> values) { }
    }

    private sealed class FakeGoogleSheetsApiAdapter : IGoogleSheetsApiAdapter
    {
        public string SpreadsheetTitle { get; set; } = "CNRL 251078 Corporate Tracker";
        public List<GoogleSheetTabInfo> Tabs { get; set; } = new()
        {
            new() { SheetId = 0, Title = "PO_Feed", RowCount = 100, ColumnCount = 10 },
            new() { SheetId = 101, Title = "Archive", RowCount = 20, ColumnCount = 5 }
        };

        public string[][] CurrentGrid { get; set; } = Array.Empty<string[]>();

        public Task<GoogleSpreadsheetMetadata> GetSpreadsheetMetadataAsync(string spreadsheetId, CancellationToken ct = default)
        {
            return Task.FromResult(new GoogleSpreadsheetMetadata
            {
                SpreadsheetId = spreadsheetId,
                Title = SpreadsheetTitle,
                Tabs = Tabs
            });
        }

        public Task<string[][]> GetTabGridAsync(string spreadsheetId, string tabName, CancellationToken ct = default)
        {
            var copy = CurrentGrid.Select(r => r.ToArray()).ToArray();
            return Task.FromResult(copy);
        }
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

    private static AppDbContext CreateInMemoryDb(string dbName)
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        return new AppDbContext(opts);
    }

    private static void AttachHttpContext(IMvcTestPage page)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("localhost", 5062);
        var actionDescriptor = new PageActionDescriptor
        {
            RouteValues = new Dictionary<string, string?> { ["page"] = "/DeveloperDatabase" }
        };
        var actionContext = new ActionContext(httpContext, new RouteData(), actionDescriptor, new ModelStateDictionary());
        page.PageContext = new PageContext(actionContext);
        page.TempData = new TempDataDictionary(httpContext, new NoOpTempDataProvider());
    }

    private DeveloperDatabaseModel CreateDeveloperPageModel(
        AppDbContext db,
        IUserPersonaService personaService,
        DatabaseSchemaCatalog? catalog = null,
        IGoogleSheetsApiAdapter? sheetsApi = null,
        GoogleSheetsSyncService? syncService = null)
    {
        var env = new StubWebHostEnvironment
        {
            ContentRootPath = _tempDir,
            EnvironmentName = "Development"
        };
        var modeService = new DatabaseModeService(Path.Combine(_tempDir, "App_Data"));
        var persistence = new LiveDatabasePersistenceService(modeService);
        var cache = new MemoryCache(new MemoryCacheOptions());
        var schemaCatalog = catalog ?? new DatabaseSchemaCatalog(modeService);
        var importEngine = new SpreadsheetImportEngine(cache, schemaCatalog, persistence);
        var oauth = new GoogleOAuthManager(DataProtectionProvider.Create("MaterialsAlstar.Tests"), cache, modeService);

        var page = new DeveloperDatabaseModel(
            db,
            modeService,
            persistence,
            schemaCatalog,
            importEngine,
            personaService,
            env,
            oauth,
            sheetsApi,
            syncService);

        AttachHttpContext(page);
        return page;
    }

    [Theory]
    [InlineData("scm-lead")]
    [InlineData("pm-lead")]
    [InlineData("qa-lead")]
    [InlineData("shep-north")]
    [InlineData("shep-north-unloader")]
    public async Task DeveloperDatabase_StrictlyRestrictedToDevAdmin_ForbidsNonDevEvenInDevelopment(string nonDevPersonaId)
    {
        await using var db = CreateInMemoryDb($"DevAccess_{nonDevPersonaId}_{Guid.NewGuid():N}");
        var env = new StubWebHostEnvironment { ContentRootPath = _tempDir, EnvironmentName = "Development" };
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers.Cookie = $"{UserPersonaService.PersonaCookieName}={nonDevPersonaId}";
        var accessor = new HttpContextAccessor { HttpContext = httpContext };
        var personaService = new UserPersonaService(accessor, env);

        Assert.False(personaService.CurrentPersona.IsDevAdmin);

        var page = CreateDeveloperPageModel(db, personaService);

        Assert.IsType<ForbidResult>(await page.OnGetAsync());
        Assert.IsType<ForbidResult>(page.OnPostCreateCustomField(new DeveloperDatabaseModel.CreateCustomFieldRequest
        {
            TableKey = "ExpectedOrders",
            FieldName = "UnauthorizedField",
            DisplayName = "Unauthorized"
        }));
        Assert.IsType<ForbidResult>(page.OnGetStartGoogleOAuth());
        Assert.IsType<ForbidResult>(page.OnPostSwitchMode("Test"));
    }

    [Fact]
    public async Task DeveloperDatabase_AllowsDevAdmin_AndHidesNavLinksInLayoutForNonDev()
    {
        await using var db = CreateInMemoryDb($"DevAllow_{Guid.NewGuid():N}");
        var personaService = new UserPersonaService(activePersonaId: "dev-admin");
        var page = CreateDeveloperPageModel(db, personaService);

        var getResult = await page.OnGetAsync();
        Assert.IsType<PageResult>(getResult);

        var root = FindRepoRoot();
        var layoutHtml = File.ReadAllText(Path.Combine(root.FullName, "Views", "Shared", "_Layout.cshtml"));
        Assert.Contains("/DataStudio", layoutHtml);
        Assert.Contains("@if (activePersona.CanAccessDataStudio)", layoutHtml);
    }

    [Fact]
    public async Task CustomDatabaseFields_AndDoNotImportColumns_PersistImportAndInlineEdit()
    {
        var customPath = Path.Combine(_tempDir, "custom_schema_fields.json");
        var catalog = new DatabaseSchemaCatalog(customFieldsFilePath: customPath);

        // 1. Validation & custom field creation
        var invalid = catalog.AddCustomField("ExpectedOrders", "123Invalid", "Bad Key", "String", "Should reject digit prefix");
        Assert.False(invalid.Success);

        var created = catalog.AddCustomField(
            "ExpectedOrders",
            "ClientTagRef",
            "Client Tag Reference",
            "String",
            "Customer asset tracking reference");
        Assert.True(created.Success, created.Error);
        Assert.NotNull(created.Field);
        Assert.True(created.Field!.IsCustomField);

        var dup = catalog.AddCustomField("ExpectedOrders", "ClientTagRef", "Duplicate", "String", "Dup");
        Assert.False(dup.Success);

        // Reload from disk in a fresh catalog instance
        var reloadedCatalog = new DatabaseSchemaCatalog(customFieldsFilePath: customPath);
        Assert.Contains(reloadedCatalog.GetCustomFieldsForTable("ExpectedOrders"),
            f => f.FieldName == "ClientTagRef" && f.IsCustomField);

        // 2. Import CSV with an intentionally skipped ("Do Not Import") column and a custom DB field mapping
        await using var db = CreateInMemoryDb($"CustomImport_{Guid.NewGuid():N}");
        var cache = new MemoryCache(new MemoryCacheOptions());
        var engine = new SpreadsheetImportEngine(cache, reloadedCatalog);

        var csv = "JobNumber,PoNumber,JunkColumnToSkip,VendorName,LoadType,ClientTagRef\n" +
                  "251078C,PO-CF-101,IGNORE-ME-999,Apex Supply,Pipe,TAG-CNRL-777\n";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        var session = engine.ParseAndCreateSession("custom_fields.csv", stream);

        var result = await engine.ExecuteImportAsync(db, session.SessionId, new ImportExecutionRequest
        {
            SessionId = session.SessionId,
            HeaderRow1Based = 1,
            StartRow1Based = 2,
            EndRow1Based = 2,
            StartCol1Based = 1,
            EndCol1Based = 6,
            DefaultYard = "Shep North",
            Mappings = new List<ColumnMappingDto>
            {
                new() { SourceCol1Based = 1, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "JobNumber" } } },
                new() { SourceCol1Based = 2, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "PoNumber" } } },
                // Col 3 ("JunkColumnToSkip") intentionally omitted => "-- Do Not Import (Skip Column) --"
                new() { SourceCol1Based = 4, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "VendorName" } } },
                new() { SourceCol1Based = 5, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "LoadType" } } },
                new() { SourceCol1Based = 6, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "ClientTagRef" } } }
            }
        }, persistLiveSnapshot: false);

        Assert.True(result.Success, result.ErrorMessage);
        var order = await db.ExpectedOrders.SingleAsync();
        Assert.Equal("PO-CF-101", order.PoNumber);
        Assert.Equal("Apex Supply", order.VendorName);
        Assert.Equal("TAG-CNRL-777", CustomFieldHelper.GetValue(order, "ClientTagRef"));

        // 3. Inline cell edit on Custom Field via DeveloperDatabaseModel
        var devPage = CreateDeveloperPageModel(db, new UserPersonaService("dev-admin"), reloadedCatalog);
        var editRes = await devPage.OnPostUpdateCellAsync(new DeveloperDatabaseModel.UpdateCellRequest
        {
            TableKey = "ExpectedOrders",
            Id = order.Id,
            FieldName = "ClientTagRef",
            Value = "UPDATED-TAG-99"
        });

        Assert.IsType<JsonResult>(editRes);
        var updatedOrder = await db.ExpectedOrders.SingleAsync();
        Assert.Equal("UPDATED-TAG-99", CustomFieldHelper.GetValue(updatedOrder, "ClientTagRef"));
    }

    [Fact]
    public async Task GoogleSheetsIncrementalSync_SkipsIdenticalRows_UpdatesChangedRows_AndAppendsNewRows()
    {
        var liveDbName = $"GsheetIncLive_{Guid.NewGuid():N}";
        var customPath = Path.Combine(_tempDir, "custom_inc.json");
        var profilesPath = Path.Combine(_tempDir, "profiles_inc.json");

        var catalog = new DatabaseSchemaCatalog(customFieldsFilePath: customPath);
        Assert.True(catalog.AddCustomField("ExpectedOrders", "ClientTagRef", "Client Tag Ref", "String", "Tag").Success);

        var services = new ServiceCollection();
        services.AddMemoryCache();
        services.AddSingleton(catalog);
        services.AddScoped<SpreadsheetImportEngine>();
        using var sp = services.BuildServiceProvider();

        var fakeApi = new FakeGoogleSheetsApiAdapter
        {
            CurrentGrid = new[]
            {
                new[] { "Job", "PO", "Vendor", "UnmappedScratchCol", "Client Tag", "Load Type" },
                new[] { "251078C", "PO-GS-101", "Vendor Alpha", "SKIP-A", "TAG-001", "Pipe" },
                new[] { "251078C", "PO-GS-102", "Vendor Beta", "SKIP-B", "TAG-002", "Valves" }
            }
        };

        var syncService = new GoogleSheetsSyncService(
            fakeApi,
            sp.GetRequiredService<IServiceScopeFactory>(),
            catalog,
            profilesFilePath: profilesPath,
            liveDatabaseStoreName: liveDbName);

        var req = new SaveGoogleSheetIntegrationRequest
        {
            Name = "CNRL Order Feed",
            SpreadsheetIdOrUrl = "https://docs.google.com/spreadsheets/d/1AbCdEfGhIjKlMnOpQrStUvWxYz999999/edit#gid=0",
            SpreadsheetTitle = "CNRL Corporate Sheet",
            TabName = "PO_Feed",
            HeaderRow1Based = 1,
            StartRow1Based = 2,
            EndRow1Based = 3,
            AutoExpandEndRow = true,
            StartCol1Based = 1,
            EndCol1Based = 6,
            DefaultYard = "Shep North",
            PollIntervalMinutes = 5,
            Mappings = new List<ColumnMappingDto>
            {
                new() { SourceCol1Based = 1, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "JobNumber" } } },
                new() { SourceCol1Based = 2, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "PoNumber" } } },
                new() { SourceCol1Based = 3, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "VendorName" } } },
                // Col 4 intentionally unmapped (Do Not Import)
                new() { SourceCol1Based = 5, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "ClientTagRef" } } },
                new() { SourceCol1Based = 6, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "LoadType" } } }
            }
        };

        // Pull 1: Initial creation & sync -> 2 added
        var pull1 = await syncService.CreateOrUpdateProfileAndSyncAsync(req);
        Assert.True(pull1.Success, pull1.Message);
        Assert.Equal(2, pull1.Added);
        Assert.Equal(0, pull1.Updated);
        Assert.Equal(0, pull1.SkippedUnchanged);
        Assert.NotNull(pull1.Profile);
        var profileId = pull1.Profile!.Id;

        string originalOrder1Id;
        await using (var verifyDb = CreateInMemoryDb(liveDbName))
        {
            var rows = await verifyDb.ExpectedOrders.OrderBy(o => o.PoNumber).ToListAsync();
            Assert.Equal(2, rows.Count);
            originalOrder1Id = rows[0].OrderId;
            Assert.Equal("Vendor Alpha", rows[0].VendorName);
            Assert.Equal("TAG-001", CustomFieldHelper.GetValue(rows[0], "ClientTagRef"));
        }

        // Pull 2: Identical sheet -> skips both rows (0 added, 0 updated, 2 skipped)
        var pull2 = await syncService.SyncProfileNowAsync(profileId, "Scheduled");
        Assert.True(pull2.Success, pull2.Message);
        Assert.Equal(0, pull2.Added);
        Assert.Equal(0, pull2.Updated);
        Assert.Equal(2, pull2.SkippedUnchanged);

        // Pull 3: Edit Row 1 (Vendor + Custom Field) AND append Row 3 below initial EndRow -> 1 updated, 1 added, 1 skipped
        fakeApi.CurrentGrid = new[]
        {
            new[] { "Job", "PO", "Vendor", "UnmappedScratchCol", "Client Tag", "Load Type" },
            new[] { "251078C", "PO-GS-101", "Vendor Alpha UPDATED", "SKIP-A", "TAG-001-REV2", "Pipe" },
            new[] { "251078C", "PO-GS-102", "Vendor Beta", "SKIP-B", "TAG-002", "Valves" },
            new[] { "251078C", "PO-GS-103", "Vendor Gamma", "SKIP-C", "TAG-003", "Pipe" }
        };

        var pull3 = await syncService.SyncProfileNowAsync(profileId, "Scheduled");
        Assert.True(pull3.Success, pull3.Message);
        Assert.Equal(1, pull3.Added);
        Assert.Equal(1, pull3.Updated);
        Assert.Equal(1, pull3.SkippedUnchanged);

        await using (var verifyDb = CreateInMemoryDb(liveDbName))
        {
            var rows = await verifyDb.ExpectedOrders.OrderBy(o => o.PoNumber).ToListAsync();
            Assert.Equal(3, rows.Count);
            Assert.Equal(originalOrder1Id, rows[0].OrderId); // Updated in-place without regenerating OrderId
            Assert.Equal("Vendor Alpha UPDATED", rows[0].VendorName);
            Assert.Equal("TAG-001-REV2", CustomFieldHelper.GetValue(rows[0], "ClientTagRef"));
            Assert.Equal("Vendor Beta", rows[1].VendorName);
            Assert.Equal("Vendor Gamma", rows[2].VendorName);
            Assert.Equal("TAG-003", CustomFieldHelper.GetValue(rows[2], "ClientTagRef"));
        }
    }

    [Fact]
    public async Task GoogleSheetsSchemaDrift_PausesOnNewColumnOrMovedHeaderRow_AndResumesAfterDevReview()
    {
        var liveDbName = $"GsheetDriftLive_{Guid.NewGuid():N}";
        var customPath = Path.Combine(_tempDir, "custom_drift.json");
        var profilesPath = Path.Combine(_tempDir, "profiles_drift.json");

        var catalog = new DatabaseSchemaCatalog(customFieldsFilePath: customPath);
        var services = new ServiceCollection();
        services.AddMemoryCache();
        services.AddSingleton(catalog);
        services.AddScoped<SpreadsheetImportEngine>();
        using var sp = services.BuildServiceProvider();

        var fakeApi = new FakeGoogleSheetsApiAdapter
        {
            CurrentGrid = new[]
            {
                new[] { "Job", "PO", "Vendor", "LoadType" },
                new[] { "251078C", "PO-DRIFT-1", "Original Vendor", "Pipe" }
            }
        };

        var syncService = new GoogleSheetsSyncService(
            fakeApi,
            sp.GetRequiredService<IServiceScopeFactory>(),
            catalog,
            profilesFilePath: profilesPath,
            liveDatabaseStoreName: liveDbName);

        var initialReq = new SaveGoogleSheetIntegrationRequest
        {
            Name = "Drift Guard Sheet",
            SpreadsheetIdOrUrl = "1DriftTestSheetIdABCDEF1234567890",
            TabName = "PO_Feed",
            HeaderRow1Based = 1,
            StartRow1Based = 2,
            EndRow1Based = 2,
            AutoExpandEndRow = true,
            StartCol1Based = 1,
            EndCol1Based = 4,
            Mappings = new List<ColumnMappingDto>
            {
                new() { SourceCol1Based = 1, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "JobNumber" } } },
                new() { SourceCol1Based = 2, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "PoNumber" } } },
                new() { SourceCol1Based = 3, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "VendorName" } } },
                new() { SourceCol1Based = 4, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "LoadType" } } }
            }
        };

        var initial = await syncService.CreateOrUpdateProfileAndSyncAsync(initialReq);
        Assert.True(initial.Success);
        var profileId = initial.Profile!.Id;

        // Case A: A new header column is appended AND a new data row is added -> MUST auto-pause before writing
        fakeApi.CurrentGrid = new[]
        {
            new[] { "Job", "PO", "Vendor", "LoadType", "NewUrgencyFlag" },
            new[] { "251078C", "PO-DRIFT-1", "Original Vendor", "Pipe", "High" },
            new[] { "251078C", "PO-DRIFT-SHOULD-NOT-WRITE", "Blocked Vendor", "Valves", "Urgent" }
        };

        var driftColOutcome = await syncService.SyncProfileNowAsync(profileId, "Scheduled");
        Assert.False(driftColOutcome.Success);
        Assert.True(driftColOutcome.PausedForSchemaDrift);
        Assert.Equal("PausedSchemaDrift", driftColOutcome.Status);
        Assert.NotNull(driftColOutcome.Profile);
        Assert.False(driftColOutcome.Profile!.IsEnabled);
        Assert.NotEmpty(driftColOutcome.DriftDetails);
        Assert.Equal(1, syncService.PausedDriftCount);

        await using (var dbCheck = CreateInMemoryDb(liveDbName))
        {
            // Blocked row must NOT have been inserted
            Assert.Equal(1, await dbCheck.ExpectedOrders.CountAsync());
        }

        // Dev Admin reviews the paused integration, expands bounds to Col 5 (leaving Col 5 unmapped/Do Not Import), and approves resume
        initialReq.ProfileId = profileId;
        initialReq.EndCol1Based = 5;
        var resumeColOutcome = await syncService.CreateOrUpdateProfileAndSyncAsync(initialReq);
        Assert.True(resumeColOutcome.Success, resumeColOutcome.Message);
        Assert.Equal("Active", resumeColOutcome.Status);
        Assert.True(resumeColOutcome.Profile!.IsEnabled);
        Assert.Equal(0, syncService.PausedDriftCount);
        Assert.Equal(1, resumeColOutcome.Added); // Now PO-DRIFT-SHOULD-NOT-WRITE syncs cleanly

        // Case B: Header row moved down (someone inserted a banner row at Row 1) -> MUST auto-pause again
        fakeApi.CurrentGrid = new[]
        {
            new[] { "CNRL WEEKLY EXPORT BANNER - DO NOT EDIT", "", "", "", "" },
            new[] { "Job", "PO", "Vendor", "LoadType", "NewUrgencyFlag" },
            new[] { "251078C", "PO-DRIFT-1", "Original Vendor", "Pipe", "High" },
            new[] { "251078C", "PO-DRIFT-SHOULD-NOT-WRITE", "Blocked Vendor", "Valves", "Urgent" },
            new[] { "251078C", "PO-ROW-MOVED-BLOCKED", "Blocked Again", "Pipe", "Low" }
        };

        var driftRowOutcome = await syncService.SyncProfileNowAsync(profileId, "Scheduled");
        Assert.False(driftRowOutcome.Success);
        Assert.True(driftRowOutcome.PausedForSchemaDrift);
        Assert.Equal("PausedSchemaDrift", driftRowOutcome.Status);
        Assert.Equal(1, syncService.PausedDriftCount);

        await using (var dbCheck2 = CreateInMemoryDb(liveDbName))
        {
            Assert.Equal(2, await dbCheck2.ExpectedOrders.CountAsync());
        }

        // Dev Admin updates HeaderRow1Based = 2, StartRow1Based = 3 and resumes
        initialReq.HeaderRow1Based = 2;
        initialReq.StartRow1Based = 3;
        initialReq.EndRow1Based = 5;
        var resumeRowOutcome = await syncService.CreateOrUpdateProfileAndSyncAsync(initialReq);
        Assert.True(resumeRowOutcome.Success, resumeRowOutcome.Message);
        Assert.Equal("Active", resumeRowOutcome.Status);
        Assert.Equal(0, syncService.PausedDriftCount);

        await using (var dbCheck3 = CreateInMemoryDb(liveDbName))
        {
            Assert.Equal(3, await dbCheck3.ExpectedOrders.CountAsync());
        }
    }

    [Fact]
    public void GoogleOAuthManager_EncryptsSecretsAtRest_BuildsPkceUrl_AndGuardsSpreadsheetIds()
    {
        var oauthPath = Path.Combine(_tempDir, "google_oauth_test.json");
        var cache = new MemoryCache(new MemoryCacheOptions());
        var protectorProvider = DataProtectionProvider.Create("MaterialsAlstar.Tests.OAuth");
        var oauth = new GoogleOAuthManager(protectorProvider, cache, storageFilePath: oauthPath);

        const string plainSecret = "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45";
        var sampleGoogleJson = $@"{{
            ""web"": {{
                ""client_id"": ""1234567890-corp.apps.googleusercontent.com"",
                ""client_secret"": ""{plainSecret}""
            }}
        }}";

        var saved = oauth.ParseAndSaveClientJson(sampleGoogleJson);
        Assert.True(saved.Success, saved.Error);
        Assert.True(oauth.GetStatus().HasClientCredentials);

        // Plaintext secret must never appear on disk
        var rawFileText = File.ReadAllText(oauthPath);
        Assert.DoesNotContain(plainSecret, rawFileText, StringComparison.Ordinal);

        var (ok, authUrl, err) = oauth.BuildAuthorizationUrl("https://localhost:5062/DeveloperDatabase?handler=GoogleOAuthCallback");
        Assert.True(ok, err);
        Assert.NotNull(authUrl);
        Assert.Contains("code_challenge_method=S256", authUrl);
        Assert.Contains("access_type=offline", authUrl);
        Assert.Contains("spreadsheets.readonly", authUrl);

        // ExtractSpreadsheetId validation + SSRF rejection
        Assert.Equal(
            "1AbCdEfGhIjKlMnOpQrStUvWxYz123456",
            GoogleSheetsSyncService.ExtractSpreadsheetId("https://docs.google.com/spreadsheets/d/1AbCdEfGhIjKlMnOpQrStUvWxYz123456/edit#gid=0"));
        Assert.Equal(
            "1AbCdEfGhIjKlMnOpQrStUvWxYz123456",
            GoogleSheetsSyncService.ExtractSpreadsheetId("1AbCdEfGhIjKlMnOpQrStUvWxYz123456"));
        Assert.Null(GoogleSheetsSyncService.ExtractSpreadsheetId("https://evil.example.com/spreadsheets/d/1AbCdEfGhIjKlMnOpQrStUvWxYz123456"));
    }
}
