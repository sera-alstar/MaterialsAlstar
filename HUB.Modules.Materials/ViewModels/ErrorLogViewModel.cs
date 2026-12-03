using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.ViewModels;

public class ErrorLogViewModel
{
    private readonly IErrorLogService _errorLogService;
    private readonly IUserPersonaService _personaService;

    public ErrorLogViewModel(IErrorLogService errorLogService, IUserPersonaService personaService)
    {
        _errorLogService = errorLogService;
        _personaService = personaService;
    }

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => _personaService.CurrentPersona.IsDevAdmin;
    public bool IsYardOrDevAdmin => _personaService.CurrentPersona.IsYardOrDevAdmin;
    public IReadOnlyList<string> YardOptions => _personaService.Yards;
    public bool CanAccessYard(string? yardName) => _personaService.CanAccessYard(yardName);
    public bool CanApproveDepartmentExit(string? yardName) => _personaService.CanApproveDepartmentExit(yardName) || _personaService.CurrentPersona.IsQaRole;
    public bool CanManageError(InspectionError error) => _personaService.CanApproveDepartmentExit(error.YardName) || _personaService.CurrentPersona.IsQaRole;
    public string? ActiveClient => _personaService.ActiveClient;
    public string? ActiveJob => _personaService.ActiveJob;

    public string? SearchTerm { get; set; }
    public string StatusFilter { get; set; } = "all";
    public string BallInCourtFilter { get; set; } = "all";
    public string QcFilter { get; set; } = "all";
    public string ScmFilter { get; set; } = "all";
    public string ErrorTypeFilter { get; set; } = "all";
    public string YardFilter { get; set; } = "all";
    public string? SortBy { get; set; }
    public string SortDir { get; set; } = "asc";

    public string NextSortDir(string column)
    {
        if (string.Equals(SortBy, column, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(SortDir, "asc", StringComparison.OrdinalIgnoreCase))
        {
            return "desc";
        }
        return "asc";
    }

    public string SortIndicator(string column)
    {
        if (!string.Equals(SortBy, column, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }
        return string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "▼" : "▲";
    }

    public int TotalErrorsCount { get; set; }
    public int OpenErrorsCount { get; set; }
    public int OpenStatusCount { get; set; }
    public int InReviewCount { get; set; }
    public int PendingQcCount { get; set; }
    public int AwaitingScmCount { get; set; }
    public int ResolvedErrorsCount { get; set; }

    public int BicQaCount { get; set; }
    public int BicPmCount { get; set; }
    public int BicVendorCount { get; set; }
    public int BicClientCount { get; set; }
    public int BicRecognizedCount { get; set; }
    public int QuarantinedCount { get; set; }

    public List<InspectionError> Errors { get; set; } = new();
    public List<string> ErrorTypeOptions { get; set; } = new();

    public List<RoutingHistoryEntry> GetRoutingHistory(InspectionError error)
    {
        return _errorLogService.GetRoutingHistory(error);
    }
}
