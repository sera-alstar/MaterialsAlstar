using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;

namespace MaterialsAlstar.Services;

public class InventoryImportService
{
    private readonly string _importsDirectory;

    public InventoryImportService(string? importsDirectory = null)
    {
        if (!string.IsNullOrEmpty(importsDirectory) && Directory.Exists(importsDirectory))
        {
            _importsDirectory = importsDirectory;
        }
        else
        {
            var current = Directory.GetCurrentDirectory();
            var path1 = Path.Combine(current, "Data", "Imports");
            var path2 = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Data", "Imports");
            var path3 = Path.Combine(AppContext.BaseDirectory, "Data", "Imports");

            if (Directory.Exists(path1)) _importsDirectory = Path.GetFullPath(path1);
            else if (Directory.Exists(path2)) _importsDirectory = Path.GetFullPath(path2);
            else if (Directory.Exists(path3)) _importsDirectory = Path.GetFullPath(path3);
            else _importsDirectory = path1;
        }
    }

    /// <summary>
    /// RFC-4180 streaming CSV record parser that handles embedded newlines inside quoted fields,
    /// escaped quotes, commas, and varied line endings.
    /// </summary>
    public static IEnumerable<List<string>> ReadCsvRecords(TextReader reader)
    {
        var currentField = new StringBuilder();
        var currentRecord = new List<string>();
        bool inQuotes = false;

        while (reader.Read() is int ch && ch != -1)
        {
            char c = (char)ch;

            if (c == '"')
            {
                if (inQuotes && reader.Peek() == '"')
                {
                    reader.Read(); // consume escaped double quote
                    currentField.Append('"');
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == ',' && !inQuotes)
            {
                currentRecord.Add(currentField.ToString());
                currentField.Clear();
            }
            else if ((c == '\r' || c == '\n') && !inQuotes)
            {
                if (c == '\r' && reader.Peek() == '\n')
                {
                    reader.Read(); // consume \n
                }
                currentRecord.Add(currentField.ToString());
                currentField.Clear();

                if (currentRecord.Count > 1 || (currentRecord.Count == 1 && !string.IsNullOrWhiteSpace(currentRecord[0])))
                {
                    yield return currentRecord;
                }
                currentRecord = new List<string>();
            }
            else
            {
                currentField.Append(c);
            }
        }

        if (currentField.Length > 0 || currentRecord.Count > 0)
        {
            currentRecord.Add(currentField.ToString());
            yield return currentRecord;
        }
    }

    /// <summary>
    /// Loads all inventory transactions from CNRL - Inventory - 251078.csv (~3,269 rows)
    /// across Rec, Kitted // Issued, Transfer Out, Transfer In, Surplus, and Quarantine.
    /// Excludes Category == "Structural" per Job 251078 invariants.
    /// Preserves full, untruncated Heat Numbers.
    /// </summary>
    public List<MaterialItem> LoadAllInventoryTransactions(string? customFilePath = null)
    {
        var items = new List<MaterialItem>();
        var filePath = !string.IsNullOrEmpty(customFilePath) && File.Exists(customFilePath)
            ? customFilePath
            : Path.Combine(_importsDirectory, "CNRL - Inventory - 251078.csv");

        if (!File.Exists(filePath))
        {
            return items;
        }

        try
        {
            using var stream = File.OpenRead(filePath);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var records = ReadCsvRecords(reader).GetEnumerator();

            if (!records.MoveNext())
            {
                return items;
            }

            var headers = records.Current;
            int typeIdx = FindHeaderIndex(headers, "Type");
            int formIdx = FindHeaderIndex(headers, "Form");
            int dateIdx = FindHeaderIndex(headers, "Date");
            int poIdx = FindHeaderIndex(headers, "PO");
            int catIdx = FindHeaderIndex(headers, "Category");
            int subcatIdx = FindHeaderIndex(headers, "Subcategory");
            int descIdx = FindHeaderIndex(headers, "Item Description", "Description");
            int bomIdx = FindHeaderIndex(headers, "BOMID", "BOM");
            int qtyIdx = FindHeaderIndex(headers, "Qty", "Quantity");
            int tagIdx = FindHeaderIndex(headers, "Tag #", "Tag", "Serial");
            int heatIdx = FindHeaderIndex(headers, "Heat #", "Heat");
            int dimIdx = FindHeaderIndex(headers, "Dimensions", "Dimension");
            int locIdx = FindHeaderIndex(headers, "Location");
            int notesIdx = FindHeaderIndex(headers, "Notes");
            int recIdx = FindHeaderIndex(headers, "Receiver/Kitter", "Receiver", "Kitter");

            int idCounter = 1;

            while (records.MoveNext())
            {
                var cols = records.Current;
                if (typeIdx < 0 || cols.Count <= typeIdx) continue;

                var typeVal = cols[typeIdx].Trim();
                if (string.IsNullOrWhiteSpace(typeVal)) continue;

                var cat = GetCol(cols, catIdx);
                // Exclude Structural per Job 251078 invariant (handled by separate receiving team)
                if (cat.Contains("Structural", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var form = GetCol(cols, formIdx);
                var dateStr = GetCol(cols, dateIdx);
                var po = GetCol(cols, poIdx);
                var subcat = GetCol(cols, subcatIdx);
                var desc = GetCol(cols, descIdx);
                var bomId = GetCol(cols, bomIdx);
                var qtyStr = GetCol(cols, qtyIdx);
                var rawHeat = GetCol(cols, heatIdx);
                var tag = GetCol(cols, tagIdx);
                var dim = GetCol(cols, dimIdx);
                var loc = GetCol(cols, locIdx);
                var notes = GetCol(cols, notesIdx);
                var receiver = GetCol(cols, recIdx);

                string heat = CleanHeatNumber(rawHeat);

                decimal qty = 1;
                if (!string.IsNullOrWhiteSpace(qtyStr))
                {
                    var cleanedQty = qtyStr.Replace(",", "").Trim();
                    if (decimal.TryParse(cleanedQty, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedQty))
                    {
                        qty = parsedQty;
                    }
                }

                DateTime? loggedDate = ParseDate(dateStr);

                string fullPo = string.IsNullOrWhiteSpace(po)
                    ? "251078C"
                    : (po.StartsWith("251078", StringComparison.OrdinalIgnoreCase) ? po : $"251078C{po.PadLeft(4, '0')}");

                string recId = !string.IsNullOrWhiteSpace(form)
                    ? form
                    : (!string.IsNullOrWhiteSpace(po) ? $"C{po.TrimStart('0')}" : $"REC-{idCounter:D4}");

                string status = typeVal.ToLowerInvariant() switch
                {
                    "quarantine" => "Quarantine",
                    "kitted // issued" => "Issued",
                    "transfer out" => "Transferred Out",
                    "transfer in" => "Transferred In",
                    "surplus" => "Surplus",
                    _ => "Received"
                };

                items.Add(new MaterialItem
                {
                    Id = idCounter++,
                    JobNumber = "251078",
                    PoNumber = fullPo,
                    ReceiverId = recId,
                    VendorName = "CNRL Supplier",
                    Description = string.IsNullOrWhiteSpace(desc) ? $"{cat} {subcat}".Trim() : desc,
                    BomId = string.IsNullOrWhiteSpace(bomId) ? "N/A" : bomId,
                    QuantityShipped = qty,
                    QuantityReceived = qty,
                    Unit = "EA",
                    HeatNumber = heat,
                    SerialNumber = tag,
                    BinLocation = string.IsNullOrWhiteSpace(loc) ? "Walkway" : loc,
                    ReceivedBy = string.IsNullOrWhiteSpace(receiver) ? "Kris" : receiver,
                    ReceivedDate = loggedDate,
                    Status = status,
                    TransactionType = typeVal,
                    FormNumber = form,
                    Category = cat,
                    Subcategory = subcat,
                    Dimensions = dim,
                    Notes = notes,
                    YardName = "Shep North"
                });
            }
        }
        catch (IOException)
        {
            // Fallback gracefully if CSV file is temporarily locked or inaccessible
        }

        return items;
    }

    /// <summary>
    /// Upgrades a legacy Rec-only seed database (or seeds an empty database) with full CSV transactions
    /// while strictly preserving YardName, multi-yard records, and any Staged/Outbound/Shipped/Error-linked rows.
    /// </summary>
    public static async Task EnsureFullTransactionsLoadedAsync(AppDbContext context, string? importsDir = null)
    {
        // Never overwrite if full transactions, multi-yard data, or staged/outbound workflow rows already exist
        bool hasMultiYardOrFullTransactions = await context.Materials.AnyAsync(m =>
            m.TransactionType == "Kitted // Issued" ||
            m.TransactionType == "Staged" ||
            m.TransactionType == "Outbound" ||
            m.TransactionType == "Transfer In" ||
            m.TransactionType == "Shipped" ||
            (m.YardName != "Shep North" && m.YardName != ""));

        if (hasMultiYardOrFullTransactions)
        {
            return;
        }

        int existingCount = await context.Materials.CountAsync();
        // Do not wipe small custom/test datasets (legacy ShipmentImportService Rec-only seed has ~1,850 rows)
        if (existingCount > 0 && existingCount < 500)
        {
            return;
        }

        var service = new InventoryImportService(importsDir);
        var allTransactions = service.LoadAllInventoryTransactions();
        if (allTransactions.Count == 0)
        {
            return;
        }

        var yards = UserPersonaService.AllYards;
        for (int i = 0; i < allTransactions.Count; i++)
        {
            var item = allTransactions[i];
            item.Id = 0;
            int hash = Math.Abs((item.PoNumber ?? string.Empty).GetHashCode());
            item.YardName = yards[hash % yards.Count];
        }

        if (existingCount > 0)
        {
            var existingMaterials = await context.Materials.ToListAsync();
            var preservedItems = existingMaterials.Where(m =>
                m.LinkedBolId != null ||
                m.LinkedErrorId != null ||
                m.TransactionType == "Shipped" ||
                m.TransactionType == "Staged" ||
                m.TransactionType == "Outbound" ||
                (m.TransactionType == "Quarantine" && m.LinkedErrorId != null)
            ).ToList();

            context.Materials.RemoveRange(existingMaterials);
            await context.SaveChangesAsync();

            context.Materials.AddRange(allTransactions);
            foreach (var preserved in preservedItems)
            {
                preserved.Id = 0;
                context.Materials.Add(preserved);
            }

            await context.SaveChangesAsync();
        }
        else
        {
            context.Materials.AddRange(allTransactions);
            await context.SaveChangesAsync();
        }
    }

    public static string CleanHeatNumber(string rawHeat)
    {
        if (string.IsNullOrWhiteSpace(rawHeat)) return string.Empty;

        var lines = rawHeat.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                           .Select(h => h.Trim())
                           .Where(h => !string.IsNullOrEmpty(h));

        return string.Join("\n", lines);
    }

    public static DateTime? ParseDate(string? str)
    {
        if (string.IsNullOrWhiteSpace(str)) return null;
        str = str.Trim();

        var formats = new[]
        {
            "M/d/yyyy",
            "MM/dd/yyyy",
            "M/d/yyyy H:mm",
            "MM/dd/yyyy H:mm",
            "yyyy-MM-dd",
            "MMM/d/yyyy",
            "MMM/dd/yyyy"
        };

        if (DateTime.TryParseExact(str, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
        {
            return dt;
        }

        if (DateTime.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dtFallback))
        {
            return dtFallback;
        }

        return null;
    }

    private static int FindHeaderIndex(List<string> headers, params string[] patterns)
    {
        for (int i = 0; i < headers.Count; i++)
        {
            string clean = CleanHeader(headers[i]);
            foreach (var p in patterns)
            {
                if (clean.Equals(CleanHeader(p), StringComparison.OrdinalIgnoreCase) ||
                    clean.StartsWith(CleanHeader(p), StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }
        return -1;
    }

    private static string CleanHeader(string h)
    {
        return h.Replace("\"", "").Replace("#", "").Trim();
    }

    private static string GetCol(List<string> cols, int index)
    {
        return (index >= 0 && cols.Count > index) ? cols[index].Trim() : string.Empty;
    }
}
