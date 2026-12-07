using HUB.Core.Models;

namespace HUB.Core.Interfaces;

/// <summary>
/// Cross-module read contract for AlstarHUB Global Active Jobs (hub_jobs).
/// </summary>
public interface IHubJobService
{
    Task<IReadOnlyList<HubJobRecord>> GetAllJobsAsync(bool activeOnly = false, CancellationToken cancellationToken = default);
    Task<HubJobRecord?> FindByJobNumberAsync(string? jobNumber, CancellationToken cancellationToken = default);
}

/// <summary>
/// Cross-module read contract for AlstarHUB Global Employee / User Directory (hub_users).
/// </summary>
public interface IHubUserService
{
    Task<IReadOnlyList<HubUserRecord>> GetAllUsersAsync(bool activeOnly = false, CancellationToken cancellationToken = default);
    Task<HubUserRecord?> FindByUserKeyOrEmailAsync(string? keyOrEmail, CancellationToken cancellationToken = default);
}
