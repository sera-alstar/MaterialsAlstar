using HUB.Core.Data;
using HUB.Core.Interfaces;
using HUB.Core.Models;
using HUB.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace MaterialsAlstar.Services;

public sealed class HubDirectoryService : IHubJobService, IHubUserService
{
    private readonly HubDbContext _hubDb;

    public HubDirectoryService(HubDbContext hubDb)
    {
        _hubDb = hubDb;
    }

    public async Task<IReadOnlyList<HubJobRecord>> GetAllJobsAsync(bool activeOnly = false, CancellationToken cancellationToken = default)
    {
        var query = _hubDb.HubJobs.AsNoTracking();
        if (activeOnly)
        {
            query = query.Where(j => !j.Status.Contains("Closed", StringComparison.OrdinalIgnoreCase));
        }

        return await query
            .OrderByDescending(j => j.JobNumber)
            .ToListAsync(cancellationToken);
    }

    public async Task<HubJobRecord?> FindByJobNumberAsync(string? jobNumber, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(jobNumber)) return null;
        var clean6 = JobNumberNormalizer.NormalizeSixDigitJob(jobNumber);
        return await _hubDb.HubJobs
            .AsNoTracking()
            .FirstOrDefaultAsync(j => j.JobNumber == clean6, cancellationToken);
    }

    public async Task<IReadOnlyList<HubUserRecord>> GetAllUsersAsync(bool activeOnly = false, CancellationToken cancellationToken = default)
    {
        var query = _hubDb.HubUsers.AsNoTracking();
        if (activeOnly)
        {
            query = query.Where(u => u.IsActive);
        }

        return await query
            .OrderBy(u => u.DisplayName)
            .ToListAsync(cancellationToken);
    }

    public async Task<HubUserRecord?> FindByUserKeyOrEmailAsync(string? keyOrEmail, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(keyOrEmail)) return null;
        var needle = keyOrEmail.Trim().ToLowerInvariant();
        return await _hubDb.HubUsers
            .AsNoTracking()
            .FirstOrDefaultAsync(u =>
                u.UserKey.ToLower() == needle ||
                u.Email.ToLower() == needle,
                cancellationToken);
    }
}
