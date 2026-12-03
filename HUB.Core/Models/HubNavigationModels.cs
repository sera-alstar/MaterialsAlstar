namespace HUB.Core.Models;

public class NavigationMenuItem
{
    public string Title { get; set; } = string.Empty;
    public string Controller { get; set; } = string.Empty;
    public string Action { get; set; } = "Index";
    public string Icon { get; set; } = "bi-app";
    public string? BadgeText { get; set; }
    public string? BadgeClass { get; set; } = "bg-primary";
    public string? RequiredRole { get; set; }
    public List<SubNavigationMenuItem> SubMenuItems { get; set; } = new List<SubNavigationMenuItem>();
}

public class SubNavigationMenuItem
{
    public string Title { get; set; } = string.Empty;
    public string Controller { get; set; } = string.Empty;
    public string Action { get; set; } = "Index";
    public string Icon { get; set; } = "bi-circle";
    public string? BadgeText { get; set; }
    public string? BadgeClass { get; set; }
    public string? RequiredRole { get; set; }
}

public class DashboardWidgetDefinition
{
    public string WidgetId { get; set; } = string.Empty;
    public string ModuleId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string IconClass { get; set; } = "bi-speedometer2";
    public string? Controller { get; set; }
    public string? Action { get; set; }
    public string? RequiredRole { get; set; }
    public int DefaultOrder { get; set; }
    public bool EnabledByDefault { get; set; } = true;
}
