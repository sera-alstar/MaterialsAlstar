using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.ViewModels;

public class ReceivingLogViewModel
{
    private readonly IUserPersonaService _personaService;

    public ReceivingLogViewModel(IUserPersonaService personaService)
    {
        _personaService = personaService;
    }

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => _personaService.CurrentPersona.IsDevAdmin;
    public IReadOnlyList<string> YardOptions => _personaService.Yards;

    public string? YardFilter { get; set; }
    public string? SortBy { get; set; }
    public string SortDir { get; set; } = "asc";

    public string GetSortDirFor(string column) =>
        string.Equals(SortBy, column, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(SortDir, "asc", StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";

    public string GetSortIndicator(string column)
    {
        if (!string.Equals(SortBy, column, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }
        return string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? " ▼" : " ▲";
    }

    public string GroupBy { get; set; } = "loadtype";
    public string? SearchTerm { get; set; }
    public string? StagingFilter { get; set; }
    public string? LoadTypeFilter { get; set; }
    public string? EntryStatusFilter { get; set; }
    public string? StatusFilter { get; set; } = "active";

    public int TotalLandedCount { get; set; }
    public int TotalAdminPendingCount { get; set; }
    public int TotalAdminInspectionCount { get; set; }
    public int TotalInInspectionCount { get; set; }
    public int TotalPalletsCount { get; set; }
    public int TotalBoxesCount { get; set; }

    public List<ReceivingLogEntry> AdminPendingShipments { get; set; } = new();
    public List<ReceivingLogEntry> AdminInspectionApprovalQueue { get; set; } = new();
    public List<ReceivingLogEntry> Items { get; set; } = new();
    public List<ReceivingGroupViewModel> Groups { get; set; } = new();

    public List<string> StagingLocationOptions { get; set; } = new();
    public List<string> LoadTypeOptions { get; set; } = new();
    public List<string> StatusOptions { get; set; } = new();
    public List<JobLookupOption> AvailableJobs { get; set; } = new();

    public static string GetStatusDisplayName(string? status)
    {
        return status switch
        {
            "In Inspection" or "Inspecting" => "Inspecting",
            "Pending Admin Approval" => "Audit Review",
            "Approved - Pending QA" => "Approved (Pre-QA)",
            "Complete" => "Received",
            _ => "In Yard"
        };
    }

    public class JobLookupOption
    {
        public string JobNumber { get; set; } = string.Empty;
        public string? ClientName { get; set; }
    }

    public class InspectionLineDto
    {
        public int Id { get; set; }
        public int ReceivingLogEntryId { get; set; }
        public string? JpKey { get; set; }
        public string? PoNumber { get; set; }
        public string? PoLineNumber { get; set; }
        public string BomId { get; set; } = string.Empty;
        public string ItemDescription { get; set; } = string.Empty;
        public decimal QuantityOrdered { get; set; }
        public decimal QuantityPreviouslyReceived { get; set; }
        public decimal QuantityDue { get; set; }
        public decimal QuantityReceivedThisShipment { get; set; }
        public string UnitOfMeasure { get; set; } = "EA";
        public bool IsFullyReceived => QuantityPreviouslyReceived >= QuantityOrdered && QuantityOrdered > 0;
        public bool IsDescriptionMatched { get; set; }
        public string? HeatNumber { get; set; }
        public string? SerialNumber { get; set; }
        public string? StorageLocation { get; set; }
        public string? StorageLocationDetail { get; set; }
        public string? Notes { get; set; }
        public bool IsAdHoc { get; set; }
        public bool HasError { get; set; }
        public int? SourceBolLineItemId { get; set; }
        public string? Category { get; set; }
        public bool IsPressurized { get; set; }
    }

    public class InspectionDraftRequest
    {
        public int EntryId { get; set; }
        public string? ReceiverName { get; set; }
        public string? InspectionNotes { get; set; }
        public List<InspectionLineDto> Lines { get; set; } = new();
    }

    public class InspectionSubmitRequest
    {
        public int EntryId { get; set; }
        public string? ReceiverName { get; set; }
        public string? InspectionNotes { get; set; }
        public List<InspectionLineDto> Lines { get; set; } = new();
    }

    public class ReceivingGroupViewModel
    {
        public string GroupTitle { get; set; } = string.Empty;
        public string GroupKey { get; set; } = string.Empty;
        public string IconClass { get; set; } = "bi-box-seam";
        public string BadgeClass { get; set; } = "bg-primary";
        public int TotalShipments => Items.Count;
        public int TotalPallets => Items.Sum(i => i.PalletCount);
        public int TotalCrates => Items.Sum(i => i.CrateCount);
        public int TotalBoxes => Items.Sum(i => i.BoxCount);
        public List<ReceivingLogEntry> Items { get; set; } = new();
    }
}
