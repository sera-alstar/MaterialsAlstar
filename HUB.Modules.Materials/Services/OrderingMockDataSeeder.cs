using MaterialsAlstar.Models;

namespace MaterialsAlstar.Services;

/// <summary>
/// Deterministic non-structural mock order generator across all 25 active jobs in ActiveJobsCatalog
/// and all 4 yards (Shep North, Shep South, Fulton, Leduc), plus incoming inter-yard BOL orders.
/// </summary>
public static class OrderingMockDataSeeder
{
    public static List<ExpectedOrder> BuildActiveJobsMockOrders(IEnumerable<BillOfLading> seededBols, DateTime refDate)
    {
        var baseDate = refDate.Date;
        var orders = new List<ExpectedOrder>();
        var generatedOrderIds = new List<string>();

        // 1. Vendor ExpectedOrders covering all 25 ActiveJobsCatalog jobs across all 4 yards
        foreach (var job in ActiveJobsCatalog.Jobs)
        {
            int bucket = job.Index % 4;
            DateTime expectedDate;
            bool hasLanded = false;
            DateTime? actualArrival = null;
            string yardStatus;
            string receivingStatus;
            string? stagingLocation = null;

            switch (bucket)
            {
                case 0: // 3-Day Window (In Transit)
                    expectedDate = baseDate;
                    yardStatus = "In Transit";
                    receivingStatus = "Not Received";
                    break;

                case 1: // Past Due (> 1 business day before YesterdayBusinessDay)
                    expectedDate = baseDate.AddDays(-4);
                    yardStatus = "Past Due";
                    receivingStatus = "Not Received";
                    break;

                case 2: // Next Week forecast (always within Mon-Fri NextWeek window)
                    expectedDate = baseDate.AddDays(7);
                    yardStatus = "In Transit";
                    receivingStatus = "Not Received";
                    break;

                default: // Landed in Yard awaiting inspection or OS&D follow-up
                    expectedDate = baseDate;
                    hasLanded = true;
                    actualArrival = baseDate.AddHours(8).AddMinutes(job.Index * 5);
                    yardStatus = "Landed in Yard";
                    receivingStatus = job.Index % 8 == 7 ? "OS&D / Backorder" : "Pending Inspection";
                    stagingLocation = "Walkway";
                    break;
            }

            string purchaserType = job.Index % 4 == 3 ? "CS" : "AS";
            string orderingYardCode = UniqueIdService.ToYardCode(job.PrimaryYard);
            string orderId = UniqueIdService.GenerateOrderId(generatedOrderIds, job.JobNumber, purchaserType, job.PrimaryYard);
            generatedOrderIds.Add(orderId);
            DateTime? nextExpectedReceivingDate = job.Index % 3 == 0 ? expectedDate : null;

            orders.Add(new ExpectedOrder
            {
                OrderId = orderId,
                PurchaserType = purchaserType,
                OrderingYard = orderingYardCode,
                RequestedBy = job.ProjectManager,
                QuoteNumber = $"Q-{job.JobNumber}-{job.Index + 101}",
                NextExpectedReceivingDate = nextExpectedReceivingDate,
                ExpectedFulfillmentDate = expectedDate,
                JobNumber = job.JobNumber,
                OrderSuffix = job.PrimaryOrderSuffix,
                PoNumber = job.PrimaryPoNumber,
                VendorName = job.VendorName,
                PackingSlipNumber = $"PS-{job.PrimaryPoNumber}",
                BolNumber = $"BOL-{job.PrimaryPoNumber}",
                LoadType = job.LoadType,
                OrderDate = expectedDate.AddDays(-14),
                ExpectedDate = expectedDate,
                HasLandedInYard = hasLanded,
                ActualArrivalDate = actualArrival,
                YardStatus = yardStatus,
                ReceivingStatus = receivingStatus,
                StagingLocation = stagingLocation,
                PalletCount = 1 + (job.Index % 2),
                CrateCount = job.Index % 2,
                BoxCount = job.Index % 3,
                ClientName = job.ClientName,
                ProjectManager = job.ProjectManager,
                ShipmentNature = "Vendor PO",
                IsLongLead = job.Index % 5 == 0,
                IsStructural = false,
                DestinationYard = job.PrimaryYard,
                Notes = $"{job.BomId} — {job.ItemDescription} ({job.ClientName})"
            });
        }

        // 2. Incoming Inter-Yard Transfer ExpectedOrders for Signed & Dispatched inter-yard BOLs
        var refYy = (baseDate.Year % 100).ToString("00");
        var completedBolNumbers = ActiveJobsCatalog.GetInterYardTransferTemplates(refYy)
            .Where(t => t.IsCompleted)
            .Select(t => t.BolNumber)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var bol in seededBols)
        {
            if (!string.Equals(bol.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(bol.DestinationYard))
            {
                continue;
            }

            var bolYy = (bol.DateCreated.Year % 100).ToString("00");
            bool isCompleted = completedBolNumbers.Contains(bol.BolNumber) ||
                               ActiveJobsCatalog.GetInterYardTransferTemplates(bolYy)
                                   .Any(t => t.IsCompleted && string.Equals(t.BolNumber, bol.BolNumber, StringComparison.OrdinalIgnoreCase));

            string clientName = UserPersonaService.InferClientForJob(bol.JobNumber) ?? "CNRL";
            var jobDef = ActiveJobsCatalog.FindByJob(bol.JobNumber);

            orders.Add(new ExpectedOrder
            {
                OrderId = string.Empty,
                PurchaserType = "AS",
                OrderingYard = UniqueIdService.ToYardCode(bol.DestinationYard),
                OrderSuffix = bol.OrderSuffix,
                ExpectedFulfillmentDate = isCompleted ? baseDate.AddDays(-1) : baseDate,
                JobNumber = bol.JobNumber,
                PoNumber = bol.BolNumber,
                BolNumber = bol.BolNumber,
                PackingSlipNumber = bol.BolNumber,
                VendorName = $"Alstar Yard Transfer ({bol.OriginYard})",
                LoadType = string.IsNullOrWhiteSpace(bol.Type) ? "Shiploose" : bol.Type,
                OrderDate = bol.DateCreated,
                ExpectedDate = isCompleted ? baseDate.AddDays(-1) : baseDate,
                HasLandedInYard = isCompleted,
                ActualArrivalDate = isCompleted ? baseDate.AddDays(-1).AddHours(14) : null,
                YardStatus = isCompleted ? "Landed in Yard" : "In Transit",
                ReceivingStatus = isCompleted ? "Received" : "Not Received",
                StagingLocation = isCompleted ? "Warehouse Bin: 1A11" : null,
                PalletCount = bol.PalletCount > 0 ? bol.PalletCount : 1,
                CrateCount = bol.CrateCount,
                BoxCount = 0,
                ClientName = clientName,
                ProjectManager = jobDef?.ProjectManager ?? "Ryan Kallis",
                ShipmentNature = "Inter-Yard Transfer",
                IsStructural = false,
                OriginYard = bol.OriginYard,
                DestinationYard = bol.DestinationYard.Trim(),
                SourceBolId = bol.Id,
                Notes = bol.Notes ?? $"Inter-yard shuttle from {bol.OriginYard} to {bol.DestinationYard} on {bol.BolNumber}."
            });
        }

        return orders;
    }
}
