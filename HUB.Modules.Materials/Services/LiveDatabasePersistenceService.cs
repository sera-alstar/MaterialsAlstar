using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;

namespace MaterialsAlstar.Services;

/// <summary>
/// Persists all 9 tables of the Live database ("MaterialsAlstarDb_Live") to App_Data/live_database.json
/// so CSV/XML uploads and manual developer edits survive restarts, while ensuring the default Live DB
/// starts 100% blank (0 rows across every table) when no snapshot file exists.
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

    public void LoadIntoLiveContext(AppDbContext liveDb)
    {
        liveDb.Database.EnsureCreated();

        LiveDatabaseSnapshot? snapshot = null;
        lock (_ioLock)
        {
            if (!File.Exists(_snapshotPath))
            {
                return; // Default live database starts completely blank
            }

            try
            {
                var json = File.ReadAllText(_snapshotPath);
                if (string.IsNullOrWhiteSpace(json)) return;
                snapshot = JsonSerializer.Deserialize<LiveDatabaseSnapshot>(json, JsonOpts);
            }
            catch
            {
                return;
            }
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

    public async Task SaveFromLiveContextAsync(AppDbContext liveDb)
    {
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
            KittingLines = await liveDb.KittingLines.AsNoTracking().OrderBy(x => x.Id).ToListAsync()
        };

        var json = JsonSerializer.Serialize(snapshot, JsonOpts);
        lock (_ioLock)
        {
            var dir = Path.GetDirectoryName(_snapshotPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(_snapshotPath, json);
        }
    }

    public async Task ClearLiveDatabaseAsync(AppDbContext liveDb, string? specificTableKey = null)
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

            lock (_ioLock)
            {
                if (File.Exists(_snapshotPath))
                {
                    File.Delete(_snapshotPath);
                }
            }
            return;
        }

        switch (specificTableKey.Trim().ToLowerInvariant())
        {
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
        await SaveFromLiveContextAsync(liveDb);
    }

    public async Task ResetTestDatabaseAsync(AppDbContext testDb)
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
    }
}
