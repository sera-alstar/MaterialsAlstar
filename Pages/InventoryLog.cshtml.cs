using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Pages;

[IgnoreAntiforgeryToken]
public class InventoryLogModel : PageModel
{
    private readonly AppDbContext _context;

    public InventoryLogModel(AppDbContext context)
    {
        _context = context;
    }

    [BindProperty(SupportsGet = true)]
    public string? SearchTerm { get; set; }

    [BindProperty(SupportsGet = true)]
    public string SelectedTab { get; set; } = "rollup"; // "rollup" or "ledger"

    [BindProperty(SupportsGet = true)]
    public string TypeFilter { get; set; } = "all"; // "Rec", "Kitted // Issued", "Quarantine", "Surplus", "Transfer Out", "Transfer In", "Shipped"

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

    // Tab 1: Ledger Data
    public List<MaterialItem> LedgerItems { get; set; } = new();

    // Tab 2: Rolled-Up Net Quantity Data (Kitting Tool KT)
    public List<InventoryRolledUpItem> RolledUpItems { get; set; } = new();

    // KPI Metrics
    public int TotalLedgerTransactionsCount { get; set; }
    public int TotalActiveBomCount { get; set; }
    public decimal TotalAvailableOnHand { get; set; }
    public decimal TotalReceivedQty { get; set; }
    public decimal TotalIssuedShippedQty { get; set; }
    public decimal TotalQuarantinedQty { get; set; }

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
        public string BomId { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Subcategory { get; set; } = string.Empty;
        public string Unit { get; set; } = "EA";
        public decimal TotalReceived { get; set; }
        public decimal TotalIssuedShipped { get; set; }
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
        // Ensure full transactions from CNRL - Inventory - 251078.csv are seeded/upgraded
        await InventoryImportService.EnsureFullTransactionsLoadedAsync(_context);

        var allMaterials = await _context.Materials
            .AsNoTracking()
            .OrderByDescending(m => m.ReceivedDate ?? DateTime.MinValue)
            .ThenByDescending(m => m.Id)
            .ToListAsync();

        TotalLedgerTransactionsCount = allMaterials.Count;

        // Build filter options
        TypeOptions = allMaterials
            .Select(m => m.TransactionType)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t)
            .ToList();

        CategoryOptions = allMaterials
            .Select(m => m.Category)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c)
            .ToList();

        PoOptions = allMaterials
            .Select(m => m.PoNumber)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p)
            .ToList();

        FormOptions = allMaterials
            .Select(m => m.FormNumber)
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f)
            .ToList();

        BinOptions = allMaterials
            .Select(m => m.BinLocation)
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(b => b, NaturalComparerInstance)
            .ToList();

        HeatOptions = allMaterials
            .SelectMany(m => ExtractHeatNumbers(m.HeatNumber))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(h => h, NaturalComparerInstance)
            .Take(100)
            .ToList();

        // 1. Build Rolled-Up Net Quantity View (All items grouped first for overall KPIs and Tab 2)
        var grouped = allMaterials
            .GroupBy(m => GetGroupKey(m), StringComparer.OrdinalIgnoreCase)
            .Select(g => BuildRolledUpItem(g.Key, g.ToList()))
            .OrderBy(r => r.BomId == "N/A" ? 1 : 0)
            .ThenBy(r => r.BomId, NaturalComparerInstance)
            .ThenBy(r => r.Description)
            .ToList();

        TotalActiveBomCount = grouped.Count;
        TotalAvailableOnHand = grouped.Sum(g => g.AvailableOnHand);
        TotalReceivedQty = grouped.Sum(g => g.TotalReceived);
        TotalIssuedShippedQty = grouped.Sum(g => g.TotalIssuedShipped);
        TotalQuarantinedQty = grouped.Sum(g => g.QuarantinedQty);

        // Apply filters to Rolled-Up items
        IEnumerable<InventoryRolledUpItem> filteredRollup = grouped;
        if (!string.IsNullOrWhiteSpace(CategoryFilter) && CategoryFilter != "all")
        {
            filteredRollup = filteredRollup.Where(r => string.Equals(r.Category, CategoryFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(BinFilter) && BinFilter != "all")
        {
            filteredRollup = filteredRollup.Where(r => r.ActiveLocations.Contains(BinFilter, StringComparer.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(HeatFilter) && HeatFilter != "all")
        {
            filteredRollup = filteredRollup.Where(r => r.ActiveHeatNumbers.Contains(HeatFilter, StringComparer.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            var term = SearchTerm.Trim();
            filteredRollup = filteredRollup.Where(r =>
                r.BomId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.Description.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.Category.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.Subcategory.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.ActiveHeatNumbers.Any(h => h.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                r.ActiveLocations.Any(l => l.Contains(term, StringComparison.OrdinalIgnoreCase))
            );
        }

        RolledUpItems = filteredRollup.ToList();

        // 2. Build Itemized Ledger View
        IEnumerable<MaterialItem> filteredLedger = allMaterials;

        if (!string.IsNullOrWhiteSpace(TypeFilter) && TypeFilter != "all")
        {
            filteredLedger = filteredLedger.Where(m => string.Equals(m.TransactionType, TypeFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(CategoryFilter) && CategoryFilter != "all")
        {
            filteredLedger = filteredLedger.Where(m => string.Equals(m.Category, CategoryFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(PoFilter) && PoFilter != "all")
        {
            filteredLedger = filteredLedger.Where(m => string.Equals(m.PoNumber, PoFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(FormFilter) && FormFilter != "all")
        {
            filteredLedger = filteredLedger.Where(m => string.Equals(m.FormNumber, FormFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(BinFilter) && BinFilter != "all")
        {
            filteredLedger = filteredLedger.Where(m => string.Equals(m.BinLocation, BinFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(HeatFilter) && HeatFilter != "all")
        {
            filteredLedger = filteredLedger.Where(m => m.HeatNumber.Contains(HeatFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            var term = SearchTerm.Trim();
            filteredLedger = filteredLedger.Where(m =>
                m.Description.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.BomId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.PoNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.FormNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.HeatNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.SerialNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.BinLocation.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.ReceivedBy.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.Notes.Contains(term, StringComparison.OrdinalIgnoreCase)
            );
        }

        LedgerItems = filteredLedger.Take(1000).ToList();
    }

    public static string GetGroupKey(MaterialItem m)
    {
        if (!string.IsNullOrWhiteSpace(m.BomId) && !m.BomId.Equals("N/A", StringComparison.OrdinalIgnoreCase))
        {
            return "BOM:" + m.BomId.Trim().ToUpperInvariant();
        }

        var normalizedDesc = (m.Description ?? string.Empty).Trim().ToLowerInvariant();
        return "DESC:" + normalizedDesc;
    }

    public static InventoryRolledUpItem BuildRolledUpItem(string key, List<MaterialItem> items)
    {
        var first = items.FirstOrDefault() ?? new MaterialItem();
        string bomId = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.BomId) && !i.BomId.Equals("N/A", StringComparison.OrdinalIgnoreCase))?.BomId ?? "N/A";
        string desc = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.Description))?.Description ?? first.Description;
        string cat = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.Category))?.Category ?? first.Category;
        string subcat = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.Subcategory))?.Subcategory ?? first.Subcategory;
        string unit = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.Unit))?.Unit ?? "EA";
        string po = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.PoNumber))?.PoNumber ?? first.PoNumber;
        string form = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.FormNumber))?.FormNumber ?? first.FormNumber;

        // Calculate quantities
        decimal rec = items.Where(i => string.Equals(i.TransactionType, "Rec", StringComparison.OrdinalIgnoreCase)).Sum(i => i.QuantityReceived);
        decimal transferIn = items.Where(i => string.Equals(i.TransactionType, "Transfer In", StringComparison.OrdinalIgnoreCase)).Sum(i => i.QuantityReceived);

        decimal kitted = items.Where(i => string.Equals(i.TransactionType, "Kitted // Issued", StringComparison.OrdinalIgnoreCase)).Sum(i => i.QuantityReceived);
        decimal transferOut = items.Where(i => string.Equals(i.TransactionType, "Transfer Out", StringComparison.OrdinalIgnoreCase)).Sum(i => i.QuantityReceived);
        decimal surplus = items.Where(i => string.Equals(i.TransactionType, "Surplus", StringComparison.OrdinalIgnoreCase)).Sum(i => i.QuantityReceived);
        decimal shipped = items.Where(i => string.Equals(i.TransactionType, "Shipped", StringComparison.OrdinalIgnoreCase)).Sum(i => i.QuantityReceived);

        decimal quarantine = items.Where(i => string.Equals(i.TransactionType, "Quarantine", StringComparison.OrdinalIgnoreCase)).Sum(i => i.QuantityReceived);

        decimal totalReceived = rec + transferIn;
        decimal totalIssuedShipped = kitted + transferOut + surplus + shipped;
        decimal available = totalReceived - totalIssuedShipped;

        // Active Heat #s: Parse multi-line/comma/semicolon heat numbers
        var allHeats = items
            .SelectMany(i => ExtractHeatNumbers(i.HeatNumber))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(h => h, NaturalComparerInstance)
            .ToList();

        // Active physical locations: exclude non-physical markers (K+R, QUARANTINE, LEGACY)
        var allLocs = items
            .Select(i => i.BinLocation)
            .Where(b => !string.IsNullOrWhiteSpace(b) && !NonPhysicalLocations.Contains(b.Trim()))
            .Select(b => b.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(b => b, NaturalComparerInstance)
            .ToList();

        var primaryItem = items.FirstOrDefault(i => string.Equals(i.TransactionType, "Rec", StringComparison.OrdinalIgnoreCase)) ?? first;

        return new InventoryRolledUpItem
        {
            GroupKey = key,
            BomId = bomId,
            Description = desc,
            Category = cat,
            Subcategory = subcat,
            Unit = unit,
            TotalReceived = totalReceived,
            TotalIssuedShipped = totalIssuedShipped,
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
    /// Multi-Select Create Outgoing BOL Workflow:
    /// Accepts selected item IDs and quantities, assigns Pallet/Crate locations,
    /// generates next AO{yy}.BOL###, creates BillOfLading + BolLineItems,
    /// logs corresponding MaterialItem ledger rows (TransactionType = "Shipped", LinkedBolId = bol.Id)
    /// to deduct available inventory, and redirects to /Shipping.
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
        List<string>? locations)
    {
        var selectionList = new List<BolItemSelectionDto>();

        // 1. Try parsing JSON selection input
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
            catch { }
        }

        // 2. Fallback to standard form collections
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

        if (selectionList.Count == 0)
        {
            if (TempData != null)
            {
                TempData["WarningMessage"] = "Please select at least one inventory item to create a Bill of Lading.";
            }
            return RedirectToPage(new { SelectedTab = "rollup" });
        }

        // Fetch source items from DB
        var targetIds = selectionList.Select(s => s.ItemId).Distinct().ToList();
        var materials = await _context.Materials
            .Where(m => targetIds.Contains(m.Id))
            .ToListAsync();

        if (materials.Count == 0)
        {
            if (TempData != null)
            {
                TempData["WarningMessage"] = "Selected items could not be found in the inventory database.";
            }
            return RedirectToPage(new { SelectedTab = "rollup" });
        }

        var existingBolNumbers = await _context.BillsOfLading
            .Select(b => b.BolNumber)
            .ToListAsync();

        var now = DateTime.Now;
        var autoBolNumber = BillOfLading.GenerateNextBolNumber(existingBolNumbers, now);

        // Count distinct Pallets and Crates from assigned package locations
        var assignedLocations = selectionList.Select(s => s.Location).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        var (palletCount, crateCount) = CountPalletsAndCrates(assignedLocations);

        string effectiveJobNumber = string.IsNullOrWhiteSpace(jobNumber) ? "251078C" : jobNumber.Trim();
        string effectiveShipTo = string.IsNullOrWhiteSpace(shipTo) ? "Cenovus" : shipTo.Trim();
        string effectiveKitter = string.IsNullOrWhiteSpace(kitter) ? "Kris" : kitter.Trim();
        string effectiveType = string.Equals(type, "Assembly", StringComparison.OrdinalIgnoreCase) ? "Assembly" : "Shiploose";

        var newBol = new BillOfLading
        {
            BolNumber = autoBolNumber,
            JobNumber = effectiveJobNumber,
            ShipFrom = "Alstar Group - Calgary Fab Shop\n8700 Venture Ave\nCalgary, AB T3S 0A2",
            ShipTo = effectiveShipTo,
            Type = effectiveType,
            Kitter = effectiveKitter,
            PalletCount = palletCount,
            CrateCount = crateCount,
            DateCreated = now,
            Status = "Ready for Driver",
            InventoryDeducted = true,
            Notes = string.IsNullOrWhiteSpace(notes) ? $"Created from Inventory Log multi-selection ({materials.Count} items)." : notes.Trim()
        };

        _context.BillsOfLading.Add(newBol);
        await _context.SaveChangesAsync(); // Generates newBol.Id

        var bolLines = new List<BolLineItem>();
        var deductionMaterials = new List<MaterialItem>();

        foreach (var sel in selectionList)
        {
            var mat = materials.FirstOrDefault(m => m.Id == sel.ItemId);
            if (mat == null) continue;

            decimal shipQty = sel.Quantity > 0 ? sel.Quantity : 1;
            string pkgLoc = string.IsNullOrWhiteSpace(sel.Location) ? "Pallet 1" : sel.Location.Trim();

            // Create BolLineItem
            var line = new BolLineItem
            {
                BillOfLadingId = newBol.Id,
                BolNumber = newBol.BolNumber,
                BomId = mat.BomId,
                Description = mat.Description,
                Category = mat.Category,
                Quantity = shipQty,
                Unit = string.IsNullOrWhiteSpace(mat.Unit) ? "EA" : mat.Unit,
                HeatNumber = mat.HeatNumber,
                SerialOrTagNumber = mat.SerialNumber,
                SourceLocation = mat.BinLocation,
                KittedLocation = pkgLoc,
                Notes = sel.Notes ?? $"Outgoing line from Form {mat.FormNumber}",
                SourceMaterialItemId = mat.Id
            };
            bolLines.Add(line);

            // Create deduction MaterialItem ledger row
            var shippedItem = new MaterialItem
            {
                JobNumber = effectiveJobNumber,
                PoNumber = mat.PoNumber,
                ReceiverId = newBol.BolNumber,
                VendorName = mat.VendorName,
                Description = mat.Description,
                BomId = mat.BomId,
                QuantityShipped = shipQty,
                QuantityReceived = shipQty,
                Unit = string.IsNullOrWhiteSpace(mat.Unit) ? "EA" : mat.Unit,
                HeatNumber = mat.HeatNumber,
                SerialNumber = mat.SerialNumber,
                BinLocation = pkgLoc,
                ReceivedBy = effectiveKitter,
                ReceivedDate = now,
                Status = "Shipped",
                TransactionType = "Shipped",
                FormNumber = newBol.BolNumber,
                Category = mat.Category,
                Subcategory = mat.Subcategory,
                Dimensions = mat.Dimensions,
                LinkedBolId = newBol.Id,
                Notes = $"Deducted via Outgoing BOL {newBol.BolNumber} ({pkgLoc})"
            };
            deductionMaterials.Add(shippedItem);
        }

        _context.BolLineItems.AddRange(bolLines);
        _context.Materials.AddRange(deductionMaterials);
        await _context.SaveChangesAsync();

        // Also save to persisted BOL json store
        var allBols = await _context.BillsOfLading.Include(b => b.LineItems).ToListAsync();
        BillOfLading.SavePersistedBols(allBols);

        if (TempData != null)
        {
            TempData["SuccessMessage"] = $"Outgoing Bill of Lading {newBol.BolNumber} successfully created with {bolLines.Count} line items and deducted from shop inventory.";
        }
        return RedirectToPage("/Shipping");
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
