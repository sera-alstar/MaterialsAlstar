using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;

namespace MaterialsAlstar.Services;

public class ShippingService
{
    private readonly AppDbContext _context;

    private static readonly HashSet<string> PositiveStockTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Rec", "Transfer In", "Received", ""
    };

    private static readonly HashSet<string> NegativeStockTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Kitted // Issued", "Transfer Out", "Surplus", "Shipped", "Staged", "Outbound"
    };

    public ShippingService(AppDbContext context)
    {
        _context = context;
    }

    private bool IsInMemoryProvider =>
        string.Equals(_context.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.OrdinalIgnoreCase);

    private void PersistBolsIfRelational(IEnumerable<BillOfLading> bols)
    {
        if (!IsInMemoryProvider)
        {
            BillOfLading.SavePersistedBols(bols);
        }
    }

    /// <summary>
    /// Validates that an optional signature payload is strictly a base64-encoded PNG data URL.
    /// Rejects HTML, SVG, script breakouts, or non-PNG URI schemes.
    /// </summary>
    public static bool IsValidPngDataUrl(string? dataUrl)
    {
        if (string.IsNullOrWhiteSpace(dataUrl)) return true;

        var trimmed = dataUrl.Trim();
        const string prefix = "data:image/png;base64,";
        if (!trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var base64Part = trimmed.Substring(prefix.Length);
        if (string.IsNullOrWhiteSpace(base64Part))
        {
            return false;
        }

        var buffer = new byte[(base64Part.Length * 3 + 3) / 4];
        return Convert.TryFromBase64String(base64Part, buffer, out _);
    }

    /// <summary>
    /// Normalizes raw priority input into distinct, ordered integer and range tokens (e.g. "1, 3, 5-8, 12").
    /// </summary>
    public static string NormalizePriorities(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        var tokens = raw.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
        var validTokens = new List<string>();

        foreach (var token in tokens)
        {
            var trimmed = token.Trim();
            if (Regex.IsMatch(trimmed, @"^\d+$"))
            {
                validTokens.Add(trimmed);
            }
            else
            {
                var rangeMatch = Regex.Match(trimmed, @"^(\d+)\s*-\s*(\d+)$");
                if (rangeMatch.Success)
                {
                    int start = int.Parse(rangeMatch.Groups[1].Value);
                    int end = int.Parse(rangeMatch.Groups[2].Value);
                    if (start > end)
                    {
                        (start, end) = (end, start);
                    }
                    validTokens.Add(start == end ? $"{start}" : $"{start}-{end}");
                }
                else if (!string.IsNullOrWhiteSpace(trimmed))
                {
                    validTokens.Add(trimmed);
                }
            }
        }

        var distinct = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in validTokens)
        {
            if (seen.Add(t))
            {
                distinct.Add(t);
            }
        }

        return string.Join(", ", distinct);
    }

    /// <summary>
    /// Classifies a location string into "Assembly Cart", "Pallet", "Crate", "Box", or "Other".
    /// Preserves legacy ClassifyLocation semantics ("Pallet", "Crate", "Other") for backward compatibility.
    /// </summary>
    public static string ClassifyLocation(string? location)
    {
        if (string.IsNullOrWhiteSpace(location)) return "Other";
        var trimmed = location.Trim();

        if (trimmed.IndexOf("crate", StringComparison.OrdinalIgnoreCase) >= 0 ||
            trimmed.IndexOf("box", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return "Crate";
        }

        if (trimmed.IndexOf("pallet", StringComparison.OrdinalIgnoreCase) >= 0 ||
            trimmed.IndexOf("skid", StringComparison.OrdinalIgnoreCase) >= 0 ||
            trimmed.IndexOf("cart", StringComparison.OrdinalIgnoreCase) >= 0 ||
            Regex.IsMatch(trimmed, @"^P\s*-?\s*\d+", RegexOptions.IgnoreCase))
        {
            return "Pallet";
        }

        return "Other";
    }

    public static (int AssemblyCartCount, int PalletCount, int CrateCount, int BoxCount) ComputeAllContainerCounts(
        IEnumerable<(string? ContainerType, string? KitLocation)> items)
    {
        var carts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pallets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var crates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var boxes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (containerType, kitLoc) in items)
        {
            var label = string.IsNullOrWhiteSpace(kitLoc) ? containerType : kitLoc;
            if (string.IsNullOrWhiteSpace(label)) continue;
            var trimmed = label.Trim();
            var ct = (containerType ?? string.Empty).Trim();

            if (ct.Equals("Assembly Cart", StringComparison.OrdinalIgnoreCase) ||
                trimmed.IndexOf("assembly cart", StringComparison.OrdinalIgnoreCase) >= 0 ||
                trimmed.IndexOf("cart", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                carts.Add(trimmed);
            }
            else if (ct.Equals("Box", StringComparison.OrdinalIgnoreCase) ||
                     trimmed.IndexOf("box", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                boxes.Add(trimmed);
            }
            else if (ct.Equals("Crate", StringComparison.OrdinalIgnoreCase) ||
                     trimmed.IndexOf("crate", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                crates.Add(trimmed);
            }
            else
            {
                pallets.Add(trimmed);
            }
        }

        return (carts.Count, pallets.Count, crates.Count, boxes.Count);
    }

    /// <summary>
    /// Auto-computes distinct PalletCount and CrateCount based on line item locations.
    /// </summary>
    public static (int PalletCount, int CrateCount) ComputePalletAndCrateCounts(IEnumerable<string?> locations)
    {
        var distinctPallets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var distinctCrates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var loc in locations)
        {
            if (string.IsNullOrWhiteSpace(loc)) continue;
            var trimmed = loc.Trim();
            var classification = ClassifyLocation(trimmed);

            if (classification == "Crate")
            {
                distinctCrates.Add(trimmed);
            }
            else
            {
                distinctPallets.Add(trimmed);
            }
        }

        return (distinctPallets.Count, distinctCrates.Count);
    }

    public static string GetMaterialGroupKey(string? bomId, string? description, string? jobNumber = null)
    {
        var bom = (bomId ?? string.Empty).Trim();
        string baseKey = (!string.IsNullOrEmpty(bom) && !bom.Equals("N/A", StringComparison.OrdinalIgnoreCase))
            ? "BOM:" + bom.ToUpperInvariant()
            : "DESC:" + (description ?? string.Empty).Trim().ToUpperInvariant();

        if (!string.IsNullOrWhiteSpace(jobNumber))
        {
            string jobBase = UserPersonaService.NormalizeJobBase(jobNumber);
            if (!string.IsNullOrEmpty(jobBase))
            {
                return $"{jobBase}|{baseKey}";
            }
        }

        return baseKey;
    }

    /// <summary>
    /// Calculates available on-hand shop inventory for Shiploose selection scoped to a yard and optional job scope:
    /// Net On Hand = SUM(Rec) + SUM(Transfer In) - SUM(Kitted // Issued) - SUM(Transfer Out) - SUM(Surplus) - SUM(Shipped) - SUM(Staged) - SUM(Outbound)
    /// </summary>
    public async Task<List<AvailableStockItem>> GetAvailableShiplooseStockAsync(
        string? searchTerm = null,
        string? originYard = null,
        Func<string?, bool>? matchesJobScope = null)
    {
        var allMaterials = await _context.Materials.AsNoTracking().ToListAsync();

        var filteredMaterials = allMaterials
            .Where(m => !string.Equals(m.TransactionType, "Quarantine", StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(originYard) &&
            !string.Equals(originYard, "all", StringComparison.OrdinalIgnoreCase))
        {
            var targetYard = UserPersonaService.NormalizeYardName(originYard) ?? originYard.Trim();
            filteredMaterials = filteredMaterials.Where(m =>
                string.Equals(
                    string.IsNullOrWhiteSpace(m.YardName) ? "Shep North" : m.YardName.Trim(),
                    targetYard,
                    StringComparison.OrdinalIgnoreCase));
        }

        if (matchesJobScope != null)
        {
            filteredMaterials = filteredMaterials.Where(m => matchesJobScope(m.JobNumber));
        }

        // Group by (YardName, JobBase, BomId/Description) so bins/BOMs across yards or client jobs never collide
        var groups = filteredMaterials.GroupBy(m =>
        {
            var yard = string.IsNullOrWhiteSpace(m.YardName) ? "Shep North" : m.YardName.Trim();
            var keyPart = GetMaterialGroupKey(m.BomId, m.Description, m.JobNumber);
            return $"{yard.ToUpperInvariant()}|{keyPart}";
        });

        var results = new List<AvailableStockItem>();

        foreach (var group in groups)
        {
            decimal pos = group
                .Where(m => PositiveStockTypes.Contains((m.TransactionType ?? "").Trim()))
                .Sum(m => m.QuantityReceived);

            decimal neg = group
                .Where(m => NegativeStockTypes.Contains((m.TransactionType ?? "").Trim()))
                .Sum(m => m.QuantityShipped > 0 ? m.QuantityShipped : m.QuantityReceived);

            decimal available = pos - neg;
            if (available <= 0) continue;

            var first = group.First();
            var yardName = string.IsNullOrWhiteSpace(first.YardName) ? "Shep North" : first.YardName.Trim();

            var distinctHeats = group
                .Select(m => m.HeatNumber)
                .Where(h => !string.IsNullOrWhiteSpace(h))
                .Distinct()
                .ToList();

            var distinctBins = group
                .Where(m => PositiveStockTypes.Contains((m.TransactionType ?? "").Trim()))
                .Select(m => m.BinLocation)
                .Where(b => !string.IsNullOrWhiteSpace(b))
                .Distinct()
                .ToList();

            if (distinctBins.Count == 0 && !string.IsNullOrWhiteSpace(first.BinLocation))
            {
                distinctBins.Add(first.BinLocation);
            }

            results.Add(new AvailableStockItem
            {
                SourceMaterialItemId = first.Id,
                YardName = yardName,
                JobNumber = first.JobNumber ?? string.Empty,
                BomId = first.BomId ?? string.Empty,
                Description = first.Description ?? string.Empty,
                Category = first.Category ?? string.Empty,
                Unit = string.IsNullOrWhiteSpace(first.Unit) ? "EA" : first.Unit,
                HeatNumber = string.Join(", ", distinctHeats),
                BinLocation = string.Join(", ", distinctBins),
                AvailableOnHand = available
            });
        }

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var term = searchTerm.Trim();
            results = results.Where(r =>
                r.BomId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.Description.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.JobNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.HeatNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.BinLocation.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.YardName.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        return results
            .OrderBy(r => r.YardName)
            .ThenBy(r => r.JobNumber)
            .ThenByDescending(r => r.AvailableOnHand)
            .ToList();
    }

    /// <summary>
    /// Validates requested line item quantities against AvailableOnHand at the specified OriginYard and JobNumber.
    /// Excludes any existing Staged rows belonging to excludeStagedBolId (for updates/re-staging).
    /// </summary>
    public async Task<(bool IsValid, string? ErrorMessage)> ValidateStockForLineItemsAsync(
        string? originYard,
        IEnumerable<BolLineItem> lineItems,
        int? excludeStagedBolId = null,
        string? bolJobNumber = null)
    {
        var itemsList = lineItems
            .Where(l => l.Quantity > 0 && !l.IsCustomLine && !l.WasRemovedByAdmin)
            .ToList();
        if (itemsList.Count == 0)
        {
            return (true, null);
        }

        string effectiveYard = ResolveOriginYard(originYard);

        var yardMaterials = await _context.Materials
            .AsNoTracking()
            .Where(m => !string.Equals(m.TransactionType, "Quarantine", StringComparison.OrdinalIgnoreCase))
            .ToListAsync();

        var availableByGroup = yardMaterials
            .Where(m => string.Equals(
                string.IsNullOrWhiteSpace(m.YardName) ? "Shep North" : m.YardName.Trim(),
                effectiveYard,
                StringComparison.OrdinalIgnoreCase))
            .Where(m => !(excludeStagedBolId.HasValue &&
                          m.LinkedBolId == excludeStagedBolId.Value &&
                          string.Equals(m.TransactionType, "Staged", StringComparison.OrdinalIgnoreCase)))
            .GroupBy(m => GetMaterialGroupKey(m.BomId, m.Description, m.JobNumber))
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    decimal pos = g.Where(m => PositiveStockTypes.Contains((m.TransactionType ?? "").Trim()))
                                   .Sum(m => m.QuantityReceived);
                    decimal neg = g.Where(m => NegativeStockTypes.Contains((m.TransactionType ?? "").Trim()))
                                   .Sum(m => m.QuantityShipped > 0 ? m.QuantityShipped : m.QuantityReceived);
                    return pos - neg;
                });

        var requestedByGroup = itemsList
            .GroupBy(li => GetMaterialGroupKey(li.BomId, li.Description, bolJobNumber));

        foreach (var reqGroup in requestedByGroup)
        {
            decimal requestedQty = reqGroup.Sum(x => x.Quantity);
            decimal available = availableByGroup.TryGetValue(reqGroup.Key, out var qty) ? qty : 0m;

            if (requestedQty > available)
            {
                var sample = reqGroup.First();
                string label = !string.IsNullOrWhiteSpace(sample.BomId) ? sample.BomId : sample.Description;
                string jobSuffix = !string.IsNullOrWhiteSpace(bolJobNumber) ? $" (Job {bolJobNumber})" : string.Empty;
                return (false, $"Insufficient stock in {effectiveYard}{jobSuffix} for '{label}': requested {requestedQty}, available {Math.Max(0m, available)}.");
            }
        }

        return (true, null);
    }

    /// <summary>
    /// Reads assembly items from Data/Imports/251078 MMT - Item Report - ASSM.csv (or FAB.csv)
    /// </summary>
    public static Task<List<AssemblySpoolItem>> LoadAssemblyItemsAsync(
        string? priorityFilter = null,
        string? kittingOrderFilter = null,
        string? searchTerm = null,
        int maxResults = 100)
    {
        var csvPath = ResolveAssmCsvPath();
        if (csvPath == null || !File.Exists(csvPath))
        {
            return Task.FromResult(new List<AssemblySpoolItem>());
        }

        var results = new List<AssemblySpoolItem>();

        using var fileStream = new FileStream(csvPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(fileStream, Encoding.UTF8);

        int priorityCol = -1;
        int itemNoCol = -1;
        int descCol = -1;
        int qtyCol = -1;
        int heatCol = -1;
        int bomIdCol = -1;
        int koCol = -1;
        int drawingCol = -1;
        int statusCol = -1;
        int categoryCol = -1;

        bool headerFound = false;

        foreach (var row in ReadCsvRows(reader))
        {
            if (!headerFound)
            {
                for (int i = 0; i < row.Count; i++)
                {
                    var colName = row[i].Trim();
                    if (colName.Equals("Category", StringComparison.OrdinalIgnoreCase)) categoryCol = i;
                    else if (colName.Equals("PRIORITY", StringComparison.OrdinalIgnoreCase)) priorityCol = i;
                    else if (colName.Equals("Item No.", StringComparison.OrdinalIgnoreCase)) itemNoCol = i;
                    else if (colName.Equals("Description", StringComparison.OrdinalIgnoreCase)) descCol = i;
                    else if (colName.Equals("Qty_mm", StringComparison.OrdinalIgnoreCase)) qtyCol = i;
                    else if (colName.Equals("Heat No.", StringComparison.OrdinalIgnoreCase)) heatCol = i;
                    else if (colName.Equals("BOM ID", StringComparison.OrdinalIgnoreCase)) bomIdCol = i;
                    else if (colName.Equals("Kitting Order #", StringComparison.OrdinalIgnoreCase)) koCol = i;
                    else if (colName.Equals("Drawing #", StringComparison.OrdinalIgnoreCase)) drawingCol = i;
                    else if (colName.Equals("FAB SPOOL STATUS", StringComparison.OrdinalIgnoreCase)) statusCol = i;
                }

                if (priorityCol >= 0 && descCol >= 0)
                {
                    headerFound = true;
                }
                continue;
            }

            if (row.Count <= Math.Max(priorityCol, descCol)) continue;

            string priority = priorityCol >= 0 && priorityCol < row.Count ? row[priorityCol].Trim() : "";
            string itemNo = itemNoCol >= 0 && itemNoCol < row.Count ? row[itemNoCol].Trim() : "";
            string desc = descCol >= 0 && descCol < row.Count ? row[descCol].Trim() : "";
            string heat = heatCol >= 0 && heatCol < row.Count ? row[heatCol].Trim() : "";
            string bomId = bomIdCol >= 0 && bomIdCol < row.Count ? row[bomIdCol].Trim() : "";
            string ko = koCol >= 0 && koCol < row.Count ? row[koCol].Trim() : "";
            string drawing = drawingCol >= 0 && drawingCol < row.Count ? row[drawingCol].Trim() : "";
            string status = statusCol >= 0 && statusCol < row.Count ? row[statusCol].Trim() : "";
            string category = categoryCol >= 0 && categoryCol < row.Count ? row[categoryCol].Trim() : "Assembly";

            if (string.IsNullOrWhiteSpace(desc) || desc.Equals("Description", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            decimal qty = 1;
            if (qtyCol >= 0 && qtyCol < row.Count && decimal.TryParse(row[qtyCol].Trim(), out decimal parsedQty))
            {
                qty = parsedQty;
            }

            if (!string.IsNullOrWhiteSpace(priorityFilter) && !priority.Equals(priorityFilter.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(kittingOrderFilter) && !ko.Contains(kittingOrderFilter.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(searchTerm))
            {
                var term = searchTerm.Trim();
                if (!desc.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                    !bomId.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                    !drawing.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                    !ko.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                    !itemNo.Contains(term, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            results.Add(new AssemblySpoolItem
            {
                Priority = priority,
                ItemNumber = itemNo,
                Description = desc,
                BomId = bomId,
                Quantity = qty,
                Unit = "EA",
                HeatNumber = heat,
                KittingOrder = ko,
                DrawingNumber = drawing,
                SpoolStatus = status,
                Category = category
            });

            if (results.Count >= maxResults)
            {
                break;
            }
        }

        return Task.FromResult(results);
    }

    public async Task<bool> StageBolInventoryAsync(BillOfLading bol, string stagingLocation = "Walkway")
    {
        var (success, _) = await TryStageBolInventoryAsync(bol, stagingLocation);
        return success;
    }

    /// <summary>
    /// Stages shop stock into a staging location (e.g. "Walkway") when a Ready for Driver BOL is staged.
    /// Rejects over-staging against AvailableOnHand and NEVER creates an ExpectedOrder before driver signature.
    /// </summary>
    public async Task<(bool Success, string? ErrorMessage)> TryStageBolInventoryAsync(BillOfLading bol, string stagingLocation = "Walkway")
    {
        if (bol == null || bol.InventoryStaged || bol.InventoryDeducted)
        {
            return (false, null);
        }

        if (string.Equals(bol.Status, "Draft", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(bol.Status, "Pick List", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "Pick List / Draft BOLs stage live as Kitters pack items in Kitting Log.");
        }

        bool alreadyHasLedgerRows = await _context.Materials.AnyAsync(m =>
            m.LinkedBolId == bol.Id &&
            (m.TransactionType == "Staged" || m.TransactionType == "Outbound" || m.TransactionType == "Shipped"));

        if (alreadyHasLedgerRows)
        {
            bol.InventoryStaged = true;
            await _context.SaveChangesAsync();
            return (false, null);
        }

        var lineItems = await ResolveLineItemsForBolAsync(bol);
        if (lineItems.Count == 0)
        {
            return (false, null);
        }

        string effectiveOriginYard = ResolveOriginYard(bol.OriginYard);
        var (isValid, errorMsg) = await ValidateStockForLineItemsAsync(effectiveOriginYard, lineItems, bol.Id, bol.JobNumber);
        if (!isValid)
        {
            return (false, errorMsg);
        }

        string effectiveStagingLoc = string.IsNullOrWhiteSpace(stagingLocation) ? "Walkway" : stagingLocation.Trim();

        foreach (var item in lineItems)
        {
            if (item.Quantity <= 0 || item.IsCustomLine || item.WasRemovedByAdmin) continue;

            var stagedItem = BuildLedgerRowFromLineItem(
                bol,
                item,
                effectiveOriginYard,
                transactionType: "Staged",
                status: "Staged for Shipping",
                binLocation: effectiveStagingLoc,
                previousBinLocation: string.IsNullOrWhiteSpace(item.SourceLocation) ? "Shop Stock" : item.SourceLocation.Trim(),
                notes: $"Staged for BOL {bol.BolNumber} ({item.KittedLocation})");

            _context.Materials.Add(stagedItem);
        }

        bol.OriginYard = effectiveOriginYard;
        bol.InventoryStaged = true;
        bol.InventoryDeducted = false;
        await _context.SaveChangesAsync();

        var allBols = await _context.BillsOfLading.Include(b => b.LineItems).ToListAsync();
        PersistBolsIfRelational(allBols);

        return (true, null);
    }

    /// <summary>
    /// Idempotently transitions staged stock or deducts shop inventory when a BOL is signed and dispatched:
    /// - Inter-Yard Transfer: transitions Staged -> Outbound (IsOutboundCleared = false) and creates 1 ExpectedOrder at DestinationYard.
    /// - External Client: transitions Staged -> Shipped permanently with NO ExpectedOrder created.
    /// </summary>
    public async Task<bool> DeductShopInventoryAsync(BillOfLading bol)
    {
        if (bol == null) return false;

        // Pick Lists and Draft BOLs cannot be handed to a Driver until kitting is submitted and Admin-approved
        if (string.Equals(bol.Status, "Draft", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(bol.Status, "Pick List", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (bol.KittingLogEntryId.HasValue &&
            !string.Equals(bol.PickListStatus, "Approved - Ready for Driver", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(bol.PickListStatus, "Dispatched to Driver", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string effectiveOriginYard = ResolveOriginYard(bol.OriginYard);
        bol.OriginYard = effectiveOriginYard;

        var linkedRows = await _context.Materials
            .Where(m => m.LinkedBolId == bol.Id)
            .ToListAsync();

        var stagedRows = linkedRows
            .Where(m => string.Equals(m.TransactionType, "Staged", StringComparison.OrdinalIgnoreCase))
            .ToList();

        bool hasDispatchedRows = linkedRows.Any(m =>
            string.Equals(m.TransactionType, "Outbound", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(m.TransactionType, "Shipped", StringComparison.OrdinalIgnoreCase));

        bool expectedOrderExists = !bol.IsInterYardTransfer ||
            await _context.ExpectedOrders.AnyAsync(o => o.SourceBolId == bol.Id);

        if (bol.InventoryDeducted && stagedRows.Count == 0 && (hasDispatchedRows || linkedRows.Count == 0) && expectedOrderExists)
        {
            return false;
        }

        bool changed = false;

        if (bol.IsInterYardTransfer)
        {
            string destYard = UserPersonaService.NormalizeYardName(bol.DestinationYard) ?? bol.DestinationYard!.Trim();
            bol.DestinationYard = destYard;

            if (stagedRows.Count > 0)
            {
                foreach (var row in stagedRows)
                {
                    row.TransactionType = "Outbound";
                    row.Status = "Outbound - In Transit";
                    row.YardName = effectiveOriginYard;
                    row.OriginYard = effectiveOriginYard;
                    row.DestinationYard = destYard;
                    row.IsOutboundCleared = false;
                    changed = true;
                }
            }
            else if (!hasDispatchedRows && !bol.InventoryDeducted)
            {
                var lineItems = await ResolveLineItemsForBolAsync(bol);
                foreach (var item in lineItems)
                {
                    if (item.Quantity <= 0 || item.IsCustomLine || item.WasRemovedByAdmin) continue;

                    var outboundRow = BuildLedgerRowFromLineItem(
                        bol,
                        item,
                        effectiveOriginYard,
                        transactionType: "Outbound",
                        status: "Outbound - In Transit",
                        binLocation: "Walkway",
                        previousBinLocation: string.IsNullOrWhiteSpace(item.SourceLocation) ? "Shop Stock" : item.SourceLocation.Trim(),
                        notes: $"Outbound inter-yard transfer via BOL {bol.BolNumber} to {destYard} ({item.KittedLocation})");
                    outboundRow.IsOutboundCleared = false;
                    _context.Materials.Add(outboundRow);
                    changed = true;
                }
            }

            if (!expectedOrderExists)
            {
                var incomingOrder = new ExpectedOrder
                {
                    SourceBolId = bol.Id,
                    OriginYard = effectiveOriginYard,
                    DestinationYard = destYard,
                    JobNumber = string.IsNullOrWhiteSpace(bol.JobNumber) ? "251078" : HUB.Core.Services.JobNumberNormalizer.NormalizeSixDigitJob(bol.JobNumber),
                    OrderSuffix = bol.OrderSuffix,
                    PoNumber = bol.BolNumber,
                    BolNumber = bol.BolNumber,
                    PackingSlipNumber = bol.BolNumber,
                    VendorName = $"Alstar Yard Transfer ({effectiveOriginYard})",
                    LoadType = bol.Type,
                    ShipmentNature = "Inter-Yard Transfer",
                    PalletCount = bol.PalletCount,
                    CrateCount = bol.CrateCount,
                    ExpectedDate = DateTime.Today,
                    YardStatus = "In Transit",
                    ReceivingStatus = "Not Received",
                    ClientName = UserPersonaService.InferClientForJob(bol.JobNumber) ?? "CNRL",
                    Notes = $"Inter-yard shipment signed by driver {bol.DriverName} on {bol.BolNumber} from {effectiveOriginYard}."
                };
                _context.ExpectedOrders.Add(incomingOrder);
                changed = true;
            }
        }
        else
        {
            if (stagedRows.Count > 0)
            {
                foreach (var row in stagedRows)
                {
                    row.TransactionType = "Shipped";
                    row.Status = "Shipped";
                    row.YardName = effectiveOriginYard;
                    row.OriginYard = effectiveOriginYard;
                    changed = true;
                }
            }
            else if (!hasDispatchedRows && !bol.InventoryDeducted)
            {
                var lineItems = await ResolveLineItemsForBolAsync(bol);
                foreach (var item in lineItems)
                {
                    if (item.Quantity <= 0 || item.IsCustomLine || item.WasRemovedByAdmin) continue;

                    var shippedRow = BuildLedgerRowFromLineItem(
                        bol,
                        item,
                        effectiveOriginYard,
                        transactionType: "Shipped",
                        status: "Shipped",
                        binLocation: string.IsNullOrWhiteSpace(item.KittedLocation) ? "SHIPPED" : item.KittedLocation.Trim(),
                        previousBinLocation: string.IsNullOrWhiteSpace(item.SourceLocation) ? "Shop Stock" : item.SourceLocation.Trim(),
                        notes: $"Shipped via BOL {bol.BolNumber} ({item.KittedLocation})");
                    _context.Materials.Add(shippedRow);
                    changed = true;
                }
            }
        }

        if (!bol.InventoryStaged || !bol.InventoryDeducted)
        {
            bol.InventoryStaged = true;
            bol.InventoryDeducted = true;
            changed = true;
        }

        if (!changed)
        {
            return false;
        }

        await _context.SaveChangesAsync();

        var allBols = await _context.BillsOfLading.Include(b => b.LineItems).ToListAsync();
        PersistBolsIfRelational(allBols);

        return true;
    }

    /// <summary>
    /// Processes digital driver signature, validates PNG data URL, updates status to "Signed & Dispatched",
    /// and triggers closed-loop handoff/deduction.
    /// </summary>
    public async Task<bool> SignAndDispatchAsync(
        int bolId,
        string? driverName,
        string? carrierName,
        string? truckNumber,
        string? shipperSignedBy,
        string? signatureDataUrl,
        string? receiverName = null)
    {
        if (!IsValidPngDataUrl(signatureDataUrl))
        {
            return false;
        }

        var bol = await _context.BillsOfLading
            .Include(b => b.LineItems)
            .FirstOrDefaultAsync(b => b.Id == bolId);

        if (bol == null) return false;

        // Pick Lists and Draft BOLs cannot be handed to a Driver until kitting is submitted and Admin-approved
        if (string.Equals(bol.Status, "Draft", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(bol.Status, "Pick List", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (bol.KittingLogEntryId.HasValue &&
            !string.Equals(bol.PickListStatus, "Approved - Ready for Driver", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(bol.PickListStatus, "Dispatched to Driver", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        bol.DriverName = string.IsNullOrWhiteSpace(driverName) ? "Driver" : driverName.Trim();
        bol.CarrierName = string.IsNullOrWhiteSpace(carrierName) ? "Alstar Transport" : carrierName.Trim();
        bol.TruckNumber = string.IsNullOrWhiteSpace(truckNumber) ? "Direct" : truckNumber.Trim();
        bol.ShipperSignedBy = string.IsNullOrWhiteSpace(shipperSignedBy) ? bol.Kitter : shipperSignedBy.Trim();
        bol.DriverSignatureDataUrl = string.IsNullOrWhiteSpace(signatureDataUrl) ? null : signatureDataUrl.Trim();
        bol.DriverSignedAt = DateTime.Now;
        if (!string.IsNullOrWhiteSpace(receiverName))
        {
            bol.ReceiverName = receiverName.Trim();
        }

        bol.Status = "Signed & Dispatched";
        bol.PickListStatus = "Dispatched to Driver";

        await DeductShopInventoryAsync(bol);

        // Keep linked Kitting Log entry & Custody Paper Trail synchronized on Driver handoff
        var kittingEntry = await _context.KittingLogs.FirstOrDefaultAsync(k => k.BillOfLadingId == bol.Id);
        if (kittingEntry != null)
        {
            var actor = new UserPersona
            {
                DisplayName = bol.ShipperSignedBy ?? "Materials Admin",
                RoleCategory = "Admin",
                AssignedYard = bol.OriginYard
            };
            var trail = KittingSyncService.ParsePaperTrail(kittingEntry.CustodyPaperTrailJson);
            trail.Add(new CustodyPaperTrailEvent
            {
                TimestampUtc = DateTime.UtcNow,
                ActorName = actor.DisplayName,
                ActorRole = $"Admin ({bol.OriginYard})",
                Action = "Signed & Dispatched to Driver",
                Details = $"Driver {bol.DriverName} ({bol.CarrierName} / Truck {bol.TruckNumber}) signed BOL {bol.BolNumber}."
            });
            string serialized = System.Text.Json.JsonSerializer.Serialize(trail);
            kittingEntry.Status = "Dispatched to Driver";
            kittingEntry.ApprovedByAdmin ??= actor.DisplayName;
            kittingEntry.ApprovedAt ??= DateTime.UtcNow;
            kittingEntry.CustodyTransferredTo = $"Driver: {bol.DriverName} ({bol.CarrierName})";
            kittingEntry.CustodyPaperTrailJson = serialized;
            bol.CustodyTransferredTo = kittingEntry.CustodyTransferredTo;
            bol.CustodyPaperTrailJson = serialized;
        }

        await _context.SaveChangesAsync();

        var allBols = await _context.BillsOfLading.Include(b => b.LineItems).ToListAsync();
        PersistBolsIfRelational(allBols);

        return true;
    }

    public async Task<bool> UpdateBolLineItemsAsync(BillOfLading bol, List<BolLineItem> lineItems, string stagingLocation = "Walkway")
    {
        var (success, _) = await TryUpdateBolLineItemsAsync(bol, lineItems, stagingLocation);
        return success;
    }

    /// <summary>
    /// Syncs line items for an unsigned Bill of Lading, validating stock availability, recalculating exact PalletCount/CrateCount,
    /// and updating Staged rows only when Status == "Ready for Driver" (never staging Draft BOLs).
    /// </summary>
    public async Task<(bool Success, string? ErrorMessage)> TryUpdateBolLineItemsAsync(
        BillOfLading bol,
        List<BolLineItem> lineItems,
        string stagingLocation = "Walkway")
    {
        if (bol == null) return (false, "BOL not found.");

        if (bol.InventoryDeducted || string.Equals(bol.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"BOL {bol.BolNumber} is already Signed & Dispatched and line items are locked.");
        }

        bool isReadyForDriver = string.Equals(bol.Status, "Ready for Driver", StringComparison.OrdinalIgnoreCase);

        if (isReadyForDriver && lineItems.Count > 0)
        {
            var (isValid, errorMsg) = await ValidateStockForLineItemsAsync(bol.OriginYard, lineItems, bol.Id, bol.JobNumber);
            if (!isValid)
            {
                return (false, errorMsg);
            }
        }

        var existing = await _context.BolLineItems
            .Where(l => l.BillOfLadingId == bol.Id || (l.BillOfLadingId == 0 && l.BolNumber == bol.BolNumber))
            .ToListAsync();

        if (existing.Count > 0)
        {
            _context.BolLineItems.RemoveRange(existing);
        }

        foreach (var item in lineItems)
        {
            item.Id = 0;
            item.BillOfLadingId = bol.Id;
            item.BolNumber = bol.BolNumber;
            _context.BolLineItems.Add(item);
        }

        bol.LineItems = lineItems;

        // Exact package count calculation (returns 0, 0 when all items are removed)
        if (lineItems.Count > 0)
        {
            var (pallets, crates) = ComputePalletAndCrateCounts(lineItems.Select(l => l.KittedLocation));
            bol.PalletCount = pallets;
            bol.CrateCount = crates;
        }
        else
        {
            bol.PalletCount = 0;
            bol.CrateCount = 0;
        }

        // Remove stale Staged rows first
        var oldStaged = await _context.Materials
            .Where(m => m.LinkedBolId == bol.Id && m.TransactionType == "Staged")
            .ToListAsync();
        if (oldStaged.Count > 0)
        {
            _context.Materials.RemoveRange(oldStaged);
        }
        bol.InventoryStaged = false;

        // Persist line items first so every BolLineItem receives its DB Id for SourceBolLineItemId
        await _context.SaveChangesAsync();

        if (isReadyForDriver && lineItems.Count > 0)
        {
            var (stagedOk, stageErr) = await TryStageBolInventoryAsync(bol, stagingLocation);
            if (!stagedOk && !string.IsNullOrWhiteSpace(stageErr))
            {
                return (false, stageErr);
            }
            return (true, null);
        }

        var allBols = await _context.BillsOfLading.Include(b => b.LineItems).ToListAsync();
        PersistBolsIfRelational(allBols);
        return (true, null);
    }

    private async Task<List<BolLineItem>> ResolveLineItemsForBolAsync(BillOfLading bol)
    {
        if (bol.LineItems != null && bol.LineItems.Count > 0)
        {
            return bol.LineItems;
        }

        return await _context.BolLineItems
            .Where(l => l.BillOfLadingId == bol.Id || (l.BillOfLadingId == 0 && l.BolNumber == bol.BolNumber))
            .ToListAsync();
    }

    private static string ResolveOriginYard(string? yardName)
    {
        if (string.IsNullOrWhiteSpace(yardName)) return "Shep North";
        return UserPersonaService.NormalizeYardName(yardName) ?? yardName.Trim();
    }

    private MaterialItem BuildLedgerRowFromLineItem(
        BillOfLading bol,
        BolLineItem item,
        string originYard,
        string transactionType,
        string status,
        string binLocation,
        string previousBinLocation,
        string notes,
        IList<string>? existingInventoryIds = null)
    {
        bool isIy = bol.IsInterYardTransfer;
        string job = string.IsNullOrWhiteSpace(bol.JobNumber) ? "251078" : HUB.Core.Services.JobNumberNormalizer.NormalizeSixDigitJob(bol.JobNumber);
        string purch = isIy ? "IY" : "AS";
        var invPool = existingInventoryIds ?? _context.Materials.Select(m => m.InventoryId).Where(id => !string.IsNullOrEmpty(id)).ToList();
        string invId = UniqueIdService.GenerateInventoryId(invPool, job, purch, originYard, isIy);
        existingInventoryIds?.Add(invId);
        var srcMat = item.SourceMaterialItemId.HasValue ? _context.Materials.Find(item.SourceMaterialItemId.Value) : null;

        return new MaterialItem
        {
            InventoryId = invId,
            OrderId = !string.IsNullOrWhiteSpace(item.OrderId) ? item.OrderId : (srcMat?.OrderId ?? string.Empty),
            InspectionId = srcMat?.InspectionId ?? string.Empty,
            ExpectedOrderId = srcMat?.ExpectedOrderId,
            ReceivingLogEntryId = srcMat?.ReceivingLogEntryId,
            InspectionLineItemId = srcMat?.InspectionLineItemId,
            SourceMaterialItemId = item.SourceMaterialItemId,
            PurchaserType = purch,
            JobNumber = job,
            PoNumber = $"BOL-{bol.BolNumber}",
            Description = item.Description,
            BomId = item.BomId,
            Category = string.IsNullOrWhiteSpace(item.Category) ? bol.Type : item.Category,
            QuantityReceived = item.Quantity,
            QuantityShipped = item.Quantity,
            Unit = string.IsNullOrWhiteSpace(item.Unit) ? "EA" : item.Unit,
            HeatNumber = item.HeatNumber,
            SerialNumber = item.SerialOrTagNumber,
            YardName = originYard,
            OriginYard = originYard,
            DestinationYard = bol.DestinationYard,
            BinLocation = binLocation,
            PreviousBinLocation = previousBinLocation,
            ReceivedBy = string.IsNullOrWhiteSpace(bol.Kitter) ? "Shipping" : bol.Kitter,
            ReceivedDate = DateTime.Now,
            Status = status,
            TransactionType = transactionType,
            FormNumber = bol.BolNumber,
            LinkedBolId = bol.Id,
            SourceBolLineItemId = item.Id > 0 ? item.Id : null,
            KittingType = bol.Type,
            ControlNumber = bol.ControlNumber,
            Priority = bol.Priorities,
            Notes = notes
        };
    }

    private static string? ResolveAssmCsvPath()
    {
        var candidates = new[]
        {
            Path.Combine(Directory.GetCurrentDirectory(), "Data", "Imports", "251078 MMT - Item Report - ASSM.csv"),
            Path.Combine(AppContext.BaseDirectory, "Data", "Imports", "251078 MMT - Item Report - ASSM.csv"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Data", "Imports", "251078 MMT - Item Report - ASSM.csv"),
            Path.Combine(Directory.GetCurrentDirectory(), "Data", "Imports", "251078 MMT - Item Report - FAB.csv"),
            Path.Combine(AppContext.BaseDirectory, "Data", "Imports", "251078 MMT - Item Report - FAB.csv")
        };

        foreach (var c in candidates)
        {
            if (File.Exists(c)) return Path.GetFullPath(c);
        }
        return null;
    }

    private static IEnumerable<List<string>> ReadCsvRows(TextReader reader)
    {
        var row = new List<string>();
        var cell = new StringBuilder();
        bool inQuotes = false;
        int ch;

        while ((ch = reader.Read()) != -1)
        {
            char c = (char)ch;
            if (c == '\"')
            {
                if (inQuotes && reader.Peek() == '\"')
                {
                    reader.Read();
                    cell.Append('\"');
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == ',' && !inQuotes)
            {
                row.Add(cell.ToString());
                cell.Clear();
            }
            else if ((c == '\r' || c == '\n') && !inQuotes)
            {
                if (c == '\r' && reader.Peek() == '\n')
                {
                    reader.Read();
                }
                row.Add(cell.ToString());
                cell.Clear();
                if (row.Count > 1 || (row.Count == 1 && !string.IsNullOrWhiteSpace(row[0])))
                {
                    yield return row;
                }
                row = new List<string>();
            }
            else
            {
                cell.Append(c);
            }
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            yield return row;
        }
    }
}

public class AvailableStockItem
{
    public int? SourceMaterialItemId { get; set; }
    public string YardName { get; set; } = "Shep North";
    public string JobNumber { get; set; } = string.Empty;
    public string BomId { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Unit { get; set; } = "EA";
    public string HeatNumber { get; set; } = string.Empty;
    public string BinLocation { get; set; } = string.Empty;
    public decimal AvailableOnHand { get; set; }
}

public class AssemblySpoolItem
{
    public string Priority { get; set; } = string.Empty;
    public string ItemNumber { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string BomId { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public string Unit { get; set; } = "EA";
    public string HeatNumber { get; set; } = string.Empty;
    public string KittingOrder { get; set; } = string.Empty;
    public string DrawingNumber { get; set; } = string.Empty;
    public string SpoolStatus { get; set; } = string.Empty;
    public string Category { get; set; } = "Assembly";
}
