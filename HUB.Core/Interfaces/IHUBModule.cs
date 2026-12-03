using HUB.Core.Models;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HUB.Core.Interfaces;

public interface IHUBModule
{
    string ModuleId { get; }
    string DisplayName { get; }
    string IconClass { get; }
    string? RequiredRole { get; }

    IEnumerable<NavigationMenuItem> GetMenuItems();
    IEnumerable<DashboardWidgetDefinition> GetDashboardWidgets();
    void ConfigureServices(IServiceCollection services, IConfiguration configuration);
    void ConfigureRouting(IEndpointRouteBuilder endpoints);
}

public interface IModuleRegistry
{
    IReadOnlyList<IHUBModule> Modules { get; }
    void RegisterModule(IHUBModule module);
    IHUBModule? GetModule(string moduleId);
    bool IsModuleEnabled(string moduleId);
}

public interface IEmailService
{
    Task SendEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default);
}

public interface ITimeclockStatusService
{
    Task<TimeclockUserStatus?> GetUserStatusAsync(string userEmail, CancellationToken cancellationToken = default);
}

public sealed class TimeclockUserStatus
{
    public string UserEmail { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Status { get; set; } = "Clocked Out";
    public DateTime? ClockInTime { get; set; }
    public DateTime? ClockOutTime { get; set; }
    public string? ClockId { get; set; }
    public string? ClockLocation { get; set; }
    public DateTime? LastSyncTime { get; set; }
}
