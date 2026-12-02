using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.ViewModels;

public class ErrorViewModel
{
    public string? RequestId { get; set; }
    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);
}

public class MaterialsIndexViewModel
{
    private readonly IUserPersonaService _personaService;

    public MaterialsIndexViewModel(IUserPersonaService personaService)
    {
        _personaService = personaService;
    }

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => CurrentPersona.IsDevAdmin;
    public string? ActiveClient => _personaService.ActiveClient;
    public string? ActiveJob => _personaService.ActiveJob;

    public string ScopeSummary
    {
        get
        {
            string yardPart = IsDevAdmin ? "All 4 Yards" : $"{CurrentPersona.AssignedYard} Yard";
            string clientPart = string.IsNullOrWhiteSpace(ActiveClient) ? "All Clients" : ActiveClient;
            string jobPart = string.IsNullOrWhiteSpace(ActiveJob) ? "All Jobs" : ActiveJob;
            return $"{yardPart} • {clientPart} • {jobPart}";
        }
    }

    public IList<MaterialItem> Materials { get; set; } = new List<MaterialItem>();
    public int TotalItems => Materials.Count;
    public decimal TotalQuantityReceived => Materials.Sum(m => m.QuantityReceived);
    public int UniqueJobsCount => Materials.Select(m => m.JobNumber).Distinct().Count();
    public int UniqueHeatNumbersCount => Materials.Select(m => m.HeatNumber).Where(h => !string.IsNullOrEmpty(h)).Distinct().Count();
    public int UniqueBinsCount => Materials.Select(m => m.BinLocation).Where(b => !string.IsNullOrEmpty(b)).Distinct().Count();
    public List<string> JobOptions => Materials.Select(m => m.JobNumber).Distinct().OrderBy(j => j).ToList();
    public List<string> BinOptions => Materials.Select(m => m.BinLocation).Where(b => !string.IsNullOrEmpty(b)).Distinct().OrderBy(b => b).ToList();
    public List<string> VendorOptions => Materials.Select(m => m.VendorName).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).ToList();
    public List<string> HeatOptions => Materials.Select(m => m.HeatNumber).Where(h => !string.IsNullOrEmpty(h)).Distinct().OrderBy(h => h).ToList();

    // 1. Ordering Log
    public int OrderingActiveCount { get; set; }
    public int OrderingPastDueCount { get; set; }
    public int OrderingInterYardCount { get; set; }

    // 2. Receiving Log
    public int ReceivingQueueCount { get; set; }
    public int ReceivingInspectingCount { get; set; }
    public int ReceivingPendingApprovalCount { get; set; }

    // 3. Error Log
    public int ErrorOpenCount { get; set; }
    public int ErrorQuarantinedCount { get; set; }

    // 4. Inventory Log
    public int InventoryUniqueBomCount { get; set; }
    public int InventoryShipmentCount { get; set; }
    public int InventoryStagedCount { get; set; }
    public int InventoryOutboundCount { get; set; }
    public int InventoryQuarantinedCount { get; set; }

    // 4b. Kitting Log (Outgoing Pick Lists)
    public int KittingQueueCount { get; set; }
    public int KittingOpenCount { get; set; }
    public int KittingInProgressCount { get; set; }
    public int KittingPendingApprovalCount { get; set; }

    // 5. Shipping Log (BOL)
    public int ShippingReadyCount { get; set; }
    public int ShippingDispatchedCount { get; set; }
    public int ShippingInterYardCount { get; set; }
}
