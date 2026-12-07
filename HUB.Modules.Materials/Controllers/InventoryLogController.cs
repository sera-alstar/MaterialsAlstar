using System.Text.Json;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;
using MaterialsAlstar.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MaterialsAlstar.Controllers;

[Route("InventoryLog")]
[Route("Materials/InventoryLog")]
public class InventoryLogController : Controller
{
    private readonly AppDbContext _context;
    private readonly IUserPersonaService _personaService;
    private readonly KittingSyncService _kittingSyncService;

    public InventoryLogController(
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

    [HttpGet("")]
    [HttpGet("Index")]
    public async Task<IActionResult> Index(
        string YardFilter = "all",
        string? SearchTerm = null,
        string SelectedTab = "rollup",
        string TypeFilter = "all",
        string CategoryFilter = "all",
        string PoFilter = "all",
        string FormFilter = "all",
        string BinFilter = "all",
        string HeatFilter = "all",
        string OutboundStatusFilter = "all",
        string? SortBy = null,
        string SortDir = "asc")
    {
        var vm = new InventoryLogViewModel(_personaService)
        {
            YardFilter = string.IsNullOrWhiteSpace(YardFilter) ? "all" : YardFilter,
            SearchTerm = SearchTerm,
            SelectedTab = string.IsNullOrWhiteSpace(SelectedTab) ? "rollup" : SelectedTab,
            TypeFilter = string.IsNullOrWhiteSpace(TypeFilter) ? "all" : TypeFilter,
            CategoryFilter = string.IsNullOrWhiteSpace(CategoryFilter) ? "all" : CategoryFilter,
            PoFilter = string.IsNullOrWhiteSpace(PoFilter) ? "all" : PoFilter,
            FormFilter = string.IsNullOrWhiteSpace(FormFilter) ? "all" : FormFilter,
            BinFilter = string.IsNullOrWhiteSpace(BinFilter) ? "all" : BinFilter,
            HeatFilter = string.IsNullOrWhiteSpace(HeatFilter) ? "all" : HeatFilter,
            OutboundStatusFilter = string.IsNullOrWhiteSpace(OutboundStatusFilter) ? "all" : OutboundStatusFilter,
            SortBy = SortBy,
            SortDir = string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "desc" : "asc"
        };

        await InventoryImportService.EnsureFullTransactionsLoadedAsync(_context);

        var allMaterials = await _context.Materials
            .AsNoTracking()
            .OrderByDescending(m => m.ReceivedDate ?? DateTime.MinValue)
            .ThenByDescending(m => m.Id)
            .ToListAsync();

        var scopedMaterials = allMaterials
            .Where(m => _personaService.CanAccessYard(m.YardName) &&
                        _personaService.MatchesClientJobScope(null, m.JobNumber))
            .ToList();

        if (IsDevAdmin && !string.IsNullOrWhiteSpace(vm.YardFilter) && !vm.YardFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            scopedMaterials = scopedMaterials
                .Where(m => string.Equals(NormalizeYardOrDefault(m.YardName), vm.YardFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        vm.TotalLedgerTransactionsCount = scopedMaterials.Count;
        PopulateFilterOptions(vm, scopedMaterials);

        var grouped = scopedMaterials
            .GroupBy(m => InventoryLogViewModel.GetGroupKey(m), StringComparer.OrdinalIgnoreCase)
            .Select(g => InventoryLogViewModel.BuildRolledUpItem(g.Key, g.ToList()))
            .ToList();

        vm.TotalActiveBomCount = grouped.Count;
        vm.TotalUniqueBomCount = grouped
            .Select(g => g.BomId != "N/A" ? g.BomId : g.Description)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        vm.TotalShipmentsCount = scopedMaterials
            .Select(m => (NormalizeYardOrDefault(m.YardName), !string.IsNullOrWhiteSpace(m.FormNumber) ? m.FormNumber.Trim() : m.ReceiverId.Trim()))
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Item2))
            .Distinct()
            .Count();

        vm.StagedLinesCount = scopedMaterials.Count(m => string.Equals(m.TransactionType, "Staged", StringComparison.OrdinalIgnoreCase));
        vm.QuarantinedLinesCount = scopedMaterials.Count(m => string.Equals(m.TransactionType, "Quarantine", StringComparison.OrdinalIgnoreCase));

        vm.TotalAvailableOnHand = grouped.Sum(g => g.AvailableOnHand);
        vm.TotalReceivedQty = grouped.Sum(g => g.TotalReceived);
        vm.TotalIssuedShippedQty = grouped.Sum(g => g.TotalIssuedShipped);
        vm.TotalStagedQty = grouped.Sum(g => g.StagedQty);
        vm.TotalQuarantinedQty = grouped.Sum(g => g.QuarantinedQty);

        vm.RolledUpItems = SortRollupItems(ApplyRollupFilters(grouped, vm), vm.SortBy, vm.SortDir);

        var filteredLedger = SortLedgerItems(ApplyLedgerFilters(scopedMaterials, vm), vm.SortBy, vm.SortDir);
        vm.LedgerTotalMatchedCount = filteredLedger.Count;
        vm.LedgerItems = filteredLedger.Take(1000).ToList();

        var outboundAccessible = allMaterials
            .Where(m => string.Equals(m.TransactionType, "Outbound", StringComparison.OrdinalIgnoreCase))
            .Where(m => (_personaService.CanAccessYard(m.OriginYard ?? m.YardName) ||
                         (!string.IsNullOrWhiteSpace(m.DestinationYard) && _personaService.CanAccessYard(m.DestinationYard))) &&
                        _personaService.MatchesClientJobScope(null, m.JobNumber))
            .ToList();

        if (IsDevAdmin && !string.IsNullOrWhiteSpace(vm.YardFilter) && !vm.YardFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            var yf = vm.YardFilter.Trim();
            outboundAccessible = outboundAccessible
                .Where(m => string.Equals(NormalizeYardOrDefault(m.OriginYard ?? m.YardName), yf, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(m.DestinationYard, yf, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        vm.ActiveOutboundCount = outboundAccessible.Count(m => !m.IsOutboundCleared);
        vm.ClearedOutboundCount = outboundAccessible.Count(m => m.IsOutboundCleared);
        vm.TotalOutboundInTransitQty = outboundAccessible.Where(m => !m.IsOutboundCleared).Sum(GetEffectiveQuantity);

        vm.OutboundItems = SortOutboundItems(ApplyOutboundFilters(outboundAccessible, vm), vm.SortBy, vm.SortDir);

        return View(vm);
    }

    private static List<InventoryLogViewModel.InventoryRolledUpItem> SortRollupItems(
        List<InventoryLogViewModel.InventoryRolledUpItem> items,
        string? sortBy,
        string sortDir)
    {
        bool desc = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var key = (sortBy ?? string.Empty).Trim().ToLowerInvariant();
        var cmp = InventoryLogViewModel.NaturalComparerInstance;

        if (string.IsNullOrEmpty(key))
        {
            return items
                .OrderBy(r => r.YardName)
                .ThenBy(r => r.BomId == "N/A" ? 1 : 0)
                .ThenBy(r => r.BomId, cmp)
                .ThenBy(r => r.Description)
                .ToList();
        }

        return key switch
        {
            "yard" => (desc ? items.OrderByDescending(r => r.YardName) : items.OrderBy(r => r.YardName)).ThenBy(r => r.BomId, cmp).ToList(),
            "bom" => (desc ? items.OrderByDescending(r => r.BomId, cmp) : items.OrderBy(r => r.BomId, cmp)).ThenBy(r => r.YardName).ToList(),
            "size" => (desc ? items.OrderByDescending(r => r.Dimensions, cmp) : items.OrderBy(r => r.Dimensions, cmp)).ThenBy(r => r.BomId, cmp).ToList(),
            "description" => (desc ? items.OrderByDescending(r => r.Description) : items.OrderBy(r => r.Description)).ThenBy(r => r.YardName).ToList(),
            "available" => (desc ? items.OrderByDescending(r => r.AvailableOnHand) : items.OrderBy(r => r.AvailableOnHand)).ThenBy(r => r.BomId, cmp).ToList(),
            "staged" => (desc ? items.OrderByDescending(r => r.StagedQty) : items.OrderBy(r => r.StagedQty)).ThenBy(r => r.BomId, cmp).ToList(),
            "received" => (desc ? items.OrderByDescending(r => r.TotalReceived) : items.OrderBy(r => r.TotalReceived)).ThenBy(r => r.BomId, cmp).ToList(),
            "heats" => (desc ? items.OrderByDescending(r => r.ActiveHeatNumbers.Count) : items.OrderBy(r => r.ActiveHeatNumbers.Count)).ThenBy(r => r.ActiveHeatNumbers.FirstOrDefault() ?? "", cmp).ToList(),
            "locations" => (desc ? items.OrderByDescending(r => r.ActiveLocations.FirstOrDefault() ?? "", cmp) : items.OrderBy(r => r.ActiveLocations.FirstOrDefault() ?? "", cmp)).ThenBy(r => r.YardName).ToList(),
            _ => items
        };
    }

    private static List<MaterialItem> SortLedgerItems(List<MaterialItem> items, string? sortBy, string sortDir)
    {
        bool desc = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var key = (sortBy ?? string.Empty).Trim().ToLowerInvariant();
        var cmp = InventoryLogViewModel.NaturalComparerInstance;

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
            "form" => (desc ? items.OrderByDescending(m => m.FormNumber, cmp) : items.OrderBy(m => m.FormNumber, cmp)).ThenBy(m => m.Id).ToList(),
            "po" => (desc ? items.OrderByDescending(m => m.PoNumber, cmp) : items.OrderBy(m => m.PoNumber, cmp)).ThenBy(m => m.Id).ToList(),
            "bom" => (desc ? items.OrderByDescending(m => m.BomId, cmp) : items.OrderBy(m => m.BomId, cmp)).ThenBy(m => m.Id).ToList(),
            "description" => (desc ? items.OrderByDescending(m => m.Description) : items.OrderBy(m => m.Description)).ThenBy(m => m.Id).ToList(),
            "qty" => (desc ? items.OrderByDescending(m => m.QuantityReceived) : items.OrderBy(m => m.QuantityReceived)).ThenBy(m => m.Id).ToList(),
            "heat" => (desc ? items.OrderByDescending(m => m.HeatNumber, cmp) : items.OrderBy(m => m.HeatNumber, cmp)).ThenBy(m => m.Id).ToList(),
            "bin" => (desc ? items.OrderByDescending(m => m.BinLocation, cmp) : items.OrderBy(m => m.BinLocation, cmp)).ThenBy(m => m.Id).ToList(),
            "receiver" => (desc ? items.OrderByDescending(m => m.ReceivedBy) : items.OrderBy(m => m.ReceivedBy)).ThenBy(m => m.Id).ToList(),
            _ => items
        };
    }

    private static List<MaterialItem> SortOutboundItems(List<MaterialItem> items, string? sortBy, string sortDir)
    {
        bool desc = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var key = (sortBy ?? string.Empty).Trim().ToLowerInvariant();
        var cmp = InventoryLogViewModel.NaturalComparerInstance;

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
            "bol" => (desc ? items.OrderByDescending(m => m.FormNumber, cmp) : items.OrderBy(m => m.FormNumber, cmp)).ToList(),
            "bom" => (desc ? items.OrderByDescending(m => m.BomId, cmp) : items.OrderBy(m => m.BomId, cmp)).ToList(),
            "description" => (desc ? items.OrderByDescending(m => m.Description) : items.OrderBy(m => m.Description)).ToList(),
            "bin" => (desc ? items.OrderByDescending(m => m.PreviousBinLocation ?? "", cmp).ThenByDescending(m => m.BinLocation, cmp) : items.OrderBy(m => m.PreviousBinLocation ?? "", cmp).ThenBy(m => m.BinLocation, cmp)).ToList(),
            "heat" => (desc ? items.OrderByDescending(m => m.HeatNumber, cmp) : items.OrderBy(m => m.HeatNumber, cmp)).ToList(),
            "qty" => (desc ? items.OrderByDescending(m => m.QuantityReceived) : items.OrderBy(m => m.QuantityReceived)).ToList(),
            "date" => (desc ? items.OrderByDescending(m => m.ReceivedDate ?? DateTime.MinValue) : items.OrderBy(m => m.ReceivedDate ?? DateTime.MinValue)).ToList(),
            _ => items
        };
    }

    private static void PopulateFilterOptions(InventoryLogViewModel vm, List<MaterialItem> materials)
    {
        var cmp = InventoryLogViewModel.NaturalComparerInstance;
        vm.TypeOptions = materials.Select(m => m.TransactionType).Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t).ToList();
        vm.CategoryOptions = materials.Select(m => m.Category).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c).ToList();
        vm.PoOptions = materials.Select(m => m.PoNumber).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p).ToList();
        vm.FormOptions = materials.Select(m => m.FormNumber).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f).ToList();
        vm.BinOptions = materials.Select(m => m.BinLocation).Where(b => !string.IsNullOrWhiteSpace(b)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(b => b, cmp).ToList();
        vm.HeatOptions = materials.SelectMany(m => InventoryLogViewModel.ExtractHeatNumbers(m.HeatNumber)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(h => h, cmp).Take(100).ToList();
    }

    private static List<InventoryLogViewModel.InventoryRolledUpItem> ApplyRollupFilters(
        List<InventoryLogViewModel.InventoryRolledUpItem> grouped,
        InventoryLogViewModel vm)
    {
        IEnumerable<InventoryLogViewModel.InventoryRolledUpItem> query = grouped;

        if (!string.IsNullOrWhiteSpace(vm.CategoryFilter) && vm.CategoryFilter != "all")
        {
            query = query.Where(r => string.Equals(r.Category, vm.CategoryFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(vm.BinFilter) && vm.BinFilter != "all")
        {
            query = query.Where(r => r.ActiveLocations.Contains(vm.BinFilter, StringComparer.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(vm.HeatFilter) && vm.HeatFilter != "all")
        {
            query = query.Where(r => r.ActiveHeatNumbers.Contains(vm.HeatFilter, StringComparer.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(vm.SearchTerm))
        {
            var term = vm.SearchTerm.Trim();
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

    private static List<MaterialItem> ApplyLedgerFilters(List<MaterialItem> materials, InventoryLogViewModel vm)
    {
        IEnumerable<MaterialItem> query = materials;

        if (!string.IsNullOrWhiteSpace(vm.TypeFilter) && vm.TypeFilter != "all")
            query = query.Where(m => string.Equals(m.TransactionType, vm.TypeFilter, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(vm.CategoryFilter) && vm.CategoryFilter != "all")
            query = query.Where(m => string.Equals(m.Category, vm.CategoryFilter, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(vm.PoFilter) && vm.PoFilter != "all")
            query = query.Where(m => string.Equals(m.PoNumber, vm.PoFilter, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(vm.FormFilter) && vm.FormFilter != "all")
            query = query.Where(m => string.Equals(m.FormNumber, vm.FormFilter, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(vm.BinFilter) && vm.BinFilter != "all")
            query = query.Where(m => string.Equals(m.BinLocation, vm.BinFilter, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(vm.HeatFilter) && vm.HeatFilter != "all")
            query = query.Where(m => m.HeatNumber.Contains(vm.HeatFilter, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(vm.SearchTerm))
        {
            var term = vm.SearchTerm.Trim();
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

    private static List<MaterialItem> ApplyOutboundFilters(List<MaterialItem> outbound, InventoryLogViewModel vm)
    {
        IEnumerable<MaterialItem> query = outbound;

        if (string.Equals(vm.OutboundStatusFilter, "active", StringComparison.OrdinalIgnoreCase))
            query = query.Where(m => !m.IsOutboundCleared);
        else if (string.Equals(vm.OutboundStatusFilter, "cleared", StringComparison.OrdinalIgnoreCase))
            query = query.Where(m => m.IsOutboundCleared);

        if (!string.IsNullOrWhiteSpace(vm.SearchTerm))
        {
            var term = vm.SearchTerm.Trim();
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

    private static string NormalizeYardOrDefault(string? yardName) =>
        string.IsNullOrWhiteSpace(yardName) ? "Shep North" : yardName.Trim();

    private static decimal GetEffectiveQuantity(MaterialItem item) =>
        item.QuantityReceived > 0 ? item.QuantityReceived : item.QuantityShipped;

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
                        string.Equals(InventoryLogViewModel.GetGroupKey(m), groupKey, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (groupItems.Count == 0) return 0m;
        return InventoryLogViewModel.BuildRolledUpItem(groupKey, groupItems).AvailableOnHand;
    }

    [HttpPost("LogKitting")]
    public async Task<IActionResult> LogKitting(
        int sourceMaterialItemId,
        decimal quantity,
        string kittingType,
        string? controlNumber,
        string? priority,
        string? kitter,
        string? heatNumber,
        string? notes,
        string? yardFilter = null,
        string? selectedTab = null,
        string? SortBy = null,
        string SortDir = "asc")
    {
        if (!CurrentPersona.IsYardOrDevAdmin)
        {
            return Forbid();
        }

        string targetTab = string.IsNullOrWhiteSpace(selectedTab) ? "ledger" : selectedTab;
        string targetYard = string.IsNullOrWhiteSpace(yardFilter) ? "all" : yardFilter;

        if (quantity <= 0)
        {
            SetTempData("WarningMessage", "Kitting quantity must be greater than zero.");
            return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        var sourceMat = await _context.Materials.FirstOrDefaultAsync(m => m.Id == sourceMaterialItemId);
        if (sourceMat == null)
        {
            SetTempData("WarningMessage", "Source material item could not be found.");
            return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        if (!_personaService.CanApproveDepartmentExit(sourceMat.YardName))
        {
            return Forbid();
        }

        if (!IsAvailableSourceTransaction(sourceMat.TransactionType))
        {
            SetTempData("WarningMessage", $"Cannot log kitting from a '{sourceMat.TransactionType}' row; select approved 'Rec' or 'Transfer In' inventory.");
            return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        if (sourceMat.IsPressurized && !sourceMat.IsQaApproved)
        {
            SetTempData("WarningMessage", $"Cannot kit {sourceMat.BomId}: Pressurized material requires QA MTR approval. (Admin can apply pressure override if pre-approved for site).");
            return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        string effectiveYard = NormalizeYardOrDefault(sourceMat.YardName);
        decimal availableOnHand = await ComputeAvailableOnHandForGroupAsync(effectiveYard, InventoryLogViewModel.GetGroupKey(sourceMat));
        if (quantity > availableOnHand)
        {
            SetTempData("WarningMessage", $"Cannot kit {quantity:N0} {sourceMat.Unit} of {sourceMat.BomId} in {effectiveYard}: only {availableOnHand:N0} available on hand.");
            return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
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
            JobNumber = string.IsNullOrWhiteSpace(sourceMat.JobNumber) ? "251078" : HUB.Core.Services.JobNumberNormalizer.NormalizeSixDigitJob(sourceMat.JobNumber),
            OrderSuffix = HUB.Core.Services.JobNumberNormalizer.ResolveYardOrderSuffix(effectiveYard),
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
        return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
    }

    [HttpPost("CreateBolFromSelection")]
    public async Task<IActionResult> CreateBolFromSelection(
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
        string? controlNumber = null,
        string? SortBy = null,
        string SortDir = "asc")
    {
        string targetTab = string.IsNullOrWhiteSpace(selectedTab) ? "rollup" : selectedTab;
        string targetYard = string.IsNullOrWhiteSpace(yardFilter) ? "all" : yardFilter;

        var parsedSelections = ParseSelectionDtos(selectedItemsJson, itemIds, quantities, locations);
        var inventorySelections = parsedSelections.Where(s => !s.IsCustomLine && s.ItemId > 0).ToList();
        var customLines = ParseCustomLineDtos(customLinesJson);

        foreach (var inlineCustom in parsedSelections.Where(s => s.IsCustomLine || s.ItemId <= 0))
        {
            if (!string.IsNullOrWhiteSpace(inlineCustom.Description) && inlineCustom.Quantity > 0)
            {
                customLines.Add(new InventoryLogViewModel.CustomPickLineDto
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
            return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        var targetIds = inventorySelections.Select(s => s.ItemId).Distinct().ToList();
        var materials = targetIds.Count > 0
            ? await _context.Materials.Where(m => targetIds.Contains(m.Id)).ToListAsync()
            : new List<MaterialItem>();

        if (targetIds.Count > 0 && materials.Count == 0)
        {
            SetTempData("WarningMessage", "Selected items could not be found in the inventory database.");
            return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        if (materials.Any(m => !_personaService.CanPerformFloorOps(m.YardName)))
        {
            return Forbid();
        }

        var unapprovedPressurized = materials.FirstOrDefault(m => m.IsPressurized && !m.IsQaApproved);
        if (unapprovedPressurized != null)
        {
            SetTempData("WarningMessage", $"Cannot add '{unapprovedPressurized.BomId}' to Pick List: Pressurized material requires QA MTR approval before picking. (Admin can apply pressure override if pre-approved for site).");
            return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        var distinctSourceYards = materials
            .Select(m => NormalizeYardOrDefault(m.YardName))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (distinctSourceYards.Count > 1)
        {
            SetTempData("WarningMessage", $"Cannot mix items from multiple yards ({string.Join(", ", distinctSourceYards)}) into a single Pick List.");
            return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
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
                return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
            }

            if (sel.Quantity <= 0)
            {
                SetTempData("WarningMessage", $"Requested quantity for {mat.BomId} must be greater than zero.");
                return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
            }

            if (!IsAvailableSourceTransaction(mat.TransactionType))
            {
                SetTempData("WarningMessage", $"Cannot pick from a '{mat.TransactionType}' row ({mat.BomId}); select approved 'Rec' or 'Transfer In' inventory.");
                return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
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
            return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        string rawEffectiveJob = !string.IsNullOrWhiteSpace(jobNumber)
            ? jobNumber.Trim()
            : (materials.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m.JobNumber))?.JobNumber
               ?? _personaService.ActiveJob
               ?? "251078");
        string effectiveJobNumber = HUB.Core.Services.JobNumberNormalizer.NormalizeSixDigitJob(rawEffectiveJob);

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
            return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
        }

        if (!string.Equals(_context.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.OrdinalIgnoreCase))
        {
            var allBols = await _context.BillsOfLading.Include(b => b.LineItems).ToListAsync();
            BillOfLading.SavePersistedBols(allBols);
        }

        string destLabel = normalizedDestYard != null ? $"Inter-Yard ({originYard} -> {normalizedDestYard})" : effectiveDept;
        SetTempData("SuccessMessage", $"Pick List {createdBol.BolNumber} for Job {createdBol.JobNumber} ({destLabel}, {pickLines.Count} line(s)) sent live to Kitting Log & Shipping.");
        return RedirectToAction("Index", "KittingLog", new { openId = createdKitting.Id, YardFilter = targetYard });
    }

    [HttpPost("TogglePressureOverride")]
    public async Task<IActionResult> TogglePressureOverride(
        int materialId,
        bool isPressurized,
        string? reason,
        string? yardFilter = null,
        string? selectedTab = null,
        string? SortBy = null,
        string SortDir = "asc")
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
        string targetYard = string.IsNullOrWhiteSpace(yardFilter) ? "all" : yardFilter;

        SetTempData("SuccessMessage", $"Pressure status for {mat.BomId} ({mat.Description}) updated to {(isPressurized ? "Pressurized" : "Non-Pressurized")}.");
        return RedirectToAction(nameof(Index), new { SelectedTab = targetTab, YardFilter = targetYard, SortBy, SortDir });
    }

    private static List<InventoryLogViewModel.CustomPickLineDto> ParseCustomLineDtos(string? customLinesJson)
    {
        var list = new List<InventoryLogViewModel.CustomPickLineDto>();
        if (string.IsNullOrWhiteSpace(customLinesJson)) return list;
        try
        {
            var parsed = JsonSerializer.Deserialize<List<InventoryLogViewModel.CustomPickLineDto>>(customLinesJson, new JsonSerializerOptions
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

    private static List<InventoryLogViewModel.BolItemSelectionDto> ParseSelectionDtos(
        string? selectedItemsJson,
        List<int>? itemIds,
        List<decimal>? quantities,
        List<string>? locations)
    {
        var selectionList = new List<InventoryLogViewModel.BolItemSelectionDto>();

        if (!string.IsNullOrWhiteSpace(selectedItemsJson))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<InventoryLogViewModel.BolItemSelectionDto>>(selectedItemsJson, new JsonSerializerOptions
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
                selectionList.Add(new InventoryLogViewModel.BolItemSelectionDto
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
}
