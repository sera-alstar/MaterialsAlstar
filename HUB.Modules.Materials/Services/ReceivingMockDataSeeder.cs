using System.Text.Json;
using MaterialsAlstar.Models;
using MaterialsAlstar.ViewModels;

namespace MaterialsAlstar.Services;

public record MockReceivingBundle(ReceivingLogEntry Entry, List<InspectionLineItem> Lines);

/// <summary>
/// Deterministic multi-yard, multi-client receiving seed builder covering all 25 active jobs
/// in <see cref="ActiveJobsCatalog"/> across all 4 yards and all 6 receiving lifecycle states.
/// </summary>
public static class ReceivingMockDataSeeder
{
    private static readonly (string Suffix, string Description, string Unit, string LoadType)[] SecondaryLineTemplates =
    {
        ("GSK", "3\" 600# Spiral Wound Gasket 316L/FG", "EA", "SNG"),
        ("STD", "3/4\" x 4-1/2\" B7 Stud Bolt w/ 2H Nuts", "EA", "SNG"),
        ("FLG", "2\" 600# RF Weld Neck Flange A350-LF2", "EA", "Flanges & Fittings"),
        ("ELB", "4\" 90 Deg LR Elbow Sch 80 WPHY-52", "EA", "Flanges & Fittings")
    };

    private static readonly string[] InspectorNames =
    {
        "Marcus Vance",
        "Elena Rostova",
        "Devon Brooks",
        "Tasha Sterling"
    };

    private static readonly string[] StagingBays =
    {
        "Walkway",
        "1W Pad",
        "2W Pad",
        "Modyard",
        "Warehouse Bin: 1A11"
    };

    public static List<MockReceivingBundle> BuildActiveJobsMockReceiving(DateTime now)
    {
        var bundles = new List<MockReceivingBundle>();
        var jobs = ActiveJobsCatalog.Jobs;

        for (int i = 0; i < jobs.Count; i++)
        {
            var job = jobs[i];
            int yardPosition = job.Index / 4;
            string yardName = job.PrimaryYard;
            string poNumber = job.PrimaryPoNumber;
            string jpKey = job.PrimaryJpKey;
            string inspector = InspectorNames[job.Index % InspectorNames.Length];
            string staging = StagingBays[job.Index % StagingBays.Length];
            DateTime arrival = now.AddHours(-(8 + job.Index * 4));
            var secTpl = SecondaryLineTemplates[job.Index % SecondaryLineTemplates.Length];

            // Distribute all 6 lifecycle statuses across every yard's jobs
            string status = (yardPosition % 6) switch
            {
                0 => "Landed - Pending Inspection",
                1 => "In Inspection",
                2 => "Pending Admin Approval",
                3 => "Approved - Pending QA",
                4 => "Pending Admin Verification",
                _ => "Complete"
            };

            bool isVerified = status != "Pending Admin Verification";
            bool hasStartedInspection = status is "In Inspection" or "Pending Admin Approval" or "Approved - Pending QA" or "Complete";
            bool hasSubmittedInspection = status is "Pending Admin Approval" or "Approved - Pending QA" or "Complete";
            bool isApproved = status is "Approved - Pending QA" or "Complete";
            bool isComplete = status == "Complete";
            bool hasDiscrepancy = status is "In Inspection" or "Pending Admin Approval";
            bool useShortage = (job.Index % 2) == 0;

            decimal line1Qty = Math.Max(4m, Math.Min(12m, job.InitialStockQty / 4m));
            decimal line2Qty = 10m;
            decimal line2ReceivedThisShipment = status switch
            {
                "Landed - Pending Inspection" or "Pending Admin Verification" => 0m,
                _ when hasDiscrepancy && useShortage => line2Qty - 2m,
                _ => line2Qty
            };
            decimal line1ReceivedThisShipment = status is "Landed - Pending Inspection" or "Pending Admin Verification"
                ? 0m
                : line1Qty;

            decimal line1Prev = isApproved ? line1Qty : 0m;
            decimal line2Prev = isApproved ? line2ReceivedThisShipment : 0m;

            string line2Note = !hasDiscrepancy
                ? (isApproved ? "Verified against MTR & packing slip" : string.Empty)
                : (useShortage
                    ? "Short 2 EA vs packing slip during physical count"
                    : "Damaged sealing face noticed during yard receiving");

            var line1 = new InspectionLineItem
            {
                Id = 0,
                ReceivingLogEntryId = 0,
                JpKey = jpKey,
                PoNumber = poNumber,
                PoLineNumber = "1",
                BomId = job.BomId,
                ItemDescription = job.ItemDescription,
                QuantityOrdered = line1Qty,
                QuantityPreviouslyReceived = line1Prev,
                QuantityDue = Math.Max(0m, line1Qty - line1Prev),
                UnitOfMeasure = job.Unit,
                IsDescriptionMatched = hasStartedInspection,
                QuantityReceivedThisShipment = line1ReceivedThisShipment,
                HeatNumber = $"{job.HeatPrefix}-R1",
                SerialNumber = $"SN-{job.JobNumber}-01",
                StorageLocation = job.BinLocation,
                Notes = hasStartedInspection ? "Tag & heat verified" : string.Empty,
                HasError = false
            };

            var line2 = new InspectionLineItem
            {
                Id = 0,
                ReceivingLogEntryId = 0,
                JpKey = jpKey,
                PoNumber = poNumber,
                PoLineNumber = "2",
                BomId = $"{secTpl.Suffix}-{job.JobNumber}",
                ItemDescription = secTpl.Description,
                QuantityOrdered = line2Qty,
                QuantityPreviouslyReceived = line2Prev,
                QuantityDue = Math.Max(0m, line2Qty - line2Prev),
                UnitOfMeasure = secTpl.Unit,
                IsDescriptionMatched = hasStartedInspection,
                QuantityReceivedThisShipment = line2ReceivedThisShipment,
                HeatNumber = $"{job.HeatPrefix}-R2",
                SerialNumber = string.Empty,
                StorageLocation = hasDiscrepancy && !useShortage ? "Quarantine" : staging,
                Notes = line2Note,
                HasError = hasDiscrepancy
            };

            var lines = new List<InspectionLineItem> { line1, line2 };

            string? draftJson = null;
            if (hasStartedInspection)
            {
                var dtos = lines.Select(l => new ReceivingLogViewModel.InspectionLineDto
                {
                    PoLineNumber = l.PoLineNumber,
                    BomId = l.BomId,
                    ItemDescription = l.ItemDescription,
                    QuantityOrdered = l.QuantityOrdered,
                    QuantityPreviouslyReceived = l.QuantityPreviouslyReceived,
                    QuantityDue = l.QuantityDue,
                    QuantityReceivedThisShipment = l.QuantityReceivedThisShipment,
                    UnitOfMeasure = l.UnitOfMeasure,
                    IsDescriptionMatched = l.IsDescriptionMatched,
                    HeatNumber = l.HeatNumber,
                    SerialNumber = l.SerialNumber,
                    StorageLocation = l.StorageLocation,
                    Notes = l.Notes,
                    HasError = l.HasError
                }).ToList();

                draftJson = JsonSerializer.Serialize(dtos);
            }

            var entry = new ReceivingLogEntry
            {
                Id = 0,
                JpKey = jpKey,
                JobNumber = job.JobNumber,
                OrderSuffix = job.PrimaryOrderSuffix,
                PoNumber = poNumber,
                VendorName = job.VendorName,
                PackingSlipNumber = $"PS-{job.JobNumber}-{poNumber}",
                BolNumber = $"BOL-{poNumber}",
                PalletCount = 1 + (job.Index % 3),
                CrateCount = job.Index % 2,
                BoxCount = 2 + (job.Index % 4),
                LoadType = job.LoadType,
                StagingLocation = staging,
                ArrivalDateTime = arrival,
                Status = status,
                IsAdminVerified = isVerified,
                AdminVerifiedBy = isVerified ? "Materials Admin" : null,
                AdminVerifiedAt = isVerified ? arrival.AddMinutes(20) : null,
                ClientName = job.ClientName,
                ProjectManager = job.ProjectManager,
                ReceiverName = hasStartedInspection ? inspector : null,
                Unloader = "Yard Crew",
                RecId = $"REC-{5100 + job.Index}",
                MrrNumber = isComplete ? $"MRR-{job.JobNumber}-{poNumber}" : null,
                MaterialsMtrCheck = isComplete ? "Complete" : (isApproved ? "Pending" : null),
                QcMtrCheck = isComplete ? "Complete" : (isApproved ? "Pending" : null),
                ReceiveStartTime = hasStartedInspection ? arrival.AddMinutes(35) : null,
                ReceiveEndTime = hasSubmittedInspection ? arrival.AddMinutes(75) : null,
                ReceivingCompletedAt = isApproved ? arrival.AddMinutes(95) : null,
                InspectionDraftJson = draftJson,
                InspectionNotes = hasDiscrepancy
                    ? $"Flagged line 2 discrepancy ({(useShortage ? "Quantity Shortage" : "Damaged Goods")}) for {job.JobNumber}."
                    : (isApproved ? $"All lines verified for {job.JobNumber} ({job.ClientName})." : null),
                Notes = isVerified
                    ? $"{job.ClientName} {job.JobNumber} dock check-in at {yardName}."
                    : $"Unscheduled driver arrival at {yardName} pending admin verification for {job.ClientName} {job.JobNumber}.",
                YardName = yardName
            };

            bundles.Add(new MockReceivingBundle(entry, lines));
        }

        // Add completed inter-yard transfer receipt for BOL-251071-F-SN-0001 (Fulton -> Shep North, Suncor 251071)
        var completedTemplate = ActiveJobsCatalog
            .GetInterYardTransferTemplates(now.ToString("yy"))
            .FirstOrDefault(t => t.IsCompleted);

        if (completedTemplate != null)
        {
            var destSuffix = HUB.Core.Services.JobNumberNormalizer.ResolveYardOrderSuffix(completedTemplate.OriginYard);
            var xferJpKey = HUB.Core.Services.JobNumberNormalizer.BuildJpKey(completedTemplate.JobNumber, destSuffix, completedTemplate.BolNumber);
            var xferArrival = now.AddDays(-2);
            var xferJobDef = ActiveJobsCatalog.FindByJob(completedTemplate.JobNumber);

            var xferLine = new InspectionLineItem
            {
                Id = 0,
                ReceivingLogEntryId = 0,
                JpKey = xferJpKey,
                PoNumber = completedTemplate.BolNumber,
                PoLineNumber = "1",
                BomId = completedTemplate.BomId,
                ItemDescription = completedTemplate.Description,
                QuantityOrdered = completedTemplate.Quantity,
                QuantityPreviouslyReceived = completedTemplate.Quantity,
                QuantityDue = 0m,
                UnitOfMeasure = completedTemplate.Unit,
                IsDescriptionMatched = true,
                QuantityReceivedThisShipment = completedTemplate.Quantity,
                HeatNumber = completedTemplate.HeatNumber,
                SerialNumber = string.Empty,
                StorageLocation = completedTemplate.SourceLocation,
                Notes = "Inter-yard transfer received complete",
                HasError = false
            };

            var xferLines = new List<InspectionLineItem> { xferLine };
            var xferDraftJson = JsonSerializer.Serialize(xferLines.Select(l => new ReceivingLogViewModel.InspectionLineDto
            {
                PoLineNumber = l.PoLineNumber,
                BomId = l.BomId,
                ItemDescription = l.ItemDescription,
                QuantityOrdered = l.QuantityOrdered,
                QuantityPreviouslyReceived = l.QuantityPreviouslyReceived,
                QuantityDue = l.QuantityDue,
                QuantityReceivedThisShipment = l.QuantityReceivedThisShipment,
                UnitOfMeasure = l.UnitOfMeasure,
                IsDescriptionMatched = l.IsDescriptionMatched,
                HeatNumber = l.HeatNumber,
                SerialNumber = l.SerialNumber,
                StorageLocation = l.StorageLocation,
                Notes = l.Notes,
                HasError = l.HasError
            }).ToList());

            var xferEntry = new ReceivingLogEntry
            {
                Id = 0,
                JpKey = xferJpKey,
                JobNumber = completedTemplate.JobNumber,
                OrderSuffix = destSuffix,
                PoNumber = completedTemplate.BolNumber,
                VendorName = $"Alstar Yard Transfer ({completedTemplate.OriginYard})",
                PackingSlipNumber = completedTemplate.BolNumber,
                BolNumber = completedTemplate.BolNumber,
                PalletCount = 1,
                CrateCount = 0,
                BoxCount = 1,
                LoadType = completedTemplate.Category,
                StagingLocation = completedTemplate.SourceLocation,
                ArrivalDateTime = xferArrival,
                Status = "Complete",
                IsAdminVerified = true,
                AdminVerifiedBy = "Materials Admin",
                AdminVerifiedAt = xferArrival.AddMinutes(15),
                ClientName = completedTemplate.ClientName,
                ProjectManager = xferJobDef?.ProjectManager ?? "Ryan Kallis",
                ReceiverName = "Marcus Vance",
                Unloader = "Yard Crew",
                RecId = "REC-BOL105",
                MrrNumber = $"MRR-{completedTemplate.JobNumber}-{completedTemplate.BolNumber}",
                MaterialsMtrCheck = "Complete",
                QcMtrCheck = "Complete",
                ReceiveStartTime = xferArrival.AddMinutes(20),
                ReceiveEndTime = xferArrival.AddMinutes(45),
                ReceivingCompletedAt = xferArrival.AddMinutes(55),
                InspectionDraftJson = xferDraftJson,
                InspectionNotes = $"Completed inter-yard shuttle from {completedTemplate.OriginYard} to {completedTemplate.DestinationYard}.",
                Notes = $"Completed inter-yard transfer receipt ({completedTemplate.BolNumber}) from {completedTemplate.OriginYard} to {completedTemplate.DestinationYard}.",
                YardName = completedTemplate.DestinationYard,
                OriginYard = completedTemplate.OriginYard
            };

            bundles.Add(new MockReceivingBundle(xferEntry, xferLines));
        }

        return bundles;
    }
}
