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
    private readonly KittingSyncService _kittingSyncService;

    public InventoryLogModel(
        AppDbContext context,
        IUserPersonaService? personaService = null,
        KittingSyncService? kittingSyncService = null)
    {
        _context = context;
        _personaService = personaService ?? new UserPersonaService();
        _kittingSyncService = kittingSyncService ?? new KittingSyncService(context, new ShippingService(context));
    }

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => CurrentPersona.IsDevAdmin;
    public bool CanApproveCustodyExit => CurrentPersona.IsYardOrDevAdmin;
    public IReadOnlyList<string> YardOptions => _personaService.Yards;
    public string? ActiveClient => _personaService.ActiveClient;
    public string? ActiveJob => _personaService.ActiveJob;

    [BindProperty(SupportsGet = true)]
    public string YardFilter { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public string? SearchTerm { get; set; }

    [BindProperty(SupportsGet = true)]
    public string SelectedTab { get; set; } = "rollup"; // "rollup" (Summed by BOM ID), "ledger" (Itemized by Shipment), "outbound"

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

    [BindProperty(SupportsGet = true)]
    public string? SortBy { get; set; }

    [BindProperty(SupportsGet = true)]
    public string SortDir { get; set; } = "asc";

    // View 1: Summed by BOM ID
    public List<InventoryRolledUpItem> RolledUpItems { get; set; } = new();

    // View 2: Itemized by Shipment / Packing Slip
    public List<MaterialItem> LedgerItems { get; set; } = new();
    public int LedgerTotalMatchedCount { get; set; }

    // View 3: Outbound In-Transit
    public List<MaterialItem> OutboundItems { get; set; } = new();
    public int ActiveOutboundCount { get; set; }
    public int ClearedOutboundCount { get; set; }

    // Actionable Per-SKU / Per-Shipment KPI Metrics (scoped to Yard + Client + Job)
    public int TotalUniqueBomCount { get; set; }
    public int TotalActiveBomCount { get; set; }
    public int TotalShipmentsCount { get; set; }
    public int StagedLinesCount { get; set; }
    public int QuarantinedLinesCount { get; set; }
    public int TotalLedgerTransactionsCount { get; set; }

    // Supporting unit totals (for secondary subtitles / internal checks)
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
        public string Dimensions { get; set; } = string.Empty;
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
        public string PrimaryJobNumber { get; set; } = string.Empty;
        public string PrimaryPo { get; set; } = string.Empty;
        public string PrimaryForm { get; set; } = string.Empty;
        public bool IsPressurized { get; set; }
        public bool IsPressureOverridden { get; set; }
        public bool IsQaApproved { get; set; } = true;
        public decimal PendingQaQty { get; set; }
    }

    public class BolItemSelectionDto
    {
        public int ItemId { get; set; }
        public decimal Quantity { get; set; }
        public string? Location { get; set; }
        public string? Notes { get; set; }
        public bool IsCustomLine { get; set; }
        public string? BomId { get; set; }
        public string? Description { get; set; }
        public string? Unit { get; set; }
        public string? Category { get; set; }
        public string? JobNumber { get; set; }
    }

    public class CustomPickLineDto
    {
        public string Description { get; set; } = string.Empty;
        public decimal Quantity { get; set; } = 1m;
        public string? Unit { get; set; } = "EA";
        public string? Category { get; set; } = "Custom / Spool";
        public string? Notes { get; set; }
    }

    public string GetNextSortDir(string column)
    {
        if (string.Equals(SortBy, column, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(SortDir, "asc", StringComparison.OrdinalIgnoreCase))
        {
            return "desc";
        }
        return "asc";
    }

    public string GetSortIndicator(string column)
    {
        if (!string.Equals(SortBy, column, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }
        return string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "▼" : "▲";
    }

    public async Task OnGetAsync()
    {
        SortDir = string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "desc" : "asc";

        await InventoryImportService.EnsureFullTransactionsLoadedAsync(_context);

        var allMaterials = await _context.Materials
            .AsNoTracking()
            .OrderByDescending(m => m.ReceivedDate ?? DateTime.MinValue)
            .ThenByDescending(m => m.Id)
            .ToListAsync();

        // Scope by Yard Persona + Global Client->Job Scope + DevAdmin YardFilter
        var scopedMaterials = allMaterials
            .Where(m => _personaService.CanAccessYard(m.YardName) &&
                        _personaService.MatchesClientJobScope(null, m.JobNumber))
            .ToList();

        if (IsDevAdmin && !string.IsNullOrWhiteSpace(YardFilter) && !YardFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            scopedMaterials = scopedMaterials
                .Where(m => string.Equals(NormalizeYardOrDefault(m.YardName), YardFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        TotalLedgerTransactionsCount = scopedMaterials.Count;

        PopulateFilterOptions(scopedMaterials);

        // 1. Build Summed by BOM ID View
        var grouped = scopedMaterials
            .GroupBy(m => GetGroupKey(m), StringComparer.OrdinalIgnoreCase)
            .Select(g => BuildRolledUpItem(g.Key, g.ToList()))
            .ToList();

        TotalActiveBomCount = grouped.Count;
        TotalUniqueBomCount = grouped
            .Select(g => g.BomId != "N/A" ? g.BomId : g.Description)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        TotalShipmentsCount = scopedMaterials
            .Select(m => (NormalizeYardOrDefault(m.YardName), !string.IsNullOrWhiteSpace(m.FormNumber) ? m.FormNumber.Trim() : m.ReceiverId.Trim()))
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Item2))
            .Distinct()
            .Count();

        StagedLinesCount = scopedMaterials.Count(m => string.Equals(m.TransactionType, "Staged", StringComparison.OrdinalIgnoreCase));
        QuarantinedLinesCount = scopedMaterials.Count(m => string.Equals(m.TransactionType, "Quarantine", StringComparison.OrdinalIgnoreCase));

        TotalAvailableOnHand = grouped.Sum(g => g.AvailableOnHand);
        TotalReceivedQty = grouped.Sum(g => g.TotalReceived);
        TotalIssuedShippedQty = grouped.Sum(g => g.TotalIssuedShipped);
        TotalStagedQty = grouped.Sum(g => g.StagedQty);
        TotalQuarantinedQty = grouped.Sum(g => g.QuarantinedQty);

        RolledUpItems = SortRollupItems(ApplyRollupFilters(grouped));

        // 2. Build Itemized by Shipment / Packing Slip View
        var filteredLedger = SortLedgerItems(ApplyLedgerFilters(scopedMaterials));
        LedgerTotalMatchedCount = filteredLedger.Count;
        LedgerItems = filteredLedger.Take(1000).ToList();

        // 3. Build Outbound In-Transit View (OriginYard OR DestinationYard + Client->Job Scope)
        var outboundAccessible = allMaterials
            .Where(m => string.Equals(m.TransactionType, "Outbound", StringComparison.OrdinalIgnoreCase))
            .Where(m => (_personaService.CanAccessYard(m.OriginYard ?? m.YardName) ||
                         (!string.IsNullOrWhiteSpace(m.DestinationYard) && _personaService.CanAccessYard(m.DestinationYard))) &&
                        _personaService.MatchesClientJobScope(null, m.JobNumber))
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

        OutboundItems = SortOutboundItems(ApplyOutboundFilters(outboundAccessible));
    }

    private List<InventoryRolledUpItem> SortRollupItems(List<InventoryRolledUpItem> items)
    {
        bool desc = string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var key = (SortBy ?? string.Empty).Trim().ToLowerInvariant();

        if (string.IsNullOrEmpty(key))
        {
            return items
                .OrderBy(r => r.YardName)
                .ThenBy(r => r.BomId == "N/A" ? 1 : 0)
                .ThenBy(r => r.BomId, NaturalComparerInstance)
                .ThenBy(r => r.Description)
                .ToList();
        }

        return key switch
        {
            "yard" => (desc ? items.OrderByDescending(r => r.YardName) : items.OrderBy(r => r.YardName)).ThenBy(r => r.BomId, NaturalComparerInstance).ToList(),
            "bom" => (desc ? items.OrderByDescending(r => r.BomId, NaturalComparerInstance) : items.OrderBy(r => r.BomId, NaturalComparerInstance)).ThenBy(r => r.YardName).ToList(),
            "size" => (desc ? items.OrderByDescending(r => r.Dimensions, NaturalComparerInstance) : items.OrderBy(r => r.Dimensions, NaturalComparerInstance)).ThenBy(r => r.BomId, NaturalComparerInstance).ToList(),
            "description" => (desc ? items.OrderByDescending(r => r.Description) : items.OrderBy(r => r.Description)).ThenBy(r => r.YardName).ToList(),
            "available" => (desc ? items.OrderByDescending(r => r.AvailableOnHand) : items.OrderBy(r => r.AvailableOnHand)).ThenBy(r => r.BomId, NaturalComparerInstance).ToList(),
            "staged" => (desc ? items.OrderByDescending(r => r.StagedQty) : items.OrderBy(r => r.StagedQty)).ThenBy(r => r.BomId, NaturalComparerInstance).ToList(),
            "received" => (desc ? items.OrderByDescending(r => r.TotalReceived) : items.OrderBy(r => r.TotalReceived)).ThenBy(r => r.BomId, NaturalComparerInstance).ToList(),
            "heats" => (desc ? items.OrderByDescending(r => r.ActiveHeatNumbers.Count) : items.OrderBy(r => r.ActiveHeatNumbers.Count)).ThenBy(r => r.ActiveHeatNumbers.FirstOrDefault() ?? "", NaturalComparerInstance).ToList(),
            "locations" => (desc ? items.OrderByDescending(r => r.ActiveLocations.FirstOrDefault() ?? "", NaturalComparerInstance) : items.OrderBy(r => r.ActiveLocations.FirstOrDefault() ?? "", NaturalComparerInstance)).ThenBy(r => r.YardName).ToList(),
            _ => items
        };
    }

    private List<MaterialItem> SortLedgerItems(List<MaterialItem> items)
    {
        bool desc = string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var key = (SortBy ?? string.Empty).Trim().ToLowerInvariant();

        if (string.IsNullOrEmpty(key))
        {
            return items
                .OrderByDescending(m => m.ReceivedDate ?? DateTime.MinValue)
                .ThenByDescending(m => m.Id)
                .ToList();
        }

        return key switch
        {
            "date" => (desc ? items.OrderByDescending(m => m.ReceivedDate ?? DateTime.MinValue) : items.OrderBy(m => m.ReceivedDate ?? DateTime.MinValue)).ThenBy(m => m.Id).ToList(),
            "yard" => (desc ? items.OrderByDescending(m => m.YardName) : items.OrderBy(m => m.YardName)).ThenByDescending(m => m.ReceivedDate ?? DateTime.MinValue).ToList(),
            "type" => (desc ? items.OrderByDescending(m => m.TransactionType) : items.OrderBy(m => m.TransactionType)).ThenByDescending(m => m.ReceivedDate ?? DateTime.MinValue).ToList(),
            "kitting" => (desc ? items.OrderByDescending(m => m.KittingType ?? "").ThenByDescending(m => m.ControlNumber ?? "") : items.OrderBy(m => m.KittingType ?? "").ThenBy(m => m.ControlNumber ?? "")).ToList(),
            "form" => (desc ? items.OrderByDescending(m => m.FormNumber, NaturalComparerInstance) : items.OrderBy(m => m.FormNumber, NaturalComparerInstance)).ThenBy(m => m.Id).ToList(),
            "po" => (desc ? items.OrderByDescending(m => m.PoNumber, NaturalComparerInstance) : items.OrderBy(m => m.PoNumber, NaturalComparerInstance)).ThenBy(m => m.Id).ToList(),
            "bom" => (desc ? items.OrderByDescending(m => m.BomId, NaturalComparerInstance) : items.OrderBy(m => m.BomId, NaturalComparerInstance)).ThenBy(m => m.Id).ToList(),
            "description" => (desc ? items.OrderByDescending(m => m.Description) : items.OrderBy(m => m.Description)).ThenBy(m => m.Id).ToList(),
            "qty" => (desc ? items.OrderByDescending(m => m.QuantityReceived) : items.OrderBy(m => m.QuantityReceived)).ThenBy(m => m.Id).ToList(),
            "heat" => (desc ? items.OrderByDescending(m => m.HeatNumber, NaturalComparerInstance) : items.OrderBy(m => m.HeatNumber, NaturalComparerInstance)).ThenBy(m => m.Id).ToList(),
            "bin" => (desc ? items.OrderByDescending(m => m.BinLocation, NaturalComparerInstance) : items.OrderBy(m => m.BinLocation, NaturalComparerInstance)).ThenBy(m => m.Id).ToList(),
            "receiver" => (desc ? items.OrderByDescending(m => m.ReceivedBy) : items.OrderBy(m => m.ReceivedBy)).ThenBy(m => m.Id).ToList(),
            _ => items
        };
    }

    private List<MaterialItem> SortOutboundItems(List<MaterialItem> items)
    {
        bool desc = string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var key = (SortBy ?? string.Empty).Trim().ToLowerInvariant();

        if (string.IsNullOrEmpty(key))
        {
            return items
                .OrderBy(m => m.IsOutboundCleared)
                .ThenByDescending(m => m.ReceivedDate ?? DateTime.MinValue)
                .ThenByDescending(m => m.Id)
                .ToList();
        }

        return key switch
        {
            "status" => (desc ? items.OrderByDescending(m => m.IsOutboundCleared) : items.OrderBy(m => m.IsOutboundCleared)).ThenByDescending(m => m.ReceivedDate ?? DateTime.MinValue).ToList(),
            "route" => (desc ? items.OrderByDescending(m => m.OriginYard ?? m.YardName).ThenByDescending(m => m.DestinationYard ?? "") : items.OrderBy(m => m.OriginYard ?? m.YardName).ThenBy(m => m.DestinationYard ?? "")).ToList(),
            "bol" => (desc ? items.OrderByDescending(m => m.FormNumber, NaturalComparerInstance) : items.OrderBy(m => m.FormNumber, NaturalComparerInstance)).ToList(),
            "bom" => (desc ? items.OrderByDescending(m => m.BomId, NaturalComparerInstance) : items.OrderBy(m => m.BomId, NaturalComparerInstance)).ToList(),
            "description" => (desc ? items.OrderByDescending(m => m.Description) : items.OrderBy(m => m.Description)).ToList(),
            "bin" => (desc ? items.OrderByDescending(m => m.PreviousBinLocation ?? "", NaturalComparerInstance).ThenByDescending(m => m.BinLocation, NaturalComparerInstance) : items.OrderBy(m => m.PreviousBinLocation ?? "", NaturalComparerInstance).ThenBy(m => m.BinLocation, NaturalComparerInstance)).ToList(),
            "heat" => (desc ? items.OrderByDescending(m => m.HeatNumber, NaturalComparerInstance) : items.OrderBy(m => m.HeatNumber, NaturalComparerInstance)).ToList(),
            "qty" => (desc ? items.OrderByDescending(m => m.QuantityReceived) : items.OrderBy(m => m.QuantityReceived)).ToList(),
            "date" => (desc ? items.OrderByDescending(m => m.ReceivedDate ?? DateTime.MinValue) : items.OrderBy(m => m.ReceivedDate ?? DateTime.MinValue)).ToList(),
            _ => items
        };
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
                r.Dimensions.Contains(term, StringComparison.OrdinalIgnoreCase) ||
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
                m.InventoryId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.OrderId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.InspectionId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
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

        return query.ToList();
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
    /// Groups rolled-up rows by (YardName, NormalizedJobBase, BomId/Description) so identical bin names
    /// across yards (e.g. "1W Pad", "Walkway", "1A11") and identical BOM IDs across jobs never collide.
    /// </summary>
    public static string GetGroupKey(MaterialItem m)
    {
        string yard = NormalizeYardOrDefault(m.YardName).ToUpperInvariant();
        string jobBase = UserPersonaService.NormalizeJobBase(m.JobNumber);
        string jobPart = string.IsNullOrEmpty(jobBase) ? string.Empty : $"|{jobBase}";

        if (!string.IsNullOrWhiteSpace(m.BomId) && !m.BomId.Equals("N/A", StringComparison.OrdinalIgnoreCase))
        {
            return $"{yard}{jobPart}|BOM:{m.BomId.Trim().ToUpperInvariant()}";
        }

        var normalizedDesc = (m.Description ?? string.Empty).Trim().ToLowerInvariant();
        return $"{yard}{jobPart}|DESC:{normalizedDesc}";
    }

    public static InventoryRolledUpItem BuildRolledUpItem(string key, List<MaterialItem> items)
    {
        var first = items.FirstOrDefault() ?? new MaterialItem();
        string yardName = NormalizeYardOrDefault(items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.YardName))?.YardName ?? first.YardName);
        string bomId = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.BomId) && !i.BomId.Equals("N/A", StringComparison.OrdinalIgnoreCase))?.BomId ?? "N/A";
        string dims = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.Dimensions))?.Dimensions ?? first.Dimensions;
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
        decimal activeOutbound = items.Where(i => string.Equals(i.TransactionType, "Outbound", StringComparison.OrdinalIgnoreCase) && !i.IsOutboundCleared).Sum(GetEffectiveQuantity);
        decimal clearedOutbound = items.Where(i => string.Equals(i.TransactionType, "Outbound", StringComparison.OrdinalIgnoreCase) && i.IsOutboundCleared).Sum(GetEffectiveQuantity);
        decimal quarantine = items.Where(i => string.Equals(i.TransactionType, "Quarantine", StringComparison.OrdinalIgnoreCase)).Sum(GetEffectiveQuantity);

        decimal totalReceived = rec + transferIn;
        decimal totalIssuedShipped = kitted + transferOut + surplus + shipped + activeOutbound + clearedOutbound;
        decimal available = totalReceived - totalIssuedShipped - staged;

        var allHeats = items
            .SelectMany(i => ExtractHeatNumbers(i.HeatNumber))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(h => h, NaturalComparerInstance)
            .ToList();

        var physicalLocs = items
            .Where(i => !string.Equals(i.TransactionType, "Outbound", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(i.TransactionType, "Shipped", StringComparison.OrdinalIgnoreCase))
            .Select(i => i.BinLocation)
            .Where(b => !string.IsNullOrWhiteSpace(b) && !NonPhysicalLocations.Contains(b.Trim()))
            .Select(b => b.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(b => b, NaturalComparerInstance)
            .ToList();

        var allLocs = physicalLocs.Count > 0
            ? physicalLocs
            : items
                .Select(i => i.BinLocation)
                .Where(b => !string.IsNullOrWhiteSpace(b) && !NonPhysicalLocations.Contains(b.Trim()))
                .Select(b => b.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(b => b, NaturalComparerInstance)
                .ToList();

        var primaryItem = items.FirstOrDefault(i => IsAvailableSourceTransaction(i.TransactionType)) ?? first;
        string primaryJob = !string.IsNullOrWhiteSpace(primaryItem.JobNumber)
            ? primaryItem.JobNumber
            : (items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.JobNumber))?.JobNumber ?? string.Empty);

        bool isPressurized = items.Any(i => i.IsPressurized);
        bool isPressureOverridden = items.Any(i => i.IsPressureOverridden);
        bool isQaApproved = items.All(i => i.IsQaApproved);
        decimal pendingQaQty = items.Where(i => i.IsPressurized && !i.IsQaApproved).Sum(GetEffectiveQuantity);

        return new InventoryRolledUpItem
        {
            GroupKey = key,
            YardName = yardName,
            BomId = bomId,
            Dimensions = dims,
            Description = desc,
            Category = cat,
            Subcategory = subcat,
            Unit = unit,
            TotalReceived = totalReceived,
            TotalIssuedShipped = totalIssuedShipped,
            StagedQty = staged,
            OutboundQty = activeOutbound,
            QuarantinedQty = quarantine,
            AvailableOnHand = available,
            ActiveHeatNumbers = allHeats,
            ActiveLocations = allLocs,
            SourceMaterialItemIds = items.Select(i => i.Id).ToList(),
            PrimaryMaterialItemId = primaryItem.Id,
            PrimaryJobNumber = primaryJob,
            PrimaryPo = po,
            PrimaryForm = form,
            IsPressurized = isPressurized,
            IsPressureOverridden = isPressureOverridden,
            IsQaApproved = isQaApproved,
            PendingQaQty = pendingQaQty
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
        if (!CurrentPersona.IsYardOrDevAdmin)
        {
            return Forbid();
        }

        string targetTab = string.IsNullOrWhiteSpace(selectedTab) ? "ledger" : selectedTab;
        string targetYard = string.IsNullOrWhiteSpace(yardFilter) ? YardFilter : yardFilter;

        if (quantity <= 0)
        {
            SetTempData("WarningMessage", "Kitting quantity must be greater than zero.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        var sourceMat = await _context.Materials.FirstOrDefaultAsync(m => m.Id == sourceMaterialItemId);
        if (sourceMat == null)
        {
            SetTempData("WarningMessage", "Source material item could not be found.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        if (!_personaService.CanApproveDepartmentExit(sourceMat.YardName))
        {
            return Forbid();
        }

        if (!IsAvailableSourceTransaction(sourceMat.TransactionType))
        {
            SetTempData("WarningMessage", $"Cannot log kitting from a '{sourceMat.TransactionType}' row; select approved 'Rec' or 'Transfer In' inventory.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        if (sourceMat.IsPressurized && !sourceMat.IsQaApproved)
        {
            SetTempData("WarningMessage", $"Cannot kit {sourceMat.BomId}: Pressurized material requires QA MTR approval. (Admin can apply pressure override if pre-approved for site).");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        string effectiveYard = NormalizeYardOrDefault(sourceMat.YardName);
        decimal availableOnHand = await ComputeAvailableOnHandForGroupAsync(effectiveYard, GetGroupKey(sourceMat));
        if (quantity > availableOnHand)
        {
            SetTempData("WarningMessage", $"Cannot kit {quantity:N0} {sourceMat.Unit} of {sourceMat.BomId} in {effectiveYard}: only {availableOnHand:N0} available on hand.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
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
            "Assembly" => "Assembly",
            "Shiploose" => "Walkway",
            _ => "Fabrication"
        };

        var kittingEntry = new MaterialItem
        {
            OrderId = sourceMat.OrderId,
            InspectionId = sourceMat.InspectionId,
            ExpectedOrderId = sourceMat.ExpectedOrderId,
            ReceivingLogEntryId = sourceMat.ReceivingLogEntryId,
            InspectionLineItemId = sourceMat.InspectionLineItemId,
            SourceMaterialItemId = sourceMat.Id,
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
        return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
    }

    /// <summary>
    /// Amazon-Style Pick List Cart Workflow:
    /// Enforces yard floor authorization (CanPerformFloorOps) and strict single-job cart rules
    /// (while supporting rare cross-job/spool Custom Lines), then delegates to KittingSyncService.CreatePickListAsync
    /// so Pick Lists open live in /KittingLog and /Shipping without pre-staging stock before kitting.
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
        string? selectedTab = null,
        string? customLinesJson = null,
        string? destinationDepartment = null,
        string? priorities = null,
        string? controlNumber = null)
    {
        string targetTab = string.IsNullOrWhiteSpace(selectedTab) ? "rollup" : selectedTab;
        string targetYard = string.IsNullOrWhiteSpace(yardFilter) ? YardFilter : yardFilter;

        var parsedSelections = ParseSelectionDtos(selectedItemsJson, itemIds, quantities, locations);
        var inventorySelections = parsedSelections.Where(s => !s.IsCustomLine && s.ItemId > 0).ToList();
        var customLines = ParseCustomLineDtos(customLinesJson);

        foreach (var inlineCustom in parsedSelections.Where(s => s.IsCustomLine || s.ItemId <= 0))
        {
            if (!string.IsNullOrWhiteSpace(inlineCustom.Description) && inlineCustom.Quantity > 0)
            {
                customLines.Add(new CustomPickLineDto
                {
                    Description = inlineCustom.Description.Trim(),
                    Quantity = inlineCustom.Quantity,
                    Unit = string.IsNullOrWhiteSpace(inlineCustom.Unit) ? "EA" : inlineCustom.Unit.Trim(),
                    Category = string.IsNullOrWhiteSpace(inlineCustom.Category) ? "Custom / Spool" : inlineCustom.Category.Trim(),
                    Notes = inlineCustom.Notes
                });
            }
        }

        if (inventorySelections.Count == 0 && customLines.Count == 0)
        {
            SetTempData("WarningMessage", "Please add at least one inventory item or custom line to the Pick List Cart.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        var targetIds = inventorySelections.Select(s => s.ItemId).Distinct().ToList();
        var materials = targetIds.Count > 0
            ? await _context.Materials.Where(m => targetIds.Contains(m.Id)).ToListAsync()
            : new List<MaterialItem>();

        if (targetIds.Count > 0 && materials.Count == 0)
        {
            SetTempData("WarningMessage", "Selected items could not be found in the inventory database.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        if (materials.Any(m => !_personaService.CanPerformFloorOps(m.YardName)))
        {
            return Forbid();
        }

        var unapprovedPressurized = materials.FirstOrDefault(m => m.IsPressurized && !m.IsQaApproved);
        if (unapprovedPressurized != null)
        {
            SetTempData("WarningMessage", $"Cannot add '{unapprovedPressurized.BomId}' to Pick List: Pressurized material requires QA MTR approval before picking. (Admin can apply pressure override if pre-approved for site).");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        var distinctSourceYards = materials
            .Select(m => NormalizeYardOrDefault(m.YardName))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (distinctSourceYards.Count > 1)
        {
            SetTempData("WarningMessage", $"Cannot mix items from multiple yards ({string.Join(", ", distinctSourceYards)}) into a single Pick List.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        string originYard = distinctSourceYards.Count == 1
            ? distinctSourceYards[0]
            : (CurrentPersona.IsDevAdmin
                ? (UserPersonaService.NormalizeYardName(targetYard) ?? "Shep North")
                : (CurrentPersona.AssignedYard ?? "Shep North"));

        if (!_personaService.CanPerformFloorOps(originYard))
        {
            return Forbid();
        }

        var pickLines = new List<PickListLineInput>();
        foreach (var sel in inventorySelections)
        {
            var mat = materials.FirstOrDefault(m => m.Id == sel.ItemId);
            if (mat == null)
            {
                SetTempData("WarningMessage", $"Material item #{sel.ItemId} could not be found.");
                return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
            }

            if (sel.Quantity <= 0)
            {
                SetTempData("WarningMessage", $"Requested quantity for {mat.BomId} must be greater than zero.");
                return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
            }

            if (!IsAvailableSourceTransaction(mat.TransactionType))
            {
                SetTempData("WarningMessage", $"Cannot pick from a '{mat.TransactionType}' row ({mat.BomId}); select approved 'Rec' or 'Transfer In' inventory.");
                return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
            }

            pickLines.Add(new PickListLineInput
            {
                SourceMaterialItemId = mat.Id,
                BomId = mat.BomId,
                Description = mat.Description,
                Category = mat.Category,
                Quantity = sel.Quantity,
                Unit = string.IsNullOrWhiteSpace(mat.Unit) ? "EA" : mat.Unit,
                HeatNumber = mat.HeatNumber,
                SourceLocation = mat.BinLocation,
                JobNumber = mat.JobNumber,
                IsCustomLine = false,
                Notes = sel.Notes
            });
        }

        foreach (var custom in customLines.Where(c => !string.IsNullOrWhiteSpace(c.Description) && c.Quantity > 0))
        {
            pickLines.Add(new PickListLineInput
            {
                IsCustomLine = true,
                BomId = "CUSTOM",
                Description = custom.Description.Trim(),
                Category = string.IsNullOrWhiteSpace(custom.Category) ? "Custom / Spool" : custom.Category.Trim(),
                Quantity = custom.Quantity,
                Unit = string.IsNullOrWhiteSpace(custom.Unit) ? "EA" : custom.Unit.Trim(),
                SourceLocation = "Custom Entry",
                Notes = custom.Notes
            });
        }

        string? normalizedDestYard = UserPersonaService.NormalizeYardName(destinationYard);
        string effectiveDept = !string.IsNullOrWhiteSpace(destinationDepartment)
            ? destinationDepartment.Trim()
            : (normalizedDestYard != null ? "Driver / Inter-Yard" : "Driver / External Client");

        if (!string.Equals(effectiveDept, "Driver / Inter-Yard", StringComparison.OrdinalIgnoreCase))
        {
            normalizedDestYard = null;
        }
        else if (!string.IsNullOrWhiteSpace(normalizedDestYard) &&
                 string.Equals(normalizedDestYard, originYard, StringComparison.OrdinalIgnoreCase))
        {
            SetTempData("WarningMessage", "Origin Yard and Target Yard cannot be the same for an Inter-Yard transfer.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        string effectiveJobNumber = !string.IsNullOrWhiteSpace(jobNumber)
            ? jobNumber.Trim()
            : (materials.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m.JobNumber))?.JobNumber
               ?? _personaService.ActiveJob
               ?? "251078C");

        string effectiveType = !string.IsNullOrWhiteSpace(type)
            ? type.Trim()
            : (YardLocationsCatalog.IsDriverDestination(effectiveDept) ? "Shiploose" : "Department Issue");

        var request = new PickListCreateRequest
        {
            JobNumber = effectiveJobNumber,
            OriginYard = originYard,
            DestinationYard = normalizedDestYard,
            DestinationDepartment = effectiveDept,
            ShipTo = normalizedDestYard != null
                ? $"Alstar Group - {normalizedDestYard} Yard"
                : (shipTo ?? string.Empty).Trim(),
            Type = effectiveType,
            Priorities = priorities,
            ControlNumber = controlNumber,
            Notes = string.IsNullOrWhiteSpace(notes)
                ? $"Pick List created from Inventory Cart ({pickLines.Count} line(s))."
                : notes.Trim(),
            Lines = pickLines
        };

        var (success, errorMessage, createdBol, createdKitting) = await _kittingSyncService.CreatePickListAsync(request, _personaService);
        if (!success || createdBol == null || createdKitting == null)
        {
            SetTempData("WarningMessage", errorMessage ?? "Unable to create Pick List from Cart.");
            return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        if (!string.Equals(_context.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.OrdinalIgnoreCase))
        {
            var allBols = await _context.BillsOfLading.Include(b => b.LineItems).ToListAsync();
            BillOfLading.SavePersistedBols(allBols);
        }

        string destLabel = normalizedDestYard != null ? $"Inter-Yard ({originYard} -> {normalizedDestYard})" : effectiveDept;
        SetTempData("SuccessMessage", $"Pick List {createdBol.BolNumber} for Job {createdBol.JobNumber} ({destLabel}, {pickLines.Count} line(s)) sent live to Kitting Log & Shipping.");
        return RedirectToPage("/KittingLog", new { openId = createdKitting.Id, YardFilter = targetYard });
    }

    private static List<CustomPickLineDto> ParseCustomLineDtos(string? customLinesJson)
    {
        var list = new List<CustomPickLineDto>();
        if (string.IsNullOrWhiteSpace(customLinesJson)) return list;
        try
        {
            var parsed = JsonSerializer.Deserialize<List<CustomPickLineDto>>(customLinesJson, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
            if (parsed != null)
            {
                list.AddRange(parsed);
            }
        }
        catch (JsonException) { }
        return list;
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

    public async Task<IActionResult> OnPostTogglePressureOverrideAsync(
        int materialId,
        bool isPressurized,
        string? reason,
        string? yardFilter = null,
        string? selectedTab = null)
    {
        var mat = await _context.Materials.FindAsync(materialId);
        if (mat == null) return NotFound();

        if (!_personaService.CanOverridePressure(mat.YardName))
        {
            return Forbid();
        }

        mat.IsPressurized = isPressurized;
        mat.IsPressureOverridden = true;
        mat.PressureOverrideBy = CurrentPersona.DisplayName;
        mat.PressureOverrideReason = !string.IsNullOrWhiteSpace(reason) ? reason.Trim() : "Admin pressure override";

        if (!isPressurized)
        {
            mat.IsQaApproved = true;
            if (mat.Status == "Received - Pending QA")
            {
                mat.Status = "Received";
            }
        }

        await _context.SaveChangesAsync();

        string targetTab = string.IsNullOrWhiteSpace(selectedTab) ? "ledger" : selectedTab;
        string targetYard = string.IsNullOrWhiteSpace(yardFilter) ? YardFilter : yardFilter;

        SetTempData("SuccessMessage", $"Pressure status for {mat.BomId} ({mat.Description}) updated to {(isPressurized ? "Pressurized" : "Non-Pressurized")}.");
        return RedirectToPage(new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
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
