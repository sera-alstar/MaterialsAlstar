using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Pages;

public class IndexModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly IUserPersonaService _personaService;

    public IndexModel(AppDbContext context, IUserPersonaService? personaService = null)
    {
        _context = context;
        _personaService = personaService ?? new UserPersonaService();
    }

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => CurrentPersona.IsDevAdmin;
    public string? ActiveClient => _personaService.ActiveClient;
    public string? ActiveJob => _personaService.ActiveJob;

    public string ScopeSummary
    {
        get
        {
            string yardPart = IsDevAdmin ? "All 4 Yards" : $"{CurrentPersona.AssignedYard} Yard";
            string clientPart = string.IsNullOrWhiteSpace(ActiveClient) ? "All Clients" : ActiveClient;
            string jobPart = string.IsNullOrWhiteSpace(ActiveJob) ? "All Jobs" : ActiveJob;
            return $"{yardPart} • {clientPart} • {jobPart}";
        }
    }

    // Legacy / Compatibility Material Properties (scoped by Yard + Client + Job)
    public IList<MaterialItem> Materials { get; set; } = new List<MaterialItem>();
    public int TotalItems => Materials.Count;
    public decimal TotalQuantityReceived => Materials.Sum(m => m.QuantityReceived);
    public int UniqueJobsCount => Materials.Select(m => m.JobNumber).Distinct().Count();
    public int UniqueHeatNumbersCount => Materials.Select(m => m.HeatNumber).Where(h => !string.IsNullOrEmpty(h)).Distinct().Count();
    public int UniqueBinsCount => Materials.Select(m => m.BinLocation).Where(b => !string.IsNullOrEmpty(b)).Distinct().Count();
    public List<string> JobOptions => Materials.Select(m => m.JobNumber).Distinct().OrderBy(j => j).ToList();
    public List<string> BinOptions => Materials.Select(m => m.BinLocation).Where(b => !string.IsNullOrEmpty(b)).Distinct().OrderBy(b => b).ToList();
    public List<string> VendorOptions => Materials.Select(m => m.VendorName).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).ToList();
    public List<string> HeatOptions => Materials.Select(m => m.HeatNumber).Where(h => !string.IsNullOrEmpty(h)).Distinct().OrderBy(h => h).ToList();

    // Pipeline Node Live Scoped Counts
    // 1. Ordering Log
    public int OrderingActiveCount { get; set; }
    public int OrderingPastDueCount { get; set; }
    public int OrderingInterYardCount { get; set; }

    // 2. Receiving Log
    public int ReceivingQueueCount { get; set; }
    public int ReceivingInspectingCount { get; set; }
    public int ReceivingPendingApprovalCount { get; set; }

    // 3. Error Log
    public int ErrorOpenCount { get; set; }
    public int ErrorQuarantinedCount { get; set; }

    // 4. Inventory Log
    public int InventoryUniqueBomCount { get; set; }
    public int InventoryShipmentCount { get; set; }
    public int InventoryStagedCount { get; set; }
    public int InventoryOutboundCount { get; set; }
    public int InventoryQuarantinedCount { get; set; }

    // 4b. Kitting Log (Outgoing Pick Lists)
    public int KittingQueueCount { get; set; }
    public int KittingOpenCount { get; set; }
    public int KittingInProgressCount { get; set; }
    public int KittingPendingApprovalCount { get; set; }

    // 5. Shipping Log (BOL)
    public int ShippingReadyCount { get; set; }
    public int ShippingDispatchedCount { get; set; }
    public int ShippingInterYardCount { get; set; }

    public async Task OnGetAsync()
    {
        // 1. Ordering Log scoped counts
        var expectedOrders = await _context.ExpectedOrders.AsNoTracking().ToListAsync();
        var scopedOrders = expectedOrders
            .Where(o => !o.IsStructural &&
                        _personaService.CanAccessYard(o.DestinationYard) &&
                        _personaService.MatchesClientJobScope(o.ClientName, o.JobNumber))
            .ToList();

        var unlandedOrders = scopedOrders.Where(o => !o.HasLandedInYard).ToList();
        OrderingActiveCount = unlandedOrders.Count;
        OrderingPastDueCount = unlandedOrders.Count(o =>
            string.Equals(o.YardStatus, "Past Due", StringComparison.OrdinalIgnoreCase) ||
            (o.ExpectedDate.HasValue && o.ExpectedDate.Value.Date < new DateTime(2026, 10, 5) && !o.IsInterYardTransfer));
        OrderingInterYardCount = unlandedOrders.Count(o => o.IsInterYardTransfer);

        // 2. Receiving Log scoped counts
        var recLogs = await _context.ReceivingLogs.AsNoTracking().ToListAsync();
        var scopedRecLogs = recLogs
            .Where(r => _personaService.CanAccessYard(r.YardName) &&
                        _personaService.MatchesClientJobScope(r.ClientName, r.JobNumber))
            .ToList();

        var activeRecQueue = scopedRecLogs
            .Where(r => !string.Equals(r.Status, "Approved", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(r.Status, "Approved - Pending QA", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(r.Status, "Complete", StringComparison.OrdinalIgnoreCase))
            .ToList();
        ReceivingQueueCount = activeRecQueue.Count;
        ReceivingInspectingCount = activeRecQueue.Count(r =>
            string.Equals(r.Status, "In Inspection", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(r.Status, "Inspecting", StringComparison.OrdinalIgnoreCase));
        ReceivingPendingApprovalCount = activeRecQueue.Count(r => string.Equals(r.Status, "Pending Admin Approval", StringComparison.OrdinalIgnoreCase));

        // 3. Error Log scoped counts
        var errors = await _context.InspectionErrors.AsNoTracking().ToListAsync();
        var scopedErrors = errors
            .Where(e => _personaService.CanAccessError(e.YardName, e.OriginYard) &&
                        _personaService.MatchesClientJobScope(null, ExtractErrorJobNumber(e)))
            .ToList();

        ErrorOpenCount = scopedErrors.Count(e => !e.IsResolved);
        ErrorQuarantinedCount = scopedErrors.Count(e => !e.IsResolved && e.IsQuarantinedInInventory);

        // 4. Inventory Log scoped counts
        var allMaterials = await _context.Materials
            .AsNoTracking()
            .OrderBy(m => m.JobNumber)
            .ThenBy(m => m.PoNumber)
            .ThenBy(m => m.Id)
            .ToListAsync();

        Materials = allMaterials
            .Where(m => _personaService.CanAccessYard(m.YardName) &&
                        _personaService.MatchesClientJobScope(null, m.JobNumber))
            .ToList();

        InventoryUniqueBomCount = Materials
            .Select(m => (!string.IsNullOrWhiteSpace(m.BomId) && !m.BomId.Equals("N/A", StringComparison.OrdinalIgnoreCase))
                ? m.BomId.Trim()
                : (m.Description ?? string.Empty).Trim())
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        InventoryShipmentCount = Materials
            .Select(m => !string.IsNullOrWhiteSpace(m.FormNumber) ? m.FormNumber.Trim() : m.ReceiverId.Trim())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        InventoryStagedCount = Materials.Count(m => string.Equals(m.TransactionType, "Staged", StringComparison.OrdinalIgnoreCase));
        InventoryQuarantinedCount = Materials.Count(m => string.Equals(m.TransactionType, "Quarantine", StringComparison.OrdinalIgnoreCase));

        InventoryOutboundCount = allMaterials
            .Where(m => string.Equals(m.TransactionType, "Outbound", StringComparison.OrdinalIgnoreCase) && !m.IsOutboundCleared)
            .Where(m => (_personaService.CanAccessYard(m.OriginYard ?? m.YardName) ||
                         (!string.IsNullOrWhiteSpace(m.DestinationYard) && _personaService.CanAccessYard(m.DestinationYard))) &&
                        _personaService.MatchesClientJobScope(null, m.JobNumber))
            .Count();

        // 4b. Kitting Log scoped counts
        var kittingLogs = await _context.KittingLogs.AsNoTracking().ToListAsync();
        var scopedKitting = kittingLogs
            .Where(k => _personaService.CanAccessYard(k.OriginYard) &&
                        _personaService.MatchesClientJobScope(k.ClientName, k.JobNumber))
            .ToList();

        KittingOpenCount = scopedKitting.Count(k => string.Equals(k.Status, "Open - Pending Kitting", StringComparison.OrdinalIgnoreCase));
        KittingInProgressCount = scopedKitting.Count(k => string.Equals(k.Status, "In Progress - Kitting", StringComparison.OrdinalIgnoreCase));
        KittingPendingApprovalCount = scopedKitting.Count(k => string.Equals(k.Status, "Staged - Pending Admin Review", StringComparison.OrdinalIgnoreCase));
        KittingQueueCount = KittingOpenCount + KittingInProgressCount + KittingPendingApprovalCount;

        // 5. Shipping Log scoped counts
        var bols = await _context.BillsOfLading.AsNoTracking().ToListAsync();
        var scopedBols = bols
            .Where(b => (_personaService.CanAccessYard(b.OriginYard) ||
                         (b.IsInterYardTransfer && _personaService.CanAccessYard(b.DestinationYard))) &&
                        _personaService.MatchesClientJobScope(null, b.JobNumber))
            .ToList();

        ShippingReadyCount = scopedBols.Count(b => !string.Equals(b.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase));
        ShippingDispatchedCount = scopedBols.Count(b => string.Equals(b.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase));
        ShippingInterYardCount = scopedBols.Count(b => b.IsInterYardTransfer);
    }

    private static string ExtractErrorJobNumber(InspectionError error)
    {
        if (!string.IsNullOrWhiteSpace(error.JobNumber)) return error.JobNumber;
        if (!string.IsNullOrWhiteSpace(error.JpKey) && error.JpKey.Length >= 7) return error.JpKey.Substring(0, 7);
        return error.JpKey;
    }
}
