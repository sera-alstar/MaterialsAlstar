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
        var generatedBolNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string yy = (now.Year % 100).ToString("00");

        // 1. All 5 Inter-Yard Transfer Templates (BOL-{Job6}-{Orig}-{Dest}-0001)
        var transferTemplates = ActiveJobsCatalog.GetInterYardTransferTemplates(yy);
        for (int i = 0; i < transferTemplates.Count; i++)
        {
            var tpl = transferTemplates[i];
            generatedBolNumbers.Add(tpl.BolNumber);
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
                OrderSuffix = HUB.Core.Services.JobNumberNormalizer.ResolveYardOrderSuffix(tpl.OriginYard),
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

        // 2. External & Inter-Yard Draft and Ready for Driver BOLs covering ALL 20 remaining non-template jobs (AOxx.BOL110..BOL129)
        // Combined with the 5 shuttle template BOLs (BOL101..105), all 25/25 active jobs from ActiveJobsCatalog are represented.
        var templateJobs = new HashSet<string>(
            transferTemplates.Select(t => t.JobNumber),
            StringComparer.OrdinalIgnoreCase);

        var remainingJobs = ActiveJobsCatalog.Jobs
            .Where(j => !templateJobs.Contains(j.JobNumber))
            .ToList();

        for (int i = 0; i < remainingJobs.Count; i++)
        {
            var job = remainingJobs[i];
            bool isDraft = i % 3 == 0; // Mix of Draft (unstaged) and Ready for Driver (staged)
            bool isInterYard = i % 4 == 1;

            string originYard = job.PrimaryYard;
            string? destYard = isInterYard ? job.SecondaryYard : null;
            string destDept = isInterYard ? "Driver / Inter-Yard" : "Driver / External Client";
            string bolNumber = UniqueIdService.GenerateBolId(generatedBolNumbers, job.JobNumber, originYard, destDept, destYard);
            generatedBolNumbers.Add(bolNumber);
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
                OrderSuffix = job.PrimaryOrderSuffix,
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

    private static string GetYardLeadName(string yard) => yard switch
    {
        "Shep North" => "Marcus Vance",
        "Shep South" => "Elena Rostova",
        "Fulton" => "Devon Brooks",
        "Leduc" => "Tasha Sterling",
        _ => "Aaron Victoria"
    };
}
