using System.Globalization;
using System.Text;
using HUB.Core.Models;
using HUB.Core.Services;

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
    string BinLocation,
    string ProvinceOrCountry = "Alberta",
    string RegionSuffix = "A",
    string SiteName = "",
    string GsidMmtId = "",
    string GsidQcprId = "",
    string GsidQcpr2Id = "",
    string GsidInvId = "")
{
    public string PrimaryOrderSuffix => JobNumberNormalizer.ResolveYardOrderSuffix(PrimaryYard);
    public string SecondaryOrderSuffix => JobNumberNormalizer.ResolveYardOrderSuffix(SecondaryYard);
    public string PrimaryJpKey => JobNumberNormalizer.BuildJpKey(JobNumber, PrimaryOrderSuffix, PrimaryPoNumber);
    public string SecondaryJpKey => JobNumberNormalizer.BuildJpKey(JobNumber, SecondaryOrderSuffix, SecondaryPoNumber);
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
/// Authoritative non-structural catalog of the 25 active baseline client jobs enriched from
/// Data/Imports/ALSTAR JOB BOARD (ACTIVE) - JOB BOARD DATA.csv + GSID Database.csv.
/// Also exposes LoadAllJobBoardRecords() for populating the AlstarHUB Global Job Log (hub_jobs).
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

    private static readonly (string JobNumber, string ClientManual, string ClientAuto)[] BaselineActiveJobs =
    {
        ("261037", "CONOCO", "CONOCO"),
        ("261030", "Enbridge", "Enbridge"),
        ("261008", "CONOCO", "CONOCO"),
        ("251103", "CNRL", "CNRL"),
        ("251079", "Cenovus", "Cenovus Energy c/o Tetranex Solutions Inc"),
        ("251054", "CNRL", "CNRL"),
        ("241143", "CNRL", "CNRL"),
        ("251078", "CNRL", "CNRL"),
        ("251147", "Cenovus", "Cenovus Energy c/o Tetranex Solutions Inc"),
        ("251048", "AltaGas", "AltaGas"),
        ("261046", "CNRL", "CNRL"),
        ("261041", "CNRL", "CNRL"),
        ("251160", "CNRL", "CNRL"),
        ("251135", "AOC", "AOC c/o Millenia Engineering"),
        ("251071", "Suncor", "Suncor Energy c/o Wood"),
        ("261072", "Cenovus", "Cenovus Energy c/o Tetranex Solutions Inc"),
        ("261073", "Cenovus", "Cenovus"),
        ("261089", "CNRL", "CNRL"),
        ("261065", "Cenovus", "Cenovus"),
        ("261115", "CNRL", "CNRL"),
        ("261003", "AltaGas", "AltaGas"),
        ("261074", "CNRL", "CNRL"),
        ("261099", "CONOCO", "CONOCO"),
        ("261066", "Cenovus", "Cenovus"),
        ("261091", "Cenovus", "Cenovus")
    };

    private static readonly string[] ProjectManagers =
    {
        "Ryan Kallis",
        "S. Patel",
        "L. Tremblay",
        "K. Kowalski"
    };

    private static readonly (string ProvinceOrCountry, string RegionSuffix, string SiteTemplate)[] BuildRegions =
    {
        ("Alberta", "A", "Fort McMurray / Oil Sands Site"),
        ("BC", "B", "Northeast BC Montney Gas Plant"),
        ("Saskatchewan", "S", "Lloydminster Heavy Oil Facility"),
        ("United States", "U", "Gulf Coast / Permian Modular Site")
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
            if (!cnrlList.Any(x => string.Equals(x, "251082", StringComparison.OrdinalIgnoreCase)))
            {
                cnrlList.Add("251082");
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
        var cleanBase = JobNumberNormalizer.NormalizeSixDigitJob(jobNumber);
        return Jobs.FirstOrDefault(j =>
            string.Equals(j.JobNumber, cleanBase, StringComparison.OrdinalIgnoreCase));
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
        var jConoco = FindByJob("261037") ?? Jobs[0];
        var jEnbridge = FindByJob("261030") ?? Jobs[1];
        var jCenovus = FindByJob("251079") ?? Jobs[4];
        var jAltaGas = FindByJob("251048") ?? Jobs[9];
        var jSuncor = FindByJob("251071") ?? Jobs[14];

        return new[]
        {
            new InterYardTransferTemplate(
                jConoco.JobNumber, jConoco.ClientName, "Shep North", "Shep South",
                $"BOL-{jConoco.JobNumber}-SN-SS-0001",
                jConoco.BomId, jConoco.ItemDescription, jConoco.Category, 10m, jConoco.Unit,
                $"{jConoco.HeatPrefix}-X1", jConoco.BinLocation, "101", IsCompleted: false),
            new InterYardTransferTemplate(
                jEnbridge.JobNumber, jEnbridge.ClientName, "Fulton", "Leduc",
                $"BOL-{jEnbridge.JobNumber}-F-L-0001",
                jEnbridge.BomId, jEnbridge.ItemDescription, jEnbridge.Category, 6m, jEnbridge.Unit,
                $"{jEnbridge.HeatPrefix}-X1", jEnbridge.BinLocation, "102", IsCompleted: false),
            new InterYardTransferTemplate(
                jCenovus.JobNumber, jCenovus.ClientName, "Shep South", "Fulton",
                $"BOL-{jCenovus.JobNumber}-SS-F-0001",
                jCenovus.BomId, jCenovus.ItemDescription, jCenovus.Category, 8m, jCenovus.Unit,
                $"{jCenovus.HeatPrefix}-X1", jCenovus.BinLocation, "103", IsCompleted: false),
            new InterYardTransferTemplate(
                jAltaGas.JobNumber, jAltaGas.ClientName, "Leduc", "Shep North",
                $"BOL-{jAltaGas.JobNumber}-L-SN-0001",
                jAltaGas.BomId, jAltaGas.ItemDescription, jAltaGas.Category, 5m, jAltaGas.Unit,
                $"{jAltaGas.HeatPrefix}-X1", jAltaGas.BinLocation, "104", IsCompleted: false),
            new InterYardTransferTemplate(
                jSuncor.JobNumber, jSuncor.ClientName, "Fulton", "Shep North",
                $"BOL-{jSuncor.JobNumber}-F-SN-0001",
                jSuncor.BomId, jSuncor.ItemDescription, jSuncor.Category, 10m, jSuncor.Unit,
                $"{jSuncor.HeatPrefix}-DONE", jSuncor.BinLocation, "105", IsCompleted: true)
        };
    }

    /// <summary>
    /// Reads Data/Imports/ALSTAR JOB BOARD (ACTIVE) - JOB BOARD DATA.csv + GSID Database.csv
    /// and merges Shop + Field rows per 6-digit Contract / Job # into unified Global HubJobRecord entries.
    /// When includeClosed is false, returns Active/New/Billing/Substantial rows plus the 25 baseline catalog jobs.
    /// </summary>
    public static List<HubJobRecord> LoadAllJobBoardRecords(bool includeClosed = false)
    {
        var gsidMap = ReadGsidMap();
        var merged = new Dictionary<string, HubJobRecord>(StringComparer.OrdinalIgnoreCase);

        void UpsertMerged(
            string job6,
            string? suffix,
            string clientRaw,
            string projectName,
            string status,
            string pm,
            string location,
            string workType,
            string jbType,
            string lsd,
            string supervisor,
            string estimateNum,
            string contractNum,
            string controller,
            string shopCharge,
            string fieldCharge,
            DateTime? activeDate,
            string groupEmail,
            string clientContact)
        {
            if (!JobNumberNormalizer.IsValidSixDigitJob(job6)) return;

            var clientShort = ShortenClientName(clientRaw);
            var clientLegal = string.IsNullOrWhiteSpace(clientRaw) ? clientShort : clientRaw.Trim();
            var (regionName, regionSuffix) = JobNumberNormalizer.InferRegionFromJobBoardLocation(location, suffix);
            string inferredYard = location.Contains("Leduc", StringComparison.OrdinalIgnoreCase)
                ? "Leduc"
                : "Shep North";

            gsidMap.TryGetValue(job6, out var gsid);

            if (!merged.TryGetValue(job6, out var existing))
            {
                merged[job6] = new HubJobRecord
                {
                    JobNumber = job6,
                    ActiveSuffixes = string.IsNullOrWhiteSpace(suffix) ? "C" : suffix.ToUpperInvariant(),
                    ClientName = clientShort,
                    ClientLegalName = clientLegal,
                    ProjectName = projectName,
                    ProjectManager = pm,
                    ProjectController = controller,
                    ProvinceOrCountry = regionName,
                    RegionSuffix = regionSuffix,
                    PrimaryYard = inferredYard,
                    ProjectLocation = string.IsNullOrWhiteSpace(location) ? "Shop Calgary" : location,
                    ProjectWorkType = workType,
                    JobBoardType = jbType,
                    LsdLocation = lsd,
                    SiteSupervisor = supervisor,
                    EstimateNumber = estimateNum,
                    ContractNumber = string.IsNullOrWhiteSpace(contractNum) ? job6 : contractNum,
                    ShopChargeType = shopCharge,
                    FieldChargeType = fieldCharge,
                    SiteName = !string.IsNullOrWhiteSpace(lsd) ? $"{projectName} ({lsd})" : projectName,
                    Status = string.IsNullOrWhiteSpace(status) ? "Active" : status,
                    ProjectGroupEmail = groupEmail,
                    ClientContactName = clientContact,
                    ActiveDate = activeDate,
                    GsidMmtId = gsid.MmtId ?? string.Empty,
                    GsidQcprId = gsid.QcprId ?? string.Empty,
                    GsidQcpr2Id = gsid.Qcpr2Id ?? string.Empty,
                    GsidInvId = gsid.InvId ?? string.Empty
                };
                return;
            }

            if (!string.IsNullOrWhiteSpace(suffix))
            {
                var tokens = existing.ActiveSuffixes
                    .Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                    .ToList();
                if (!tokens.Contains(suffix.ToUpperInvariant(), StringComparer.OrdinalIgnoreCase))
                {
                    tokens.Add(suffix.ToUpperInvariant());
                    existing.ActiveSuffixes = string.Join(", ", tokens);
                }
            }

            if (JobNumberNormalizer.IsSiteSuffix(regionSuffix) &&
                string.Equals(existing.RegionSuffix, "A", StringComparison.OrdinalIgnoreCase))
            {
                existing.ProvinceOrCountry = regionName;
                existing.RegionSuffix = regionSuffix;
            }

            if (string.IsNullOrWhiteSpace(existing.LsdLocation) && !string.IsNullOrWhiteSpace(lsd))
            {
                existing.LsdLocation = lsd;
                existing.SiteName = $"{existing.ProjectName} ({lsd})";
            }
            if (string.IsNullOrWhiteSpace(existing.SiteSupervisor) && !string.IsNullOrWhiteSpace(supervisor))
            {
                existing.SiteSupervisor = supervisor;
            }
            if (string.IsNullOrWhiteSpace(existing.FieldChargeType) && !string.IsNullOrWhiteSpace(fieldCharge))
            {
                existing.FieldChargeType = fieldCharge;
            }
            if (string.IsNullOrWhiteSpace(existing.ShopChargeType) && !string.IsNullOrWhiteSpace(shopCharge))
            {
                existing.ShopChargeType = shopCharge;
            }
            if (string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase))
            {
                existing.Status = "Active";
            }
        }

        var jobBoardPath = ResolveDataImportPath("ALSTAR JOB BOARD (ACTIVE) - JOB BOARD DATA.csv");
        if (jobBoardPath != null && File.Exists(jobBoardPath))
        {
            try
            {
                using var stream = new FileStream(jobBoardPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var records = InventoryImportService.ReadCsvRecords(reader).ToList();

                int headerIdx = records.FindIndex(r =>
                    r.Count > 0 && r[0].Trim().Equals("PROJECT NUMBER", StringComparison.OrdinalIgnoreCase));

                if (headerIdx >= 0)
                {
                    var h = records[headerIdx].Select(NormalizeHeaderKey).ToList();
                    int idxProjNum = h.FindIndex(x => x == "PROJECT NUMBER");
                    int idxClient = h.FindIndex(x => x == "CLIENT");
                    int idxName = h.FindIndex(x => x == "PROJECT NAME");
                    int idxStatus = h.FindIndex(x => x == "STATUS");
                    int idxPm = h.FindIndex(x => x == "PROJECT PM");
                    int idxLoc = h.FindIndex(x => x == "PROJECT LOCATION");
                    int idxWork = h.FindIndex(x => x == "PROJECT WORK TYPE");
                    int idxType = h.FindIndex(x => x.Contains("JOB BOARD"));
                    int idxLsd = h.FindIndex(x => x == "LSD");
                    int idxSup = h.FindIndex(x => x == "SUPERVISOR");
                    int idxEst = h.FindIndex(x => x == "ESTIMATE NUMBER");
                    int idxContract = h.FindIndex(x => x == "CONTRACT NUMBER");
                    int idxCtrl = h.FindIndex(x => x == "PROJECT CONTROLLER");
                    int idxShopChg = h.FindIndex(x => x == "SHOP CHARGE TYPE");
                    int idxFieldChg = h.FindIndex(x => x == "FIELD CHARGE TYPE");
                    int idxActiveDt = h.FindIndex(x => x.Contains("2. ACTIVE DATE"));
                    int idxEmail = h.FindIndex(x => x.Contains("PROJECT GROUP EMAIL"));
                    int idxContact = h.FindIndex(x => x == "CLIENT CONTACT NAME");

                    string Col(List<string> row, int i) =>
                        i >= 0 && i < row.Count ? JobNumberNormalizer.CleanOptionalText(row[i]) : string.Empty;

                    for (int r = headerIdx + 1; r < records.Count; r++)
                    {
                        var row = records[r];
                        var rawProj = idxProjNum >= 0 && idxProjNum < row.Count ? row[idxProjNum].Trim() : string.Empty;
                        if (!JobNumberNormalizer.TryParseJobAndSuffix(rawProj, out var job6, out var suf))
                        {
                            var rawContract = Col(row, idxContract);
                            if (!JobNumberNormalizer.TryParseJobAndSuffix(rawContract, out job6, out _))
                            {
                                continue;
                            }
                        }

                        var status = Col(row, idxStatus);
                        bool isBaseline25 = BaselineActiveJobs.Any(b => string.Equals(b.JobNumber, job6, StringComparison.OrdinalIgnoreCase));
                        bool isClosedStatus = status.Contains("Closed", StringComparison.OrdinalIgnoreCase);
                        if (!includeClosed && isClosedStatus && !isBaseline25)
                        {
                            continue;
                        }

                        DateTime? actDate = null;
                        var rawDate = Col(row, idxActiveDt);
                        if (!string.IsNullOrWhiteSpace(rawDate) &&
                            DateTime.TryParse(rawDate, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dt))
                        {
                            actDate = dt;
                        }

                        UpsertMerged(
                            job6,
                            suf,
                            Col(row, idxClient),
                            Col(row, idxName),
                            string.IsNullOrWhiteSpace(status) ? "Active" : status,
                            Col(row, idxPm),
                            Col(row, idxLoc),
                            Col(row, idxWork),
                            Col(row, idxType),
                            Col(row, idxLsd),
                            Col(row, idxSup),
                            Col(row, idxEst),
                            Col(row, idxContract),
                            Col(row, idxCtrl),
                            Col(row, idxShopChg),
                            Col(row, idxFieldChg),
                            actDate,
                            Col(row, idxEmail),
                            Col(row, idxContact));
                    }
                }
            }
            catch (IOException)
            {
            }
        }

        // Ensure all 25 baseline showcase jobs from ActiveJobsCatalog are always present in hub_jobs
        foreach (var j in Jobs)
        {
            if (!merged.TryGetValue(j.JobNumber, out var rec))
            {
                merged[j.JobNumber] = new HubJobRecord
                {
                    JobNumber = j.JobNumber,
                    ActiveSuffixes = j.PrimaryOrderSuffix == "C" ? "C" : $"C, {j.PrimaryOrderSuffix}",
                    ClientName = j.ClientName,
                    ClientLegalName = j.ClientAutoName,
                    ProjectName = j.SiteName,
                    ProjectManager = j.ProjectManager,
                    ProvinceOrCountry = j.ProvinceOrCountry,
                    RegionSuffix = j.RegionSuffix,
                    PrimaryYard = j.PrimaryYard,
                    ProjectLocation = j.PrimaryYard == "Leduc" ? "Shop Leduc" : "Shop Calgary",
                    SiteName = j.SiteName,
                    Status = "Active",
                    GsidMmtId = j.GsidMmtId,
                    GsidQcprId = j.GsidQcprId,
                    GsidQcpr2Id = j.GsidQcpr2Id,
                    GsidInvId = j.GsidInvId
                };
            }
            else
            {
                if (string.IsNullOrWhiteSpace(rec.GsidMmtId)) rec.GsidMmtId = j.GsidMmtId;
                if (string.IsNullOrWhiteSpace(rec.GsidQcprId)) rec.GsidQcprId = j.GsidQcprId;
                if (string.IsNullOrWhiteSpace(rec.GsidQcpr2Id)) rec.GsidQcpr2Id = j.GsidQcpr2Id;
                if (string.IsNullOrWhiteSpace(rec.GsidInvId)) rec.GsidInvId = j.GsidInvId;
            }
        }

        return merged.Values
            .OrderByDescending(j => j.JobNumber, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IReadOnlyList<ActiveJobDefinition> LoadJobsInternal()
    {
        var gsidMap = ReadGsidMap();
        var jbMetadata = ReadJobBoardBaselineMetadata();
        var yards = new[] { "Shep North", "Shep South", "Fulton", "Leduc" };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<ActiveJobDefinition>();

        foreach (var (jobRaw, manualRaw, autoRaw) in BaselineActiveJobs)
        {
            var jobNumber = JobNumberNormalizer.NormalizeSixDigitJob(jobRaw);
            if (string.IsNullOrWhiteSpace(jobNumber) || !seen.Add(jobNumber))
            {
                continue;
            }

            jbMetadata.TryGetValue(jobNumber, out var jb);

            string clientName = string.IsNullOrWhiteSpace(manualRaw) ? "CNRL" : manualRaw.Trim();
            string clientAuto = !string.IsNullOrWhiteSpace(jb.ClientRaw) && jb.ClientRaw.Length > autoRaw.Length
                ? jb.ClientRaw
                : (string.IsNullOrWhiteSpace(autoRaw) ? clientName : autoRaw.Trim());

            int idx = list.Count;
            var tpl = BomTemplates[idx % BomTemplates.Length];
            string primaryYard = yards[idx % yards.Length];
            string secondaryYard = yards[(idx + 1) % yards.Length];

            // Keep 251078 pinned to Ryan Kallis as canonical baseline; enrich others with Job Board PM when valid
            string pm = string.Equals(jobNumber, "251078", StringComparison.OrdinalIgnoreCase)
                ? "Ryan Kallis"
                : (!string.IsNullOrWhiteSpace(jb.ProjectManager) ? jb.ProjectManager : ProjectManagers[idx % ProjectManagers.Length]);

            string primaryPo = $"{5100 + idx:D4}";
            string secondaryPo = $"{6100 + idx:D4}";

            var region = string.Equals(jobNumber, "251078", StringComparison.OrdinalIgnoreCase)
                ? BuildRegions[0]
                : (jb.RegionSuffix != null && jb.ProvinceOrCountry != null
                    ? (jb.ProvinceOrCountry, jb.RegionSuffix, SiteTemplate: jb.ProjectName ?? BuildRegions[idx % BuildRegions.Length].SiteTemplate)
                    : BuildRegions[idx % BuildRegions.Length]);

            gsidMap.TryGetValue(jobNumber, out var gsid);

            string bomId = $"{tpl.BomId}-J{idx:D2}";
            string heatPrefix = $"HT-{jobNumber}-{idx + 1:D2}";
            string siteName = !string.IsNullOrWhiteSpace(jb.ProjectName)
                ? jb.ProjectName
                : $"{clientName} — {region.SiteTemplate}";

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
                BinLocation: tpl.BinLocation,
                ProvinceOrCountry: region.ProvinceOrCountry,
                RegionSuffix: region.RegionSuffix,
                SiteName: siteName,
                GsidMmtId: gsid.MmtId ?? string.Empty,
                GsidQcprId: gsid.QcprId ?? string.Empty,
                GsidQcpr2Id: gsid.Qcpr2Id ?? string.Empty,
                GsidInvId: gsid.InvId ?? string.Empty));
        }

        return list;
    }

    private static Dictionary<string, (string? ClientRaw, string? ProjectName, string? ProjectManager, string? ProvinceOrCountry, string? RegionSuffix)> ReadJobBoardBaselineMetadata()
    {
        var map = new Dictionary<string, (string? ClientRaw, string? ProjectName, string? ProjectManager, string? ProvinceOrCountry, string? RegionSuffix)>(StringComparer.OrdinalIgnoreCase);
        var path = ResolveDataImportPath("ALSTAR JOB BOARD (ACTIVE) - JOB BOARD DATA.csv");
        if (path == null || !File.Exists(path)) return map;

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var records = InventoryImportService.ReadCsvRecords(reader).ToList();
            int headerIdx = records.FindIndex(r =>
                r.Count > 0 && r[0].Trim().Equals("PROJECT NUMBER", StringComparison.OrdinalIgnoreCase));
            if (headerIdx < 0) return map;

            var h = records[headerIdx].Select(NormalizeHeaderKey).ToList();
            int idxProj = h.FindIndex(x => x == "PROJECT NUMBER");
            int idxClient = h.FindIndex(x => x == "CLIENT");
            int idxName = h.FindIndex(x => x == "PROJECT NAME");
            int idxPm = h.FindIndex(x => x == "PROJECT PM");
            int idxLoc = h.FindIndex(x => x == "PROJECT LOCATION");
            int idxContract = h.FindIndex(x => x == "CONTRACT NUMBER");

            for (int r = headerIdx + 1; r < records.Count; r++)
            {
                var row = records[r];
                var rawProj = idxProj >= 0 && idxProj < row.Count ? row[idxProj].Trim() : string.Empty;
                if (!JobNumberNormalizer.TryParseJobAndSuffix(rawProj, out var job6, out var suf))
                {
                    var rawC = idxContract >= 0 && idxContract < row.Count ? row[idxContract].Trim() : string.Empty;
                    if (!JobNumberNormalizer.TryParseJobAndSuffix(rawC, out job6, out _)) continue;
                }

                string client = idxClient >= 0 && idxClient < row.Count ? JobNumberNormalizer.CleanOptionalText(row[idxClient]) : string.Empty;
                string name = idxName >= 0 && idxName < row.Count ? JobNumberNormalizer.CleanOptionalText(row[idxName]) : string.Empty;
                string pm = idxPm >= 0 && idxPm < row.Count ? JobNumberNormalizer.CleanOptionalText(row[idxPm]) : string.Empty;
                string loc = idxLoc >= 0 && idxLoc < row.Count ? JobNumberNormalizer.CleanOptionalText(row[idxLoc]) : string.Empty;
                var (prov, regSuf) = JobNumberNormalizer.InferRegionFromJobBoardLocation(loc, suf);

                if (!map.TryGetValue(job6, out var existing))
                {
                    map[job6] = (client, name, pm, prov, regSuf);
                }
                else if (JobNumberNormalizer.IsSiteSuffix(regSuf) && existing.RegionSuffix == "A")
                {
                    map[job6] = (existing.ClientRaw, existing.ProjectName, existing.ProjectManager, prov, regSuf);
                }
            }
        }
        catch (IOException)
        {
        }

        return map;
    }

    private static Dictionary<string, (string? MmtId, string? QcprId, string? Qcpr2Id, string? InvId)> ReadGsidMap()
    {
        var map = new Dictionary<string, (string?, string?, string?, string?)>(StringComparer.OrdinalIgnoreCase);
        var path = ResolveDataImportPath("MTS Shared Data - GSID Database.csv");
        if (path == null || !File.Exists(path)) return map;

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
                if (cols.Count >= 1 && !string.IsNullOrWhiteSpace(cols[0]))
                {
                    var job6 = JobNumberNormalizer.NormalizeSixDigitJob(cols[0]);
                    if (!string.IsNullOrWhiteSpace(job6) && !map.ContainsKey(job6))
                    {
                        string mmt = cols.Count > 1 ? cols[1].Trim() : string.Empty;
                        string qcpr = cols.Count > 3 ? cols[3].Trim() : string.Empty;
                        string qcpr2 = cols.Count > 5 ? cols[5].Trim() : string.Empty;
                        string inv = cols.Count > 7 ? cols[7].Trim() : string.Empty;
                        map[job6] = (mmt, qcpr, qcpr2, inv);
                    }
                }
            }
        }
        catch (IOException)
        {
        }

        return map;
    }

    public static string ShortenClientName(string? rawClient)
    {
        if (string.IsNullOrWhiteSpace(rawClient)) return "CNRL";
        var trimmed = rawClient.Trim();
        var upper = trimmed.ToUpperInvariant();
        if (upper.Contains("CENOVUS")) return "Cenovus";
        if (upper.Contains("CONOCO")) return "CONOCO";
        if (upper.Contains("CNRL") || upper.Contains("CANADIAN NATURAL")) return "CNRL";
        if (upper.Contains("ENBRIDGE")) return "Enbridge";
        if (upper.Contains("ALTAGAS")) return "AltaGas";
        if (upper.StartsWith("AOC", StringComparison.Ordinal) || upper.Contains("ATHABASCA")) return "AOC";
        if (upper.Contains("SUNCOR")) return "Suncor";
        if (upper.Contains("STRATHCONA")) return "Strathcona";
        if (upper.Contains("WOOD")) return "Wood Group";
        if (upper == "ALSTAR") return "ALSTAR";
        int coIdx = trimmed.IndexOf(" c/o ", StringComparison.OrdinalIgnoreCase);
        return coIdx > 0 ? trimmed[..coIdx].Trim() : trimmed;
    }

    private static string NormalizeHeaderKey(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        return string.Join(" ", raw.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            .Trim()
            .ToUpperInvariant();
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

    private static string? ResolveDataImportPath(string fileName)
    {
        var candidates = new[]
        {
            Path.Combine(Directory.GetCurrentDirectory(), "Data", "Imports", fileName),
            Path.Combine(AppContext.BaseDirectory, "Data", "Imports", fileName),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Data", "Imports", fileName),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Data", "Imports", fileName)
        };

        foreach (var c in candidates)
        {
            if (File.Exists(c)) return Path.GetFullPath(c);
        }
        return null;
    }
}
