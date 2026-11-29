using MaterialsAlstar.Models;

namespace MaterialsAlstar.Services;

/// <summary>
/// Deterministic mock data seeder for Shipping Logs across all 25 active client jobs
/// from ActiveJobsCatalog and all 4 Alstar yards (Shep North, Shep South, Fulton, Leduc).
/// </summary>
public static class ShippingMockDataSeeder
{
    private const string DemoSignatureDataUrl =
        "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

    public static List<BillOfLading> BuildActiveJobsMockBols(DateTime now)
    {
        var bols = new List<BillOfLading>();
        string yy = (now.Year % 100).ToString("00");

        // 1. All 5 Inter-Yard Transfer Templates (AOxx.BOL101..BOL105)
        var transferTemplates = ActiveJobsCatalog.GetInterYardTransferTemplates(yy);
        for (int i = 0; i < transferTemplates.Count; i++)
        {
            var tpl = transferTemplates[i];
            DateTime created = tpl.IsCompleted
                ? now.AddDays(-5)
                : now.AddHours(-(i + 1) * 4);

            string shipper = GetYardLeadName(tpl.OriginYard);
            string bolType = i % 2 == 0 ? "Shiploose" : "Assembly";
            string kittedLoc = i % 2 == 0 ? "Pallet 1" : "Crate 1";

            var bol = new BillOfLading
            {
                Id = 0,
                BolNumber = tpl.BolNumber,
                JobNumber = tpl.JobNumber,
                OriginYard = tpl.OriginYard,
                DestinationYard = tpl.DestinationYard,
                ControlNumber = $"{tpl.Priority}0{i + 1}A",
                ShipFrom = $"Alstar Group - {tpl.OriginYard} Yard\n8700 Venture Ave\nCalgary, AB T3S 0A2",
                ShipTo = $"Alstar Group - {tpl.DestinationYard} Yard",
                BatchId = 101 + i,
                Priorities = tpl.Priority,
                Type = bolType,
                Kitter = shipper,
                PalletCount = kittedLoc.StartsWith("Pallet", StringComparison.OrdinalIgnoreCase) ? 1 : 0,
                CrateCount = kittedLoc.StartsWith("Crate", StringComparison.OrdinalIgnoreCase) ? 1 : 0,
                DateCreated = created,
                Status = "Signed & Dispatched",
                CarrierName = "Alstar Fleet Shuttle",
                DriverName = $"Driver {(i + 1):D2}",
                TruckNumber = $"Unit {401 + i}",
                ShipperSignedBy = shipper,
                DriverSignedAt = created.AddMinutes(35),
                DriverSignatureDataUrl = DemoSignatureDataUrl,
                InventoryStaged = true,
                InventoryDeducted = true,
                Notes = tpl.IsCompleted
                    ? $"Completed inter-yard shuttle ({tpl.ClientName} {tpl.JobNumber}) from {tpl.OriginYard} to {tpl.DestinationYard}."
                    : $"Active in-transit inter-yard shuttle ({tpl.ClientName} {tpl.JobNumber}) from {tpl.OriginYard} to {tpl.DestinationYard}.",
                LineItems = new List<BolLineItem>
                {
                    new BolLineItem
                    {
                        Id = 0,
                        BillOfLadingId = 0,
                        BolNumber = tpl.BolNumber,
                        BomId = tpl.BomId,
                        Description = tpl.Description,
                        Category = tpl.Category,
                        Quantity = tpl.Quantity,
                        Unit = tpl.Unit,
                        HeatNumber = tpl.HeatNumber,
                        SourceLocation = tpl.SourceLocation,
                        KittedLocation = kittedLoc,
                        Notes = $"Inter-yard shuttle line for {tpl.JobNumber}"
                    }
                }
            };

            bols.Add(bol);
        }

        // 2. External & Inter-Yard Draft and Ready for Driver BOLs (AOxx.BOL110..BOL125)
        // Select 16 jobs covering all 7 clients (CONOCO, Enbridge, CNRL, Cenovus, AltaGas, AOC, Suncor) across all 4 yards.
        var allJobs = ActiveJobsCatalog.Jobs;
        var selectedJobs = SelectRepresentativeJobs(allJobs, 16);

        for (int i = 0; i < selectedJobs.Count; i++)
        {
            var job = selectedJobs[i];
            int bolSeq = 110 + i;
            string bolNumber = $"AO{yy}.BOL{bolSeq:D3}";
            // Keep Suncor (251071C, already used by BOL105) as Draft so Fulton's BOL105 stock numbers remain exact
            bool isDraft = i % 3 == 0 || string.Equals(job.JobNumber, "251071C", StringComparison.OrdinalIgnoreCase);
            bool isInterYard = i % 4 == 1;

            string originYard = job.PrimaryYard;
            string? destYard = isInterYard ? job.SecondaryYard : null;
            string shipTo = isInterYard
                ? $"Alstar Group - {destYard} Yard"
                : $"{job.ClientAutoName} — Field Site ({job.JobNumber})";

            string bolType = i % 2 == 0 ? "Shiploose" : "Assembly";
            string kittedLoc = i % 2 == 0 ? "Pallet 1" : "Crate 1";
            decimal shipQty = Math.Max(1m, Math.Min(4m, Math.Floor(job.InitialStockQty * 0.15m))); // <= 15% of InitialStockQty
            string shipper = GetYardLeadName(originYard);
            string priority = $"{101 + (i % 6)}";

            var bol = new BillOfLading
            {
                Id = 0,
                BolNumber = bolNumber,
                JobNumber = job.JobNumber,
                OriginYard = originYard,
                DestinationYard = destYard,
                ControlNumber = $"{priority}{i + 1:D2}B",
                ShipFrom = $"Alstar Group - {originYard} Yard\n8700 Venture Ave\nCalgary, AB T3S 0A2",
                ShipTo = shipTo,
                BatchId = 200 + i,
                Priorities = priority,
                Type = bolType,
                Kitter = shipper,
                PalletCount = kittedLoc.StartsWith("Pallet", StringComparison.OrdinalIgnoreCase) ? 1 : 0,
                CrateCount = kittedLoc.StartsWith("Crate", StringComparison.OrdinalIgnoreCase) ? 1 : 0,
                DateCreated = now.AddHours(-(i + 1) * 2),
                Status = isDraft ? "Draft" : "Ready for Driver",
                InventoryStaged = !isDraft,
                InventoryDeducted = false,
                Notes = isDraft
                    ? $"Draft kitting manifest for {job.ClientName} {job.JobNumber} at {originYard}."
                    : (isInterYard
                        ? $"Staged inter-yard transfer for {job.ClientName} {job.JobNumber} ({originYard} -> {destYard})."
                        : $"Staged client shipment for {job.ClientName} {job.JobNumber} from {originYard}."),
                LineItems = new List<BolLineItem>
                {
                    new BolLineItem
                    {
                        Id = 0,
                        BillOfLadingId = 0,
                        BolNumber = bolNumber,
                        BomId = job.BomId,
                        Description = job.ItemDescription,
                        Category = job.Category,
                        Quantity = shipQty,
                        Unit = job.Unit,
                        HeatNumber = $"{job.HeatPrefix}-A",
                        SourceLocation = job.BinLocation,
                        KittedLocation = kittedLoc,
                        Notes = $"{job.ClientName} {job.JobNumber} kitted from {job.BinLocation}"
                    }
                }
            };

            bols.Add(bol);
        }

        return bols;
    }

    private static List<ActiveJobDefinition> SelectRepresentativeJobs(IReadOnlyList<ActiveJobDefinition> jobs, int targetCount)
    {
        var selected = new List<ActiveJobDefinition>();
        var addedJobNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var templateJobs = new HashSet<string>(
            ActiveJobsCatalog.GetInterYardTransferTemplates("26").Select(t => t.JobNumber),
            StringComparer.OrdinalIgnoreCase);

        // First guarantee at least one job per client across all clients, preferring non-template jobs
        // so inter-yard showcase templates (e.g. 261037C CONOCO 64 -> 54) keep exact demo quantities.
        foreach (var client in ActiveJobsCatalog.AllClients)
        {
            var match = jobs.FirstOrDefault(j =>
                            string.Equals(j.ClientName, client, StringComparison.OrdinalIgnoreCase) &&
                            !templateJobs.Contains(j.JobNumber) &&
                            !addedJobNumbers.Contains(j.JobNumber))
                        ?? jobs.FirstOrDefault(j =>
                            string.Equals(j.ClientName, client, StringComparison.OrdinalIgnoreCase) &&
                            !addedJobNumbers.Contains(j.JobNumber));

            if (match != null && selected.Count < targetCount)
            {
                selected.Add(match);
                addedJobNumbers.Add(match.JobNumber);
            }
        }

        // Fill remaining slots with non-template jobs across all 4 yards
        foreach (var job in jobs.Where(j => !templateJobs.Contains(j.JobNumber)))
        {
            if (selected.Count >= targetCount) break;
            if (addedJobNumbers.Add(job.JobNumber))
            {
                selected.Add(job);
            }
        }

        return selected;
    }

    private static string GetYardLeadName(string yard) => yard switch
    {
        "Shep North" => "Marcus Vance",
        "Shep South" => "Elena Rostova",
        "Fulton" => "Devon Brooks",
        "Leduc" => "Tasha Sterling",
        _ => "Aaron Victoria"
    };
}
