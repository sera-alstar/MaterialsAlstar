using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Pages;

public class DeveloperDatabaseModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly IDatabaseModeService _modeService;
    private readonly LiveDatabasePersistenceService _persistence;
    private readonly DatabaseSchemaCatalog _schemaCatalog;
    private readonly SpreadsheetImportEngine _importEngine;
    private readonly IUserPersonaService _personaService;
    private readonly IWebHostEnvironment? _env;
    private readonly GoogleOAuthManager? _googleOAuth;
    private readonly IGoogleSheetsApiAdapter? _googleSheetsApi;
    private readonly GoogleSheetsSyncService? _googleSyncService;

    public DeveloperDatabaseModel(
        AppDbContext context,
        IDatabaseModeService modeService,
        LiveDatabasePersistenceService persistence,
        DatabaseSchemaCatalog schemaCatalog,
        SpreadsheetImportEngine importEngine,
        IUserPersonaService? personaService = null,
        IWebHostEnvironment? env = null,
        GoogleOAuthManager? googleOAuth = null,
        IGoogleSheetsApiAdapter? googleSheetsApi = null,
        GoogleSheetsSyncService? googleSyncService = null)
    {
        _context = context;
        _modeService = modeService;
        _persistence = persistence;
        _schemaCatalog = schemaCatalog;
        _importEngine = importEngine;
        _personaService = personaService ?? new UserPersonaService();
        _env = env;
        _googleOAuth = googleOAuth;
        _googleSheetsApi = googleSheetsApi;
        _googleSyncService = googleSyncService;
    }

    public DatabaseMode ActiveMode => _modeService.ActiveMode;
    public bool IsLiveMode => _modeService.IsLiveMode;
    public bool LiveSnapshotExists => _persistence.SnapshotExists;
    public IReadOnlyList<DatabaseTableDescriptor> Tables => _schemaCatalog.Tables;
    public IReadOnlyList<DatabaseFieldDescriptor> AllFields => _schemaCatalog.Fields;
    public IReadOnlyList<string> YardOptions => _personaService.Yards;

    [BindProperty(SupportsGet = true)]
    public string ActiveTableKey { get; set; } = "ExpectedOrders";

    [BindProperty(SupportsGet = true)]
    public string? TableSearch { get; set; }

    [BindProperty(SupportsGet = true)]
    public string ActiveTab { get; set; } = "importer";

    public Dictionary<string, int> TableRowCounts { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    public int TotalRowCount => TableRowCounts.Values.Sum();
    public List<string> ActiveTableColumns { get; private set; } = new();
    public List<TableRowView> ActiveTableRows { get; private set; } = new();

    public string SchemaCatalogJson { get; private set; } = "[]";
    public GoogleOAuthStatusView GoogleOAuthStatus { get; private set; } = new();
    public IReadOnlyList<GoogleSheetSyncProfile> GoogleSheetProfiles { get; private set; } = Array.Empty<GoogleSheetSyncProfile>();
    public int PausedDriftCount => GoogleSheetProfiles.Count(p => string.Equals(p.Status, "PausedSchemaDrift", StringComparison.OrdinalIgnoreCase));
    public string GoogleOAuthRedirectUri => Url.Page("/DeveloperDatabase", pageHandler: "GoogleOAuthCallback", values: null, protocol: Request?.Scheme ?? "http", host: Request?.Host.Value) ?? "/DeveloperDatabase?handler=GoogleOAuthCallback";

    public async Task<IActionResult> OnGetAsync()
    {
        if (!CanAccessDeveloperTools())
        {
            return Forbid();
        }

        await LoadSummaryAndTableRowsAsync();
        return Page();
    }

    public IActionResult OnPostSwitchMode(string mode)
    {
        if (!CanAccessDeveloperTools()) return Forbid();

        var parsed = Enum.TryParse<DatabaseMode>(mode, ignoreCase: true, out var targetMode)
            ? targetMode
            : DatabaseMode.Live;

        _modeService.SetMode(parsed);
        TempData["SuccessMessage"] = parsed == DatabaseMode.Live
            ? "Switched to LIVE Database mode (blank by default / populated via CSV & XML imports)."
            : "Switched to TEST Database mode (full 25-job, 4-yard Mock Data active).";

        return RedirectToPage(new { ActiveTableKey });
    }

    public async Task<IActionResult> OnPostClearLiveDatabaseAsync(string? tableKey = null)
    {
        if (!CanAccessDeveloperTools()) return Forbid();

        using var liveDb = CreateExplicitLiveContext();
        await _persistence.ClearLiveDatabaseAsync(liveDb, tableKey);

        TempData["SuccessMessage"] = string.IsNullOrWhiteSpace(tableKey) || tableKey == "all"
            ? "Live Database wiped completely blank across all 9 tables."
            : $"Cleared all rows from Live table '{tableKey}'.";

        return RedirectToPage(new { ActiveTableKey = string.IsNullOrWhiteSpace(tableKey) || tableKey == "all" ? ActiveTableKey : tableKey });
    }

    public async Task<IActionResult> OnPostResetTestDatabaseAsync()
    {
        if (!CanAccessDeveloperTools()) return Forbid();

        using var testDb = CreateExplicitTestContext();
        await _persistence.ResetTestDatabaseAsync(testDb);

        TempData["SuccessMessage"] = "Test Mock Database re-seeded across all 25 jobs and 4 yards.";
        return RedirectToPage(new { ActiveTableKey });
    }

    public async Task<IActionResult> OnPostDeleteRowAsync(string tableKey, int id)
    {
        if (!CanAccessDeveloperTools()) return Forbid();

        bool deleted = false;
        switch (tableKey)
        {
            case "ExpectedOrders":
                var eo = await _context.ExpectedOrders.FindAsync(id);
                if (eo != null) { _context.ExpectedOrders.Remove(eo); deleted = true; }
                break;
            case "ReceivingLogs":
                var rl = await _context.ReceivingLogs.FindAsync(id);
                if (rl != null) { _context.ReceivingLogs.Remove(rl); deleted = true; }
                break;
            case "InspectionLines":
                var il = await _context.InspectionLines.FindAsync(id);
                if (il != null) { _context.InspectionLines.Remove(il); deleted = true; }
                break;
            case "InspectionErrors":
                var err = await _context.InspectionErrors.FindAsync(id);
                if (err != null) { _context.InspectionErrors.Remove(err); deleted = true; }
                break;
            case "Materials":
                var mat = await _context.Materials.FindAsync(id);
                if (mat != null) { _context.Materials.Remove(mat); deleted = true; }
                break;
            case "BillsOfLading":
                var bol = await _context.BillsOfLading.FindAsync(id);
                if (bol != null) { _context.BillsOfLading.Remove(bol); deleted = true; }
                break;
            case "BolLineItems":
                var bl = await _context.BolLineItems.FindAsync(id);
                if (bl != null) { _context.BolLineItems.Remove(bl); deleted = true; }
                break;
            case "KittingLogs":
                var kl = await _context.KittingLogs.FindAsync(id);
                if (kl != null) { _context.KittingLogs.Remove(kl); deleted = true; }
                break;
            case "KittingLines":
                var kli = await _context.KittingLines.FindAsync(id);
                if (kli != null) { _context.KittingLines.Remove(kli); deleted = true; }
                break;
        }

        if (deleted)
        {
            await _context.SaveChangesAsync();
            if (_modeService.IsLiveMode)
            {
                await _persistence.SaveFromLiveContextAsync(_context);
            }
            TempData["SuccessMessage"] = $"Deleted row #{id} from {tableKey}.";
        }

        return RedirectToPage(new { ActiveTableKey = tableKey });
    }

    public async Task<IActionResult> OnPostUpdateCellAsync([FromBody] UpdateCellRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (req == null || string.IsNullOrWhiteSpace(req.TableKey) || string.IsNullOrWhiteSpace(req.FieldName) || req.Id <= 0)
        {
            return BadRequest(new { success = false, message = "Invalid cell update request." });
        }

        object? entity = req.TableKey switch
        {
            "ExpectedOrders" => await _context.ExpectedOrders.FindAsync(req.Id),
            "ReceivingLogs" => await _context.ReceivingLogs.FindAsync(req.Id),
            "InspectionLines" => await _context.InspectionLines.FindAsync(req.Id),
            "InspectionErrors" => await _context.InspectionErrors.FindAsync(req.Id),
            "Materials" => await _context.Materials.FindAsync(req.Id),
            "BillsOfLading" => await _context.BillsOfLading.FindAsync(req.Id),
            "BolLineItems" => await _context.BolLineItems.FindAsync(req.Id),
            "KittingLogs" => await _context.KittingLogs.FindAsync(req.Id),
            "KittingLines" => await _context.KittingLines.FindAsync(req.Id),
            _ => null
        };

        if (entity == null)
        {
            return NotFound(new { success = false, message = $"Row #{req.Id} not found in {req.TableKey}." });
        }

        var fieldMeta = _schemaCatalog.FindField(req.TableKey, req.FieldName);
        if (fieldMeta != null && fieldMeta.IsCustomField)
        {
            if (!TryNormalizeCustomFieldCell(req.Value, fieldMeta.DataType, out var normalizedVal, out var customErr))
            {
                return BadRequest(new { success = false, message = customErr });
            }
            CustomFieldHelper.SetValue(entity, fieldMeta.FieldName, normalizedVal);
        }
        else
        {
            var prop = entity.GetType().GetProperty(req.FieldName);
            if (prop == null || !prop.CanWrite || string.Equals(prop.Name, "Id", StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(new { success = false, message = $"Field '{req.FieldName}' is read-only or not found." });
            }

            if (!TryConvertAndSetProperty(entity, prop, req.Value, out var errMsg))
            {
                return BadRequest(new { success = false, message = errMsg });
            }
        }

        await _context.SaveChangesAsync();
        if (_modeService.IsLiveMode)
        {
            await _persistence.SaveFromLiveContextAsync(_context);
        }

        return new JsonResult(new { success = true, value = req.Value ?? string.Empty });
    }

    public IActionResult OnPostCreateCustomField([FromBody] CreateCustomFieldRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (req == null) return BadRequest(new { success = false, message = "Invalid field definition." });

        var (ok, err, field) = _schemaCatalog.AddCustomField(req.TableKey, req.FieldName, req.DisplayName, req.DataType, req.Description);
        if (!ok || field == null)
        {
            return BadRequest(new { success = false, message = err ?? "Could not create custom DB field." });
        }

        return new JsonResult(new
        {
            success = true,
            field = new
            {
                field.TableKey,
                field.TableDisplayName,
                field.FieldName,
                field.DisplayName,
                field.DataType,
                field.IsRequired,
                field.IsAutoGeneratedId,
                field.Description,
                field.PipelineUsage,
                field.IsCustomField
            }
        });
    }

    public IActionResult OnPostSaveGoogleOAuthClient([FromBody] SaveOAuthClientRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleOAuth == null || req == null)
        {
            return BadRequest(new { success = false, message = "Google OAuth service is unavailable." });
        }

        var (ok, err) = _googleOAuth.SaveClientCredentials(req.ClientId, req.ClientSecret);
        if (!ok)
        {
            return BadRequest(new { success = false, message = err ?? "Failed to save client credentials." });
        }

        return new JsonResult(new { success = true, status = _googleOAuth.GetStatus() });
    }

    public async Task<IActionResult> OnPostUploadGoogleOAuthJsonAsync(IFormFile? clientJsonFile)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleOAuth == null || clientJsonFile == null || clientJsonFile.Length == 0)
        {
            TempData["WarningMessage"] = "Select a valid Google Cloud OAuth client_secret JSON file.";
            return RedirectToPage(new { ActiveTableKey, ActiveTab = "gsheets" });
        }

        using var reader = new StreamReader(clientJsonFile.OpenReadStream());
        var json = await reader.ReadToEndAsync();
        var (ok, err) = _googleOAuth.ParseAndSaveClientJson(json);
        TempData[ok ? "SuccessMessage" : "WarningMessage"] = ok
            ? "Corporate Google OAuth client configuration encrypted and saved. Click Sign in with Corporate Google Account to link."
            : err;
        return RedirectToPage(new { ActiveTableKey, ActiveTab = "gsheets" });
    }

    public IActionResult OnGetStartGoogleOAuth()
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleOAuth == null)
        {
            TempData["WarningMessage"] = "Google OAuth manager is not configured.";
            return RedirectToPage(new { ActiveTableKey, ActiveTab = "gsheets" });
        }

        var (ok, url, err) = _googleOAuth.BuildAuthorizationUrl(GoogleOAuthRedirectUri);
        if (!ok || string.IsNullOrWhiteSpace(url))
        {
            TempData["WarningMessage"] = err ?? "Configure Google OAuth Client ID and Client Secret first.";
            return RedirectToPage(new { ActiveTableKey, ActiveTab = "gsheets" });
        }

        return Redirect(url);
    }

    public async Task<IActionResult> OnGetGoogleOAuthCallbackAsync(string? code, string? state, string? error)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleOAuth == null)
        {
            TempData["WarningMessage"] = "Google OAuth manager is not configured.";
            return RedirectToPage(new { ActiveTableKey, ActiveTab = "gsheets" });
        }

        if (!string.IsNullOrWhiteSpace(error))
        {
            TempData["WarningMessage"] = $"Google sign-in canceled or denied: {error}";
            return RedirectToPage(new { ActiveTableKey, ActiveTab = "gsheets" });
        }

        var (ok, err, status) = await _googleOAuth.CompleteAuthorizationCodeCallbackAsync(code, state, GoogleOAuthRedirectUri);
        TempData[ok ? "SuccessMessage" : "WarningMessage"] = ok
            ? $"Linked Corporate Google Account: {status.LinkedEmail ?? "Connected"}."
            : (err ?? "Failed to complete Google OAuth linking.");
        return RedirectToPage(new { ActiveTableKey, ActiveTab = "gsheets" });
    }

    public async Task<IActionResult> OnPostDisconnectGoogleAccountAsync()
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleOAuth != null)
        {
            await _googleOAuth.DisconnectAsync();
            TempData["SuccessMessage"] = "Disconnected Corporate Google Account tokens.";
        }
        return RedirectToPage(new { ActiveTableKey, ActiveTab = "gsheets" });
    }

    public async Task<IActionResult> OnPostFetchGoogleSheetTabsAsync([FromBody] FetchTabsRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleSheetsApi == null || req == null)
        {
            return BadRequest(new { success = false, message = "Google Sheets API service unavailable." });
        }

        var spreadsheetId = GoogleSheetsSyncService.ExtractSpreadsheetId(req.SpreadsheetIdOrUrl);
        if (string.IsNullOrWhiteSpace(spreadsheetId))
        {
            return BadRequest(new { success = false, message = "Enter a valid Google Sheet ID or https://docs.google.com/spreadsheets/d/... URL." });
        }

        try
        {
            var meta = await _googleSheetsApi.GetSpreadsheetMetadataAsync(spreadsheetId);
            return new JsonResult(new { success = true, metadata = meta });
        }
        catch (Exception ex)
        {
            return BadRequest(new { success = false, message = ex.Message });
        }
    }

    public async Task<IActionResult> OnPostLoadGoogleSheetPreviewAsync([FromBody] LoadSheetTabRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleSheetsApi == null || req == null || string.IsNullOrWhiteSpace(req.TabName))
        {
            return BadRequest(new { success = false, message = "Select a valid Google Sheet and worksheet tab." });
        }

        var spreadsheetId = GoogleSheetsSyncService.ExtractSpreadsheetId(req.SpreadsheetIdOrUrl);
        if (string.IsNullOrWhiteSpace(spreadsheetId))
        {
            return BadRequest(new { success = false, message = "Invalid Google Sheet ID." });
        }

        try
        {
            var grid = await _googleSheetsApi.GetTabGridAsync(spreadsheetId, req.TabName.Trim());
            var session = _importEngine.CreateSessionFromGrid($"{req.SpreadsheetTitle ?? spreadsheetId} [{req.TabName}]", "GSHEET", grid);
            var preview = _importEngine.GetPreviewWindow(session.SessionId, maxRows: 120, maxCols: 50);
            return new JsonResult(new { success = true, preview });
        }
        catch (Exception ex)
        {
            return BadRequest(new { success = false, message = ex.Message });
        }
    }

    public async Task<IActionResult> OnPostSaveGoogleSheetIntegrationAsync([FromBody] SaveGoogleSheetIntegrationRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleSyncService == null || req == null)
        {
            return BadRequest(new { success = false, message = "Google Sheets sync service unavailable." });
        }

        try
        {
            var outcome = await _googleSyncService.CreateOrUpdateProfileAndSyncAsync(req);
            if (!outcome.Success && !outcome.PausedForSchemaDrift)
            {
                return BadRequest(new { success = false, message = outcome.Message, outcome });
            }

            if (outcome.Success && !_modeService.IsLiveMode)
            {
                _modeService.SetMode(DatabaseMode.Live);
            }

            return new JsonResult(new { success = true, outcome });
        }
        catch (Exception ex)
        {
            return BadRequest(new { success = false, message = ex.Message });
        }
    }

    public async Task<IActionResult> OnPostSyncGoogleSheetNowAsync([FromBody] ProfileActionRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleSyncService == null || req == null || req.ProfileId == Guid.Empty)
        {
            return BadRequest(new { success = false, message = "Invalid integration profile ID." });
        }

        var outcome = await _googleSyncService.SyncProfileNowAsync(req.ProfileId, "Manual");
        return new JsonResult(new { success = outcome.Success, outcome });
    }

    public IActionResult OnPostToggleGoogleSheetPause([FromBody] ProfileActionRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleSyncService == null || req == null || req.ProfileId == Guid.Empty)
        {
            return BadRequest(new { success = false, message = "Invalid integration profile ID." });
        }

        var (ok, msg) = _googleSyncService.TogglePause(req.ProfileId);
        if (!ok) return BadRequest(new { success = false, message = msg });
        return new JsonResult(new { success = true, message = msg });
    }

    public IActionResult OnPostDeleteGoogleSheetIntegration([FromBody] ProfileActionRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleSyncService == null || req == null || req.ProfileId == Guid.Empty)
        {
            return BadRequest(new { success = false, message = "Invalid integration profile ID." });
        }

        bool deleted = _googleSyncService.DeleteProfile(req.ProfileId);
        return new JsonResult(new { success = deleted, message = deleted ? "Integration deleted." : "Profile not found." });
    }

    public IActionResult OnPostUploadFile(IFormFile? file)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (file == null || file.Length == 0)
        {
            return BadRequest(new { success = false, message = "Select a non-empty .csv or .xml file." });
        }

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext != ".csv" && ext != ".xml")
        {
            return BadRequest(new { success = false, message = "Only .csv and .xml files are supported." });
        }

        try
        {
            using var stream = file.OpenReadStream();
            var session = _importEngine.ParseAndCreateSession(file.FileName, stream);
            var preview = _importEngine.GetPreviewWindow(session.SessionId, maxRows: 120, maxCols: 50);
            return new JsonResult(new { success = true, preview });
        }
        catch (Exception ex)
        {
            return BadRequest(new { success = false, message = $"Unable to parse file: {ex.Message}" });
        }
    }

    public IActionResult OnPostScanHeaders([FromBody] ScanHeadersRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (req == null || req.SessionId == Guid.Empty)
        {
            return BadRequest(new { success = false, message = "Invalid upload session." });
        }

        var columns = _importEngine.ScanHeaderRow(
            req.SessionId,
            req.HeaderRow1Based,
            req.StartRow1Based,
            req.EndRow1Based,
            req.StartCol1Based,
            req.EndCol1Based);

        return new JsonResult(new { success = true, columns });
    }

    public async Task<IActionResult> OnPostCheckDuplicatesAsync([FromBody] ImportApiRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (req == null || req.SessionId == Guid.Empty)
        {
            return BadRequest(new { success = false, message = "Invalid duplicate scan request." });
        }

        using var liveDb = CreateExplicitLiveContext();
        _persistence.LoadIntoLiveContext(liveDb);

        var checkReq = new ImportExecutionRequest
        {
            SessionId = req.SessionId,
            HeaderRow1Based = req.HeaderRow1Based,
            StartRow1Based = req.StartRow1Based,
            EndRow1Based = req.EndRow1Based,
            StartCol1Based = req.StartCol1Based,
            EndCol1Based = req.EndCol1Based,
            DefaultYard = req.DefaultYard,
            Mappings = req.Mappings ?? new List<ColumnMappingDto>()
        };

        var checkResult = await _importEngine.CheckDuplicatesAsync(liveDb, req.SessionId, checkReq);
        if (!checkResult.Success)
        {
            return BadRequest(new { success = false, message = checkResult.ErrorMessage, check = checkResult });
        }

        return new JsonResult(new { success = true, check = checkResult });
    }

    public async Task<IActionResult> OnPostExecuteImportAsync([FromBody] ImportApiRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (req == null || req.SessionId == Guid.Empty)
        {
            return BadRequest(new { success = false, message = "Invalid import request." });
        }

        using var liveDb = CreateExplicitLiveContext();
        _persistence.LoadIntoLiveContext(liveDb);

        var execReq = new ImportExecutionRequest
        {
            SessionId = req.SessionId,
            HeaderRow1Based = req.HeaderRow1Based,
            StartRow1Based = req.StartRow1Based,
            EndRow1Based = req.EndRow1Based,
            StartCol1Based = req.StartCol1Based,
            EndCol1Based = req.EndCol1Based,
            DefaultYard = req.DefaultYard,
            Mappings = req.Mappings ?? new List<ColumnMappingDto>(),
            DefaultDuplicateAction = string.IsNullOrWhiteSpace(req.DefaultDuplicateAction) ? "Skip" : req.DefaultDuplicateAction,
            DuplicateResolutions = req.DuplicateResolutions ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        };

        var result = await _importEngine.ExecuteImportAsync(liveDb, req.SessionId, execReq, persistLiveSnapshot: true);
        if (!result.Success)
        {
            return BadRequest(new { success = false, message = result.ErrorMessage, result });
        }

        if (req.SwitchToLiveAfterImport && !_modeService.IsLiveMode)
        {
            _modeService.SetMode(DatabaseMode.Live);
        }

        return new JsonResult(new { success = true, result, activeMode = _modeService.ActiveMode.ToString() });
    }

    private bool CanAccessDeveloperTools()
        => _personaService.CurrentPersona.IsDevAdmin;

    private static AppDbContext CreateExplicitLiveContext()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(DatabaseModeService.LiveStoreName)
            .Options;
        return new AppDbContext(opts);
    }

    private static AppDbContext CreateExplicitTestContext()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(DatabaseModeService.TestStoreName)
            .Options;
        return new AppDbContext(opts);
    }

    private async Task LoadSummaryAndTableRowsAsync()
    {
        TableRowCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["ExpectedOrders"] = await _context.ExpectedOrders.CountAsync(),
            ["ReceivingLogs"] = await _context.ReceivingLogs.CountAsync(),
            ["InspectionLines"] = await _context.InspectionLines.CountAsync(),
            ["InspectionErrors"] = await _context.InspectionErrors.CountAsync(),
            ["Materials"] = await _context.Materials.CountAsync(),
            ["BillsOfLading"] = await _context.BillsOfLading.CountAsync(),
            ["BolLineItems"] = await _context.BolLineItems.CountAsync(),
            ["KittingLogs"] = await _context.KittingLogs.CountAsync(),
            ["KittingLines"] = await _context.KittingLines.CountAsync()
        };

        if (!_schemaCatalog.TablesByKey.ContainsKey(ActiveTableKey))
        {
            ActiveTableKey = "ExpectedOrders";
        }

        GoogleOAuthStatus = _googleOAuth?.GetStatus() ?? new GoogleOAuthStatusView();
        GoogleSheetProfiles = _googleSyncService?.GetAllProfiles() ?? Array.Empty<GoogleSheetSyncProfile>();

        SchemaCatalogJson = JsonSerializer.Serialize(_schemaCatalog.Fields.Select(f => new
        {
            f.TableKey,
            f.TableDisplayName,
            f.FieldName,
            f.DisplayName,
            f.DataType,
            f.IsRequired,
            f.IsAutoGeneratedId,
            f.Description,
            f.PipelineUsage,
            f.IsCustomField
        }));

        switch (ActiveTableKey)
        {
            case "ExpectedOrders":
                BuildRows(await _context.ExpectedOrders.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("ExpectedOrders", new[] { "OrderId", "JobNumber", "PoNumber", "PurchaserType", "OrderingYard", "DestinationYard", "VendorName", "NextExpectedReceivingDate", "ExpectedFulfillmentDate", "YardStatus", "ReceivingStatus", "ClientName", "RequestedBy", "QuoteNumber" }));
                break;
            case "ReceivingLogs":
                BuildRows(await _context.ReceivingLogs.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("ReceivingLogs", new[] { "InspectionId", "OrderId", "JobNumber", "PoNumber", "PurchaserType", "YardName", "VendorName", "PackingSlipNumber", "StagingLocation", "Status", "ArrivalDateTime", "ClientName" }));
                break;
            case "InspectionLines":
                BuildRows(await _context.InspectionLines.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("InspectionLines", new[] { "ReceivingLogEntryId", "InspectionId", "OrderId", "PoNumber", "PoLineNumber", "BomId", "ItemDescription", "QuantityOrdered", "QuantityDue", "QuantityReceivedThisShipment", "HeatNumber", "StorageLocation" }));
                break;
            case "InspectionErrors":
                BuildRows(await _context.InspectionErrors.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("InspectionErrors", new[] { "ErrorId", "InspectionId", "OrderId", "JobNumber", "PoNumber", "YardName", "ErrorType", "Severity", "BomId", "BallInCourt", "Status", "ErrorDescription" }));
                break;
            case "Materials":
                BuildRows(await _context.Materials.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("Materials", new[] { "InventoryId", "OrderId", "InspectionId", "JobNumber", "PoNumber", "BomId", "Description", "TransactionType", "QuantityReceived", "QuantityShipped", "Unit", "YardName", "BinLocation", "HeatNumber" }));
                break;
            case "BillsOfLading":
                BuildRows(await _context.BillsOfLading.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("BillsOfLading", new[] { "BolNumber", "JobNumber", "OriginYard", "DestinationYard", "DestinationDepartment", "ShipTo", "Type", "Priorities", "ControlNumber", "Status", "Kitter" }));
                break;
            case "BolLineItems":
                BuildRows(await _context.BolLineItems.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("BolLineItems", new[] { "BillOfLadingId", "BolNumber", "BomId", "Description", "Quantity", "QuantityPicked", "Unit", "HeatNumber", "KittedLocation", "StageLocation" }));
                break;
            case "KittingLogs":
                BuildRows(await _context.KittingLogs.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("KittingLogs", new[] { "BolNumber", "JobNumber", "OriginYard", "DestinationYard", "DestinationDepartment", "ShipTo", "Type", "Status", "AssignedKitter" }));
                break;
            case "KittingLines":
                BuildRows(await _context.KittingLines.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("KittingLines", new[] { "KittingLogEntryId", "BomId", "Description", "QuantityOrdered", "QuantityPicked", "KitLocation", "StageLocation", "SelectedHeatNumber" }));
                break;
        }
    }

    private string[] AppendCustomColumns(string tableKey, string[] builtInCols)
    {
        var customNames = _schemaCatalog.GetCustomFieldsForTable(tableKey).Select(f => f.FieldName);
        return builtInCols.Concat(customNames).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private void BuildRows<T>(IEnumerable<T> items, string[] columns)
    {
        ActiveTableColumns = columns.ToList();
        var term = TableSearch?.Trim();
        var customFieldSet = new HashSet<string>(_schemaCatalog.GetCustomFieldsForTable(ActiveTableKey).Select(f => f.FieldName), StringComparer.OrdinalIgnoreCase);

        var props = typeof(T).GetProperties()
            .Where(p => columns.Contains(p.Name, StringComparer.OrdinalIgnoreCase) || p.Name == "Id")
            .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

        var rows = new List<TableRowView>();
        foreach (var item in items)
        {
            int id = props.TryGetValue("Id", out var idProp) && idProp.GetValue(item) is int idVal ? idVal : 0;
            var cells = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool matches = string.IsNullOrWhiteSpace(term);

            foreach (var col in columns)
            {
                string valStr = string.Empty;
                if (customFieldSet.Contains(col))
                {
                    valStr = CustomFieldHelper.GetValue(item, col);
                }
                else if (props.TryGetValue(col, out var p))
                {
                    var val = p.GetValue(item);
                    valStr = val switch
                    {
                        DateTime dt => dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                        decimal d => d.ToString("0.####", CultureInfo.InvariantCulture),
                        null => string.Empty,
                        _ => val.ToString() ?? string.Empty
                    };
                }
                cells[col] = valStr;
                if (!matches && valStr.Contains(term!, StringComparison.OrdinalIgnoreCase))
                {
                    matches = true;
                }
            }

            if (matches)
            {
                rows.Add(new TableRowView { Id = id, Cells = cells });
                if (rows.Count >= 100) break;
            }
        }

        ActiveTableRows = rows;
    }

    private static bool TryNormalizeCustomFieldCell(string? rawValue, string dataType, out string? normalized, out string error)
    {
        error = string.Empty;
        var trimmed = rawValue?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            normalized = string.Empty;
            return true;
        }

        switch (dataType)
        {
            case "Int32":
                if (!int.TryParse(trimmed, NumberStyles.Any, CultureInfo.InvariantCulture, out int iv))
                { error = "Expected integer value."; normalized = null; return false; }
                normalized = iv.ToString(CultureInfo.InvariantCulture);
                return true;
            case "Decimal":
                if (!decimal.TryParse(trimmed.Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal dv))
                { error = "Expected decimal value."; normalized = null; return false; }
                normalized = dv.ToString("0.####", CultureInfo.InvariantCulture);
                return true;
            case "Boolean":
                bool bv = trimmed.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                          trimmed.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
                          trimmed.Equals("y", StringComparison.OrdinalIgnoreCase) ||
                          trimmed == "1";
                normalized = bv ? "true" : "false";
                return true;
            case "DateTime":
                if (!DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dt))
                { error = "Expected valid date/time."; normalized = null; return false; }
                normalized = dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                return true;
            default:
                normalized = trimmed;
                return true;
        }
    }

    private static bool TryConvertAndSetProperty(object entity, System.Reflection.PropertyInfo prop, string? rawValue, out string error)
    {
        error = string.Empty;
        var targetType = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
        var trimmed = rawValue?.Trim();

        try
        {
            if (targetType == typeof(string))
            {
                prop.SetValue(entity, trimmed ?? string.Empty);
                return true;
            }

            if (string.IsNullOrWhiteSpace(trimmed))
            {
                if (Nullable.GetUnderlyingType(prop.PropertyType) != null)
                {
                    prop.SetValue(entity, null);
                    return true;
                }
                if (targetType == typeof(int)) { prop.SetValue(entity, 0); return true; }
                if (targetType == typeof(decimal)) { prop.SetValue(entity, 0m); return true; }
                if (targetType == typeof(bool)) { prop.SetValue(entity, false); return true; }
            }

            if (targetType == typeof(int))
            {
                if (!int.TryParse(trimmed, out int iv)) { error = "Expected integer value."; return false; }
                prop.SetValue(entity, iv);
                return true;
            }

            if (targetType == typeof(decimal))
            {
                if (!decimal.TryParse(trimmed!.Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal dv))
                { error = "Expected decimal value."; return false; }
                prop.SetValue(entity, dv);
                return true;
            }

            if (targetType == typeof(bool))
            {
                bool bv = trimmed!.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                          trimmed.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
                          trimmed.Equals("y", StringComparison.OrdinalIgnoreCase) ||
                          trimmed == "1";
                prop.SetValue(entity, bv);
                return true;
            }

            if (targetType == typeof(DateTime))
            {
                if (!DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dt))
                { error = "Expected valid date/time."; return false; }
                prop.SetValue(entity, dt);
                return true;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }

        error = $"Unsupported field type {targetType.Name}.";
        return false;
    }

    public sealed class TableRowView
    {
        public int Id { get; set; }
        public Dictionary<string, string> Cells { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class UpdateCellRequest
    {
        public string TableKey { get; set; } = string.Empty;
        public int Id { get; set; }
        public string FieldName { get; set; } = string.Empty;
        public string? Value { get; set; }
    }

    public sealed class ScanHeadersRequest
    {
        public Guid SessionId { get; set; }
        public int HeaderRow1Based { get; set; } = 1;
        public int StartRow1Based { get; set; } = 2;
        public int EndRow1Based { get; set; }
        public int StartCol1Based { get; set; } = 1;
        public int EndCol1Based { get; set; }
    }

    public sealed class ImportApiRequest
    {
        public Guid SessionId { get; set; }
        public int HeaderRow1Based { get; set; } = 1;
        public int StartRow1Based { get; set; } = 2;
        public int EndRow1Based { get; set; }
        public int StartCol1Based { get; set; } = 1;
        public int EndCol1Based { get; set; }
        public string DefaultYard { get; set; } = "Shep North";
        public bool SwitchToLiveAfterImport { get; set; } = true;
        public List<ColumnMappingDto>? Mappings { get; set; }
        public string DefaultDuplicateAction { get; set; } = "Skip";
        public Dictionary<string, string>? DuplicateResolutions { get; set; }
    }

    public sealed class CreateCustomFieldRequest
    {
        public string TableKey { get; set; } = "ExpectedOrders";
        public string FieldName { get; set; } = string.Empty;
        public string? DisplayName { get; set; }
        public string DataType { get; set; } = "String";
        public string? Description { get; set; }
    }

    public sealed class SaveOAuthClientRequest
    {
        public string ClientId { get; set; } = string.Empty;
        public string ClientSecret { get; set; } = string.Empty;
    }

    public sealed class FetchTabsRequest
    {
        public string SpreadsheetIdOrUrl { get; set; } = string.Empty;
    }

    public sealed class LoadSheetTabRequest
    {
        public string SpreadsheetIdOrUrl { get; set; } = string.Empty;
        public string? SpreadsheetTitle { get; set; }
        public string TabName { get; set; } = string.Empty;
    }

    public sealed class ProfileActionRequest
    {
        public Guid ProfileId { get; set; }
    }
}
