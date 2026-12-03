using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.ViewModels;

public class ShippingViewModel
{
    private readonly IUserPersonaService _personaService;

    public ShippingViewModel(IUserPersonaService personaService)
    {
        _personaService = personaService;
    }

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => CurrentPersona.IsDevAdmin;
    public bool IsYardOrDevAdmin => CurrentPersona.IsYardOrDevAdmin;
    public List<string> YardOptions { get; set; } = new();
    public IReadOnlyList<string> StandardLocations => YardLocationsCatalog.AllLocations;
    public IReadOnlyList<string> DestinationDepartmentOptions => YardLocationsCatalog.DestinationDepartments;
    public List<ActiveJobDefinition> ActiveJobsForPickList { get; set; } = new();

    public string? SearchTerm { get; set; }
    public string TypeFilter { get; set; } = "all";
    public string JobFilter { get; set; } = "all";
    public string StatusFilter { get; set; } = "all";
    public string YardFilter { get; set; } = "all";
    public string? SortBy { get; set; }
    public string SortDir { get; set; } = "asc";

    public string NextSortDir(string column) =>
        string.Equals(SortBy, column, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(SortDir, "asc", StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";

    public string SortIndicator(string column) =>
        string.Equals(SortBy, column, StringComparison.OrdinalIgnoreCase)
            ? (string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "▼" : "▲")
            : string.Empty;

    public List<BillOfLading> BillsOfLading { get; set; } = new();
    public List<string> JobOptions { get; set; } = new();
    public List<string> KitterOptions { get; set; } = new();
    public string NextBolNumber { get; set; } = string.Empty;

    public int TotalBolsCount { get; set; }
    public int PickListCount { get; set; }
    public int ShiplooseCount { get; set; }
    public int AssemblyCount { get; set; }
    public int TotalPalletsCount { get; set; }
    public int TotalCratesCount { get; set; }
    public int DraftCount { get; set; }
    public int ReadyForDriverCount { get; set; }
    public int DispatchedCount { get; set; }
    public int IncomingTransferCount { get; set; }

    public bool CanModifyBol(BillOfLading bol) => _personaService.CanAccessYard(bol.OriginYard);
    public bool CanCreatePickList(string? yardName = null) => _personaService.CanPerformFloorOps(yardName ?? CurrentPersona.AssignedYard ?? "Shep North");
    public bool CanApproveExit(BillOfLading bol) => _personaService.CanApproveDepartmentExit(bol.OriginYard);
    public bool CanEditPickList(BillOfLading bol) =>
        string.Equals(bol.Status, "Pick List", StringComparison.OrdinalIgnoreCase) &&
        !KittingSyncService.IsPickListLockedForAdminEdit(bol.PickListStatus) &&
        _personaService.CanEditActivePickList(bol.OriginYard);
    public bool CanDispatchBol(BillOfLading bol) =>
        _personaService.CanApproveDepartmentExit(bol.OriginYard) &&
        string.Equals(bol.Status, "Ready for Driver", StringComparison.OrdinalIgnoreCase) &&
        !bol.InventoryDeducted;
}
