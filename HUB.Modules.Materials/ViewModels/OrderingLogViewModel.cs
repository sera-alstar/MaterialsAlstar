using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.ViewModels;

public class OrderingLogViewModel
{
    private readonly IUserPersonaService _personaService;

    public OrderingLogViewModel(IUserPersonaService personaService)
    {
        _personaService = personaService;
    }

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => CurrentPersona.IsDevAdmin;
    public IReadOnlyList<string> YardOptions => _personaService.Yards;
    public IReadOnlyList<string> StandardStagingLocations => YardLocationsCatalog.AllLocations;

    public string? YardFilter { get; set; }
    public string ViewMode { get; set; } = "3day";
    public string? ReferenceDateStr { get; set; }
    public string? SearchTerm { get; set; }
    public string? VendorFilter { get; set; }
    public string? LoadTypeFilter { get; set; }
    public string? YardStatusFilter { get; set; }
    public string? SortBy { get; set; }
    public string SortDir { get; set; } = "asc";

    public DateTime ReferenceDate { get; set; }
    public DateTime YesterdayBusinessDay { get; set; }
    public DateTime TomorrowBusinessDay { get; set; }
    public bool IsThursdayOrFriday => ReferenceDate.DayOfWeek == DayOfWeek.Thursday || ReferenceDate.DayOfWeek == DayOfWeek.Friday;
    public DateTime CurrentWeekFriday { get; set; }
    public DateTime NextWeekMonday { get; set; }
    public DateTime NextWeekFriday { get; set; }

    public List<ExpectedOrder> Orders { get; set; } = new();
    public int TotalWindowOrders { get; set; }
    public int LandedInYardCount { get; set; }
    public int PastDueCount { get; set; }
    public int NextWeekCount { get; set; }
    public int TotalOpenOrders { get; set; }

    public bool IsSearchNotFound { get; set; }
    public bool IsJpSearchActive { get; set; }

    public List<string> VendorOptions { get; set; } = new();
    public List<string> LoadTypeOptions { get; set; } = new();
    public List<string> JobOptions { get; set; } = new();

    public List<string> ExistingVendors { get; set; } = new();
    public List<PoLookupOption> ExistingPOs { get; set; } = new();
    public List<JobLookupOption> ExistingJobs { get; set; } = new();

    public class PoLookupOption
    {
        public string PoNumber { get; set; } = string.Empty;
        public string? VendorName { get; set; }
        public string? JobNumber { get; set; }
        public string? LoadType { get; set; }
    }

    public class JobLookupOption
    {
        public string JobNumber { get; set; } = string.Empty;
        public string? ClientName { get; set; }
    }

    public string NextSortDir(string columnKey) =>
        string.Equals(SortBy, columnKey, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(SortDir, "asc", StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";

    public string SortIndicator(string columnKey) =>
        string.Equals(SortBy, columnKey, StringComparison.OrdinalIgnoreCase)
            ? (string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "▼" : "▲")
            : string.Empty;

    public string GetOrderRelativeDateBadge(ExpectedOrder order)
    {
        if (order.IsInterYardTransfer && !order.HasLandedInYard)
        {
            return "Inter-Yard Transit";
        }
        return GetRelativeDateBadge(order.EffectiveExpectedDate);
    }

    public string? GetSafeDriveLink(string? driveLink) => UrlSafetyHelper.SanitizeExternalUrl(driveLink);

    public string GetRelativeDateBadge(DateTime? expectedDate)
    {
        if (!expectedDate.HasValue) return "Date Pending";

        var d = expectedDate.Value.Date;
        if (d == ReferenceDate.Date) return "Today";
        if (d == YesterdayBusinessDay.Date) return "Yesterday";
        if (d == TomorrowBusinessDay.Date) return "Tomorrow";

        if (d < YesterdayBusinessDay.Date)
        {
            int diff = (YesterdayBusinessDay.Date - d).Days;
            return $"{diff}d past window";
        }

        int futureDiff = (d - ReferenceDate.Date).Days;
        return $"In {futureDiff}d";
    }

    public string GetLoadTypeBadgeClass(string? loadType)
    {
        if (string.IsNullOrWhiteSpace(loadType)) return "badge-default";
        var lower = loadType.ToLowerInvariant();
        if (lower.Contains("valve")) return "badge-valves";
        if (lower.Contains("flange") || lower.Contains("fitting")) return "badge-flanges";
        if (lower.Contains("support")) return "badge-supports";
        if (lower.Contains("pipe")) return "badge-pipe";
        if (lower.Contains("sng") || lower.Contains("bolt") || lower.Contains("fastener") || lower.Contains("stud") || lower.Contains("gasket")) return "badge-sng";
        if (lower.Contains("electrical")) return "badge-electrical";
        if (lower.Contains("instrument")) return "badge-instrumentation";
        if (lower.Contains("assembly") || lower.Contains("spool") || lower.Contains("skid")) return "badge-assembly";
        if (lower.Contains("shiploose") || lower.Contains("ship loose")) return "badge-shiploose";
        return "badge-default";
    }
}
