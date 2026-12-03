using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.ViewModels;

public class KittingLogViewModel
{
    private readonly IUserPersonaService _personaService;

    public KittingLogViewModel(IUserPersonaService personaService)
    {
        _personaService = personaService;
    }

    public string? SearchTerm { get; set; }
    public string StatusFilter { get; set; } = "All";
    public string SortBy { get; set; } = "DateCreated";
    public string SortDir { get; set; } = "desc";
    public int? OpenId { get; set; }
    public string YardFilter { get; set; } = "all";

    public IReadOnlyList<string> YardOptions => _personaService.Yards;

    public string? StatusMessage { get; set; }
    public string? ErrorMessage { get; set; }

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public string? ActiveClient => _personaService.ActiveClient;
    public string? ActiveJob => _personaService.ActiveJob;

    public List<KittingLogEntry> Entries { get; set; } = new();
    public KittingLogEntry? ActiveEntry { get; set; }
    public string? ActiveEntryJson { get; set; }

    public int OpenCount { get; set; }
    public int InProgressCount { get; set; }
    public int PendingReviewCount { get; set; }
    public int ApprovedCompleteCount { get; set; }
    public int ConflictCount { get; set; }

    public bool CanPerformFloorOps(string? yard) => _personaService.CanPerformFloorOps(yard);
    public bool CanApproveDepartmentExit(string? yard) => _personaService.CanApproveDepartmentExit(yard);

    public static string GetStatusBadgeClass(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return "kit-badge-open";
        if (status.StartsWith("Open", StringComparison.OrdinalIgnoreCase)) return "kit-badge-open";
        if (status.StartsWith("In Progress", StringComparison.OrdinalIgnoreCase)) return "kit-badge-progress";
        if (status.StartsWith("Staged", StringComparison.OrdinalIgnoreCase)) return "kit-badge-review";
        if (status.StartsWith("Approved", StringComparison.OrdinalIgnoreCase)) return "kit-badge-approved";
        return "kit-badge-complete";
    }
}
