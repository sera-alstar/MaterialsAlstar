using System.Text.RegularExpressions;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.ViewModels;

public class InventoryLogViewModel
{
    private readonly IUserPersonaService _personaService;

    public InventoryLogViewModel(IUserPersonaService personaService)
    {
        _personaService = personaService;
    }

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => CurrentPersona.IsDevAdmin;
    public bool CanApproveCustodyExit => CurrentPersona.IsYardOrDevAdmin;
    public IReadOnlyList<string> YardOptions => _personaService.Yards;
    public string? ActiveClient => _personaService.ActiveClient;
    public string? ActiveJob => _personaService.ActiveJob;

    public string YardFilter { get; set; } = "all";
    public string? SearchTerm { get; set; }
    public string SelectedTab { get; set; } = "rollup";
    public string TypeFilter { get; set; } = "all";
    public string CategoryFilter { get; set; } = "all";
    public string PoFilter { get; set; } = "all";
    public string FormFilter { get; set; } = "all";
    public string BinFilter { get; set; } = "all";
    public string HeatFilter { get; set; } = "all";
    public string OutboundStatusFilter { get; set; } = "all";
    public string? SortBy { get; set; }
    public string SortDir { get; set; } = "asc";

    public List<InventoryRolledUpItem> RolledUpItems { get; set; } = new();
    public List<MaterialItem> LedgerItems { get; set; } = new();
    public int LedgerTotalMatchedCount { get; set; }
    public List<MaterialItem> OutboundItems { get; set; } = new();
    public int ActiveOutboundCount { get; set; }
    public int ClearedOutboundCount { get; set; }

    public int TotalUniqueBomCount { get; set; }
    public int TotalActiveBomCount { get; set; }
    public int TotalShipmentsCount { get; set; }
    public int StagedLinesCount { get; set; }
    public int QuarantinedLinesCount { get; set; }
    public int TotalLedgerTransactionsCount { get; set; }

    public decimal TotalAvailableOnHand { get; set; }
    public decimal TotalReceivedQty { get; set; }
    public decimal TotalIssuedShippedQty { get; set; }
    public decimal TotalStagedQty { get; set; }
    public decimal TotalQuarantinedQty { get; set; }
    public decimal TotalOutboundInTransitQty { get; set; }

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

    public static string GetGroupKey(MaterialItem m)
    {
        string yard = (string.IsNullOrWhiteSpace(m.YardName) ? "Shep North" : m.YardName.Trim()).ToUpperInvariant();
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
        static string NormalizeYardOrDefault(string? yardName) => string.IsNullOrWhiteSpace(yardName) ? "Shep North" : yardName.Trim();
        static decimal GetEffectiveQuantity(MaterialItem item) => item.QuantityReceived > 0 ? item.QuantityReceived : item.QuantityShipped;
        static bool IsAvailableSourceTransaction(string? transactionType)
        {
            var t = (transactionType ?? string.Empty).Trim();
            return string.Equals(t, "Rec", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(t, "Transfer In", StringComparison.OrdinalIgnoreCase);
        }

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
