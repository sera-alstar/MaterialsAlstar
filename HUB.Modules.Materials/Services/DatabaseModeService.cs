using System.Text.Json;

namespace MaterialsAlstar.Services;

public enum DatabaseMode
{
    Live = 0,
    Test = 1
}

public interface IDatabaseModeService
{
    DatabaseMode ActiveMode { get; }
    bool IsLiveMode { get; }
    string ActiveStoreName { get; }
    string ActiveHubStoreName => IsLiveMode ? DatabaseModeService.HubLiveStoreName : DatabaseModeService.HubTestStoreName;
    string AppDataDirectory { get; }
    void SetMode(DatabaseMode mode);
}

/// <summary>
/// Controls whether the application queries the default blank Live database ("MaterialsAlstarDb_Live",
/// populated via CSV/XML imports &amp; persisted to App_Data/live_database.json) or the seeded Test Mock
/// database ("MaterialsAlstarDb_Test"). Defaults to Live when no configuration file exists yet.
/// </summary>
public sealed class DatabaseModeService : IDatabaseModeService
{
    public const string LiveStoreName = "MaterialsAlstarDb_Live";
    public const string TestStoreName = "MaterialsAlstarDb_Test";
    public const string HubLiveStoreName = "MaterialsAlstarHubCore_Live";
    public const string HubTestStoreName = "MaterialsAlstarHubCore_Test";

    private readonly object _gate = new();
    private readonly string _modeFilePath;
    private DatabaseMode _activeMode;

    public DatabaseModeService(string? appDataDirectory = null, DatabaseMode? initialMode = null)
    {
        AppDataDirectory = string.IsNullOrWhiteSpace(appDataDirectory)
            ? Path.Combine(Directory.GetCurrentDirectory(), "App_Data")
            : Path.GetFullPath(appDataDirectory);

        Directory.CreateDirectory(AppDataDirectory);
        _modeFilePath = Path.Combine(AppDataDirectory, "database_mode.json");

        if (initialMode.HasValue)
        {
            _activeMode = initialMode.Value;
        }
        else
        {
            _activeMode = ReadPersistedModeOrDefault();
        }
    }

    public string AppDataDirectory { get; }

    public DatabaseMode ActiveMode
    {
        get
        {
            lock (_gate)
            {
                return _activeMode;
            }
        }
    }

    public bool IsLiveMode => ActiveMode == DatabaseMode.Live;

    public string ActiveStoreName => ActiveMode == DatabaseMode.Live ? LiveStoreName : TestStoreName;

    public void SetMode(DatabaseMode mode)
    {
        lock (_gate)
        {
            _activeMode = mode;
            try
            {
                Directory.CreateDirectory(AppDataDirectory);
                var payload = JsonSerializer.Serialize(new ModeFileDto
                {
                    Mode = mode.ToString(),
                    UpdatedAtUtc = DateTime.UtcNow
                }, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_modeFilePath, payload);
            }
            catch
            {
                // Keep in-memory state if disk write fails in restricted test sandboxes
            }
        }
    }

    private DatabaseMode ReadPersistedModeOrDefault()
    {
        try
        {
            if (!File.Exists(_modeFilePath))
            {
                return DatabaseMode.Live;
            }

            var json = File.ReadAllText(_modeFilePath);
            var dto = JsonSerializer.Deserialize<ModeFileDto>(json);
            if (dto != null && Enum.TryParse<DatabaseMode>(dto.Mode, ignoreCase: true, out var parsed))
            {
                return parsed;
            }
        }
        catch
        {
            // Fall through to blank Live mode by default
        }

        return DatabaseMode.Live;
    }

    private sealed class ModeFileDto
    {
        public string Mode { get; set; } = nameof(DatabaseMode.Live);
        public DateTime UpdatedAtUtc { get; set; }
    }
}
