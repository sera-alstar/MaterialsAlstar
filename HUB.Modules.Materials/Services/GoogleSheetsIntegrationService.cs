using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using HUB.Core.Data;
using MaterialsAlstar.Data;

namespace MaterialsAlstar.Services;

public sealed class GoogleOAuthStatusView
{
    public bool HasClientCredentials { get; set; }
    public bool IsLinked { get; set; }
    public string? LinkedEmail { get; set; }
    public string? LinkedName { get; set; }
    public DateTime? LinkedAtUtc { get; set; }
    public string? ClientIdPreview { get; set; }
    public string? LastAuthError { get; set; }
}

internal sealed class PersistedGoogleOAuthState
{
    public string? ClientId { get; set; }
    public string? EncryptedClientSecret { get; set; }
    public string? EncryptedAccessToken { get; set; }
    public string? EncryptedRefreshToken { get; set; }
    public DateTime? AccessTokenExpiresAtUtc { get; set; }
    public string? LinkedEmail { get; set; }
    public string? LinkedName { get; set; }
    public DateTime? LinkedAtUtc { get; set; }
    public string? LastAuthError { get; set; }
}

public sealed class GoogleSheetTabInfo
{
    public int SheetId { get; set; }
    public string Title { get; set; } = string.Empty;
    public int RowCount { get; set; }
    public int ColumnCount { get; set; }
}

public sealed class GoogleSpreadsheetMetadata
{
    public string SpreadsheetId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public List<GoogleSheetTabInfo> Tabs { get; set; } = new();
}

public sealed class HeaderFingerprintSnapshot
{
    public int HeaderRow1Based { get; set; } = 1;
    public int StartCol1Based { get; set; } = 1;
    public int EndCol1Based { get; set; } = 1;
    public int LastNonEmptyHeaderCol1Based { get; set; } = 1;
    public Dictionary<int, string> HeadersByCol1Based { get; set; } = new();
}

public sealed class GoogleSheetSyncLogEntry
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string Trigger { get; set; } = "Manual"; // "Manual" | "Scheduled" | "Initial" | "DriftResume"
    public string Outcome { get; set; } = "Success"; // "Success" | "PausedSchemaDrift" | "AuthError" | "Error"
    public int Added { get; set; }
    public int Updated { get; set; }
    public int SkippedUnchanged { get; set; }
    public string Message { get; set; } = string.Empty;
}

public sealed class GoogleSheetSyncProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string SpreadsheetId { get; set; } = string.Empty;
    public string SpreadsheetTitle { get; set; } = string.Empty;
    public string TabName { get; set; } = string.Empty;
    public int? SheetGid { get; set; }
    public int HeaderRow1Based { get; set; } = 1;
    public int StartRow1Based { get; set; } = 2;
    public int EndRow1Based { get; set; }
    public bool AutoExpandEndRow { get; set; } = true;
    public int StartCol1Based { get; set; } = 1;
    public int EndCol1Based { get; set; } = 1;
    public string DefaultYard { get; set; } = "Shep North";
    public List<ColumnMappingDto> Mappings { get; set; } = new();
    public List<int> IgnoredCols1Based { get; set; } = new();
    public HeaderFingerprintSnapshot HeaderFingerprint { get; set; } = new();
    public int PollIntervalMinutes { get; set; } = 5;
    public bool IsEnabled { get; set; } = true;
    public string Status { get; set; } = "Active"; // "Active" | "PausedSchemaDrift" | "PausedByDev" | "AuthError"
    public string? PauseReason { get; set; }
    public List<string> SchemaDriftDetails { get; set; } = new();
    public DateTime? PausedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastSyncedAtUtc { get; set; }
    public DateTime? NextSyncDueUtc { get; set; }
    public int LastAddedCount { get; set; }
    public int LastUpdatedCount { get; set; }
    public int LastSkippedCount { get; set; }
    public Dictionary<string, SyncedRowState> RowStates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<GoogleSheetSyncLogEntry> History { get; set; } = new();
}

public sealed class SaveGoogleSheetIntegrationRequest
{
    public Guid? ProfileId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string SpreadsheetIdOrUrl { get; set; } = string.Empty;
    public string SpreadsheetTitle { get; set; } = string.Empty;
    public string TabName { get; set; } = string.Empty;
    public int? SheetGid { get; set; }
    public int HeaderRow1Based { get; set; } = 1;
    public int StartRow1Based { get; set; } = 2;
    public int EndRow1Based { get; set; }
    public bool AutoExpandEndRow { get; set; } = true;
    public int StartCol1Based { get; set; } = 1;
    public int EndCol1Based { get; set; } = 1;
    public string DefaultYard { get; set; } = "Shep North";
    public int PollIntervalMinutes { get; set; } = 5;
    public List<ColumnMappingDto> Mappings { get; set; } = new();
}

public sealed class GoogleSheetSyncRunOutcome
{
    public bool Success { get; set; }
    public bool PausedForSchemaDrift { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public int Added { get; set; }
    public int Updated { get; set; }
    public int SkippedUnchanged { get; set; }
    public List<string> DriftDetails { get; set; } = new();
    public GoogleSheetSyncProfile? Profile { get; set; }
}

public interface IGoogleSheetsApiAdapter
{
    Task<GoogleSpreadsheetMetadata> GetSpreadsheetMetadataAsync(string spreadsheetId, CancellationToken ct = default);
    Task<string[][]> GetTabGridAsync(string spreadsheetId, string tabName, CancellationToken ct = default);
}

public sealed class GoogleOAuthException : Exception
{
    public HttpStatusCode? StatusCode { get; }
    public GoogleOAuthException(string message, HttpStatusCode? statusCode = null) : base(message)
    {
        StatusCode = statusCode;
    }
}

/// <summary>
/// Manages Corporate Google Account OAuth 2.0 (Authorization Code + PKCE + Offline Refresh Token),
/// storing encrypted client secrets and refresh/access tokens in App_Data/google_oauth_connection.json.
/// </summary>
public sealed class GoogleOAuthManager
{
    private const string ProtectorPurpose = "MaterialsAlstar.GoogleOAuth.v1";
    private const string Scopes = "https://www.googleapis.com/auth/spreadsheets.readonly openid email profile";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly IDataProtector _protector;
    private readonly IMemoryCache _cache;
    private readonly IHttpClientFactory? _httpFactory;
    private readonly IConfiguration? _configuration;
    private readonly string _storagePath;
    private readonly object _fileLock = new();
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public GoogleOAuthManager(
        IDataProtectionProvider dataProtectionProvider,
        IMemoryCache cache,
        IDatabaseModeService? modeService = null,
        IHttpClientFactory? httpFactory = null,
        IConfiguration? configuration = null,
        string? storageFilePath = null)
    {
        _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
        _cache = cache;
        _httpFactory = httpFactory;
        _configuration = configuration;

        if (!string.IsNullOrWhiteSpace(storageFilePath))
        {
            _storagePath = Path.GetFullPath(storageFilePath);
        }
        else
        {
            var appData = modeService?.AppDataDirectory ?? Path.Combine(Directory.GetCurrentDirectory(), "App_Data");
            Directory.CreateDirectory(appData);
            _storagePath = Path.Combine(appData, "google_oauth_connection.json");
        }
    }

    public GoogleOAuthStatusView GetStatus()
    {
        var state = LoadState();
        var (clientId, clientSecret) = ResolveEffectiveClientCredentials(state);
        return new GoogleOAuthStatusView
        {
            HasClientCredentials = !string.IsNullOrWhiteSpace(clientId) && !string.IsNullOrWhiteSpace(clientSecret),
            IsLinked = !string.IsNullOrWhiteSpace(state.EncryptedRefreshToken) || !string.IsNullOrWhiteSpace(state.EncryptedAccessToken),
            LinkedEmail = state.LinkedEmail,
            LinkedName = state.LinkedName,
            LinkedAtUtc = state.LinkedAtUtc,
            ClientIdPreview = MaskClientId(clientId),
            LastAuthError = state.LastAuthError
        };
    }

    public (bool Success, string? Error) SaveClientCredentials(string? clientId, string? clientSecret)
    {
        var id = (clientId ?? string.Empty).Trim();
        var secret = (clientSecret ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(secret))
        {
            return (false, "Both Google OAuth Client ID and Client Secret are required.");
        }

        var state = LoadState();
        state.ClientId = id;
        state.EncryptedClientSecret = Protect(secret);
        state.LastAuthError = null;
        SaveState(state);
        return (true, null);
    }

    public (bool Success, string? Error) ParseAndSaveClientJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return (false, "Client secret JSON content cannot be empty.");
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            JsonElement container = root;

            if (root.TryGetProperty("web", out var webEl) && webEl.ValueKind == JsonValueKind.Object)
            {
                container = webEl;
            }
            else if (root.TryGetProperty("installed", out var instEl) && instEl.ValueKind == JsonValueKind.Object)
            {
                container = instEl;
            }

            string? clientId = container.TryGetProperty("client_id", out var idEl) ? idEl.GetString() : null;
            string? clientSecret = container.TryGetProperty("client_secret", out var secEl) ? secEl.GetString() : null;

            return SaveClientCredentials(clientId, clientSecret);
        }
        catch (Exception ex)
        {
            return (false, $"Invalid Google Cloud client_secret JSON: {ex.Message}");
        }
    }

    public (bool Success, string? Url, string? Error) BuildAuthorizationUrl(string callbackUrl)
    {
        var state = LoadState();
        var (clientId, clientSecret) = ResolveEffectiveClientCredentials(state);
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            return (false, null, "Configure Corporate Google OAuth Client ID & Secret first.");
        }

        string oauthState = Base64UrlEncode(RandomNumberGenerator.GetBytes(24));
        string codeVerifier = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        string codeChallenge = Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));

        _cache.Set(OAuthCacheKey(oauthState), (CodeVerifier: codeVerifier, CallbackUrl: callbackUrl), TimeSpan.FromMinutes(15));

        var url = "https://accounts.google.com/o/oauth2/v2/auth?" + string.Join("&", new[]
        {
            $"client_id={Uri.EscapeDataString(clientId)}",
            $"redirect_uri={Uri.EscapeDataString(callbackUrl)}",
            "response_type=code",
            $"scope={Uri.EscapeDataString(Scopes)}",
            "access_type=offline",
            "prompt=consent",
            "include_granted_scopes=true",
            $"state={Uri.EscapeDataString(oauthState)}",
            $"code_challenge={Uri.EscapeDataString(codeChallenge)}",
            "code_challenge_method=S256"
        });

        return (true, url, null);
    }

    public async Task<(bool Success, string? Error, GoogleOAuthStatusView Status)> CompleteAuthorizationCodeCallbackAsync(
        string? code,
        string? oauthState,
        string callbackUrl,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(oauthState))
        {
            return (false, "Missing authorization code or state parameter from Google OAuth callback.", GetStatus());
        }

        if (!_cache.TryGetValue(OAuthCacheKey(oauthState), out (string CodeVerifier, string CallbackUrl) pkce))
        {
            return (false, "OAuth verification session expired or invalid. Please click Link Corporate Google Account again.", GetStatus());
        }
        _cache.Remove(OAuthCacheKey(oauthState));

        var state = LoadState();
        var (clientId, clientSecret) = ResolveEffectiveClientCredentials(state);
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            return (false, "OAuth Client ID and Secret are not configured.", GetStatus());
        }

        var http = CreateHttpClient();
        using var tokenReq = new HttpRequestMessage(HttpMethod.Post, "https://oauth2.googleapis.com/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["code"] = code.Trim(),
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["redirect_uri"] = string.IsNullOrWhiteSpace(pkce.CallbackUrl) ? callbackUrl : pkce.CallbackUrl,
                ["grant_type"] = "authorization_code",
                ["code_verifier"] = pkce.CodeVerifier
            })
        };

        using var tokenResp = await http.SendAsync(tokenReq, ct);
        var tokenBody = await tokenResp.Content.ReadAsStringAsync(ct);
        if (!tokenResp.IsSuccessStatusCode)
        {
            state.LastAuthError = $"Google token exchange failed ({(int)tokenResp.StatusCode}).";
            SaveState(state);
            return (false, $"{state.LastAuthError} {ExtractGoogleError(tokenBody)}", GetStatus());
        }

        using var tokenDoc = JsonDocument.Parse(tokenBody);
        var root = tokenDoc.RootElement;
        string? accessToken = root.TryGetProperty("access_token", out var atEl) ? atEl.GetString() : null;
        string? refreshToken = root.TryGetProperty("refresh_token", out var rtEl) ? rtEl.GetString() : null;
        int expiresIn = root.TryGetProperty("expires_in", out var expEl) && expEl.TryGetInt32(out int e) ? e : 3600;

        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return (false, "Google OAuth token response did not include an access_token.", GetStatus());
        }

        state.EncryptedAccessToken = Protect(accessToken);
        state.AccessTokenExpiresAtUtc = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn));
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            state.EncryptedRefreshToken = Protect(refreshToken);
        }

        // Fetch Google account profile (email + display name)
        using var profileReq = new HttpRequestMessage(HttpMethod.Get, "https://openidconnect.googleapis.com/v1/userinfo");
        profileReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var profileResp = await http.SendAsync(profileReq, ct);
        if (profileResp.IsSuccessStatusCode)
        {
            var profileBody = await profileResp.Content.ReadAsStringAsync(ct);
            using var profDoc = JsonDocument.Parse(profileBody);
            if (profDoc.RootElement.TryGetProperty("email", out var emEl)) state.LinkedEmail = emEl.GetString();
            if (profDoc.RootElement.TryGetProperty("name", out var nmEl)) state.LinkedName = nmEl.GetString();
        }

        state.LinkedAtUtc = DateTime.UtcNow;
        state.LastAuthError = null;
        SaveState(state);

        return (true, null, GetStatus());
    }

    public async Task<string> GetValidAccessTokenAsync(CancellationToken ct = default)
    {
        await _refreshLock.WaitAsync(ct);
        try
        {
            var state = LoadState();
            var existingAccess = Unprotect(state.EncryptedAccessToken);
            if (!string.IsNullOrWhiteSpace(existingAccess) &&
                state.AccessTokenExpiresAtUtc.HasValue &&
                state.AccessTokenExpiresAtUtc.Value > DateTime.UtcNow.AddMinutes(2))
            {
                return existingAccess;
            }

            var refreshToken = Unprotect(state.EncryptedRefreshToken);
            if (string.IsNullOrWhiteSpace(refreshToken))
            {
                throw new GoogleOAuthException("Corporate Google Account is not linked. Sign in with your corporate Google account in Database Studio.", HttpStatusCode.Unauthorized);
            }

            var (clientId, clientSecret) = ResolveEffectiveClientCredentials(state);
            if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            {
                throw new GoogleOAuthException("Google OAuth Client credentials are missing.", HttpStatusCode.Unauthorized);
            }

            var http = CreateHttpClient();
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://oauth2.googleapis.com/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = clientId,
                    ["client_secret"] = clientSecret,
                    ["refresh_token"] = refreshToken,
                    ["grant_type"] = "refresh_token"
                })
            };

            using var resp = await http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                state.LastAuthError = $"Token refresh failed ({(int)resp.StatusCode}): {ExtractGoogleError(body)}";
                SaveState(state);
                throw new GoogleOAuthException(state.LastAuthError, resp.StatusCode);
            }

            using var doc = JsonDocument.Parse(body);
            string? newAccess = doc.RootElement.TryGetProperty("access_token", out var atEl) ? atEl.GetString() : null;
            int expiresIn = doc.RootElement.TryGetProperty("expires_in", out var expEl) && expEl.TryGetInt32(out int e) ? e : 3600;
            if (string.IsNullOrWhiteSpace(newAccess))
            {
                throw new GoogleOAuthException("Google refresh response did not return an access_token.", HttpStatusCode.Unauthorized);
            }

            state.EncryptedAccessToken = Protect(newAccess);
            state.AccessTokenExpiresAtUtc = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn));
            state.LastAuthError = null;
            SaveState(state);
            return newAccess;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        var state = LoadState();
        var tokenToRevoke = Unprotect(state.EncryptedRefreshToken) ?? Unprotect(state.EncryptedAccessToken);
        if (!string.IsNullOrWhiteSpace(tokenToRevoke) && _httpFactory != null)
        {
            try
            {
                var http = _httpFactory.CreateClient();
                await http.PostAsync(
                    $"https://oauth2.googleapis.com/revoke?token={Uri.EscapeDataString(tokenToRevoke)}",
                    content: null,
                    ct);
            }
            catch
            {
            }
        }

        state.EncryptedAccessToken = null;
        state.EncryptedRefreshToken = null;
        state.AccessTokenExpiresAtUtc = null;
        state.LinkedEmail = null;
        state.LinkedName = null;
        state.LinkedAtUtc = null;
        state.LastAuthError = null;
        SaveState(state);
    }

    private (string? ClientId, string? ClientSecret) ResolveEffectiveClientCredentials(PersistedGoogleOAuthState state)
    {
        string? id = !string.IsNullOrWhiteSpace(state.ClientId)
            ? state.ClientId
            : _configuration?["GoogleOAuth:ClientId"];

        string? secret = Unprotect(state.EncryptedClientSecret);
        if (string.IsNullOrWhiteSpace(secret))
        {
            secret = _configuration?["GoogleOAuth:ClientSecret"];
        }

        return (id?.Trim(), secret?.Trim());
    }

    private HttpClient CreateHttpClient()
        => _httpFactory != null ? _httpFactory.CreateClient() : new HttpClient();

    private string? Protect(string? plain)
        => string.IsNullOrWhiteSpace(plain) ? null : _protector.Protect(plain);

    private string? Unprotect(string? cipher)
    {
        if (string.IsNullOrWhiteSpace(cipher)) return null;
        try
        {
            return _protector.Unprotect(cipher);
        }
        catch
        {
            return null;
        }
    }

    private PersistedGoogleOAuthState LoadState()
    {
        lock (_fileLock)
        {
            if (!File.Exists(_storagePath)) return new PersistedGoogleOAuthState();
            try
            {
                var json = File.ReadAllText(_storagePath);
                return JsonSerializer.Deserialize<PersistedGoogleOAuthState>(json, JsonOpts) ?? new PersistedGoogleOAuthState();
            }
            catch
            {
                return new PersistedGoogleOAuthState();
            }
        }
    }

    private void SaveState(PersistedGoogleOAuthState state)
    {
        lock (_fileLock)
        {
            var dir = Path.GetDirectoryName(_storagePath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_storagePath, JsonSerializer.Serialize(state, JsonOpts));
        }
    }

    private static string MaskClientId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return string.Empty;
        if (id.Length <= 14) return id;
        return $"{id[..8]}...{id[^8..]}";
    }

    private static string ExtractGoogleError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            string? err = doc.RootElement.TryGetProperty("error_description", out var dEl)
                ? dEl.GetString()
                : (doc.RootElement.TryGetProperty("error", out var eEl) ? eEl.ToString() : null);
            return err ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string Base64UrlEncode(byte[] data)
        => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string OAuthCacheKey(string oauthState) => $"GoogleOAuthPkce_{oauthState}";
}

/// <summary>
/// Live HTTP adapter to Google Sheets REST API v4 authenticated by Corporate Google OAuth Bearer tokens.
/// </summary>
public sealed class GoogleSheetsHttpApiAdapter : IGoogleSheetsApiAdapter
{
    private readonly GoogleOAuthManager _oauthManager;
    private readonly IHttpClientFactory _httpFactory;

    public GoogleSheetsHttpApiAdapter(GoogleOAuthManager oauthManager, IHttpClientFactory httpFactory)
    {
        _oauthManager = oauthManager;
        _httpFactory = httpFactory;
    }

    public async Task<GoogleSpreadsheetMetadata> GetSpreadsheetMetadataAsync(string spreadsheetId, CancellationToken ct = default)
    {
        var token = await _oauthManager.GetValidAccessTokenAsync(ct);
        var http = _httpFactory.CreateClient();

        var url = $"https://sheets.googleapis.com/v4/spreadsheets/{Uri.EscapeDataString(spreadsheetId)}?fields=spreadsheetId,properties.title,sheets.properties(sheetId,title,gridProperties)";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new GoogleOAuthException($"Google Sheets API metadata lookup failed ({(int)resp.StatusCode}). Ensure this sheet is shared with your linked Google account.", resp.StatusCode);
        }

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var meta = new GoogleSpreadsheetMetadata
        {
            SpreadsheetId = root.TryGetProperty("spreadsheetId", out var idEl) ? (idEl.GetString() ?? spreadsheetId) : spreadsheetId,
            Title = root.TryGetProperty("properties", out var pEl) && pEl.TryGetProperty("title", out var tEl)
                ? (tEl.GetString() ?? "Google Spreadsheet")
                : "Google Spreadsheet"
        };

        if (root.TryGetProperty("sheets", out var sheetsEl) && sheetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in sheetsEl.EnumerateArray())
            {
                if (!s.TryGetProperty("properties", out var sp)) continue;
                int sheetId = sp.TryGetProperty("sheetId", out var gidEl) && gidEl.TryGetInt32(out int g) ? g : 0;
                string title = sp.TryGetProperty("title", out var stEl) ? (stEl.GetString() ?? "Sheet1") : "Sheet1";
                int rows = 0, cols = 0;
                if (sp.TryGetProperty("gridProperties", out var gp))
                {
                    if (gp.TryGetProperty("rowCount", out var rcEl)) rcEl.TryGetInt32(out rows);
                    if (gp.TryGetProperty("columnCount", out var ccEl)) ccEl.TryGetInt32(out cols);
                }
                meta.Tabs.Add(new GoogleSheetTabInfo
                {
                    SheetId = sheetId,
                    Title = title,
                    RowCount = rows,
                    ColumnCount = cols
                });
            }
        }

        return meta;
    }

    public async Task<string[][]> GetTabGridAsync(string spreadsheetId, string tabName, CancellationToken ct = default)
    {
        var token = await _oauthManager.GetValidAccessTokenAsync(ct);
        var http = _httpFactory.CreateClient();

        var escapedRange = Uri.EscapeDataString($"'{tabName.Replace("'", "''")}'");
        var url = $"https://sheets.googleapis.com/v4/spreadsheets/{Uri.EscapeDataString(spreadsheetId)}/values/{escapedRange}?valueRenderOption=FORMATTED_VALUE&dateTimeRenderOption=FORMATTED_STRING";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new GoogleOAuthException($"Google Sheets API values lookup failed ({(int)resp.StatusCode}) for tab '{tabName}'.", resp.StatusCode);
        }

        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("values", out var valuesEl) || valuesEl.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string[]>();
        }

        var rawRows = new List<List<string>>();
        int maxCols = 1;
        foreach (var rowEl in valuesEl.EnumerateArray())
        {
            var rowList = new List<string>();
            if (rowEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var cellEl in rowEl.EnumerateArray())
                {
                    rowList.Add((cellEl.ToString() ?? string.Empty).Trim());
                }
            }
            if (rowList.Count > maxCols) maxCols = rowList.Count;
            rawRows.Add(rowList);
        }

        var grid = new string[rawRows.Count][];
        for (int r = 0; r < rawRows.Count; r++)
        {
            var arr = new string[maxCols];
            for (int c = 0; c < maxCols; c++)
            {
                arr[c] = c < rawRows[r].Count ? rawRows[r][c] : string.Empty;
            }
            grid[r] = arr;
        }
        return grid;
    }
}

/// <summary>
/// Manages persistent Google Sheet sync profiles, schema-drift fingerprinting & auto-pause gate,
/// and incremental row-hash synchronization into Live Database.
/// </summary>
public sealed class GoogleSheetsSyncService
{
    private static readonly Regex UrlIdRegex = new(@"docs\.google\.com/spreadsheets/d/([A-Za-z0-9_-]{10,120})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RawIdRegex = new(@"^[A-Za-z0-9_-]{10,120}$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    private readonly IGoogleSheetsApiAdapter _sheetsApi;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly DatabaseSchemaCatalog _schemaCatalog;
    private readonly string _profilesPath;
    private readonly string _liveDbStoreName;
    private readonly object _storeLock = new();
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    public GoogleSheetsSyncService(
        IGoogleSheetsApiAdapter sheetsApi,
        IServiceScopeFactory scopeFactory,
        DatabaseSchemaCatalog schemaCatalog,
        IDatabaseModeService? modeService = null,
        string? profilesFilePath = null,
        string? liveDatabaseStoreName = null)
    {
        _sheetsApi = sheetsApi;
        _scopeFactory = scopeFactory;
        _schemaCatalog = schemaCatalog;
        _liveDbStoreName = string.IsNullOrWhiteSpace(liveDatabaseStoreName)
            ? DatabaseModeService.LiveStoreName
            : liveDatabaseStoreName.Trim();

        if (!string.IsNullOrWhiteSpace(profilesFilePath))
        {
            _profilesPath = Path.GetFullPath(profilesFilePath);
        }
        else
        {
            var appData = modeService?.AppDataDirectory ?? Path.Combine(Directory.GetCurrentDirectory(), "App_Data");
            Directory.CreateDirectory(appData);
            _profilesPath = Path.Combine(appData, "gsheet_integrations.json");
        }
    }

    public static string? ExtractSpreadsheetId(string? rawUrlOrId)
    {
        if (string.IsNullOrWhiteSpace(rawUrlOrId)) return null;
        var clean = rawUrlOrId.Trim();

        var urlMatch = UrlIdRegex.Match(clean);
        if (urlMatch.Success)
        {
            return urlMatch.Groups[1].Value;
        }

        if (clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return null; // Reject arbitrary non-Google-Sheets URLs (SSRF guard)
        }

        return RawIdRegex.IsMatch(clean) ? clean : null;
    }

    public IReadOnlyList<GoogleSheetSyncProfile> GetAllProfiles()
    {
        lock (_storeLock)
        {
            return LoadProfilesUnsafe();
        }
    }

    public GoogleSheetSyncProfile? GetProfile(Guid id)
    {
        lock (_storeLock)
        {
            return LoadProfilesUnsafe().FirstOrDefault(p => p.Id == id);
        }
    }

    public int PausedDriftCount
    {
        get
        {
            lock (_storeLock)
            {
                return LoadProfilesUnsafe().Count(p => string.Equals(p.Status, "PausedSchemaDrift", StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    public async Task<GoogleSheetSyncRunOutcome> CreateOrUpdateProfileAndSyncAsync(
        SaveGoogleSheetIntegrationRequest req,
        CancellationToken ct = default)
    {
        var spreadsheetId = ExtractSpreadsheetId(req.SpreadsheetIdOrUrl);
        if (string.IsNullOrWhiteSpace(spreadsheetId))
        {
            return new GoogleSheetSyncRunOutcome
            {
                Success = false,
                Message = "Provide a valid Google Sheet ID or https://docs.google.com/spreadsheets/d/... URL."
            };
        }

        if (string.IsNullOrWhiteSpace(req.TabName))
        {
            return new GoogleSheetSyncRunOutcome
            {
                Success = false,
                Message = "Select a worksheet tab before saving."
            };
        }

        var grid = await _sheetsApi.GetTabGridAsync(spreadsheetId, req.TabName.Trim(), ct);
        if (grid.Length == 0 || grid[0].Length == 0)
        {
            return new GoogleSheetSyncRunOutcome
            {
                Success = false,
                Message = $"Worksheet tab '{req.TabName}' returned no cells."
            };
        }

        int totalCols = grid[0].Length;
        int hRow = Math.Clamp(req.HeaderRow1Based, 1, grid.Length);
        int sCol = Math.Clamp(req.StartCol1Based, 1, totalCols);
        int eCol = Math.Clamp(req.EndCol1Based <= 0 ? totalCols : req.EndCol1Based, sCol, totalCols);
        int sRow = Math.Clamp(req.StartRow1Based <= 0 ? Math.Min(grid.Length, hRow + 1) : req.StartRow1Based, 1, grid.Length);
        int eRow = req.EndRow1Based <= 0 ? grid.Length : Math.Clamp(req.EndRow1Based, sRow, grid.Length);

        var fingerprint = BuildHeaderFingerprint(grid, hRow, sCol, eCol);
        var mappedCols = (req.Mappings ?? new List<ColumnMappingDto>())
            .Where(m => m.Targets != null && m.Targets.Any(t => !string.IsNullOrWhiteSpace(t.TableKey) && !string.IsNullOrWhiteSpace(t.FieldName)))
            .ToList();

        if (mappedCols.Count == 0)
        {
            return new GoogleSheetSyncRunOutcome
            {
                Success = false,
                Message = "Map at least one header column to a database field (remaining columns will be treated as Do Not Import)."
            };
        }

        var ignoredCols = Enumerable.Range(sCol, eCol - sCol + 1)
            .Where(c => !mappedCols.Any(m => m.SourceCol1Based == c))
            .ToList();

        bool isResume = req.ProfileId.HasValue && req.ProfileId.Value != Guid.Empty;
        GoogleSheetSyncProfile savedProfile;

        lock (_storeLock)
        {
            var profiles = LoadProfilesUnsafe();
            var existing = isResume ? profiles.FirstOrDefault(p => p.Id == req.ProfileId!.Value) : null;
            if (existing == null)
            {
                existing = new GoogleSheetSyncProfile { Id = Guid.NewGuid(), CreatedAtUtc = DateTime.UtcNow };
                profiles.Add(existing);
            }

            existing.Name = string.IsNullOrWhiteSpace(req.Name)
                ? $"{(string.IsNullOrWhiteSpace(req.SpreadsheetTitle) ? spreadsheetId[..Math.Min(12, spreadsheetId.Length)] : req.SpreadsheetTitle)} — {req.TabName}"
                : req.Name.Trim();
            existing.SpreadsheetId = spreadsheetId;
            existing.SpreadsheetTitle = string.IsNullOrWhiteSpace(req.SpreadsheetTitle) ? spreadsheetId : req.SpreadsheetTitle.Trim();
            existing.TabName = req.TabName.Trim();
            existing.SheetGid = req.SheetGid;
            existing.HeaderRow1Based = hRow;
            existing.StartRow1Based = sRow;
            existing.EndRow1Based = eRow;
            existing.AutoExpandEndRow = req.AutoExpandEndRow;
            existing.StartCol1Based = sCol;
            existing.EndCol1Based = eCol;
            existing.DefaultYard = UserPersonaService.NormalizeYardName(req.DefaultYard) ?? "Shep North";
            existing.PollIntervalMinutes = Math.Clamp(req.PollIntervalMinutes, 0, 1440);
            existing.Mappings = mappedCols;
            existing.IgnoredCols1Based = ignoredCols;
            existing.HeaderFingerprint = fingerprint;
            existing.Status = "Active";
            existing.IsEnabled = true;
            existing.PauseReason = null;
            existing.SchemaDriftDetails.Clear();
            existing.PausedAtUtc = null;
            existing.NextSyncDueUtc = existing.PollIntervalMinutes > 0
                ? DateTime.UtcNow.AddMinutes(existing.PollIntervalMinutes)
                : null;

            SaveProfilesUnsafe(profiles);
            savedProfile = CloneProfile(existing);
        }

        return await SyncProfileNowAsync(savedProfile.Id, isResume ? "DriftResume" : "Initial", ct);
    }

    public async Task<GoogleSheetSyncRunOutcome> SyncProfileNowAsync(
        Guid profileId,
        string trigger = "Manual",
        CancellationToken ct = default)
    {
        await _syncLock.WaitAsync(ct);
        try
        {
            GoogleSheetSyncProfile? profile;
            lock (_storeLock)
            {
                profile = LoadProfilesUnsafe().FirstOrDefault(p => p.Id == profileId);
                if (profile == null)
                {
                    return new GoogleSheetSyncRunOutcome { Success = false, Message = "Google Sheet integration profile not found." };
                }
                profile = CloneProfile(profile);
            }

            string[][] grid;
            try
            {
                grid = await _sheetsApi.GetTabGridAsync(profile.SpreadsheetId, profile.TabName, ct);
            }
            catch (GoogleOAuthException authEx) when (authEx.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                UpdateProfileState(profile.Id, p =>
                {
                    p.Status = "AuthError";
                    p.IsEnabled = false;
                    p.PauseReason = authEx.Message;
                    p.PausedAtUtc = DateTime.UtcNow;
                    AppendLog(p, trigger, "AuthError", 0, 0, 0, authEx.Message);
                });

                return new GoogleSheetSyncRunOutcome
                {
                    Success = false,
                    Status = "AuthError",
                    Message = authEx.Message,
                    Profile = GetProfile(profile.Id)
                };
            }

            // Schema-Drift Circuit Breaker BEFORE writing anything to DB
            var driftIssues = ValidateHeaderFingerprint(grid, profile.HeaderFingerprint);
            if (driftIssues.Count > 0)
            {
                string summary = $"Paused — Schema Drift Detected ({driftIssues.Count} issue{(driftIssues.Count == 1 ? "" : "s")}). Dev Admin review required before resuming.";
                UpdateProfileState(profile.Id, p =>
                {
                    p.Status = "PausedSchemaDrift";
                    p.IsEnabled = false;
                    p.PauseReason = summary;
                    p.SchemaDriftDetails = driftIssues;
                    p.PausedAtUtc = DateTime.UtcNow;
                    AppendLog(p, trigger, "PausedSchemaDrift", 0, 0, 0, $"{summary} {string.Join(" | ", driftIssues)}");
                });

                return new GoogleSheetSyncRunOutcome
                {
                    Success = false,
                    PausedForSchemaDrift = true,
                    Status = "PausedSchemaDrift",
                    Message = summary,
                    DriftDetails = driftIssues,
                    Profile = GetProfile(profile.Id)
                };
            }

            // Schema verified intact -> Run Incremental Row-Hash Sync into Live DB
            using var scope = _scopeFactory.CreateScope();
            var liveOpts = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(_liveDbStoreName)
                .Options;
            await using var liveDb = new AppDbContext(liveOpts);

            var hubLiveOpts = new DbContextOptionsBuilder<HubDbContext>()
                .UseInMemoryDatabase(DatabaseModeService.HubLiveStoreName)
                .Options;
            await using var hubLiveDb = new HubDbContext(hubLiveOpts);

            var persistence = scope.ServiceProvider.GetService<LiveDatabasePersistenceService>();
            persistence?.LoadIntoLiveContext(liveDb);
            persistence?.LoadIntoHubLiveContext(hubLiveDb);

            if (persistence != null)
            {
                var p = persistence;
                var appRef = liveDb;
                hubLiveDb.OnSavedAsync = h => p.SaveFromHubLiveContextAsync(h, appRef);
            }

            var importEngine = scope.ServiceProvider.GetRequiredService<SpreadsheetImportEngine>();
            var execResult = await importEngine.ExecuteIncrementalGridSyncAsync(
                liveDb,
                grid,
                new IncrementalSyncRequest
                {
                    HeaderRow1Based = profile.HeaderRow1Based,
                    StartRow1Based = profile.StartRow1Based,
                    EndRow1Based = profile.EndRow1Based,
                    AutoExpandEndRow = profile.AutoExpandEndRow,
                    StartCol1Based = profile.StartCol1Based,
                    EndCol1Based = profile.EndCol1Based,
                    DefaultYard = profile.DefaultYard,
                    Mappings = profile.Mappings
                },
                profile.RowStates,
                persistLiveSnapshot: persistence != null,
                hubDb: hubLiveDb);

            if (!execResult.Success)
            {
                UpdateProfileState(profile.Id, p =>
                {
                    AppendLog(p, trigger, "Error", 0, 0, 0, execResult.ErrorMessage ?? "Incremental sync failed.");
                });
                return new GoogleSheetSyncRunOutcome
                {
                    Success = false,
                    Status = profile.Status,
                    Message = execResult.ErrorMessage ?? "Incremental sync failed.",
                    Profile = GetProfile(profile.Id)
                };
            }

            string okMsg = $"Synced ({trigger}): +{execResult.RowsAdded} new, ~{execResult.RowsUpdated} updated, ={execResult.UnchangedRowsSkipped} unchanged skipped.";
            UpdateProfileState(profile.Id, p =>
            {
                p.Status = "Active";
                p.PauseReason = null;
                p.SchemaDriftDetails.Clear();
                p.LastSyncedAtUtc = DateTime.UtcNow;
                p.NextSyncDueUtc = p.PollIntervalMinutes > 0
                    ? DateTime.UtcNow.AddMinutes(p.PollIntervalMinutes)
                    : null;
                p.LastAddedCount = execResult.RowsAdded;
                p.LastUpdatedCount = execResult.RowsUpdated;
                p.LastSkippedCount = execResult.UnchangedRowsSkipped;
                p.RowStates = execResult.UpdatedRowStates;
                AppendLog(p, trigger, "Success", execResult.RowsAdded, execResult.RowsUpdated, execResult.UnchangedRowsSkipped, okMsg);
            });

            return new GoogleSheetSyncRunOutcome
            {
                Success = true,
                Status = "Active",
                Message = okMsg,
                Added = execResult.RowsAdded,
                Updated = execResult.RowsUpdated,
                SkippedUnchanged = execResult.UnchangedRowsSkipped,
                Profile = GetProfile(profile.Id)
            };
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<int> RunDueSyncsAsync(CancellationToken ct = default)
    {
        List<Guid> dueIds;
        var now = DateTime.UtcNow;
        lock (_storeLock)
        {
            dueIds = LoadProfilesUnsafe()
                .Where(p => p.IsEnabled &&
                            string.Equals(p.Status, "Active", StringComparison.OrdinalIgnoreCase) &&
                            p.PollIntervalMinutes > 0 &&
                            (!p.NextSyncDueUtc.HasValue || p.NextSyncDueUtc.Value <= now))
                .Select(p => p.Id)
                .ToList();
        }

        int executed = 0;
        foreach (var id in dueIds)
        {
            if (ct.IsCancellationRequested) break;
            await SyncProfileNowAsync(id, "Scheduled", ct);
            executed++;
        }
        return executed;
    }

    public (bool Success, string Message) TogglePause(Guid profileId)
    {
        lock (_storeLock)
        {
            var profiles = LoadProfilesUnsafe();
            var p = profiles.FirstOrDefault(x => x.Id == profileId);
            if (p == null) return (false, "Integration profile not found.");

            if (string.Equals(p.Status, "PausedSchemaDrift", StringComparison.OrdinalIgnoreCase))
            {
                return (false, "Cannot unpause a Schema Drift halt without Dev Admin Review & Re-Mapping.");
            }

            p.IsEnabled = !p.IsEnabled;
            p.Status = p.IsEnabled ? "Active" : "PausedByDev";
            p.NextSyncDueUtc = p.IsEnabled && p.PollIntervalMinutes > 0
                ? DateTime.UtcNow.AddMinutes(p.PollIntervalMinutes)
                : null;
            SaveProfilesUnsafe(profiles);
            return (true, p.IsEnabled ? "Background sync resumed." : "Integration paused by Dev Admin.");
        }
    }

    public bool DeleteProfile(Guid profileId)
    {
        lock (_storeLock)
        {
            var profiles = LoadProfilesUnsafe();
            int removed = profiles.RemoveAll(p => p.Id == profileId);
            if (removed > 0)
            {
                SaveProfilesUnsafe(profiles);
                return true;
            }
            return false;
        }
    }

    public static HeaderFingerprintSnapshot BuildHeaderFingerprint(string[][] grid, int headerRow1Based, int startCol1Based, int endCol1Based)
    {
        var rowArr = headerRow1Based >= 1 && headerRow1Based <= grid.Length
            ? grid[headerRow1Based - 1]
            : Array.Empty<string>();

        int lastNonEmpty = 0;
        for (int c = 1; c <= rowArr.Length; c++)
        {
            if (!string.IsNullOrWhiteSpace(rowArr[c - 1])) lastNonEmpty = c;
        }

        int maxCol = Math.Max(endCol1Based, lastNonEmpty);
        var headers = new Dictionary<int, string>();
        for (int c = Math.Min(1, startCol1Based); c <= maxCol; c++)
        {
            if (c < 1) continue;
            headers[c] = c <= rowArr.Length ? NormalizeHeaderCell(rowArr[c - 1]) : string.Empty;
        }

        return new HeaderFingerprintSnapshot
        {
            HeaderRow1Based = headerRow1Based,
            StartCol1Based = startCol1Based,
            EndCol1Based = endCol1Based,
            LastNonEmptyHeaderCol1Based = lastNonEmpty,
            HeadersByCol1Based = headers
        };
    }

    public static List<string> ValidateHeaderFingerprint(string[][] grid, HeaderFingerprintSnapshot? expected)
    {
        var issues = new List<string>();
        if (expected == null)
        {
            issues.Add("No baseline Header Fingerprint recorded.");
            return issues;
        }

        if (grid.Length < expected.HeaderRow1Based)
        {
            issues.Add($"Sheet currently has only {grid.Length} row(s); expected Header Row at Row {expected.HeaderRow1Based}.");
            return issues;
        }

        var liveHeaderRow = grid[expected.HeaderRow1Based - 1];
        int liveLastNonEmpty = 0;
        for (int c = 1; c <= liveHeaderRow.Length; c++)
        {
            if (!string.IsNullOrWhiteSpace(liveHeaderRow[c - 1])) liveLastNonEmpty = c;
        }

        int scanMaxCol = Math.Max(Math.Max(expected.EndCol1Based, expected.LastNonEmptyHeaderCol1Based), liveLastNonEmpty);
        for (int c = Math.Max(1, expected.StartCol1Based); c <= scanMaxCol; c++)
        {
            string exp = expected.HeadersByCol1Based.TryGetValue(c, out var eVal) ? eVal : string.Empty;
            string act = c <= liveHeaderRow.Length ? NormalizeHeaderCell(liveHeaderRow[c - 1]) : string.Empty;

            if (!string.Equals(exp, act, StringComparison.Ordinal))
            {
                string colLabel = $"{SpreadsheetImportEngine.ToExcelColumnLetter(c)} ({c})";
                if (string.IsNullOrEmpty(exp) && !string.IsNullOrEmpty(act))
                {
                    issues.Add($"New header column detected at Col {colLabel}: '{act}'.");
                }
                else if (!string.IsNullOrEmpty(exp) && string.IsNullOrEmpty(act))
                {
                    issues.Add($"Expected header '{exp}' at Col {colLabel} is missing/blank.");
                }
                else
                {
                    issues.Add($"Header changed at Col {colLabel}: expected '{exp}', found '{act}'.");
                }
            }
        }

        if (issues.Count > 0)
        {
            // Check if header row was shifted/moved vertically
            int searchRows = Math.Min(25, grid.Length);
            var expectedNonEmpty = expected.HeadersByCol1Based
                .Where(kv => kv.Key >= expected.StartCol1Based && kv.Key <= expected.EndCol1Based && !string.IsNullOrEmpty(kv.Value))
                .ToList();

            if (expectedNonEmpty.Count >= 2)
            {
                for (int r = 1; r <= searchRows; r++)
                {
                    if (r == expected.HeaderRow1Based) continue;
                    var cand = grid[r - 1];
                    bool allMatch = expectedNonEmpty.All(kv =>
                        kv.Key <= cand.Length &&
                        string.Equals(NormalizeHeaderCell(cand[kv.Key - 1]), kv.Value, StringComparison.OrdinalIgnoreCase));
                    if (allMatch)
                    {
                        issues.Insert(0, $"Header row appears to have moved from Row {expected.HeaderRow1Based} to Row {r}.");
                        break;
                    }
                }
            }
        }

        return issues;
    }

    private static string NormalizeHeaderCell(string? raw)
        => string.IsNullOrWhiteSpace(raw)
            ? string.Empty
            : string.Join(" ", raw.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Trim();

    private void UpdateProfileState(Guid profileId, Action<GoogleSheetSyncProfile> mutate)
    {
        lock (_storeLock)
        {
            var profiles = LoadProfilesUnsafe();
            var target = profiles.FirstOrDefault(p => p.Id == profileId);
            if (target == null) return;
            mutate(target);
            SaveProfilesUnsafe(profiles);
        }
    }

    private static void AppendLog(
        GoogleSheetSyncProfile profile,
        string trigger,
        string outcome,
        int added,
        int updated,
        int skipped,
        string message)
    {
        profile.History.Insert(0, new GoogleSheetSyncLogEntry
        {
            TimestampUtc = DateTime.UtcNow,
            Trigger = trigger,
            Outcome = outcome,
            Added = added,
            Updated = updated,
            SkippedUnchanged = skipped,
            Message = message
        });
        if (profile.History.Count > 25)
        {
            profile.History.RemoveRange(25, profile.History.Count - 25);
        }
    }

    private List<GoogleSheetSyncProfile> LoadProfilesUnsafe()
    {
        if (!File.Exists(_profilesPath)) return new List<GoogleSheetSyncProfile>();
        try
        {
            var json = File.ReadAllText(_profilesPath);
            if (string.IsNullOrWhiteSpace(json)) return new List<GoogleSheetSyncProfile>();
            return JsonSerializer.Deserialize<List<GoogleSheetSyncProfile>>(json, JsonOpts) ?? new List<GoogleSheetSyncProfile>();
        }
        catch
        {
            return new List<GoogleSheetSyncProfile>();
        }
    }

    private void SaveProfilesUnsafe(List<GoogleSheetSyncProfile> profiles)
    {
        var dir = Path.GetDirectoryName(_profilesPath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(_profilesPath, JsonSerializer.Serialize(profiles, JsonOpts));
    }

    private static GoogleSheetSyncProfile CloneProfile(GoogleSheetSyncProfile src)
    {
        var json = JsonSerializer.Serialize(src, JsonOpts);
        return JsonSerializer.Deserialize<GoogleSheetSyncProfile>(json, JsonOpts) ?? src;
    }
}

/// <summary>
/// Continuous ASP.NET Core background worker polling scheduled Google Sheet integrations.
/// Automatically pauses any profile whose header row moved or gained/lost columns.
/// </summary>
public sealed class GoogleSheetsSyncHostedService : BackgroundService
{
    private readonly GoogleSheetsSyncService _syncService;

    public GoogleSheetsSyncHostedService(GoogleSheetsSyncService syncService)
    {
        _syncService = syncService;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await _syncService.RunDueSyncsAsync(stoppingToken);
                }
                catch
                {
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
