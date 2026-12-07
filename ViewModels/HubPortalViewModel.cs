using HUB.Core.Interfaces;
using HUB.Core.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.ViewModels;

public sealed class HubModuleCardVm
{
    public string ModuleId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string IconClass { get; set; } = "bi-box-seam-fill";
    public string Description { get; set; } = string.Empty;
    public string AccentColor { get; set; } = "#f59e0b";
    public bool IsInstalledAndActive { get; set; }
    public string StatusBadge { get; set; } = "Active Module";
    public string? EntryController { get; set; }
    public string? EntryAction { get; set; }
    public string PrimaryMetricText { get; set; } = string.Empty;
    public string AllowedRolesSummary { get; set; } = string.Empty;
    public List<NavigationMenuItem> TopLinks { get; set; } = new();
}

public sealed class HubWidgetCardVm
{
    public DashboardWidgetDefinition Definition { get; set; } = new();
    public string ModuleDisplayName { get; set; } = string.Empty;
    public string MetricValue { get; set; } = "0";
    public string MetricSubtext { get; set; } = string.Empty;
    public string AccentColor { get; set; } = "#f59e0b";
}

public sealed class HrisNoticeVm
{
    public string Category { get; set; } = string.Empty;
    public string BadgeClass { get; set; } = "bg-info-subtle text-info-emphasis";
    public string Title { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string PostedAgo { get; set; } = string.Empty;
}

public sealed class HubPortalViewModel
{
    public UserPersona CurrentPersona { get; set; } = new();
    public TimeclockUserStatus TimeclockStatus { get; set; } = new();
    public string ActiveDatabaseLabel { get; set; } = "LIVE DB";
    public bool IsLiveDatabase { get; set; } = true;
    public int ActiveHubJobsCount { get; set; }
    public int ActiveHubUsersCount { get; set; }
    public List<HubModuleCardVm> ModuleCards { get; set; } = new();
    public List<HubModuleCardVm> GlobalDirectoryCards { get; set; } = new();
    public List<HubWidgetCardVm> Widgets { get; set; } = new();
    public List<HrisNoticeVm> HrisNotices { get; set; } = new();
}
