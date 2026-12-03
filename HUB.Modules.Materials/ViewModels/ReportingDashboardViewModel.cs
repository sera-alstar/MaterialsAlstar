using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.ViewModels;

public sealed record ChartSliceDto(string Label, decimal Value, string Color, string? DrillUrl = null);

public sealed record ModuleReportCardDto(
    string Key,
    string Title,
    string Subtitle,
    string ChartType, // "donut" or "bar"
    string PageRoute,
    string DrillLabel,
    string Icon,
    string AccentColor,
    string PrimaryStatLabel,
    string PrimaryStatValue,
    string SecondaryStatText,
    List<ChartSliceDto> Slices);

public sealed record YardWorkloadDto(
    string YardName,
    int ExpectedCount,
    int InspectingCount,
    int OpenErrorsCount,
    int ActiveKittingCount,
    int ReadyBolsCount);

public class ReportingDashboardViewModel
{
    private readonly IUserPersonaService _personaService;

    public ReportingDashboardViewModel(IUserPersonaService? personaService = null)
    {
        _personaService = personaService ?? new UserPersonaService();
    }

    public string YardFilter { get; set; } = "all";

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => CurrentPersona.IsDevAdmin;
    public IReadOnlyList<string> YardOptions => _personaService.Yards;

    public string ScopeSummary
    {
        get
        {
            string yardPart = IsDevAdmin
                ? (string.IsNullOrWhiteSpace(YardFilter) || YardFilter.Equals("all", StringComparison.OrdinalIgnoreCase) ? "All 4 Yards" : YardFilter)
                : (CurrentPersona.AssignedYard ?? "Shep North");
            string clientPart = string.IsNullOrWhiteSpace(_personaService.ActiveClient) ? "All Clients" : _personaService.ActiveClient!;
            string jobPart = string.IsNullOrWhiteSpace(_personaService.ActiveJob) ? "All Jobs" : _personaService.ActiveJob!;
            return $"{yardPart} • {clientPart} • {jobPart}";
        }
    }

    // Executive Summary Totals
    public int TotalActiveOrders { get; set; }
    public int TotalReceivingQueue { get; set; }
    public int TotalAuditPending { get; set; }
    public int TotalOpenErrors { get; set; }
    public int TotalInventoryRecords { get; set; }
    public int TotalActivePickLists { get; set; }
    public int TotalDispatchedBols { get; set; }
    public int TotalAuditPdfsAttached { get; set; }

    public List<ModuleReportCardDto> ModuleCards { get; set; } = new();
    public List<YardWorkloadDto> YardWorkloads { get; set; } = new();

    public string ModuleCardsJson { get; set; } = "[]";
    public string YardWorkloadsJson { get; set; } = "[]";

    public bool MatchesYard(string? yard)
    {
        if (!_personaService.CanAccessYard(yard)) return false;
        if (IsDevAdmin && !string.IsNullOrWhiteSpace(YardFilter) && !YardFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            var normFilter = UserPersonaService.NormalizeYardName(YardFilter) ?? YardFilter.Trim();
            var normYard = UserPersonaService.NormalizeYardName(yard) ?? (yard ?? string.Empty).Trim();
            return string.Equals(normYard, normFilter, StringComparison.OrdinalIgnoreCase);
        }
        return true;
    }

    public static string ExtractErrorJobNumber(InspectionError error)
    {
        if (!string.IsNullOrWhiteSpace(error.JobNumber)) return error.JobNumber;
        if (!string.IsNullOrWhiteSpace(error.JpKey) && error.JpKey.Length >= 7) return error.JpKey.Substring(0, 7);
        return error.JpKey;
    }
}
