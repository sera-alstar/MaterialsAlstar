using MaterialsAlstar.Services;

namespace MaterialsAlstar.ViewModels;

public class DeveloperDatabaseViewModel
{
    private readonly IDatabaseModeService _modeService;
    private readonly LiveDatabasePersistenceService _persistence;
    private readonly DatabaseSchemaCatalog _schemaCatalog;
    private readonly IUserPersonaService _personaService;

    public DeveloperDatabaseViewModel(
        IDatabaseModeService modeService,
        LiveDatabasePersistenceService persistence,
        DatabaseSchemaCatalog schemaCatalog,
        IUserPersonaService? personaService = null)
    {
        _modeService = modeService;
        _persistence = persistence;
        _schemaCatalog = schemaCatalog;
        _personaService = personaService ?? new UserPersonaService();
    }

    public DatabaseMode ActiveMode => _modeService.ActiveMode;
    public bool IsLiveMode => _modeService.IsLiveMode;
    public bool LiveSnapshotExists => _persistence.SnapshotExists;
    public IReadOnlyList<DatabaseTableDescriptor> Tables => _schemaCatalog.Tables;
    public IReadOnlyList<DatabaseFieldDescriptor> AllFields => _schemaCatalog.Fields;
    public IReadOnlyList<string> YardOptions => _personaService.Yards;

    public string ActiveTableKey { get; set; } = "ExpectedOrders";
    public string? TableSearch { get; set; }
    public string ActiveTab { get; set; } = "importer";

    public Dictionary<string, int> TableRowCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int TotalRowCount => TableRowCounts.Values.Sum();
    public List<string> ActiveTableColumns { get; set; } = new();
    public List<TableRowView> ActiveTableRows { get; set; } = new();

    public string SchemaCatalogJson { get; set; } = "[]";
    public GoogleOAuthStatusView GoogleOAuthStatus { get; set; } = new();
    public IReadOnlyList<GoogleSheetSyncProfile> GoogleSheetProfiles { get; set; } = Array.Empty<GoogleSheetSyncProfile>();
    public int PausedDriftCount => GoogleSheetProfiles.Count(p => string.Equals(p.Status, "PausedSchemaDrift", StringComparison.OrdinalIgnoreCase));
    public string GoogleOAuthRedirectUri { get; set; } = "/DeveloperDatabase/GoogleOAuthCallback";

    public sealed class TableRowView
    {
        public int Id { get; set; }
        public Dictionary<string, string> Cells { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
