using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Pages;

public class InventoryLogModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly IUserPersonaService _personaService;

    public InventoryLogModel(AppDbContext context, IUserPersonaService? personaService = null)
    {
        _context = context;
        _personaService = personaService ?? new UserPersonaService();
    }

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => CurrentPersona.IsDevAdmin;
    public IReadOnlyList<string> YardOptions => _personaService.Yards;

    [BindProperty(SupportsGet = true)]
    public string YardFilter { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public string? SearchTerm { get; set; }

    [BindProperty(SupportsGet = true)]
    public string SelectedTab { get; set; } = "rollup"; // "rollup", "ledger", "outbound"

    [BindProperty(SupportsGet = true)]
    public string TypeFilter { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public string CategoryFilter { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public string PoFilter { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public string FormFilter { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public string BinFilter { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public string HeatFilter { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public string OutboundStatusFilter { get; set; } = "all"; // "all", "active", "cleared"

    // Tab 1: Rolled-Up Net Quantity Data
    public List<InventoryRolledUpItem> RolledUpItems { get; set; } = new();

    // Tab 2: Itemized & Kitting Ledger Data
    public List<MaterialItem> LedgerItems { get; set; } = new();
    public int LedgerTotalMatchedCount { get; set; }

    // Tab 3: Outbound Inventory Log Data
    public List<MaterialItem> OutboundItems { get; set; } = new();
    public int ActiveOutboundCount { get; set; }
    public int ClearedOutboundCount { get; set; }

    // KPI Metrics (scoped to active yard / YardFilter)
    public int TotalLedgerTransactionsCount { get; set; }
    public int TotalActiveBomCount { get; set; }
    public decimal TotalAvailableOnHand { get; set; }
    public decimal TotalReceivedQty { get; set; }
    public decimal TotalIssuedShippedQty { get; set; }
    public decimal TotalStagedQty { get; set; }
    public decimal TotalQuarantinedQty { get; set; }
    public decimal TotalOutboundInTransitQty { get; set; }

    // Filter Options
    public List<string> TypeOptions { get; set; } = new();
    public List<string> CategoryOptions { get; set; } = new();
    public List<string> PoOptions { get; set; } = new();
    public List<string> FormOptions { get; set; } = new();
    public List<string> BinOptions { get; set; } = new();
    public List<string> HeatOptions { get; set; } = new();

    public static readonly HashSet<string> NonPhysicalLocations = new(StringComparer.OrdinalIgnoreCase)
    {
        "K+R", "QUARANTINE", "LEGACY", "N/A", "-", "NONE", ""
    };

    public class InventoryRolledUpItem
    {
        public string GroupKey { get; set; } = string.Empty;
        public string YardName { get; set; } = "Shep North";
        public string BomId { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Subcategory { get; set; } = string.Empty;
        public string Unit { get; set; } = "EA";
        public decimal TotalReceived { get; set; }
        public decimal TotalIssuedShipped { get; set; }
        public decimal StagedQty { get; set; }
        public decimal OutboundQty { get; set; }
        public decimal QuarantinedQty { get; set; }
        public decimal AvailableOnHand { get; set; }
        public List<string> ActiveHeatNumbers { get; set; } = new();
        public List<string> ActiveLocations { get; set; } = new();
        public List<int> SourceMaterialItemIds { get; set; } = new();
        public int PrimaryMaterialItemId { get; set; }
        public string PrimaryPo { get; set; } = string.Empty;
        public string PrimaryForm { get; set; } = string.Empty;
    }

    public class BolItemSelectionDto
    {
        public int ItemId { get; set; }
        public decimal Quantity { get; set; }
        public string? Location { get; set; }
        public string? Notes { get; set; }
    }

    public async Task OnGetAsync()
    {
        await InventoryImportService.EnsureFullTransactionsLoadedAsync(_context);

        var allMaterials = await _context.Materials
            .AsNoTracking()
            .OrderByDescending(m => m.ReceivedDate ?? DateTime.MinValue)
            .ThenByDescending(m => m.Id)
            .ToListAsync();

        // Scope Tab 1 & Tab 2 strictly by active yard persona (and YardFilter for Dev Admin)
        var yardScopedMaterials = allMaterials
            .Where(m => _personaService.CanAccessYard(m.YardName))
            .ToList();

        if (IsDevAdmin && !string.IsNullOrWhiteSpace(YardFilter) && !YardFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            yardScopedMaterials = yardScopedMaterials
                .Where(m => string.Equals(NormalizeYardOrDefault(m.YardName), YardFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        TotalLedgerTransactionsCount = yardScopedMaterials.Count;

        PopulateFilterOptions(yardScopedMaterials);

        // 1. Build Rolled-Up Net Quantity View (Tab 1)
        var grouped = yardScopedMaterials
            .GroupBy(m => GetGroupKey(m), StringComparer.OrdinalIgnoreCase)
            .Select(g => BuildRolledUpItem(g.Key, g.ToList()))
            .OrderBy(r => r.YardName)
            .ThenBy(r => r.BomId == "N/A" ? 1 : 0)
            .ThenBy(r => r.BomId, NaturalComparerInstance)
            .ThenBy(r => r.Description)
            .ToList();

        TotalActiveBomCount = grouped.Count;
        TotalAvailableOnHand = grouped.Sum(g => g.AvailableOnHand);
        TotalReceivedQty = grouped.Sum(g => g.TotalReceived);
        TotalIssuedShippedQty = grouped.Sum(g => g.TotalIssuedShipped);
        TotalStagedQty = grouped.Sum(g => g.StagedQty);
        TotalQuarantinedQty = grouped.Sum(g => g.QuarantinedQty);

        RolledUpItems = ApplyRollupFilters(grouped);

        // 2. Build Itemized & Kitting Ledger View (Tab 2)
        var filteredLedger = ApplyLedgerFilters(yardScopedMaterials);
        LedgerTotalMatchedCount = filteredLedger.Count;
        LedgerItems = filteredLedger.Take(1000).ToList();

        // 3. Build Outbound Inventory Log View (Tab 3)
        // Visible whenever persona can access OriginYard OR DestinationYard
        var outboundAccessible = allMaterials
            .Where(m => string.Equals(m.TransactionType, "Outbound", StringComparison.OrdinalIgnoreCase))
            .Where(m => _personaService.CanAccessYard(m.OriginYard ?? m.YardName) ||
                        (!string.IsNullOrWhiteSpace(m.DestinationYard) && _personaService.CanAccessYard(m.DestinationYard)))
            .ToList();

        if (IsDevAdmin && !string.IsNullOrWhiteSpace(YardFilter) && !YardFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            var yf = YardFilter.Trim();
            outboundAccessible = outboundAccessible
                .Where(m => string.Equals(NormalizeYardOrDefault(m.OriginYard ?? m.YardName), yf, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(m.DestinationYard, yf, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        ActiveOutboundCount = outboundAccessible.Count(m => !m.IsOutboundCleared);
        ClearedOutboundCount = outboundAccessible.Count(m => m.IsOutboundCleared);
        TotalOutboundInTransitQty = outboundAccessible.Where(m => !m.IsOutboundCleared).Sum(GetEffectiveQuantity);

        OutboundItems = ApplyOutboundFilters(outboundAccessible);
    }

    private void PopulateFilterOptions(List<MaterialItem> materials)
    {
        TypeOptions = materials
            .Select(m => m.TransactionType)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t)
            .ToList();

        CategoryOptions = materials
            .Select(m => m.Category)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c)
            .ToList();

        PoOptions = materials
            .Select(m => m.PoNumber)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p)
            .ToList();

        FormOptions = materials
            .Select(m => m.FormNumber)
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f)
            .ToList();

        BinOptions = materials
            .Select(m => m.BinLocation)
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(b => b, NaturalComparerInstance)
            .ToList();

        HeatOptions = materials
            .SelectMany(m => ExtractHeatNumbers(m.HeatNumber))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(h => h, NaturalComparerInstance)
            .Take(100)
            .ToList();
    }

    private List<InventoryRolledUpItem> ApplyRollupFilters(List<InventoryRolledUpItem> grouped)
    {
        IEnumerable<InventoryRolledUpItem> query = grouped;

        if (!string.IsNullOrWhiteSpace(CategoryFilter) && CategoryFilter != "all")
        {
            query = query.Where(r => string.Equals(r.Category, CategoryFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(BinFilter) && BinFilter != "all")
        {
            query = query.Where(r => r.ActiveLocations.Contains(BinFilter, StringComparer.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(HeatFilter) && HeatFilter != "all")
        {
            query = query.Where(r => r.ActiveHeatNumbers.Contains(HeatFilter, StringComparer.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            var term = SearchTerm.Trim();
            query = query.Where(r =>
                r.YardName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.BomId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.Description.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.Category.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.Subcategory.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.ActiveHeatNumbers.Any(h => h.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                r.ActiveLocations.Any(l => l.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        return query.ToList();
    }

    private List<MaterialItem> ApplyLedgerFilters(List<MaterialItem> materials)
    {
        IEnumerable<MaterialItem> query = materials;

        if (!string.IsNullOrWhiteSpace(TypeFilter) && TypeFilter != "all")
        {
            query = query.Where(m => string.Equals(m.TransactionType, TypeFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(CategoryFilter) && CategoryFilter != "all")
        {
            query = query.Where(m => string.Equals(m.Category, CategoryFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(PoFilter) && PoFilter != "all")
        {
            query = query.Where(m => string.Equals(m.PoNumber, PoFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(FormFilter) && FormFilter != "all")
        {
            query = query.Where(m => string.Equals(m.FormNumber, FormFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(BinFilter) && BinFilter != "all")
        {
            query = query.Where(m => string.Equals(m.BinLocation, BinFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(HeatFilter) && HeatFilter != "all")
        {
            query = query.Where(m => m.HeatNumber.Contains(HeatFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            var term = SearchTerm.Trim();
            query = query.Where(m =>
                m.Description.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.BomId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.PoNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.FormNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.HeatNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.SerialNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.BinLocation.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (m.PreviousBinLocation != null && m.PreviousBinLocation.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (m.ControlNumber != null && m.ControlNumber.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (m.KittingType != null && m.KittingType.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (m.Priority != null && m.Priority.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                m.ReceivedBy.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.Notes.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return query.ToList();
    }

    private List<MaterialItem> ApplyOutboundFilters(List<MaterialItem> outbound)
    {
        IEnumerable<MaterialItem> query = outbound;

        if (string.Equals(OutboundStatusFilter, "active", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(m => !m.IsOutboundCleared);
        }
        else if (string.Equals(OutboundStatusFilter, "cleared", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(m => m.IsOutboundCleared);
        }

        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            var term = SearchTerm.Trim();
            query = query.Where(m =>
                m.BomId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.Description.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.FormNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.HeatNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (m.OriginYard != null && m.OriginYard.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (m.DestinationYard != null && m.DestinationYard.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (m.PreviousBinLocation != null && m.PreviousBinLocation.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                m.BinLocation.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return query
            .OrderBy(m => m.IsOutboundCleared)
            .ThenByDescending(m => m.ReceivedDate ?? DateTime.MinValue)
            .ThenByDescending(m => m.Id)
            .ToList();
    }

    private static string NormalizeYardOrDefault(string? yardName)
    {
        return string.IsNullOrWhiteSpace(yardName) ? "Shep North" : yardName.Trim();
    }

    private static decimal GetEffectiveQuantity(MaterialItem item)
    {
        return item.QuantityReceived > 0 ? item.QuantityReceived : item.QuantityShipped;
    }

    private static bool IsAvailableSourceTransaction(string? transactionType)
    {
        var t = (transactionType ?? string.Empty).Trim();
        return string.Equals(t, "Rec", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(t, "Transfer In", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<decimal> ComputeAvailableOnHandForGroupAsync(string yardName, string groupKey)
    {
        string normalizedYard = NormalizeYardOrDefault(yardName);
        var allMaterials = await _context.Materials.AsNoTracking().ToListAsync();
        var groupItems = allMaterials
            .Where(m => string.Equals(NormalizeYardOrDefault(m.YardName), normalizedYard, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(GetGroupKey(m), groupKey, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (groupItems.Count == 0) return 0m;
        return BuildRolledUpItem(groupKey, groupItems).AvailableOnHand;
    }

    /// <summary>
    /// Groups rolled-up rows by (YardName, BomId/Description) so identical bin names
    /// across yards (e.g. "1A11", "Walkway", "Pipeyard") never collide.
    /// </summary>
    public static string GetGroupKey(MaterialItem m)
    {
        string yard = NormalizeYardOrDefault(m.YardName).ToUpperInvariant();

        if (!string.IsNullOrWhiteSpace(m.BomId) && !m.BomId.Equals("N/A", StringComparison.OrdinalIgnoreCase))
        {
            return $"{yard}|BOM:{m.BomId.Trim().ToUpperInvariant()}";
        }

        var normalizedDesc = (m.Description ?? string.Empty).Trim().ToLowerInvariant();
        return $"{yard}|DESC:{normalizedDesc}";
    }

    public static InventoryRolledUpItem BuildRolledUpItem(string key, List<MaterialItem> items)
    {
        var first = items.FirstOrDefault() ?? new MaterialItem();
        string yardName = NormalizeYardOrDefault(items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.YardName))?.YardName ?? first.YardName);
        string bomId = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.BomId) && !i.BomId.Equals("N/A", StringComparison.OrdinalIgnoreCase))?.BomId ?? "N/A";
        string desc = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.Description))?.Description ?? first.Description;
        string cat = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.Category))?.Category ?? first.Category;
        string subcat = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.Subcategory))?.Subcategory ?? first.Subcategory;
        string unit = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.Unit))?.Unit ?? "EA";
        string po = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.PoNumber))?.PoNumber ?? first.PoNumber;
        string form = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.FormNumber))?.FormNumber ?? first.FormNumber;

        decimal rec = items.Where(i => string.Equals(i.TransactionType, "Rec", StringComparison.OrdinalIgnoreCase)).Sum(GetEffectiveQuantity);
        decimal transferIn = items.Where(i => string.Equals(i.TransactionType, "Transfer In", StringComparison.OrdinalIgnoreCase)).Sum(GetEffectiveQuantity);

        decimal kitted = items.Where(i => string.Equals(i.TransactionType, "Kitted // Issued", StringComparison.OrdinalIgnoreCase)).Sum(GetEffectiveQuantity);
        decimal transferOut = items.Where(i => string.Equals(i.TransactionType, "Transfer Out", StringComparison.OrdinalIgnoreCase)).Sum(GetEffectiveQuantity);
        decimal surplus = items.Where(i => string.Equals(i.TransactionType, "Surplus", StringComparison.OrdinalIgnoreCase)).Sum(GetEffectiveQuantity);
        decimal shipped = items.Where(i => string.Equals(i.TransactionType, "Shipped", StringComparison.OrdinalIgnoreCase)).Sum(GetEffectiveQuantity);

        decimal staged = items.Where(i => string.Equals(i.TransactionType, "Staged", StringComparison.OrdinalIgnoreCase)).Sum(GetEffectiveQuantity);
        decimal outbound = items.Where(i => string.Equals(i.TransactionType, "Outbound", StringComparison.OrdinalIgnoreCase)).Sum(GetEffectiveQuantity);
        decimal quarantine = items.Where(i => string.Equals(i.TransactionType, "Quarantine", StringComparison.OrdinalIgnoreCase)).Sum(GetEffectiveQuantity);

        decimal totalReceived = rec + transferIn;
        decimal totalIssuedShipped = kitted + transferOut + surplus + shipped;
        decimal available = totalReceived - totalIssuedShipped - staged - outbound;

        var allHeats = items
            .SelectMany(i => ExtractHeatNumbers(i.HeatNumber))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(h => h, NaturalComparerInstance)
            .ToList();

        var allLocs = items
            .Select(i => i.BinLocation)
            .Where(b => !string.IsNullOrWhiteSpace(b) && !NonPhysicalLocations.Contains(b.Trim()))
            .Select(b => b.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(b => b, NaturalComparerInstance)
            .ToList();

        var primaryItem = items.FirstOrDefault(i => IsAvailableSourceTransaction(i.TransactionType)) ?? first;

        return new InventoryRolledUpItem
        {
            GroupKey = key,
            YardName = yardName,
            BomId = bomId,
            Description = desc,
            Category = cat,
            Subcategory = subcat,
            Unit = unit,
            TotalReceived = totalReceived,
            TotalIssuedShipped = totalIssuedShipped,
            StagedQty = staged,
            OutboundQty = outbound,
            QuarantinedQty = quarantine,
            AvailableOnHand = available,
            ActiveHeatNumbers = allHeats,
            ActiveLocations = allLocs,
            SourceMaterialItemIds = items.Select(i => i.Id).ToList(),
            PrimaryMaterialItemId = primaryItem.Id,
            PrimaryPo = po,
            PrimaryForm = form
        };
    }

    public static List<string> ExtractHeatNumbers(string? heatStr)
    {
        if (string.IsNullOrWhiteSpace(heatStr)) return new List<string>();

        var tokens = heatStr.Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
        var results = new List<string>();

        foreach (var t in tokens)
        {
            var trimmed = t.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed) &&
                !trimmed.Equals("N/A", StringComparison.OrdinalIgnoreCase) &&
                !trimmed.Equals("-", StringComparison.OrdinalIgnoreCase) &&
                !trimmed.Equals("NONE", StringComparison.OrdinalIgnoreCase))
            {
                results.Add(trimmed);
            }
        }

        return results;
    }

    /// <summary>
    /// Permanently deducts approved on-hand stock from the item's yard for Fabrication, Assembly, or Shiploose kitting.
    /// Enforces yard authorization, source transaction validity (Rec / Transfer In only), and AvailableOnHand bounds.
    /// </summary>
    public async Task<IActionResult> OnPostLogKittingAsync(
        int sourceMaterialItemId,
        decimal quantity,
        string kittingType,
        string? controlNumber,
        string? priority,
        string? kitter,
        string? heatNumber,
        string? notes,
        string? yardFilter = null,
        string? selectedTab = null)
    {
        string targetTab = string.IsNullOrWhiteSpace(selectedTab) ? "ledger" : selectedTab;
        string targetYard = string.IsNullOrWhiteSpace(yardFilter) ? YardFilter : yardFilter;

        if (quantity <= 0)
        {
            SetTempData("WarningMessage", "Kitting quantity must be greater than zero.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard });
        }

        var sourceMat = await _context.Materials.FirstOrDefaultAsync(m => m.Id == sourceMaterialItemId);
        if (sourceMat == null)
        {
            SetTempData("WarningMessage", "Source material item could not be found.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard });
        }

        if (!_personaService.CanAccessYard(sourceMat.YardName))
        {
            return Forbid();
        }

        if (!IsAvailableSourceTransaction(sourceMat.TransactionType))
        {
            SetTempData("WarningMessage", $"Cannot log kitting from a '{sourceMat.TransactionType}' row; select approved 'Rec' or 'Transfer In' inventory.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard });
        }

        string effectiveYard = NormalizeYardOrDefault(sourceMat.YardName);
        decimal availableOnHand = await ComputeAvailableOnHandForGroupAsync(effectiveYard, GetGroupKey(sourceMat));
        if (quantity > availableOnHand)
        {
            SetTempData("WarningMessage", $"Cannot kit {quantity:N0} {sourceMat.Unit} of {sourceMat.BomId} in {effectiveYard}: only {availableOnHand:N0} available on hand.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard });
        }

        string normalizedKittingType = kittingType?.Trim().ToLowerInvariant() switch
        {
            "assembly" => "Assembly",
            "shiploose" => "Shiploose",
            _ => "Fabrication"
        };

        string effectiveControl = string.IsNullOrWhiteSpace(controlNumber) ? string.Empty : controlNumber.Trim();
        string effectivePriority = string.IsNullOrWhiteSpace(priority) ? string.Empty : priority.Trim();
        string effectiveKitter = string.IsNullOrWhiteSpace(kitter) ? CurrentPersona.DisplayName : kitter.Trim();
        string effectiveHeat = string.IsNullOrWhiteSpace(heatNumber) ? sourceMat.HeatNumber : heatNumber.Trim();

        string destBin = normalizedKittingType switch
        {
            "Assembly" => "Assembly Bay",
            "Shiploose" => "Walkway",
            _ => "Fab Shop"
        };

        var kittingEntry = new MaterialItem
        {
            JobNumber = string.IsNullOrWhiteSpace(sourceMat.JobNumber) ? "251078C" : sourceMat.JobNumber,
            PoNumber = sourceMat.PoNumber,
            ReceiverId = !string.IsNullOrWhiteSpace(effectiveControl) ? $"KIT-{effectiveControl}" : $"KIT-{DateTime.Now:yyyyMMddHHmm}",
            VendorName = sourceMat.VendorName,
            Description = sourceMat.Description,
            BomId = sourceMat.BomId,
            QuantityShipped = quantity,
            QuantityReceived = quantity,
            Unit = string.IsNullOrWhiteSpace(sourceMat.Unit) ? "EA" : sourceMat.Unit,
            HeatNumber = effectiveHeat,
            SerialNumber = sourceMat.SerialNumber,
            PreviousBinLocation = sourceMat.BinLocation,
            BinLocation = destBin,
            YardName = effectiveYard,
            ReceivedBy = effectiveKitter,
            ReceivedDate = DateTime.Now,
            Status = "Issued",
            TransactionType = "Kitted // Issued",
            FormNumber = !string.IsNullOrWhiteSpace(effectiveControl)
                ? effectiveControl
                : (!string.IsNullOrWhiteSpace(effectivePriority) ? $"PRI-{effectivePriority}" : $"KIT-{sourceMat.Id}"),
            Category = sourceMat.Category,
            Subcategory = sourceMat.Subcategory,
            Dimensions = sourceMat.Dimensions,
            KittingType = normalizedKittingType,
            ControlNumber = string.IsNullOrWhiteSpace(effectiveControl) ? null : effectiveControl,
            Priority = string.IsNullOrWhiteSpace(effectivePriority) ? null : effectivePriority,
            Notes = string.IsNullOrWhiteSpace(notes)
                ? $"Kitted to {normalizedKittingType}" +
                  (!string.IsNullOrWhiteSpace(effectiveControl) ? $" | Control # {effectiveControl}" : "") +
                  (!string.IsNullOrWhiteSpace(effectivePriority) ? $" | Priority {effectivePriority}" : "")
                : notes.Trim()
        };

        _context.Materials.Add(kittingEntry);
        await _context.SaveChangesAsync();

        SetTempData("SuccessMessage", $"Logged {quantity:N0} {kittingEntry.Unit} of {kittingEntry.BomId} to {normalizedKittingType} ({effectiveYard}).");
        return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard });
    }

    /// <summary>
    /// Multi-Select Create Outgoing BOL Workflow:
    /// Validates strict yard authorization, single-yard selection, and AvailableOnHand per group,
    /// then stages selected items in the origin yard's staging location (default "Walkway") with
    /// TransactionType = "Staged", SourceBolLineItemId = line.Id, InventoryStaged = true, InventoryDeducted = false.
    /// </summary>
    public async Task<IActionResult> OnPostCreateBolFromSelectionAsync(
        string? selectedItemsJson,
        string? jobNumber,
        string? shipTo,
        string? kitter,
        string? type,
        string? notes,
        List<int>? itemIds,
        List<decimal>? quantities,
        List<string>? locations,
        string? destinationYard = null,
        string? stagingLocation = "Walkway",
        string? yardFilter = null,
        string? selectedTab = null)
    {
        string targetTab = string.IsNullOrWhiteSpace(selectedTab) ? "rollup" : selectedTab;
        string targetYard = string.IsNullOrWhiteSpace(yardFilter) ? YardFilter : yardFilter;

        var selectionList = ParseSelectionDtos(selectedItemsJson, itemIds, quantities, locations);

        if (selectionList.Count == 0)
        {
            SetTempData("WarningMessage", "Please select at least one inventory item to create a Bill of Lading.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard });
        }

        var targetIds = selectionList.Select(s => s.ItemId).Distinct().ToList();
        var materials = await _context.Materials
            .Where(m => targetIds.Contains(m.Id))
            .ToListAsync();

        if (materials.Count == 0)
        {
            SetTempData("WarningMessage", "Selected items could not be found in the inventory database.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard });
        }

        if (materials.Any(m => !_personaService.CanAccessYard(m.YardName)))
        {
            return Forbid();
        }

        var distinctSourceYards = materials
            .Select(m => NormalizeYardOrDefault(m.YardName))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (distinctSourceYards.Count > 1)
        {
            SetTempData("WarningMessage", $"Cannot mix items from multiple yards ({string.Join(", ", distinctSourceYards)}) into a single Bill of Lading.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard });
        }

        string originYard = distinctSourceYards[0];

        // Aggregate requested quantities per (YardName, GroupKey) and validate against AvailableOnHand
        var requestedByGroup = new Dictionary<string, (decimal RequestedQty, string BomId)>(StringComparer.OrdinalIgnoreCase);
        var resolvedSelections = new List<(BolItemSelectionDto Sel, MaterialItem Mat, string PkgLoc)>();

        foreach (var sel in selectionList)
        {
            var mat = materials.FirstOrDefault(m => m.Id == sel.ItemId);
            if (mat == null)
            {
                SetTempData("WarningMessage", $"Material item #{sel.ItemId} could not be found.");
                return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard });
            }

            if (sel.Quantity <= 0)
            {
                SetTempData("WarningMessage", $"Requested quantity for {mat.BomId} must be greater than zero.");
                return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard });
            }

            if (!IsAvailableSourceTransaction(mat.TransactionType))
            {
                SetTempData("WarningMessage", $"Cannot stage from a '{mat.TransactionType}' row ({mat.BomId}); select approved 'Rec' or 'Transfer In' inventory.");
                return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard });
            }

            string groupKey = GetGroupKey(mat);
            if (requestedByGroup.TryGetValue(groupKey, out var existing))
            {
                requestedByGroup[groupKey] = (existing.RequestedQty + sel.Quantity, existing.BomId);
            }
            else
            {
                requestedByGroup[groupKey] = (sel.Quantity, mat.BomId);
            }

            string pkgLoc = string.IsNullOrWhiteSpace(sel.Location) ? "Pallet 1" : sel.Location.Trim();
            resolvedSelections.Add((sel, mat, pkgLoc));
        }

        foreach (var kvp in requestedByGroup)
        {
            decimal availableOnHand = await ComputeAvailableOnHandForGroupAsync(originYard, kvp.Key);
            if (kvp.Value.RequestedQty > availableOnHand)
            {
                SetTempData("WarningMessage", $"Cannot stage {kvp.Value.RequestedQty:N0} of {kvp.Value.BomId} in {originYard}: only {availableOnHand:N0} available on hand.");
                return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard });
            }
        }

        var existingBolNumbers = await _context.BillsOfLading
            .Select(b => b.BolNumber)
            .ToListAsync();

        var now = DateTime.Now;
        var autoBolNumber = BillOfLading.GenerateNextBolNumber(existingBolNumbers, now);

        var assignedLocations = resolvedSelections.Select(r => r.PkgLoc).ToList();
        var (palletCount, crateCount) = CountPalletsAndCrates(assignedLocations);

        string? normalizedDestYard = UserPersonaService.NormalizeYardName(destinationYard);
        string effectiveStagingLoc = string.IsNullOrWhiteSpace(stagingLocation) ? "Walkway" : stagingLocation.Trim();

        string effectiveJobNumber = string.IsNullOrWhiteSpace(jobNumber) ? "251078C" : jobNumber.Trim();
        string effectiveShipTo = normalizedDestYard != null
            ? $"Alstar Group - {normalizedDestYard} Yard"
            : (string.IsNullOrWhiteSpace(shipTo) ? "Cenovus" : shipTo.Trim());
        string effectiveKitter = string.IsNullOrWhiteSpace(kitter) ? CurrentPersona.DisplayName : kitter.Trim();
        string effectiveType = string.Equals(type, "Assembly", StringComparison.OrdinalIgnoreCase) ? "Assembly" : "Shiploose";

        var newBol = new BillOfLading
        {
            BolNumber = autoBolNumber,
            JobNumber = effectiveJobNumber,
            OriginYard = originYard,
            DestinationYard = normalizedDestYard,
            ShipFrom = $"Alstar Group - {originYard} Yard",
            ShipTo = effectiveShipTo,
            Type = effectiveType,
            Kitter = effectiveKitter,
            PalletCount = palletCount,
            CrateCount = crateCount,
            DateCreated = now,
            Status = "Ready for Driver",
            InventoryStaged = true,
            InventoryDeducted = false,
            Notes = string.IsNullOrWhiteSpace(notes)
                ? $"Staged in {originYard} ({effectiveStagingLoc}) from Inventory Log multi-selection ({resolvedSelections.Count} items)."
                : notes.Trim()
        };

        _context.BillsOfLading.Add(newBol);
        await _context.SaveChangesAsync();

        // Save BolLineItems first so each Staged MaterialItem can stamp SourceBolLineItemId = line.Id
        var linePairs = new List<(BolItemSelectionDto Sel, MaterialItem Mat, BolLineItem Line, string PkgLoc)>();
        foreach (var (sel, mat, pkgLoc) in resolvedSelections)
        {
            var line = new BolLineItem
            {
                BillOfLadingId = newBol.Id,
                BolNumber = newBol.BolNumber,
                BomId = mat.BomId,
                Description = mat.Description,
                Category = mat.Category,
                Quantity = sel.Quantity,
                Unit = string.IsNullOrWhiteSpace(mat.Unit) ? "EA" : mat.Unit,
                HeatNumber = mat.HeatNumber,
                SerialOrTagNumber = mat.SerialNumber,
                SourceLocation = mat.BinLocation,
                KittedLocation = pkgLoc,
                Notes = sel.Notes ?? $"Staged from {mat.BinLocation} (Form {mat.FormNumber})",
                SourceMaterialItemId = mat.Id
            };
            linePairs.Add((sel, mat, line, pkgLoc));
        }

        _context.BolLineItems.AddRange(linePairs.Select(p => p.Line));
        await _context.SaveChangesAsync();

        var stagedMaterials = new List<MaterialItem>();
        foreach (var (sel, mat, line, pkgLoc) in linePairs)
        {
            string matYard = NormalizeYardOrDefault(mat.YardName);
            stagedMaterials.Add(new MaterialItem
            {
                JobNumber = effectiveJobNumber,
                PoNumber = mat.PoNumber,
                ReceiverId = newBol.BolNumber,
                VendorName = mat.VendorName,
                Description = mat.Description,
                BomId = mat.BomId,
                QuantityShipped = sel.Quantity,
                QuantityReceived = sel.Quantity,
                Unit = string.IsNullOrWhiteSpace(mat.Unit) ? "EA" : mat.Unit,
                HeatNumber = mat.HeatNumber,
                SerialNumber = mat.SerialNumber,
                PreviousBinLocation = mat.BinLocation,
                BinLocation = effectiveStagingLoc,
                YardName = matYard,
                OriginYard = matYard,
                DestinationYard = normalizedDestYard,
                ReceivedBy = effectiveKitter,
                ReceivedDate = now,
                Status = "Staged for Shipping",
                TransactionType = "Staged",
                FormNumber = newBol.BolNumber,
                Category = mat.Category,
                Subcategory = mat.Subcategory,
                Dimensions = mat.Dimensions,
                LinkedBolId = newBol.Id,
                SourceBolLineItemId = line.Id,
                Notes = $"Staged in {effectiveStagingLoc} from {mat.BinLocation} for BOL {newBol.BolNumber} ({pkgLoc})"
            });
        }

        _context.Materials.AddRange(stagedMaterials);
        await _context.SaveChangesAsync();

        if (!string.Equals(_context.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.OrdinalIgnoreCase))
        {
            var allBols = await _context.BillsOfLading.Include(b => b.LineItems).ToListAsync();
            BillOfLading.SavePersistedBols(allBols);
        }

        string transferLabel = normalizedDestYard != null ? $"Inter-Yard ({originYard} -> {normalizedDestYard})" : $"External ({effectiveShipTo})";
        SetTempData("SuccessMessage", $"Outgoing Bill of Lading {newBol.BolNumber} ({transferLabel}) staged in {effectiveStagingLoc} with {linePairs.Count} line items and ready for driver signature.");
        return RedirectToPage("/Shipping", new { YardFilter = targetYard });
    }

    private static List<BolItemSelectionDto> ParseSelectionDtos(
        string? selectedItemsJson,
        List<int>? itemIds,
        List<decimal>? quantities,
        List<string>? locations)
    {
        var selectionList = new List<BolItemSelectionDto>();

        if (!string.IsNullOrWhiteSpace(selectedItemsJson))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<BolItemSelectionDto>>(selectedItemsJson, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                if (parsed != null && parsed.Count > 0)
                {
                    selectionList.AddRange(parsed);
                }
            }
            catch (JsonException) { }
        }

        if (selectionList.Count == 0 && itemIds != null && itemIds.Count > 0)
        {
            for (int i = 0; i < itemIds.Count; i++)
            {
                int id = itemIds[i];
                decimal qty = (quantities != null && quantities.Count > i) ? quantities[i] : 1;
                string loc = (locations != null && locations.Count > i) ? locations[i] : "Pallet 1";
                selectionList.Add(new BolItemSelectionDto
                {
                    ItemId = id,
                    Quantity = qty,
                    Location = loc
                });
            }
        }

        return selectionList;
    }

    private void SetTempData(string key, string message)
    {
        if (TempData != null)
        {
            TempData[key] = message;
        }
    }

    public static (int Pallets, int Crates) CountPalletsAndCrates(IEnumerable<string?> locations)
    {
        var distinctLocs = locations
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => l!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        int pallets = distinctLocs.Count(l =>
            l.Contains("pallet", StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(l, @"^P[- ]?\d+", RegexOptions.IgnoreCase));

        int crates = distinctLocs.Count(l =>
            l.Contains("crate", StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(l, @"^C[- ]?\d+", RegexOptions.IgnoreCase));

        if (pallets == 0 && crates == 0)
        {
            pallets = distinctLocs.Count > 0 ? distinctLocs.Count : 1;
        }

        return (pallets, crates);
    }

    public static IComparer<string> NaturalComparerInstance { get; } = new NaturalSortComparer();

    public class NaturalSortComparer : IComparer<string>
    {
        public int Compare(string? x, string? y) => NaturalCompare(x, y);
    }

    public static int NaturalCompare(string? x, string? y)
    {
        if (x == y) return 0;
        if (x == null) return -1;
        if (y == null) return 1;

        var regex = new Regex(@"(\d+)|(\D+)");
        var xMatches = regex.Matches(x);
        var yMatches = regex.Matches(y);

        int count = Math.Min(xMatches.Count, yMatches.Count);
        for (int i = 0; i < count; i++)
        {
            var xVal = xMatches[i].Value;
            var yVal = yMatches[i].Value;

            if (char.IsDigit(xVal[0]) && char.IsDigit(yVal[0]))
            {
                if (ulong.TryParse(xVal, out var xNum) && ulong.TryParse(yVal, out var yNum))
                {
                    int cmp = xNum.CompareTo(yNum);
                    if (cmp != 0) return cmp;
                }
                else
                {
                    int lenCmp = xVal.Length.CompareTo(yVal.Length);
                    if (lenCmp != 0) return lenCmp;
                    int strCmp = string.Compare(xVal, yVal, StringComparison.Ordinal);
                    if (strCmp != 0) return strCmp;
                }
            }
            else
            {
                int cmp = string.Compare(xVal, yVal, StringComparison.OrdinalIgnoreCase);
                if (cmp != 0) return cmp;
            }
        }

        return xMatches.Count.CompareTo(yMatches.Count);
    }
}
