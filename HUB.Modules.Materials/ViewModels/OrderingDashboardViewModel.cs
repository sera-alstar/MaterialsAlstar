using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.ViewModels;

public class OrderingDashboardViewModel
{
    private readonly IUserPersonaService _personaService;
    private readonly IDatabaseModeService? _dbModeService;

    public OrderingDashboardViewModel(
        IUserPersonaService? personaService = null,
        IDatabaseModeService? dbModeService = null)
    {
        _personaService = personaService ?? new UserPersonaService();
        _dbModeService = dbModeService;
    }

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool CanManageScm => _personaService.CanManageScmOrders;
    public bool IsLiveMode => _dbModeService?.IsLiveMode ?? false;
    public IReadOnlyList<ActiveJobDefinition> ActiveJobs => ActiveJobsCatalog.Jobs;
    public IReadOnlyList<string> ClientsList => ActiveJobsCatalog.AllClients;

    public static readonly IReadOnlyList<(string Code, string Label, string YardName)> OrderingYardOptions = new[]
    {
        ("SN", "SN — Shep North", "Shep North"),
        ("SS", "SS — Shep South", "Shep South"),
        ("L", "L — Leduc", "Leduc"),
        ("F", "F — Fulton", "Fulton"),
        ("S", "S — Direct to Site", "Site")
    };

    public static readonly IReadOnlyList<string> LoadTypeChoices = new[]
    {
        "Pipe",
        "Valves",
        "Flanges & Fittings",
        "SNG",
        "Instrumentation",
        "Supports",
        "Electrical",
        "Assembly",
        "Other"
    };

    public string Tab { get; set; } = "all"; // "all", "requests", "ordered", "partial", "site", "fulfilled"
    public string? SearchTerm { get; set; }
    public string? PurchaserFilter { get; set; }
    public string? YardCodeFilter { get; set; }
    public string? LoadTypeFilter { get; set; }
    public string? SortBy { get; set; }
    public string SortDir { get; set; } = "desc";

    // Dashboard KPIs
    public int TotalOrdersCount { get; set; }
    public int RequestsAndQuotingCount { get; set; }
    public int OrderedOpenCount { get; set; }
    public int PartialOrOsdCount { get; set; }
    public int DirectToSiteCount { get; set; }
    public int FulfilledCount { get; set; }

    public List<ExpectedOrder> Orders { get; set; } = new();
    public Dictionary<int, List<ReceivingLogEntry>> ShipmentsByOrderId { get; set; } = new();
    public List<string> VendorSuggestions { get; set; } = new();
    public List<string> JobSuggestions { get; set; } = new();
    public List<string> PmSuggestions { get; set; } = new();
    public List<string> LoadTypeOptions { get; set; } = new();

    public string NextSortDir(string col) =>
        string.Equals(SortBy, col, StringComparison.OrdinalIgnoreCase) && string.Equals(SortDir, "asc", StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";

    public string SortIndicator(string col) =>
        string.Equals(SortBy, col, StringComparison.OrdinalIgnoreCase)
            ? (string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "▼" : "▲")
            : string.Empty;

    public static string ResolveFullYardName(string? codeOrName) => UniqueIdService.ToYardCode(codeOrName, "SN") switch
    {
        "SN" => "Shep North",
        "SS" => "Shep South",
        "L" => "Leduc",
        "F" => "Fulton",
        "S" => "Site",
        _ => "Shep North"
    };

    public static bool ValidateReleaseFields(
        string purchaserType,
        string? vendorName,
        string? poNumber,
        DateTime? nextExpectedDate,
        DateTime? expectedFulfillmentDate,
        out string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(vendorName))
        {
            errorMessage = "Vendor / Supplier is required before releasing an order to Expected Receiving.";
            return false;
        }
        if (string.Equals(purchaserType, "AS", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(poNumber))
        {
            errorMessage = "PO # is required for Alstar Supplied (AS) orders before releasing to Expected Receiving.";
            return false;
        }
        if (!nextExpectedDate.HasValue && !expectedFulfillmentDate.HasValue)
        {
            errorMessage = "Provide either Next Expected Receiving Date or Expected Fulfillment Date before releasing.";
            return false;
        }

        errorMessage = string.Empty;
        return true;
    }
}
