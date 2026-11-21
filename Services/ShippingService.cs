using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;

namespace MaterialsAlstar.Services;

public class ShippingService
{
    private readonly AppDbContext _context;

    public ShippingService(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Normalizes raw priority input into distinct, sorted integer and range tokens (e.g. "1, 3, 5-8, 12").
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

        // De-duplicate while preserving insertion order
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
    /// Classifies a location string into "Pallet", "Crate", or "Other".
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
            Regex.IsMatch(trimmed, @"^P\s*-?\s*\d+", RegexOptions.IgnoreCase))
        {
            return "Pallet";
        }

        return "Other";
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
            else if (classification == "Pallet")
            {
                distinctPallets.Add(trimmed);
            }
            else
            {
                // Unspecified packaging defaults to pallet bucket
                distinctPallets.Add(trimmed);
            }
        }

        return (distinctPallets.Count, distinctCrates.Count);
    }

    /// <summary>
    /// Calculates available on-hand shop inventory for Shiploose selection:
    /// Net On Hand = SUM(Rec) + SUM(Transfer In) - SUM(Kitted // Issued) - SUM(Transfer Out) - SUM(Surplus) - SUM(Shipped)
    /// </summary>
    public async Task<List<AvailableStockItem>> GetAvailableShiplooseStockAsync(string? searchTerm = null)
    {
        var allMaterials = await _context.Materials.AsNoTracking().ToListAsync();

        var positiveTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Rec", "Transfer In", "Received", ""
        };

        var negativeTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Kitted // Issued", "Transfer Out", "Surplus", "Shipped"
        };

        // Group by BomId (if present and not N/A), otherwise Description
        var groups = allMaterials
            .Where(m => !string.Equals(m.TransactionType, "Quarantine", StringComparison.OrdinalIgnoreCase))
            .GroupBy(m =>
            {
                var bom = (m.BomId ?? string.Empty).Trim();
                return (!string.IsNullOrEmpty(bom) && !bom.Equals("N/A", StringComparison.OrdinalIgnoreCase))
                    ? ("BOM:" + bom)
                    : ("DESC:" + (m.Description ?? string.Empty).Trim().ToUpperInvariant());
            });

        var results = new List<AvailableStockItem>();

        foreach (var group in groups)
        {
            decimal pos = group
                .Where(m => positiveTypes.Contains((m.TransactionType ?? "").Trim()))
                .Sum(m => m.QuantityReceived);

            decimal neg = group
                .Where(m => negativeTypes.Contains((m.TransactionType ?? "").Trim()))
                .Sum(m => m.QuantityShipped > 0 ? m.QuantityShipped : m.QuantityReceived);

            decimal available = pos - neg;
            if (available <= 0) continue;

            var first = group.First();
            var distinctHeats = group
                .Select(m => m.HeatNumber)
                .Where(h => !string.IsNullOrWhiteSpace(h))
                .Distinct()
                .ToList();

            var distinctBins = group
                .Select(m => m.BinLocation)
                .Where(b => !string.IsNullOrWhiteSpace(b))
                .Distinct()
                .ToList();

            results.Add(new AvailableStockItem
            {
                SourceMaterialItemId = first.Id,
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
                r.HeatNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.BinLocation.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        return results.OrderByDescending(r => r.AvailableOnHand).ToList();
    }

    /// <summary>
    /// Reads assembly items from Data/Imports/251078 MMT - Item Report - ASSM.csv (or FAB.csv)
    /// </summary>
    public static async Task<List<AssemblySpoolItem>> LoadAssemblyItemsAsync(
        string? priorityFilter = null,
        string? kittingOrderFilter = null,
        string? searchTerm = null,
        int maxResults = 100)
    {
        var csvPath = ResolveAssmCsvPath();
        if (csvPath == null || !File.Exists(csvPath))
        {
            return new List<AssemblySpoolItem>();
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

            // Apply filters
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

        return await Task.FromResult(results);
    }

    /// <summary>
    /// Idempotently deducts shop inventory for a Bill of Lading.
    /// Creates MaterialItem records with TransactionType = "Shipped" and LinkedBolId = bol.Id.
    /// Re-dispatching/editing never double-deducts when InventoryDeducted is already true.
    /// </summary>
    public async Task<bool> DeductShopInventoryAsync(BillOfLading bol)
    {
        if (bol == null) return false;

        // Idempotency check: if already flagged as deducted, do nothing
        if (bol.InventoryDeducted)
        {
            return false;
        }

        // Double check if ledger rows already exist for this BOL
        bool existingDeductions = await _context.Materials
            .AnyAsync(m => m.LinkedBolId == bol.Id && m.TransactionType == "Shipped");

        if (existingDeductions)
        {
            bol.InventoryDeducted = true;
            await _context.SaveChangesAsync();
            return false;
        }

        // Ensure line items are present
        var lineItems = bol.LineItems;
        if (lineItems == null || lineItems.Count == 0)
        {
            lineItems = await _context.BolLineItems
                .Where(l => l.BillOfLadingId == bol.Id || (l.BillOfLadingId == 0 && l.BolNumber == bol.BolNumber))
                .ToListAsync();
        }

        if (lineItems != null && lineItems.Count > 0)
        {
            foreach (var item in lineItems)
            {
                if (item.Quantity <= 0) continue;

                var shippedItem = new MaterialItem
                {
                    JobNumber = string.IsNullOrWhiteSpace(bol.JobNumber) ? "251078C" : bol.JobNumber.Trim(),
                    PoNumber = $"BOL-{bol.BolNumber}",
                    Description = item.Description,
                    BomId = item.BomId,
                    Category = string.IsNullOrWhiteSpace(item.Category) ? bol.Type : item.Category,
                    QuantityReceived = item.Quantity,
                    QuantityShipped = item.Quantity,
                    Unit = string.IsNullOrWhiteSpace(item.Unit) ? "EA" : item.Unit,
                    HeatNumber = item.HeatNumber,
                    SerialNumber = item.SerialOrTagNumber,
                    BinLocation = string.IsNullOrWhiteSpace(item.KittedLocation) ? "SHIPPED" : item.KittedLocation,
                    ReceivedBy = string.IsNullOrWhiteSpace(bol.Kitter) ? "Shipping" : bol.Kitter,
                    ReceivedDate = DateTime.Now,
                    Status = "Shipped",
                    TransactionType = "Shipped",
                    FormNumber = bol.BolNumber,
                    LinkedBolId = bol.Id,
                    Notes = $"Shipped via BOL {bol.BolNumber} ({item.KittedLocation})"
                };

                _context.Materials.Add(shippedItem);
            }
        }

        bol.InventoryDeducted = true;
        await _context.SaveChangesAsync();

        // Update JSON persistence
        var allBols = await _context.BillsOfLading.Include(b => b.LineItems).ToListAsync();
        BillOfLading.SavePersistedBols(allBols);

        return true;
    }

    /// <summary>
    /// Processes digital driver signature, updates status to "Signed & Dispatched", and triggers inventory deduction.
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
        var bol = await _context.BillsOfLading
            .Include(b => b.LineItems)
            .FirstOrDefaultAsync(b => b.Id == bolId);

        if (bol == null) return false;

        bol.DriverName = string.IsNullOrWhiteSpace(driverName) ? "Driver" : driverName.Trim();
        bol.CarrierName = string.IsNullOrWhiteSpace(carrierName) ? "Alstar Transport" : carrierName.Trim();
        bol.TruckNumber = string.IsNullOrWhiteSpace(truckNumber) ? "Direct" : truckNumber.Trim();
        bol.ShipperSignedBy = string.IsNullOrWhiteSpace(shipperSignedBy) ? bol.Kitter : shipperSignedBy.Trim();
        bol.DriverSignatureDataUrl = signatureDataUrl;
        bol.DriverSignedAt = DateTime.Now;
        if (!string.IsNullOrWhiteSpace(receiverName))
        {
            bol.ReceiverName = receiverName.Trim();
        }

        bol.Status = "Signed & Dispatched";

        await DeductShopInventoryAsync(bol);
        await _context.SaveChangesAsync();

        var allBols = await _context.BillsOfLading.Include(b => b.LineItems).ToListAsync();
        BillOfLading.SavePersistedBols(allBols);

        return true;
    }

    /// <summary>
    /// Syncs line items for a given Bill of Lading, recalculating PalletCount and CrateCount.
    /// </summary>
    public async Task UpdateBolLineItemsAsync(BillOfLading bol, List<BolLineItem> lineItems)
    {
        if (bol == null) return;

        // Remove old items for this BOL
        var existing = await _context.BolLineItems
            .Where(l => l.BillOfLadingId == bol.Id || (l.BillOfLadingId == 0 && l.BolNumber == bol.BolNumber))
            .ToListAsync();

        if (existing.Count > 0)
        {
            _context.BolLineItems.RemoveRange(existing);
        }

        // Add updated line items
        foreach (var item in lineItems)
        {
            item.BillOfLadingId = bol.Id;
            item.BolNumber = bol.BolNumber;
            _context.BolLineItems.Add(item);
        }

        bol.LineItems = lineItems;

        // Auto-compute Pallet & Crate counts from item packaging locations
        if (lineItems.Count > 0)
        {
            var (pallets, crates) = ComputePalletAndCrateCounts(lineItems.Select(l => l.KittedLocation));
            bol.PalletCount = Math.Max(bol.PalletCount, pallets);
            bol.CrateCount = Math.Max(bol.CrateCount, crates);
        }

        await _context.SaveChangesAsync();

        var allBols = await _context.BillsOfLading.Include(b => b.LineItems).ToListAsync();
        BillOfLading.SavePersistedBols(allBols);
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
