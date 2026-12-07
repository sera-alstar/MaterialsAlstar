using HUB.Core.Extensions;
using HUB.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace HUB.Core.Data;

/// <summary>
/// Shared AlstarHUB Core DbContext owning enterprise-wide governance tables (hub_jobs, hub_users)
/// consumed across all departmental RCL modules without coupling to Materials-specific tables.
/// </summary>
public class HubDbContext : DbContext
{
    private bool _inSaveHook;

    public HubDbContext(DbContextOptions<HubDbContext> options) : base(options)
    {
    }

    public Func<HubDbContext, Task>? OnSavedAsync { get; set; }
    public Action<HubDbContext>? OnSaved { get; set; }

    public DbSet<HubJobRecord> HubJobs => Set<HubJobRecord>();
    public DbSet<HubUserRecord> HubUsers => Set<HubUserRecord>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        int written = base.SaveChanges(acceptAllChangesOnSuccess);
        if (!_inSaveHook && OnSaved != null)
        {
            _inSaveHook = true;
            try
            {
                OnSaved(this);
            }
            finally
            {
                _inSaveHook = false;
            }
        }
        return written;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        int written = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (!_inSaveHook)
        {
            if (OnSavedAsync != null)
            {
                _inSaveHook = true;
                try
                {
                    await OnSavedAsync(this);
                }
                finally
                {
                    _inSaveHook = false;
                }
            }
            else if (OnSaved != null)
            {
                _inSaveHook = true;
                try
                {
                    OnSaved(this);
                }
                finally
                {
                    _inSaveHook = false;
                }
            }
        }
        return written;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<HubJobRecord>(entity =>
        {
            entity.ToTable("jobs");
            entity.HasIndex(e => e.JobNumber).IsUnique();
            entity.HasIndex(e => new { e.ClientName, e.Status });
            entity.HasIndex(e => e.RegionSuffix);
        });

        modelBuilder.Entity<HubUserRecord>(entity =>
        {
            entity.ToTable("users");
            entity.HasIndex(e => e.UserKey).IsUnique();
            entity.HasIndex(e => e.Email);
            entity.HasIndex(e => new { e.RoleCategory, e.AssignedYard, e.IsActive });
        });

        modelBuilder.ApplyModuleTableNamingConvention("hub");
    }
}
