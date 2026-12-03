using HUB.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Models;

namespace MaterialsAlstar.Data;

public class AppDbContext : DbContext
{
    private bool _inSaveHook;

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public Func<AppDbContext, Task>? OnSavedAsync { get; set; }
    public Action<AppDbContext>? OnSaved { get; set; }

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

    public DbSet<MaterialItem> Materials => Set<MaterialItem>();
    public DbSet<ExpectedOrder> ExpectedOrders => Set<ExpectedOrder>();
    public DbSet<ReceivingLogEntry> ReceivingLogs => Set<ReceivingLogEntry>();
    public DbSet<InspectionLineItem> InspectionLines => Set<InspectionLineItem>();
    public DbSet<InspectionError> InspectionErrors => Set<InspectionError>();
    public DbSet<BillOfLading> BillsOfLading => Set<BillOfLading>();
    public DbSet<BolLineItem> BolLineItems => Set<BolLineItem>();
    public DbSet<KittingLogEntry> KittingLogs => Set<KittingLogEntry>();
    public DbSet<KittingLineItem> KittingLines => Set<KittingLineItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // SQL Database Precision & Indexing Configuration
        modelBuilder.Entity<MaterialItem>(entity =>
        {
            entity.ToTable("items");
            entity.Property(e => e.QuantityShipped).HasPrecision(18, 4);
            entity.Property(e => e.QuantityReceived).HasPrecision(18, 4);
            entity.HasIndex(e => new { e.YardName, e.BomId });
            entity.HasIndex(e => e.InventoryId);
            entity.HasIndex(e => e.OrderId);
            entity.HasIndex(e => e.TransactionType);
            entity.HasIndex(e => e.LinkedBolId);
            entity.HasIndex(e => e.LinkedErrorId);
            entity.HasIndex(e => e.SourceBolLineItemId);
            entity.HasIndex(e => e.ExpectedOrderId);
            entity.HasIndex(e => e.ReceivingLogEntryId);
            entity.HasIndex(e => e.SourceMaterialItemId);
        });

        modelBuilder.Entity<ExpectedOrder>(entity =>
        {
            entity.ToTable("expected_orders");
            entity.HasIndex(e => e.OrderId);
            entity.HasIndex(e => new { e.DestinationYard, e.YardStatus });
            entity.HasIndex(e => e.SourceBolId);
            entity.HasIndex(e => new { e.JobNumber, e.PoNumber });
        });

        modelBuilder.Entity<ReceivingLogEntry>(entity =>
        {
            entity.ToTable("receiving_logs");
            entity.HasIndex(e => e.InspectionId);
            entity.HasIndex(e => e.OrderId);
            entity.HasIndex(e => new { e.YardName, e.Status });
            entity.HasIndex(e => e.SourceBolId);
            entity.HasIndex(e => e.ExpectedOrderId);
            entity.HasIndex(e => e.JpKey);
        });

        modelBuilder.Entity<InspectionLineItem>(entity =>
        {
            entity.ToTable("inspection_lines");
            entity.Property(e => e.QuantityOrdered).HasPrecision(18, 4);
            entity.Property(e => e.QuantityPreviouslyReceived).HasPrecision(18, 4);
            entity.Property(e => e.QuantityDue).HasPrecision(18, 4);
            entity.Property(e => e.QuantityReceivedThisShipment).HasPrecision(18, 4);
            entity.HasIndex(e => e.ReceivingLogEntryId);
            entity.HasIndex(e => e.SourceBolLineItemId);
        });

        modelBuilder.Entity<InspectionError>(entity =>
        {
            entity.ToTable("inspection_errors");
            entity.Property(e => e.QuantityOrdered).HasPrecision(18, 4);
            entity.Property(e => e.QuantityDue).HasPrecision(18, 4);
            entity.Property(e => e.QuantityReceived).HasPrecision(18, 4);
            entity.HasIndex(e => e.ErrorId);
            entity.HasIndex(e => new { e.YardName, e.OriginYard, e.IsResolved });
            entity.HasIndex(e => e.ReceivingLogEntryId);
            entity.HasIndex(e => e.SourceBolId);
            entity.HasIndex(e => e.ExpectedOrderId);
        });

        modelBuilder.Entity<BillOfLading>(entity =>
        {
            entity.ToTable("bills_of_lading");
            entity.HasIndex(e => e.BolNumber).IsUnique();
            entity.HasIndex(e => new { e.OriginYard, e.Status });
            entity.HasIndex(e => e.DestinationYard);
            entity.HasMany(e => e.LineItems)
                  .WithOne()
                  .HasForeignKey(li => li.BillOfLadingId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BolLineItem>(entity =>
        {
            entity.ToTable("bol_line_items");
            entity.Property(e => e.Quantity).HasPrecision(18, 4);
            entity.Property(e => e.QuantityPicked).HasPrecision(18, 4);
            entity.Property(e => e.PreviousOrderedQuantity).HasPrecision(18, 4);
            entity.HasIndex(e => e.BillOfLadingId);
        });

        modelBuilder.Entity<KittingLogEntry>(entity =>
        {
            entity.ToTable("kitting_logs");
            entity.HasIndex(e => e.BolNumber);
            entity.HasIndex(e => e.BillOfLadingId);
            entity.HasIndex(e => new { e.OriginYard, e.Status });
            entity.HasIndex(e => e.JobNumber);
            entity.HasMany(e => e.LineItems)
                  .WithOne()
                  .HasForeignKey(li => li.KittingLogEntryId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<KittingLineItem>(entity =>
        {
            entity.ToTable("kitting_lines");
            entity.Property(e => e.QuantityOrdered).HasPrecision(18, 4);
            entity.Property(e => e.QuantityPicked).HasPrecision(18, 4);
            entity.Property(e => e.PreviousOrderedQuantity).HasPrecision(18, 4);
            entity.HasIndex(e => e.KittingLogEntryId);
            entity.HasIndex(e => e.BolLineItemId);
        });

        // Enforce AlstarHUB <modulename>_<tablename> snake_case MySQL naming convention globally
        modelBuilder.ApplyModuleTableNamingConvention("materials");
    }
}
