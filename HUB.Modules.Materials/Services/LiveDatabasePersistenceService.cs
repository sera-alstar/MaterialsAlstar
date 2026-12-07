using System.Text.Json;
using HUB.Core.Data;
using HUB.Core.Models;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;

namespace MaterialsAlstar.Services;

/// <summary>
/// Persists all tables of the Live database ("MaterialsAlstarDb_Live" + "MaterialsAlstarHubCore_Live")
/// to App_Data/live_database.json so CSV/XML uploads and manual developer edits survive restarts,
/// while ensuring the default Live DB starts 100% blank when no snapshot file exists.
/// </summary>
public sealed class LiveDatabasePersistenceService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _ioLock = new();
    private readonly string _snapshotPath;

    public LiveDatabasePersistenceService(IDatabaseModeService? modeService = null, string? snapshotFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(snapshotFilePath))
        {
            _snapshotPath = Path.GetFullPath(snapshotFilePath);
        }
        else
        {
            var appData = modeService?.AppDataDirectory ?? Path.Combine(Directory.GetCurrentDirectory(), "App_Data");
            Directory.CreateDirectory(appData);
            _snapshotPath = Path.Combine(appData, "live_database.json");
        }
    }

    public string SnapshotFilePath => _snapshotPath;

    public bool SnapshotExists
    {
        get
        {
            lock (_ioLock)
            {
                return File.Exists(_snapshotPath);
            }
        }
    }

    private LiveDatabaseSnapshot? ReadSnapshotUnsafe()
    {
        if (!File.Exists(_snapshotPath)) return null;
        try
        {
            var json = File.ReadAllText(_snapshotPath);
            if (string.IsNullOrWhiteSpace(json)) return null;
            return JsonSerializer.Deserialize<LiveDatabaseSnapshot>(json, JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    private void WriteSnapshotUnsafe(LiveDatabaseSnapshot snapshot)
    {
        var dir = Path.GetDirectoryName(_snapshotPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }
        File.WriteAllText(_snapshotPath, JsonSerializer.Serialize(snapshot, JsonOpts));
    }

    public void LoadIntoLiveContext(AppDbContext liveDb)
    {
        liveDb.Database.EnsureCreated();

        LiveDatabaseSnapshot? snapshot;
        lock (_ioLock)
        {
            snapshot = ReadSnapshotUnsafe();
        }

        if (snapshot == null) return;

        // Avoid duplicating existing rows if called on an already-hydrated store
        if (liveDb.ExpectedOrders.Any() ||
            liveDb.ReceivingLogs.Any() ||
            liveDb.InspectionLines.Any() ||
            liveDb.InspectionErrors.Any() ||
            liveDb.Materials.Any() ||
            liveDb.BillsOfLading.Any() ||
            liveDb.BolLineItems.Any() ||
            liveDb.KittingLogs.Any() ||
            liveDb.KittingLines.Any())
        {
            return;
        }

        if (snapshot.ExpectedOrders.Count > 0) liveDb.ExpectedOrders.AddRange(snapshot.ExpectedOrders);
        if (snapshot.ReceivingLogs.Count > 0) liveDb.ReceivingLogs.AddRange(snapshot.ReceivingLogs);
        if (snapshot.InspectionLines.Count > 0) liveDb.InspectionLines.AddRange(snapshot.InspectionLines);
        if (snapshot.InspectionErrors.Count > 0) liveDb.InspectionErrors.AddRange(snapshot.InspectionErrors);
        if (snapshot.Materials.Count > 0) liveDb.Materials.AddRange(snapshot.Materials);

        // Detach child navigation collections before adding parents to prevent duplicate EF InMemory key tracking
        if (snapshot.BillsOfLading.Count > 0)
        {
            foreach (var bol in snapshot.BillsOfLading)
            {
                bol.LineItems = new List<BolLineItem>();
            }
            liveDb.BillsOfLading.AddRange(snapshot.BillsOfLading);
        }

        if (snapshot.BolLineItems.Count > 0)
        {
            liveDb.BolLineItems.AddRange(snapshot.BolLineItems);
        }

        if (snapshot.KittingLogs.Count > 0)
        {
            foreach (var kit in snapshot.KittingLogs)
            {
                kit.LineItems = new List<KittingLineItem>();
            }
            liveDb.KittingLogs.AddRange(snapshot.KittingLogs);
        }

        if (snapshot.KittingLines.Count > 0)
        {
            liveDb.KittingLines.AddRange(snapshot.KittingLines);
        }

        liveDb.SaveChanges();
    }

    public void LoadIntoHubLiveContext(HubDbContext hubLiveDb)
    {
        hubLiveDb.Database.EnsureCreated();

        LiveDatabaseSnapshot? snapshot;
        lock (_ioLock)
        {
            snapshot = ReadSnapshotUnsafe();
        }

        bool restoredFromSnapshot = false;
        if (snapshot != null && !hubLiveDb.HubJobs.Any() && !hubLiveDb.HubUsers.Any())
        {
            if (snapshot.HubJobs.Count > 0) hubLiveDb.HubJobs.AddRange(snapshot.HubJobs);
            if (snapshot.HubUsers.Count > 0) hubLiveDb.HubUsers.AddRange(snapshot.HubUsers);

            if (snapshot.HubJobs.Count > 0 || snapshot.HubUsers.Count > 0)
            {
                hubLiveDb.SaveChanges();
                restoredFromSnapshot = true;
            }
        }

        bool ensuredDev = HubDbInitializer.EnsureProtectedDevUser(hubLiveDb);
        if (ensuredDev || (!restoredFromSnapshot && !SnapshotExists))
        {
            SaveFromHubLiveContextAsync(hubLiveDb).GetAwaiter().GetResult();
        }
    }

    public async Task SaveFromLiveContextAsync(AppDbContext liveDb, HubDbContext? hubLiveDb = null)
    {
        LiveDatabaseSnapshot? existing;
        lock (_ioLock)
        {
            existing = ReadSnapshotUnsafe();
        }

        var snapshot = new LiveDatabaseSnapshot
        {
            SavedAtUtc = DateTime.UtcNow,
            ExpectedOrders = await liveDb.ExpectedOrders.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            ReceivingLogs = await liveDb.ReceivingLogs.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            InspectionLines = await liveDb.InspectionLines.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            InspectionErrors = await liveDb.InspectionErrors.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            Materials = await liveDb.Materials.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            BillsOfLading = (await liveDb.BillsOfLading.AsNoTracking().OrderBy(x => x.Id).ToListAsync())
                .Select(b => { b.LineItems = new List<BolLineItem>(); return b; }).ToList(),
            BolLineItems = await liveDb.BolLineItems.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            KittingLogs = (await liveDb.KittingLogs.AsNoTracking().OrderBy(x => x.Id).ToListAsync())
                .Select(k => { k.LineItems = new List<KittingLineItem>(); return k; }).ToList(),
            KittingLines = await liveDb.KittingLines.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            HubJobs = hubLiveDb != null
                ? await hubLiveDb.HubJobs.AsNoTracking().OrderBy(x => x.Id).ToListAsync()
                : (existing?.HubJobs ?? new List<HubJobRecord>()),
            HubUsers = hubLiveDb != null
                ? await hubLiveDb.HubUsers.AsNoTracking().OrderBy(x => x.Id).ToListAsync()
                : (existing?.HubUsers ?? new List<HubUserRecord>())
        };

        lock (_ioLock)
        {
            WriteSnapshotUnsafe(snapshot);
        }
    }

    public async Task SaveFromHubLiveContextAsync(HubDbContext hubLiveDb, AppDbContext? liveDb = null)
    {
        if (liveDb != null)
        {
            await SaveFromLiveContextAsync(liveDb, hubLiveDb);
            return;
        }

        LiveDatabaseSnapshot? existing;
        lock (_ioLock)
        {
            existing = ReadSnapshotUnsafe();
        }

        var snapshot = existing ?? new LiveDatabaseSnapshot();
        snapshot.SavedAtUtc = DateTime.UtcNow;
        snapshot.HubJobs = await hubLiveDb.HubJobs.AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        snapshot.HubUsers = await hubLiveDb.HubUsers.AsNoTracking().OrderBy(x => x.Id).ToListAsync();

        lock (_ioLock)
        {
            WriteSnapshotUnsafe(snapshot);
        }
    }

    public async Task ClearLiveDatabaseAsync(AppDbContext liveDb, string? specificTableKey = null, HubDbContext? hubLiveDb = null)
    {
        if (string.IsNullOrWhiteSpace(specificTableKey) || string.Equals(specificTableKey, "all", StringComparison.OrdinalIgnoreCase))
        {
            liveDb.KittingLines.RemoveRange(await liveDb.KittingLines.ToListAsync());
            liveDb.KittingLogs.RemoveRange(await liveDb.KittingLogs.ToListAsync());
            liveDb.BolLineItems.RemoveRange(await liveDb.BolLineItems.ToListAsync());
            liveDb.BillsOfLading.RemoveRange(await liveDb.BillsOfLading.ToListAsync());
            liveDb.Materials.RemoveRange(await liveDb.Materials.ToListAsync());
            liveDb.InspectionErrors.RemoveRange(await liveDb.InspectionErrors.ToListAsync());
            liveDb.InspectionLines.RemoveRange(await liveDb.InspectionLines.ToListAsync());
            liveDb.ReceivingLogs.RemoveRange(await liveDb.ReceivingLogs.ToListAsync());
            liveDb.ExpectedOrders.RemoveRange(await liveDb.ExpectedOrders.ToListAsync());
            await liveDb.SaveChangesAsync();

            if (hubLiveDb != null)
            {
                hubLiveDb.HubJobs.RemoveRange(await hubLiveDb.HubJobs.ToListAsync());
                var deletableUsers = (await hubLiveDb.HubUsers.ToListAsync())
                    .Where(u => !HubDbInitializer.IsProtectedDevUser(u))
                    .ToList();
                if (deletableUsers.Count > 0)
                {
                    hubLiveDb.HubUsers.RemoveRange(deletableUsers);
                }
                await hubLiveDb.SaveChangesAsync();
                await HubDbInitializer.EnsureProtectedDevUserAsync(hubLiveDb);
                await SaveFromLiveContextAsync(liveDb, hubLiveDb);
                return;
            }

            lock (_ioLock)
            {
                if (File.Exists(_snapshotPath))
                {
                    File.Delete(_snapshotPath);
                }
            }
            return;
        }

        bool touchedHub = false;
        switch (specificTableKey.Trim().ToLowerInvariant())
        {
            case "hubjobs":
                if (hubLiveDb != null)
                {
                    hubLiveDb.HubJobs.RemoveRange(await hubLiveDb.HubJobs.ToListAsync());
                    touchedHub = true;
                }
                break;
            case "hubusers":
                if (hubLiveDb != null)
                {
                    var deletableUsers = (await hubLiveDb.HubUsers.ToListAsync())
                        .Where(u => !HubDbInitializer.IsProtectedDevUser(u))
                        .ToList();
                    if (deletableUsers.Count > 0)
                    {
                        hubLiveDb.HubUsers.RemoveRange(deletableUsers);
                    }
                    await hubLiveDb.SaveChangesAsync();
                    await HubDbInitializer.EnsureProtectedDevUserAsync(hubLiveDb);
                    touchedHub = true;
                }
                break;
            case "expectedorders":
                liveDb.ExpectedOrders.RemoveRange(await liveDb.ExpectedOrders.ToListAsync());
                break;
            case "receivinglogs":
                liveDb.ReceivingLogs.RemoveRange(await liveDb.ReceivingLogs.ToListAsync());
                break;
            case "inspectionlines":
                liveDb.InspectionLines.RemoveRange(await liveDb.InspectionLines.ToListAsync());
                break;
            case "inspectionerrors":
                liveDb.InspectionErrors.RemoveRange(await liveDb.InspectionErrors.ToListAsync());
                break;
            case "materials":
                liveDb.Materials.RemoveRange(await liveDb.Materials.ToListAsync());
                break;
            case "billsoflading":
                liveDb.BolLineItems.RemoveRange(await liveDb.BolLineItems.ToListAsync());
                liveDb.BillsOfLading.RemoveRange(await liveDb.BillsOfLading.ToListAsync());
                break;
            case "bollineitems":
                liveDb.BolLineItems.RemoveRange(await liveDb.BolLineItems.ToListAsync());
                break;
            case "kittinglogs":
                liveDb.KittingLines.RemoveRange(await liveDb.KittingLines.ToListAsync());
                liveDb.KittingLogs.RemoveRange(await liveDb.KittingLogs.ToListAsync());
                break;
            case "kittinglines":
                liveDb.KittingLines.RemoveRange(await liveDb.KittingLines.ToListAsync());
                break;
        }

        await liveDb.SaveChangesAsync();
        if (touchedHub && hubLiveDb != null)
        {
            await hubLiveDb.SaveChangesAsync();
        }
        await SaveFromLiveContextAsync(liveDb, hubLiveDb);
    }

    public async Task ResetTestDatabaseAsync(AppDbContext testDb, HubDbContext? hubTestDb = null)
    {
        testDb.KittingLines.RemoveRange(await testDb.KittingLines.ToListAsync());
        testDb.KittingLogs.RemoveRange(await testDb.KittingLogs.ToListAsync());
        testDb.BolLineItems.RemoveRange(await testDb.BolLineItems.ToListAsync());
        testDb.BillsOfLading.RemoveRange(await testDb.BillsOfLading.ToListAsync());
        testDb.Materials.RemoveRange(await testDb.Materials.ToListAsync());
        testDb.InspectionErrors.RemoveRange(await testDb.InspectionErrors.ToListAsync());
        testDb.InspectionLines.RemoveRange(await testDb.InspectionLines.ToListAsync());
        testDb.ReceivingLogs.RemoveRange(await testDb.ReceivingLogs.ToListAsync());
        testDb.ExpectedOrders.RemoveRange(await testDb.ExpectedOrders.ToListAsync());
        await testDb.SaveChangesAsync();

        DbInitializer.Initialize(testDb);

        if (hubTestDb != null)
        {
            hubTestDb.HubJobs.RemoveRange(await hubTestDb.HubJobs.ToListAsync());
            hubTestDb.HubUsers.RemoveRange(await hubTestDb.HubUsers.ToListAsync());
            await hubTestDb.SaveChangesAsync();
            HubDbInitializer.Initialize(hubTestDb);
        }
    }

    public sealed class LiveDatabaseSnapshot
    {
        public DateTime SavedAtUtc { get; set; }
        public List<ExpectedOrder> ExpectedOrders { get; set; } = new();
        public List<ReceivingLogEntry> ReceivingLogs { get; set; } = new();
        public List<InspectionLineItem> InspectionLines { get; set; } = new();
        public List<InspectionError> InspectionErrors { get; set; } = new();
        public List<MaterialItem> Materials { get; set; } = new();
        public List<BillOfLading> BillsOfLading { get; set; } = new();
        public List<BolLineItem> BolLineItems { get; set; } = new();
        public List<KittingLogEntry> KittingLogs { get; set; } = new();
        public List<KittingLineItem> KittingLines { get; set; } = new();
        public List<HubJobRecord> HubJobs { get; set; } = new();
        public List<HubUserRecord> HubUsers { get; set; } = new();
    }
}
