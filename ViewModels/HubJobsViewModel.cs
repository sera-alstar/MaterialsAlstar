using HUB.Core.Models;

namespace MaterialsAlstar.ViewModels;

public class HubJobsViewModel
{
    public List<HubJobRecord> Jobs { get; set; } = new();
    public string? SearchQuery { get; set; }
    public string? ProvinceFilter { get; set; }
    public string? StatusFilter { get; set; }
    public string? YardFilter { get; set; }

    public int TotalJobs { get; set; }
    public int ActiveJobsCount { get; set; }
    public int AlbertaCount { get; set; }
    public int BcCount { get; set; }
    public int SaskCount { get; set; }
    public int UsCount { get; set; }
    public int CalgaryShopCount { get; set; }
    public int LeducShopCount { get; set; }

    public bool CanEditJobs { get; set; }
    public string ActiveDatabaseMode { get; set; } = "Live";
    public IReadOnlyList<string> Yards { get; set; } = Array.Empty<string>();
    public IReadOnlyList<string> AvailableProvinces { get; } = new[]
    {
        "Alberta",
        "BC",
        "Saskatchewan",
        "United States"
    };

    public IReadOnlyList<string> AvailableStatuses { get; } = new[]
    {
        "New",
        "Active",
        "On Hold",
        "Soft Closed",
        "Hard Closed"
    };
}

public class HubJobFormInput
{
    public int Id { get; set; }
    public string JobNumber { get; set; } = string.Empty;
    public string? ActiveSuffixes { get; set; }
    public string ClientName { get; set; } = string.Empty;
    public string? ClientLegalName { get; set; }
    public string? ProjectName { get; set; }
    public string? ProjectManager { get; set; }
    public string? ProjectController { get; set; }
    public string? ProvinceOrCountry { get; set; }
    public string? PrimaryYard { get; set; }
    public string? ProjectLocation { get; set; }
    public string? ProjectWorkType { get; set; }
    public string? JobBoardType { get; set; }
    public string? LsdLocation { get; set; }
    public string? SiteSupervisor { get; set; }
    public string? EstimateNumber { get; set; }
    public string? ContractNumber { get; set; }
    public string? ShopChargeType { get; set; }
    public string? FieldChargeType { get; set; }
    public string? Status { get; set; }
    public string? ProjectGroupEmail { get; set; }
    public string? ClientContactName { get; set; }
    public string? Notes { get; set; }
}
