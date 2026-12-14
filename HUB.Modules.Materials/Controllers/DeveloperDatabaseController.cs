using System.Globalization;
using System.Text.Json;
using HUB.Core.Data;
using MaterialsAlstar.Data;
using MaterialsAlstar.Services;
using MaterialsAlstar.ViewModels;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MaterialsAlstar.Controllers;

[Route("DataStudio")]
[Route("DeveloperDatabase")]
[Route("Materials/DeveloperDatabase")]
public class DeveloperDatabaseController : Controller
{
    private readonly AppDbContext _context;
    private readonly HubDbContext? _hubContext;
    private readonly IDatabaseModeService _modeService;
    private readonly LiveDatabasePersistenceService _persistence;
    private readonly DatabaseSchemaCatalog _schemaCatalog;
    private readonly SpreadsheetImportEngine _importEngine;
    private readonly IUserPersonaService _personaService;
    private readonly IWebHostEnvironment? _env;
    private readonly GoogleOAuthManager? _googleOAuth;
    private readonly IGoogleSheetsApiAdapter? _googleSheetsApi;
    private readonly GoogleSheetsSyncService? _googleSyncService;

    public DeveloperDatabaseController(
        AppDbContext context,
        IDatabaseModeService modeService,
        LiveDatabasePersistenceService persistence,
        DatabaseSchemaCatalog schemaCatalog,
        SpreadsheetImportEngine importEngine,
        IUserPersonaService? personaService = null,
        IWebHostEnvironment? env = null,
        GoogleOAuthManager? googleOAuth = null,
        IGoogleSheetsApiAdapter? googleSheetsApi = null,
        GoogleSheetsSyncService? googleSyncService = null,
        HubDbContext? hubContext = null)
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
        _hubContext = hubContext;
    }

    private string GoogleOAuthRedirectUri =>
        Url?.Action(nameof(GoogleOAuthCallback), "DeveloperDatabase", values: null, protocol: Request?.Scheme ?? "http", host: Request?.Host.Value)
        ?? $"{(Request?.PathBase.HasValue == true ? Request.PathBase.Value!.TrimEnd('/') : string.Empty)}/DataStudio/GoogleOAuthCallback";

    private bool CanAccessDeveloperTools()
        => _personaService.CanAccessDataStudio;

    [HttpGet("")]
    [HttpGet("Index")]
    public async Task<IActionResult> Index(
        string ActiveTableKey = "ExpectedOrders",
        string? TableSearch = null,
        string ActiveTab = "importer")
    {
        if (!CanAccessDeveloperTools())
        {
            return Forbid();
        }

        var vm = new DeveloperDatabaseViewModel(_modeService, _persistence, _schemaCatalog, _personaService)
        {
            ActiveTableKey = string.IsNullOrWhiteSpace(ActiveTableKey) ? "ExpectedOrders" : ActiveTableKey,
            TableSearch = TableSearch,
            ActiveTab = string.IsNullOrWhiteSpace(ActiveTab) ? "importer" : ActiveTab,
            GoogleOAuthRedirectUri = GoogleOAuthRedirectUri
        };

        await LoadSummaryAndTableRowsAsync(vm);
        return View(vm);
    }

    [HttpPost("SwitchMode")]
    public IActionResult SwitchMode(string mode, string ActiveTableKey = "ExpectedOrders")
    {
        if (!CanAccessDeveloperTools()) return Forbid();

        var parsed = Enum.TryParse<DatabaseMode>(mode, ignoreCase: true, out var targetMode)
            ? targetMode
            : DatabaseMode.Live;

        _modeService.SetMode(parsed);
        if (parsed == DatabaseMode.Live)
        {
            using var hubLiveDb = CreateExplicitHubLiveContext();
            _persistence.LoadIntoHubLiveContext(hubLiveDb);

            if (HttpContext?.Request.Cookies.TryGetValue(UserPersonaService.PersonaCookieName, out var activeCookie) == true &&
                !string.IsNullOrWhiteSpace(activeCookie))
            {
                var cleanKey = activeCookie.Trim().ToLowerInvariant();
                bool validLiveUser = hubLiveDb.HubUsers.AsNoTracking()
                    .Any(u => u.IsActive && u.UserKey.ToLower() == cleanKey);
                if (!validLiveUser)
                {
                    Response?.Cookies.Append(
                        UserPersonaService.PersonaCookieName,
                        HubDbInitializer.ProtectedDevUserKey,
                        new CookieOptions
                        {
                            HttpOnly = true,
                            Secure = Request?.IsHttps ?? false,
                            SameSite = SameSiteMode.Lax,
                            Expires = DateTimeOffset.UtcNow.AddDays(30)
                        });
                }
            }
        }

        SafeSetTempData("SuccessMessage", parsed == DatabaseMode.Live
            ? "Switched to LIVE Database mode (blank operational data + protected Dev Admin account; mock users hidden)."
            : "Switched to TEST Database mode (full 25-job, 4-yard Mock Data & 27 test roles active).");

        return RedirectToAction(nameof(Index), new { ActiveTableKey });
    }

    [HttpPost("ClearLiveDatabase")]
    public async Task<IActionResult> ClearLiveDatabase(string? tableKey = null, string ActiveTableKey = "ExpectedOrders")
    {
        if (!CanAccessDeveloperTools()) return Forbid();

        using var liveDb = CreateExplicitLiveContext();
        using var hubLiveDb = CreateExplicitHubLiveContext();
        _persistence.LoadIntoLiveContext(liveDb);
        _persistence.LoadIntoHubLiveContext(hubLiveDb);
        await _persistence.ClearLiveDatabaseAsync(liveDb, tableKey, hubLiveDb);

        SafeSetTempData("SuccessMessage", string.IsNullOrWhiteSpace(tableKey) || tableKey == "all"
            ? "Live Database wiped blank across operational tables and Global Jobs (protected Dev Admin account retained)."
            : string.Equals(tableKey, "HubUsers", StringComparison.OrdinalIgnoreCase)
                ? "Cleared non-protected Global Users from Live HubUsers table (protected Dev Admin account retained)."
                : $"Cleared all rows from Live table '{tableKey}'.");

        return RedirectToAction(nameof(Index), new
        {
            ActiveTableKey = string.IsNullOrWhiteSpace(tableKey) || tableKey == "all" ? ActiveTableKey : tableKey
        });
    }

    [HttpPost("ResetTestDatabase")]
    public async Task<IActionResult> ResetTestDatabase(string ActiveTableKey = "ExpectedOrders")
    {
        if (!CanAccessDeveloperTools()) return Forbid();

        using var testDb = CreateExplicitTestContext();
        using var hubTestDb = CreateExplicitHubTestContext();
        await _persistence.ResetTestDatabaseAsync(testDb, hubTestDb);

        SafeSetTempData("SuccessMessage", "Test Mock Database re-seeded across Global Job/User logs, 25 jobs & 4 yards.");
        return RedirectToAction(nameof(Index), new { ActiveTableKey });
    }

    [HttpPost("DeleteRow")]
    public async Task<IActionResult> DeleteRow(string tableKey, int id)
    {
        if (!CanAccessDeveloperTools()) return Forbid();

        bool deleted = false;
        bool deletedHub = false;
        switch (tableKey)
        {
            case "HubJobs":
                if (_hubContext != null)
                {
                    var hj = await _hubContext.HubJobs.FindAsync(id);
                    if (hj != null) { _hubContext.HubJobs.Remove(hj); deletedHub = true; }
                }
                break;
            case "HubUsers":
                if (_hubContext != null)
                {
                    var hu = await _hubContext.HubUsers.FindAsync(id);
                    if (hu != null)
                    {
                        if (HubDbInitializer.IsProtectedDevUser(hu))
                        {
                            SafeSetTempData("ErrorMessage", "Protected Dev Admin account (Aaron Victoria) cannot be deleted.");
                            return RedirectToAction(nameof(Index), new { ActiveTableKey = tableKey, ActiveTab = "explorer" });
                        }
                        _hubContext.HubUsers.Remove(hu);
                        deletedHub = true;
                    }
                }
                break;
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
                await _persistence.SaveFromLiveContextAsync(_context, _hubContext);
            }
            SafeSetTempData("SuccessMessage", $"Deleted row #{id} from {tableKey}.");
        }
        else if (deletedHub && _hubContext != null)
        {
            await _hubContext.SaveChangesAsync();
            if (_modeService.IsLiveMode)
            {
                await _persistence.SaveFromHubLiveContextAsync(_hubContext, _context);
            }
            SafeSetTempData("SuccessMessage", $"Deleted row #{id} from {tableKey}.");
        }

        return RedirectToAction(nameof(Index), new { ActiveTableKey = tableKey, ActiveTab = "explorer" });
    }

    [HttpPost("UpdateCell")]
    public async Task<IActionResult> UpdateCell([FromBody] UpdateCellRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (req == null || string.IsNullOrWhiteSpace(req.TableKey) || string.IsNullOrWhiteSpace(req.FieldName) || req.Id <= 0)
        {
            return BadRequest(new { success = false, message = "Invalid cell update request." });
        }

        bool isHubTable = string.Equals(req.TableKey, "HubJobs", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(req.TableKey, "HubUsers", StringComparison.OrdinalIgnoreCase);

        object? entity = req.TableKey switch
        {
            "HubJobs" => _hubContext != null ? await _hubContext.HubJobs.FindAsync(req.Id) : null,
            "HubUsers" => _hubContext != null ? await _hubContext.HubUsers.FindAsync(req.Id) : null,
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

        if (entity is HUB.Core.Models.HubUserRecord protectedTarget &&
            HubDbInitializer.IsProtectedDevUser(protectedTarget))
        {
            if (string.Equals(req.FieldName, nameof(HUB.Core.Models.HubUserRecord.UserKey), StringComparison.OrdinalIgnoreCase) ||
                (string.Equals(req.FieldName, nameof(HUB.Core.Models.HubUserRecord.RoleCategory), StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(req.Value?.Trim(), "DevAdmin", StringComparison.OrdinalIgnoreCase)) ||
                (string.Equals(req.FieldName, nameof(HUB.Core.Models.HubUserRecord.IsActive), StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(req.Value?.Trim(), "false", StringComparison.OrdinalIgnoreCase)))
            {
                return BadRequest(new { success = false, message = "Protected Dev Admin UserKey, DevAdmin role, and Active status cannot be modified or disabled." });
            }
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

        if (isHubTable && _hubContext != null)
        {
            await _hubContext.SaveChangesAsync();
            if (_modeService.IsLiveMode)
            {
                await _persistence.SaveFromHubLiveContextAsync(_hubContext, _context);
            }
        }
        else
        {
            await _context.SaveChangesAsync();
            if (_modeService.IsLiveMode)
            {
                await _persistence.SaveFromLiveContextAsync(_context, _hubContext);
            }
        }

        return Json(new { success = true, value = req.Value ?? string.Empty });
    }

    [HttpPost("CreateCustomField")]
    public IActionResult CreateCustomField([FromBody] CreateCustomFieldRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (req == null) return BadRequest(new { success = false, message = "Invalid field definition." });

        var (ok, err, field) = _schemaCatalog.AddCustomField(req.TableKey, req.FieldName, req.DisplayName, req.DataType, req.Description);
        if (!ok || field == null)
        {
            return BadRequest(new { success = false, message = err ?? "Could not create custom DB field." });
        }

        return Json(new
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

    [HttpPost("SaveGoogleOAuthClient")]
    public IActionResult SaveGoogleOAuthClient([FromBody] SaveOAuthClientRequest? req)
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

        return Json(new { success = true, status = _googleOAuth.GetStatus() });
    }

    [HttpPost("UploadGoogleOAuthJson")]
    public async Task<IActionResult> UploadGoogleOAuthJson(IFormFile? clientJsonFile, string ActiveTableKey = "ExpectedOrders")
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleOAuth == null || clientJsonFile == null || clientJsonFile.Length == 0)
        {
            SafeSetTempData("WarningMessage", "Select a valid Google Cloud OAuth client_secret JSON file.");
            return RedirectToAction(nameof(Index), new { ActiveTableKey, ActiveTab = "gsheets" });
        }

        using var reader = new StreamReader(clientJsonFile.OpenReadStream());
        var json = await reader.ReadToEndAsync();
        var (ok, err) = _googleOAuth.ParseAndSaveClientJson(json);
        SafeSetTempData(ok ? "SuccessMessage" : "WarningMessage", (ok
            ? "Corporate Google OAuth client configuration encrypted and saved. Click Sign in with Corporate Google Account to link."
            : err) ?? string.Empty);
        return RedirectToAction(nameof(Index), new { ActiveTableKey, ActiveTab = "gsheets" });
    }

    [HttpGet("StartGoogleOAuth")]
    public IActionResult StartGoogleOAuth(string ActiveTableKey = "ExpectedOrders")
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleOAuth == null)
        {
            SafeSetTempData("WarningMessage", "Google OAuth manager is not configured.");
            return RedirectToAction(nameof(Index), new { ActiveTableKey, ActiveTab = "gsheets" });
        }

        var (ok, url, err) = _googleOAuth.BuildAuthorizationUrl(GoogleOAuthRedirectUri);
        if (!ok || string.IsNullOrWhiteSpace(url))
        {
            SafeSetTempData("WarningMessage", err ?? "Configure Google OAuth Client ID and Client Secret first.");
            return RedirectToAction(nameof(Index), new { ActiveTableKey, ActiveTab = "gsheets" });
        }

        return Redirect(url);
    }

    [HttpGet("GoogleOAuthCallback")]
    public async Task<IActionResult> GoogleOAuthCallback(string? code, string? state, string? error, string ActiveTableKey = "ExpectedOrders")
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleOAuth == null)
        {
            SafeSetTempData("WarningMessage", "Google OAuth manager is not configured.");
            return RedirectToAction(nameof(Index), new { ActiveTableKey, ActiveTab = "gsheets" });
        }

        if (!string.IsNullOrWhiteSpace(error))
        {
            SafeSetTempData("WarningMessage", $"Google sign-in canceled or denied: {error}");
            return RedirectToAction(nameof(Index), new { ActiveTableKey, ActiveTab = "gsheets" });
        }

        var (ok, err, status) = await _googleOAuth.CompleteAuthorizationCodeCallbackAsync(code, state, GoogleOAuthRedirectUri);
        SafeSetTempData(ok ? "SuccessMessage" : "WarningMessage", ok
            ? $"Linked Corporate Google Account: {status.LinkedEmail ?? "Connected"}."
            : (err ?? "Failed to complete Google OAuth linking."));
        return RedirectToAction(nameof(Index), new { ActiveTableKey, ActiveTab = "gsheets" });
    }

    [HttpPost("DisconnectGoogleAccount")]
    public async Task<IActionResult> DisconnectGoogleAccount(string ActiveTableKey = "ExpectedOrders")
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleOAuth != null)
        {
            await _googleOAuth.DisconnectAsync();
            SafeSetTempData("SuccessMessage", "Disconnected Corporate Google Account tokens.");
        }
        return RedirectToAction(nameof(Index), new { ActiveTableKey, ActiveTab = "gsheets" });
    }

    [HttpPost("FetchGoogleSheetTabs")]
    public async Task<IActionResult> FetchGoogleSheetTabs([FromBody] FetchTabsRequest? req)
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
            return Json(new { success = true, metadata = meta });
        }
        catch (Exception ex)
        {
            return BadRequest(new { success = false, message = ex.Message });
        }
    }

    [HttpPost("LoadGoogleSheetPreview")]
    public async Task<IActionResult> LoadGoogleSheetPreview([FromBody] LoadSheetTabRequest? req)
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
            return Json(new { success = true, preview });
        }
        catch (Exception ex)
        {
            return BadRequest(new { success = false, message = ex.Message });
        }
    }

    [HttpPost("SaveGoogleSheetIntegration")]
    public async Task<IActionResult> SaveGoogleSheetIntegration([FromBody] SaveGoogleSheetIntegrationRequest? req)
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

            return Json(new { success = true, outcome });
        }
        catch (Exception ex)
        {
            return BadRequest(new { success = false, message = ex.Message });
        }
    }

    [HttpPost("SyncGoogleSheetNow")]
    public async Task<IActionResult> SyncGoogleSheetNow([FromBody] ProfileActionRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleSyncService == null || req == null || req.ProfileId == Guid.Empty)
        {
            return BadRequest(new { success = false, message = "Invalid integration profile ID." });
        }

        var outcome = await _googleSyncService.SyncProfileNowAsync(req.ProfileId, "Manual");
        return Json(new { success = outcome.Success, outcome });
    }

    [HttpPost("ToggleGoogleSheetPause")]
    public IActionResult ToggleGoogleSheetPause([FromBody] ProfileActionRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleSyncService == null || req == null || req.ProfileId == Guid.Empty)
        {
            return BadRequest(new { success = false, message = "Invalid integration profile ID." });
        }

        var (ok, msg) = _googleSyncService.TogglePause(req.ProfileId);
        if (!ok) return BadRequest(new { success = false, message = msg });
        return Json(new { success = true, message = msg });
    }

    [HttpPost("DeleteGoogleSheetIntegration")]
    public IActionResult DeleteGoogleSheetIntegration([FromBody] ProfileActionRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (_googleSyncService == null || req == null || req.ProfileId == Guid.Empty)
        {
            return BadRequest(new { success = false, message = "Invalid integration profile ID." });
        }

        bool deleted = _googleSyncService.DeleteProfile(req.ProfileId);
        return Json(new { success = deleted, message = deleted ? "Integration deleted." : "Profile not found." });
    }

    [HttpPost("UploadPreview")]
    [HttpPost("UploadFile")]
    public IActionResult UploadPreview(IFormFile? file)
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
            return Json(new { success = true, preview });
        }
        catch (Exception ex)
        {
            return BadRequest(new { success = false, message = $"Unable to parse file: {ex.Message}" });
        }
    }

    [HttpPost("ScanHeaders")]
    public IActionResult ScanHeaders([FromBody] ScanHeadersRequest? req)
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

        return Json(new { success = true, columns });
    }

    [HttpPost("CheckDuplicates")]
    public async Task<IActionResult> CheckDuplicates([FromBody] ImportApiRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (req == null || req.SessionId == Guid.Empty)
        {
            return BadRequest(new { success = false, message = "Invalid duplicate scan request." });
        }

        using var liveDb = CreateExplicitLiveContext();
        _persistence.LoadIntoLiveContext(liveDb);
        using var hubLiveDb = CreateExplicitHubLiveContext();
        _persistence.LoadIntoHubLiveContext(hubLiveDb);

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

        var checkResult = await _importEngine.CheckDuplicatesAsync(liveDb, req.SessionId, checkReq, hubLiveDb);
        if (!checkResult.Success)
        {
            return BadRequest(new { success = false, message = checkResult.ErrorMessage, check = checkResult });
        }

        return Json(new { success = true, check = checkResult });
    }

    [HttpPost("ExecuteImport")]
    public async Task<IActionResult> ExecuteImport([FromBody] ImportApiRequest? req)
    {
        if (!CanAccessDeveloperTools()) return Forbid();
        if (req == null || req.SessionId == Guid.Empty)
        {
            return BadRequest(new { success = false, message = "Invalid import request." });
        }

        using var liveDb = CreateExplicitLiveContext();
        _persistence.LoadIntoLiveContext(liveDb);
        using var hubLiveDb = CreateExplicitHubLiveContext();
        _persistence.LoadIntoHubLiveContext(hubLiveDb);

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

        var result = await _importEngine.ExecuteImportAsync(liveDb, req.SessionId, execReq, persistLiveSnapshot: true, hubDb: hubLiveDb);
        if (!result.Success)
        {
            return BadRequest(new { success = false, message = result.ErrorMessage, result });
        }

        if (req.SwitchToLiveAfterImport && !_modeService.IsLiveMode)
        {
            _modeService.SetMode(DatabaseMode.Live);
        }

        return Json(new { success = true, result, activeMode = _modeService.ActiveMode.ToString() });
    }

    private void SafeSetTempData(string key, string value)
    {
        if (TempData != null) TempData[key] = value;
    }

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

    private static HubDbContext CreateExplicitHubLiveContext()
    {
        var opts = new DbContextOptionsBuilder<HubDbContext>()
            .UseInMemoryDatabase(DatabaseModeService.HubLiveStoreName)
            .Options;
        return new HubDbContext(opts);
    }

    private static HubDbContext CreateExplicitHubTestContext()
    {
        var opts = new DbContextOptionsBuilder<HubDbContext>()
            .UseInMemoryDatabase(DatabaseModeService.HubTestStoreName)
            .Options;
        return new HubDbContext(opts);
    }

    private async Task LoadSummaryAndTableRowsAsync(DeveloperDatabaseViewModel vm)
    {
        vm.TableRowCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["HubJobs"] = _hubContext != null ? await _hubContext.HubJobs.CountAsync() : 0,
            ["HubUsers"] = _hubContext != null ? await _hubContext.HubUsers.CountAsync() : 0,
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

        if (!_schemaCatalog.TablesByKey.ContainsKey(vm.ActiveTableKey))
        {
            vm.ActiveTableKey = "ExpectedOrders";
        }

        vm.GoogleOAuthStatus = _googleOAuth?.GetStatus() ?? new GoogleOAuthStatusView();
        vm.GoogleSheetProfiles = _googleSyncService?.GetAllProfiles() ?? Array.Empty<GoogleSheetSyncProfile>();

        vm.SchemaCatalogJson = JsonSerializer.Serialize(_schemaCatalog.Fields.Select(f => new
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

        switch (vm.ActiveTableKey)
        {
            case "HubJobs":
                if (_hubContext != null)
                {
                    BuildRows(vm, await _hubContext.HubJobs.AsNoTracking().OrderByDescending(x => x.JobNumber).ToListAsync(),
                        AppendCustomColumns("HubJobs", new[] { "JobNumber", "ActiveSuffixes", "ClientName", "ProjectName", "ProjectManager", "ProvinceOrCountry", "RegionSuffix", "ProjectLocation", "LsdLocation", "EstimateNumber", "Status", "GsidMmtId" }));
                }
                break;
            case "HubUsers":
                if (_hubContext != null)
                {
                    BuildRows(vm, await _hubContext.HubUsers.AsNoTracking().OrderBy(x => x.DisplayName).ToListAsync(),
                        AppendCustomColumns("HubUsers", new[] { "UserKey", "EmployeeCode", "DisplayName", "Email", "RoleCategory", "Department", "AssignedYard", "AllowedModulesCsv", "CanManageScmOrders", "CanApproveDepartmentExit", "CanApproveQaAudit", "IsActive" }));
                }
                break;
            case "ExpectedOrders":
                BuildRows(vm, await _context.ExpectedOrders.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("ExpectedOrders", new[] { "OrderId", "JobNumber", "OrderSuffix", "PoNumber", "PurchaserType", "OrderingYard", "DestinationYard", "VendorName", "LoadType", "NextExpectedReceivingDate", "ExpectedFulfillmentDate", "YardStatus", "ReceivingStatus", "ClientName" }));
                break;
            case "ReceivingLogs":
                BuildRows(vm, await _context.ReceivingLogs.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("ReceivingLogs", new[] { "InspectionId", "OrderId", "JobNumber", "PoNumber", "PurchaserType", "YardName", "VendorName", "PackingSlipNumber", "StagingLocation", "Status", "ArrivalDateTime", "ClientName" }));
                break;
            case "InspectionLines":
                BuildRows(vm, await _context.InspectionLines.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("InspectionLines", new[] { "ReceivingLogEntryId", "InspectionId", "OrderId", "PoNumber", "PoLineNumber", "BomId", "ItemDescription", "QuantityOrdered", "QuantityDue", "QuantityReceivedThisShipment", "HeatNumber", "StorageLocation" }));
                break;
            case "InspectionErrors":
                BuildRows(vm, await _context.InspectionErrors.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("InspectionErrors", new[] { "ErrorId", "InspectionId", "OrderId", "JobNumber", "PoNumber", "YardName", "ErrorType", "Severity", "BomId", "BallInCourt", "Status", "ErrorDescription" }));
                break;
            case "Materials":
                BuildRows(vm, await _context.Materials.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("Materials", new[] { "InventoryId", "OrderId", "InspectionId", "JobNumber", "PoNumber", "BomId", "Description", "TransactionType", "QuantityReceived", "QuantityShipped", "Unit", "YardName", "BinLocation", "HeatNumber" }));
                break;
            case "BillsOfLading":
                BuildRows(vm, await _context.BillsOfLading.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("BillsOfLading", new[] { "BolNumber", "JobNumber", "OriginYard", "DestinationYard", "DestinationDepartment", "ShipTo", "Type", "Priorities", "ControlNumber", "Status", "Kitter" }));
                break;
            case "BolLineItems":
                BuildRows(vm, await _context.BolLineItems.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("BolLineItems", new[] { "BillOfLadingId", "BolNumber", "BomId", "Description", "Quantity", "QuantityPicked", "Unit", "HeatNumber", "KittedLocation", "StageLocation" }));
                break;
            case "KittingLogs":
                BuildRows(vm, await _context.KittingLogs.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("KittingLogs", new[] { "BolNumber", "JobNumber", "OriginYard", "DestinationYard", "DestinationDepartment", "ShipTo", "Type", "Status", "AssignedKitter" }));
                break;
            case "KittingLines":
                BuildRows(vm, await _context.KittingLines.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(),
                    AppendCustomColumns("KittingLines", new[] { "KittingLogEntryId", "BomId", "Description", "QuantityOrdered", "QuantityPicked", "KitLocation", "StageLocation", "SelectedHeatNumber" }));
                break;
        }
    }

    private string[] AppendCustomColumns(string tableKey, string[] builtInCols)
    {
        var customNames = _schemaCatalog.GetCustomFieldsForTable(tableKey).Select(f => f.FieldName);
        return builtInCols.Concat(customNames).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private void BuildRows<T>(DeveloperDatabaseViewModel vm, IEnumerable<T> items, string[] columns)
    {
        vm.ActiveTableColumns = columns.ToList();
        var term = vm.TableSearch?.Trim();
        var customFieldSet = new HashSet<string>(_schemaCatalog.GetCustomFieldsForTable(vm.ActiveTableKey).Select(f => f.FieldName), StringComparer.OrdinalIgnoreCase);

        var props = typeof(T).GetProperties()
            .Where(p => columns.Contains(p.Name, StringComparer.OrdinalIgnoreCase) || p.Name == "Id")
            .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

        var rows = new List<DeveloperDatabaseViewModel.TableRowView>();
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
                rows.Add(new DeveloperDatabaseViewModel.TableRowView { Id = id, Cells = cells });
                if (rows.Count >= 100) break;
            }
        }

        vm.ActiveTableRows = rows;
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
