using System.Text;

namespace MaterialsAlstar.Services;

public sealed record ActiveJobDefinition(
    int Index,
    string JobNumber,
    string ClientName,
    string ClientAutoName,
    string PrimaryYard,
    string SecondaryYard,
    string ProjectManager,
    string PrimaryPoNumber,
    string SecondaryPoNumber,
    string BomId,
    string ItemDescription,
    string Category,
    string Subcategory,
    string Dimensions,
    string Unit,
    decimal InitialStockQty,
    string VendorName,
    string LoadType,
    string HeatPrefix,
    string BinLocation)
{
    public string PrimaryJpKey => $"{JobNumber}{PrimaryPoNumber}";
    public string SecondaryJpKey => $"{JobNumber}{SecondaryPoNumber}";
}

public sealed record InterYardTransferTemplate(
    string JobNumber,
    string ClientName,
    string OriginYard,
    string DestinationYard,
    string BolNumber,
    string BomId,
    string Description,
    string Category,
    decimal Quantity,
    string Unit,
    string HeatNumber,
    string SourceLocation,
    string Priority,
    bool IsCompleted);

/// <summary>
/// Authoritative non-structural catalog of all active client jobs from Data/Imports/MTS - Active Jobs.csv.
/// Shared across all 5 log seeders and UserPersonaService so Client -> Job cascading filters and
/// cross-log mock data match deterministically across all 4 yards.
/// </summary>
public static class ActiveJobsCatalog
{
    private static readonly (string BomId, string Description, string Category, string Subcategory, string Dimensions, string Unit, string VendorName, string LoadType, string BinLocation, decimal InitialQty)[] BomTemplates =
    {
        ("FLG2-1RFWNST350", "2\" 150# RF Weld Neck Flange Std A350-LF2 CL.1", "Flange", "RFWN", "2\" 150#", "EA", "Comco Pipe and Supply Company", "Flanges & Fittings", "Warehouse Bin: 1A11", 64m),
        ("VLV3-600BALL-WCB", "3\" 600# Ball Valve Flanged RF A216-WCB NACE", "Valve", "Ball", "3\" 600#", "EA", "Master Flo Valve", "Valves", "Warehouse Bin: 2B14", 24m),
        ("PIPE4-80SMLS333", "4\" Sch 80 Seamless Pipe A333-Gr.6 NACE", "Pipe", "SMLS", "4\" Sch 80", "EA", "CFP Industries", "Pipe", "1W Pad", 40m),
        ("TEE6-STDWPHY52", "6\" STD Seamless Tee WPHY-52", "Fittings", "Tee", "6\" STD", "EA", "Trans Am Piping Products Ltd", "Flanges & Fittings", "1W Pad", 20m),
        ("GSK4-300SW316L", "4\" 300# Spiral Wound Gasket 316L/FG/CS", "SNG", "Gasket", "4\" 300#", "EA", "Garlock Sealing Technologies", "SNG", "Warehouse Bin: 2B22", 64m),
        ("INST2-PT316SS", "Pressure Transmitter Manifold 316SS 1/2\" NPT", "Instrumentation", "Transmitter", "1/2\" NPT", "EA", "Spartan Controls", "Instrumentation", "Warehouse Bin: 1C23", 18m),
        ("VLV2-800GATE-LF2", "2\" 800# Gate Valve Socket Weld A350-LF2", "Valve", "Gate", "2\" 800#", "EA", "Unified Valve Group", "Valves", "Warehouse Bin: 2B14", 32m),
        ("ELB3-90LRSTD-Y52", "3\" 90 Deg LR Elbow STD WPHY-52", "Fittings", "Elbow", "3\" STD", "EA", "Trans Am Piping Products Ltd", "Flanges & Fittings", "1W Pad", 48m)
    };

    private static readonly (string JobNumber, string ClientManual, string ClientAuto)[] FallbackCsvRows =
    {
        ("261037C", "CONOCO", "CONOCO"),
        ("261030C", "Enbridge", "Enbridge"),
        ("261008C", "CONOCO", "CONOCO"),
        ("251103C", "CNRL", "CNRL"),
        ("251079C", "Cenovus", "Cenovus Energy c/o Tetranex Solutions Inc"),
        ("251054C", "CNRL", "CNRL"),
        ("241143C", "CNRL", "CNRL"),
        ("251078C", "CNRL", "CNRL"),
        ("251147C", "Cenovus", "Cenovus Energy c/o Tetranex Solutions Inc"),
        ("251048C", "AltaGas", "AltaGas"),
        ("261046C", "CNRL", "CNRL"),
        ("261041C", "CNRL", "CNRL"),
        ("251160C", "CNRL", "CNRL"),
        ("251135C", "AOC", "AOC c/o Millenia Engineering"),
        ("251071C", "Suncor", "Suncor Energy c/o Wood"),
        ("261072C", "Cenovus", "Cenovus Energy c/o Tetranex Solutions Inc"),
        ("261073C", "Cenovus", "Cenovus"),
        ("261089C", "CNRL", "CNRL"),
        ("261065C", "Cenovus", "Cenovus"),
        ("261115C", "CNRL", "CNRL"),
        ("261003C", "AltaGas", "AltaGas"),
        ("261074C", "CNRL", "CNRL"),
        ("261099C", "CONOCO", "CONOCO"),
        ("261066C", "Cenovus", "Cenovus"),
        ("261091C", "Cenovus", "Cenovus")
    };

    private static readonly string[] ProjectManagers =
    {
        "Ryan Kallis",
        "S. Patel",
        "L. Tremblay",
        "K. Kowalski"
    };

    private static readonly Lazy<IReadOnlyList<ActiveJobDefinition>> _jobs = new(LoadJobsInternal);

    public static IReadOnlyList<ActiveJobDefinition> Jobs => _jobs.Value;

    public static IReadOnlyList<string> AllClients { get; } = BuildClientsList();

    private static IReadOnlyList<string> BuildClientsList()
    {
        var preferredOrder = new[] { "CNRL", "Cenovus", "CONOCO", "Enbridge", "AltaGas", "AOC", "Suncor" };
        var fromCsv = Jobs
            .Select(j => j.ClientName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var ordered = new List<string>();
        foreach (var c in preferredOrder)
        {
            if (fromCsv.Contains(c))
            {
                ordered.Add(c);
            }
        }
        foreach (var c in fromCsv.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            if (!ordered.Any(x => string.Equals(x, c, StringComparison.OrdinalIgnoreCase)))
            {
                ordered.Add(c);
            }
        }
        return ordered;
    }

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> BuildClientJobsMap(bool includeLegacyTestJobs = true)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var job in Jobs)
        {
            if (!map.TryGetValue(job.ClientName, out var list))
            {
                list = new List<string>();
                map[job.ClientName] = list;
            }
            if (!list.Any(x => string.Equals(x, job.JobNumber, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(job.JobNumber);
            }
        }

        if (includeLegacyTestJobs)
        {
            if (!map.TryGetValue("CNRL", out var cnrlList))
            {
                cnrlList = new List<string>();
                map["CNRL"] = cnrlList;
            }
            if (!cnrlList.Any(x => string.Equals(x, "251082C", StringComparison.OrdinalIgnoreCase)))
            {
                cnrlList.Add("251082C");
            }
        }

        return map.ToDictionary(
            k => k.Key,
            v => (IReadOnlyList<string>)v.Value,
            StringComparer.OrdinalIgnoreCase);
    }

    public static ActiveJobDefinition? FindByJob(string? jobNumber)
    {
        if (string.IsNullOrWhiteSpace(jobNumber)) return null;
        var clean = jobNumber.Trim();
        var cleanBase = clean.TrimEnd('C', 'c').ToUpperInvariant();
        return Jobs.FirstOrDefault(j =>
            string.Equals(j.JobNumber, clean, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(j.JobNumber.TrimEnd('C', 'c'), cleanBase, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<ActiveJobDefinition> GetJobsForClient(string? clientName)
    {
        if (string.IsNullOrWhiteSpace(clientName) || string.Equals(clientName.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            return Jobs;
        }
        var clean = clientName.Trim();
        return Jobs.Where(j => string.Equals(j.ClientName, clean, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    /// Shared inter-yard transfer showcase templates aligned across Shipping, Ordering, Receiving, and Inventory seeders:
    /// 4 active in-transit shuttles across all 4 yards plus 1 completed shuttle proving cleared-outbound -> Shipped rollup.
    /// </summary>
    public static IReadOnlyList<InterYardTransferTemplate> GetInterYardTransferTemplates(string yy)
    {
        var jConoco = FindByJob("261037C") ?? Jobs[0];
        var jEnbridge = FindByJob("261030C") ?? Jobs[1];
        var jCenovus = FindByJob("251079C") ?? Jobs[4];
        var jAltaGas = FindByJob("251048C") ?? Jobs[9];
        var jSuncor = FindByJob("251071C") ?? Jobs[14];

        return new[]
        {
            new InterYardTransferTemplate(
                jConoco.JobNumber, jConoco.ClientName, "Shep North", "Shep South",
                $"BOL-{UniqueIdService.NormalizeJobSegment(jConoco.JobNumber)}-SN-SS-0001",
                jConoco.BomId, jConoco.ItemDescription, jConoco.Category, 10m, jConoco.Unit,
                $"{jConoco.HeatPrefix}-X1", jConoco.BinLocation, "101", IsCompleted: false),
            new InterYardTransferTemplate(
                jEnbridge.JobNumber, jEnbridge.ClientName, "Fulton", "Leduc",
                $"BOL-{UniqueIdService.NormalizeJobSegment(jEnbridge.JobNumber)}-F-L-0001",
                jEnbridge.BomId, jEnbridge.ItemDescription, jEnbridge.Category, 6m, jEnbridge.Unit,
                $"{jEnbridge.HeatPrefix}-X1", jEnbridge.BinLocation, "102", IsCompleted: false),
            new InterYardTransferTemplate(
                jCenovus.JobNumber, jCenovus.ClientName, "Shep South", "Fulton",
                $"BOL-{UniqueIdService.NormalizeJobSegment(jCenovus.JobNumber)}-SS-F-0001",
                jCenovus.BomId, jCenovus.ItemDescription, jCenovus.Category, 8m, jCenovus.Unit,
                $"{jCenovus.HeatPrefix}-X1", jCenovus.BinLocation, "103", IsCompleted: false),
            new InterYardTransferTemplate(
                jAltaGas.JobNumber, jAltaGas.ClientName, "Leduc", "Shep North",
                $"BOL-{UniqueIdService.NormalizeJobSegment(jAltaGas.JobNumber)}-L-SN-0001",
                jAltaGas.BomId, jAltaGas.ItemDescription, jAltaGas.Category, 5m, jAltaGas.Unit,
                $"{jAltaGas.HeatPrefix}-X1", jAltaGas.BinLocation, "104", IsCompleted: false),
            new InterYardTransferTemplate(
                jSuncor.JobNumber, jSuncor.ClientName, "Fulton", "Shep North",
                $"BOL-{UniqueIdService.NormalizeJobSegment(jSuncor.JobNumber)}-F-SN-0001",
                jSuncor.BomId, jSuncor.ItemDescription, jSuncor.Category, 10m, jSuncor.Unit,
                $"{jSuncor.HeatPrefix}-DONE", jSuncor.BinLocation, "105", IsCompleted: true)
        };
    }

    private static IReadOnlyList<ActiveJobDefinition> LoadJobsInternal()
    {
        var rawRows = ReadCsvOrFallback();
        var yards = new[] { "Shep North", "Shep South", "Fulton", "Leduc" };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<ActiveJobDefinition>();

        foreach (var (jobRaw, manualRaw, autoRaw) in rawRows)
        {
            var jobNumber = (jobRaw ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(jobNumber) || !seen.Add(jobNumber))
            {
                continue;
            }

            string clientName = string.IsNullOrWhiteSpace(manualRaw) ? "CNRL" : manualRaw.Trim();
            string clientAuto = string.IsNullOrWhiteSpace(autoRaw) ? clientName : autoRaw.Trim();

            int idx = list.Count;
            var tpl = BomTemplates[idx % BomTemplates.Length];
            string primaryYard = yards[idx % yards.Length];
            string secondaryYard = yards[(idx + 1) % yards.Length];
            string pm = ProjectManagers[idx % ProjectManagers.Length];
            string primaryPo = $"{5100 + idx:D4}";
            string secondaryPo = $"{6100 + idx:D4}";

            // Keep BOM IDs unique across all 25 client jobs so BOM rollups never collide across clients
            string bomId = $"{tpl.BomId}-J{idx:D2}";
            string heatPrefix = $"HT-{jobNumber}-{idx + 1:D2}";

            list.Add(new ActiveJobDefinition(
                Index: idx,
                JobNumber: jobNumber,
                ClientName: clientName,
                ClientAutoName: clientAuto,
                PrimaryYard: primaryYard,
                SecondaryYard: secondaryYard,
                ProjectManager: pm,
                PrimaryPoNumber: primaryPo,
                SecondaryPoNumber: secondaryPo,
                BomId: bomId,
                ItemDescription: tpl.Description,
                Category: tpl.Category,
                Subcategory: tpl.Subcategory,
                Dimensions: tpl.Dimensions,
                Unit: tpl.Unit,
                InitialStockQty: tpl.InitialQty,
                VendorName: tpl.VendorName,
                LoadType: tpl.LoadType,
                HeatPrefix: heatPrefix,
                BinLocation: tpl.BinLocation));
        }

        return list;
    }

    private static List<(string JobNumber, string ClientManual, string ClientAuto)> ReadCsvOrFallback()
    {
        var path = ResolveActiveJobsCsvPath();
        if (path == null || !File.Exists(path))
        {
            return FallbackCsvRows.ToList();
        }

        var rows = new List<(string, string, string)>();
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            bool headerSeen = false;
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var cols = SplitSimpleCsvLine(line);
                if (!headerSeen)
                {
                    headerSeen = true;
                    if (cols.Count > 0 && cols[0].Trim().StartsWith("Job", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }
                if (cols.Count >= 2 && !string.IsNullOrWhiteSpace(cols[0]))
                {
                    rows.Add((cols[0].Trim(), cols[1].Trim(), cols.Count > 2 ? cols[2].Trim() : cols[1].Trim()));
                }
            }
        }
        catch (IOException)
        {
            return FallbackCsvRows.ToList();
        }

        return rows.Count > 0 ? rows : FallbackCsvRows.ToList();
    }

    private static List<string> SplitSimpleCsvLine(string line)
    {
        var cols = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;
        foreach (char c in line)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (c == ',' && !inQuotes)
            {
                cols.Add(sb.ToString());
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }
        }
        cols.Add(sb.ToString());
        return cols;
    }

    private static string? ResolveActiveJobsCsvPath()
    {
        var candidates = new[]
        {
            Path.Combine(Directory.GetCurrentDirectory(), "Data", "Imports", "MTS - Active Jobs.csv"),
            Path.Combine(AppContext.BaseDirectory, "Data", "Imports", "MTS - Active Jobs.csv"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Data", "Imports", "MTS - Active Jobs.csv"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Data", "Imports", "MTS - Active Jobs.csv")
        };

        foreach (var c in candidates)
        {
            if (File.Exists(c)) return Path.GetFullPath(c);
        }
        return null;
    }
}
