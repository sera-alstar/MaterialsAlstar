using System.Text.Json;
using MaterialsAlstar.Models;

namespace MaterialsAlstar.Services;

/// <summary>
/// Deterministic mock data seeder for Error Log discrepancies across all 25 active non-structural jobs,
/// all 7 clients, all 4 yards, all 6 Ball-in-Court workflow stages, and bi-directional inter-yard transfers.
/// </summary>
public static class ErrorLogMockDataSeeder
{
    private static readonly string[] BallInCourtStages =
    {
        "Recognized",
        "Materials / QA Admin",
        "Project Manager",
        "Vendor",
        "Client",
        "Resolved"
    };

    private static readonly (string ErrorType, string Severity, string DetailTemplate)[] DiscrepancyTemplates =
    {
        ("Failed Chem", "High", "PMI / spectrometer check showed carbon equivalent above spec limit for {0} ({1})."),
        ("Not on Approved Manufacturer List (AML)", "High", "Manufacturer stamp on {0} ({1}) is not on client AML; concession or RMA required."),
        ("Damaged Goods", "High", "Physical flange face / bevel damage observed on {0} ({1}) during yard offload."),
        ("Missing MTR / Paperwork", "Medium", "Mill Test Report (EN 10204 3.1) missing from packing slip packet for {0} ({1})."),
        ("Spec / Quality Issue", "High", "Coating / NDE visual inspection failed acceptance criteria on {0} ({1})."),
        ("Description Mismatch", "Medium", "Received heat/rating markings on {0} ({1}) differ from PO BOM specification."),
        ("Quantity Overage", "Low", "Received extra units beyond PO due quantity for {0} ({1}); held pending PO amendment."),
        ("Quantity Shortage", "High", "Short shipment reported on {0} ({1}); vendor backorder follow-up required."),
        ("Admin Audit Return", "Medium", "Returned by Materials Admin for heat number and bin re-verification on {0} ({1}).")
    };

    private static readonly string[] ResolutionDispositions =
    {
        "Approved for Use",
        "Approved on Deviation",
        "Replacements Shipped",
        "Return to Vendor (RMA)",
        "Vendor Credit / SCM Adjusted",
        "Sent for Repair"
    };

    public static List<InspectionError> BuildActiveJobsMockErrors(
        IEnumerable<ReceivingLogEntry> seededEntries,
        IEnumerable<MaterialItem> seededQuarantineMaterials,
        DateTime now)
    {
        var errors = new List<InspectionError>();
        var entriesList = (seededEntries ?? Enumerable.Empty<ReceivingLogEntry>()).ToList();
        var quarantineList = (seededQuarantineMaterials ?? Enumerable.Empty<MaterialItem>())
            .Where(m => string.Equals(m.TransactionType, "Quarantine", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var coveredJobs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var coveredJpKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var claimedQuarantines = new HashSet<MaterialItem>();

        // 1. Dynamically link to seeded in-progress ReceivingLogEntry records whose status/notes indicate discrepancies
        //    (Skip 251078C to avoid duplicating already-seeded baseline 251078C errors)
        var discrepancyEntries = entriesList.Where(e =>
            !IsBaseline251078(e.JobNumber) &&
            (string.Equals(e.Status, "In Inspection", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(e.Status, "Pending Admin Approval", StringComparison.OrdinalIgnoreCase) ||
             ContainsDiscrepancyKeyword(e.Notes) ||
             ContainsDiscrepancyKeyword(e.InspectionNotes)));

        int seq = 0;
        foreach (var entry in discrepancyEntries)
        {
            if (string.IsNullOrWhiteSpace(entry.JobNumber)) continue;
            if (!coveredJpKeys.Add(entry.JpKey)) continue;

            var jobDef = ActiveJobsCatalog.FindByJob(entry.JobNumber);
            var stage = BallInCourtStages[seq % (BallInCourtStages.Length - 1)]; // Active stages for in-progress receiving
            var tpl = DiscrepancyTemplates[seq % DiscrepancyTemplates.Length];
            var matchedQuarantine = FindMatchingQuarantine(entry.JobNumber, entry.YardName, entry.PackingSlipNumber, entry.PoNumber, quarantineList, claimedQuarantines);

            var heatNumber = matchedQuarantine?.HeatNumber
                ?? (jobDef != null ? $"{jobDef.HeatPrefix}-ERR{seq + 1:D2}" : $"HT-ERR-{seq + 1:D3}");
            var itemDesc = matchedQuarantine?.Description
                ?? jobDef?.ItemDescription
                ?? $"{entry.LoadType} Line Item";
            var bomId = matchedQuarantine?.BomId ?? jobDef?.BomId ?? $"BOM-{entry.PoNumber}";

            var isShortage = string.Equals(tpl.ErrorType, "Quantity Shortage", StringComparison.OrdinalIgnoreCase);
            var err = new InspectionError
            {
                ReceivingLogEntryId = entry.Id,
                JpKey = entry.JpKey,
                JobNumber = entry.JobNumber,
                PoNumber = entry.PoNumber,
                VendorName = entry.VendorName,
                PackingSlipNumber = entry.PackingSlipNumber,
                InspectorName = entry.ReceiverName ?? "Yard Inspector",
                ArrivalDate = entry.ArrivalDateTime,
                DateInspected = entry.ReceiveEndTime ?? entry.ReceiveStartTime ?? now.AddHours(-(seq + 1)),
                IsQcChecked = !string.Equals(tpl.ErrorType, "Failed Chem", StringComparison.OrdinalIgnoreCase),
                QcCheckedAt = !string.Equals(tpl.ErrorType, "Failed Chem", StringComparison.OrdinalIgnoreCase) ? now.AddHours(-1) : null,
                IsSubmittedToScm = seq % 3 == 0,
                ScmSubmittedAt = seq % 3 == 0 ? now.AddHours(-2) : null,
                ErrorType = tpl.ErrorType,
                ErrorDescription = !string.IsNullOrWhiteSpace(entry.InspectionNotes)
                    ? entry.InspectionNotes
                    : string.Format(tpl.DetailTemplate, itemDesc, heatNumber),
                Severity = tpl.Severity,
                AffectedLineNumber = "1.00",
                BomId = bomId,
                ItemDescription = itemDesc,
                HeatNumber = heatNumber,
                QuantityOrdered = 12m,
                QuantityDue = 12m,
                QuantityReceived = isShortage ? 9m : (matchedQuarantine?.QuantityReceived ?? 4m),
                BallInCourt = stage,
                Status = stage is "Project Manager" or "Vendor" or "Client" ? "In Review" : "Open",
                IsResolved = false,
                YardName = string.IsNullOrWhiteSpace(entry.YardName) ? "Shep North" : entry.YardName.Trim(),
                OriginYard = string.IsNullOrWhiteSpace(entry.OriginYard) ? null : entry.OriginYard.Trim(),
                SourceBolId = entry.SourceBolId,
                QuarantineMaterialItemId = matchedQuarantine != null && matchedQuarantine.Id > 0 ? matchedQuarantine.Id : null,
                IsQuarantinedInInventory = matchedQuarantine != null,
                RoutingHistoryJson = BuildRoutingHistoryJson(
                    stage,
                    entry.ReceiverName ?? "Yard Inspector",
                    jobDef?.ProjectManager ?? "Ryan Kallis",
                    entry.VendorName,
                    jobDef?.ClientName ?? "CNRL",
                    null,
                    now.AddHours(-(seq + 4))),
                CreatedAt = now.AddHours(-(seq + 2))
            };

            if (matchedQuarantine != null)
            {
                claimedQuarantines.Add(matchedQuarantine);
            }

            coveredJobs.Add(entry.JobNumber);
            errors.Add(err);
            seq++;
        }

        // 2. Ensure ALL remaining ActiveJobsCatalog jobs (excluding 251078C) have realistic OS&D errors
        //    spanning all 6 Ball-in-Court workflow stages, all 7 clients, and all 4 yards
        foreach (var job in ActiveJobsCatalog.Jobs)
        {
            if (IsBaseline251078(job.JobNumber) || coveredJobs.Contains(job.JobNumber))
            {
                continue;
            }

            var stage = BallInCourtStages[seq % BallInCourtStages.Length];
            var tpl = DiscrepancyTemplates[seq % DiscrepancyTemplates.Length];
            bool isResolved = string.Equals(stage, "Resolved", StringComparison.OrdinalIgnoreCase);
            string? resolutionAction = isResolved ? ResolutionDispositions[seq % ResolutionDispositions.Length] : null;
            string poNumber = job.SecondaryPoNumber;
            string jpKey = job.SecondaryJpKey;
            string packingSlip = $"PS-{job.JobNumber}-{poNumber}";

            var matchedQuarantine = FindMatchingQuarantine(job.JobNumber, job.PrimaryYard, packingSlip, poNumber, quarantineList, claimedQuarantines);
            var heatNumber = matchedQuarantine?.HeatNumber ?? $"{job.HeatPrefix}-Q{seq + 1:D2}";
            var isShortage = string.Equals(tpl.ErrorType, "Quantity Shortage", StringComparison.OrdinalIgnoreCase);

            var linkedEntry = entriesList.FirstOrDefault(e =>
                string.Equals(e.JobNumber, job.JobNumber, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.YardName, job.PrimaryYard, StringComparison.OrdinalIgnoreCase));

            var err = new InspectionError
            {
                ReceivingLogEntryId = linkedEntry?.Id ?? 0,
                JpKey = jpKey,
                JobNumber = job.JobNumber,
                PoNumber = poNumber,
                VendorName = job.VendorName,
                PackingSlipNumber = linkedEntry?.PackingSlipNumber ?? packingSlip,
                InspectorName = GetYardLeadName(job.PrimaryYard),
                ArrivalDate = now.AddDays(-(seq % 5 + 1)),
                DateInspected = now.AddHours(-(seq + 3)),
                IsQcChecked = isResolved || seq % 2 == 0,
                QcCheckedAt = (isResolved || seq % 2 == 0) ? now.AddHours(-(seq + 2)) : null,
                QcNotes = isResolved ? "QA disposition closed" : "Awaiting final QA sign-off",
                IsSubmittedToScm = isResolved || seq % 3 == 0,
                ScmSubmittedAt = (isResolved || seq % 3 == 0) ? now.AddHours(-(seq + 1)) : null,
                ErrorType = tpl.ErrorType,
                ErrorDescription = string.Format(tpl.DetailTemplate, job.ItemDescription, heatNumber),
                Severity = tpl.Severity,
                AffectedLineNumber = "1.00",
                BomId = job.BomId,
                ItemDescription = job.ItemDescription,
                HeatNumber = heatNumber,
                QuantityOrdered = job.InitialStockQty,
                QuantityDue = job.InitialStockQty,
                QuantityReceived = isShortage ? Math.Max(1m, job.InitialStockQty - 4m) : (matchedQuarantine?.QuantityReceived ?? 3m),
                BallInCourt = stage,
                Status = isResolved ? "Resolved" : (stage is "Project Manager" or "Vendor" or "Client" ? "In Review" : "Open"),
                IsResolved = isResolved,
                ResolvedAt = isResolved ? now.AddHours(-1) : null,
                ResolvedBy = isResolved ? job.ProjectManager : null,
                ResolutionAction = resolutionAction,
                ResolutionNotes = isResolved ? $"Closed via {resolutionAction} for {job.ClientName} job {job.JobNumber}." : null,
                YardName = job.PrimaryYard,
                OriginYard = null,
                QuarantineMaterialItemId = (!isResolved && matchedQuarantine != null && matchedQuarantine.Id > 0) ? matchedQuarantine.Id : null,
                IsQuarantinedInInventory = !isResolved && matchedQuarantine != null,
                RoutingHistoryJson = BuildRoutingHistoryJson(
                    stage,
                    GetYardLeadName(job.PrimaryYard),
                    job.ProjectManager,
                    job.VendorName,
                    job.ClientName,
                    resolutionAction,
                    now.AddDays(-(seq % 5 + 1))),
                CreatedAt = now.AddHours(-(seq + 4))
            };

            if (!isResolved && matchedQuarantine != null)
            {
                claimedQuarantines.Add(matchedQuarantine);
            }

            coveredJobs.Add(job.JobNumber);
            coveredJpKeys.Add(jpKey);
            errors.Add(err);
            seq++;
        }

        // 3. Seed active bi-directional Inter-Yard Transfer Discrepancies across all 4 yards
        //    (Fulton -> Leduc, Shep South -> Fulton, Leduc -> Shep North, Shep North -> Shep South)
        string yy = now.ToString("yy");
        var interYardTemplates = ActiveJobsCatalog.GetInterYardTransferTemplates(yy)
            .Where(t => !t.IsCompleted)
            .ToList();

        var interYardStages = new[] { "Materials / QA Admin", "Project Manager", "Vendor", "Client" };
        for (int i = 0; i < interYardTemplates.Count; i++)
        {
            var t = interYardTemplates[i];
            var xferJpKey = $"{t.JobNumber}-XFER-{i + 1:D2}";
            if (!coveredJpKeys.Add(xferJpKey)) continue;

            if (errors.Any(e =>
                !string.IsNullOrWhiteSpace(e.OriginYard) &&
                string.Equals(e.OriginYard, t.OriginYard, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.YardName, t.DestinationYard, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.JobNumber, t.JobNumber, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var matchedEntry = entriesList.FirstOrDefault(e =>
                string.Equals(e.OriginYard, t.OriginYard, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.YardName, t.DestinationYard, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.JobNumber, t.JobNumber, StringComparison.OrdinalIgnoreCase));

            var matchedQuarantine = FindMatchingQuarantine(t.JobNumber, t.DestinationYard, t.BolNumber, t.BolNumber, quarantineList, claimedQuarantines);
            var stage = interYardStages[i % interYardStages.Length];
            var jobDef = ActiveJobsCatalog.FindByJob(t.JobNumber);

            var xferErr = new InspectionError
            {
                ReceivingLogEntryId = matchedEntry?.Id ?? 0,
                JpKey = xferJpKey,
                JobNumber = t.JobNumber,
                PoNumber = t.BolNumber,
                VendorName = $"Alstar Yard Transfer ({t.OriginYard})",
                PackingSlipNumber = t.BolNumber,
                InspectorName = GetYardLeadName(t.DestinationYard),
                ArrivalDate = now.AddHours(-(i + 3)),
                DateInspected = now.AddHours(-(i + 2)),
                IsQcChecked = i % 2 == 0,
                QcCheckedAt = i % 2 == 0 ? now.AddHours(-(i + 1)) : null,
                IsSubmittedToScm = false,
                ErrorType = i % 2 == 0 ? "Damaged Goods" : "Missing MTR / Paperwork",
                ErrorDescription = i % 2 == 0
                    ? $"Inter-yard shuttle {t.BolNumber} from {t.OriginYard} arrived at {t.DestinationYard} with transit damage on {t.Description} ({t.HeatNumber})."
                    : $"Inter-yard shuttle {t.BolNumber} from {t.OriginYard} arrived at {t.DestinationYard} missing MTR packet for {t.Description} ({t.HeatNumber}).",
                Severity = "High",
                AffectedLineNumber = "1.00",
                BomId = t.BomId,
                ItemDescription = t.Description,
                HeatNumber = t.HeatNumber,
                QuantityOrdered = t.Quantity,
                QuantityDue = t.Quantity,
                QuantityReceived = 1m,
                BallInCourt = stage,
                Status = stage == "Materials / QA Admin" ? "Open" : "In Review",
                IsResolved = false,
                YardName = t.DestinationYard,
                OriginYard = t.OriginYard,
                SourceBolId = matchedEntry?.SourceBolId,
                QuarantineMaterialItemId = matchedQuarantine != null && matchedQuarantine.Id > 0 ? matchedQuarantine.Id : null,
                IsQuarantinedInInventory = matchedQuarantine != null,
                RoutingHistoryJson = BuildRoutingHistoryJson(
                    stage,
                    GetYardLeadName(t.DestinationYard),
                    jobDef?.ProjectManager ?? "Ryan Kallis",
                    $"{t.OriginYard} Dispatch",
                    t.ClientName,
                    null,
                    now.AddHours(-(i + 3))),
                CreatedAt = now.AddHours(-(i + 2))
            };

            if (matchedQuarantine != null)
            {
                claimedQuarantines.Add(matchedQuarantine);
            }

            errors.Add(xferErr);
        }

        return errors;
    }

    private static bool IsBaseline251078(string? jobNumber)
    {
        if (string.IsNullOrWhiteSpace(jobNumber)) return false;
        var clean = jobNumber.Trim();
        return string.Equals(clean, "251078C", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(clean, "251078", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContainsDiscrepancyKeyword(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return text.Contains("error", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("short", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("damage", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("missing", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("mismatch", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("chem", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("aml", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("discrepancy", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("quarantine", StringComparison.OrdinalIgnoreCase);
    }

    private static MaterialItem? FindMatchingQuarantine(
        string jobNumber,
        string yardName,
        string packingSlip,
        string poNumber,
        List<MaterialItem> quarantineList,
        HashSet<MaterialItem> claimed)
    {
        var effectiveYard = string.IsNullOrWhiteSpace(yardName) ? "Shep North" : yardName.Trim();

        // Prefer exact Packing Slip + PO + Yard match
        var match = quarantineList.FirstOrDefault(m =>
            !claimed.Contains(m) &&
            string.Equals(m.YardName, effectiveYard, StringComparison.OrdinalIgnoreCase) &&
            ((!string.IsNullOrWhiteSpace(packingSlip) && string.Equals(m.FormNumber, packingSlip, StringComparison.OrdinalIgnoreCase)) ||
             (!string.IsNullOrWhiteSpace(poNumber) && string.Equals(m.PoNumber, poNumber, StringComparison.OrdinalIgnoreCase))));

        if (match != null) return match;

        // Fallback: same JobNumber + YardName
        return quarantineList.FirstOrDefault(m =>
            !claimed.Contains(m) &&
            string.Equals(m.YardName, effectiveYard, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(m.JobNumber?.TrimEnd('C', 'c'), jobNumber.TrimEnd('C', 'c'), StringComparison.OrdinalIgnoreCase));
    }

    private static string GetYardLeadName(string? yardName)
    {
        return (yardName ?? string.Empty).Trim() switch
        {
            "Shep North" => "Marcus Vance",
            "Shep South" => "Elena Rostova",
            "Fulton" => "Devon Brooks",
            "Leduc" => "Tasha Sterling",
            _ => "Aaron Victoria"
        };
    }

    private static string BuildRoutingHistoryJson(
        string targetStage,
        string inspectorName,
        string pmName,
        string vendorName,
        string clientName,
        string? resolutionAction,
        DateTime startTime)
    {
        var history = new List<RoutingHistoryEntry>
        {
            new()
            {
                Timestamp = startTime,
                FromStage = "Yard Receipt",
                ToStage = "Recognized",
                Actor = inspectorName,
                Note = "Discrepancy flagged during yard receiving check."
            }
        };

        if (string.Equals(targetStage, "Recognized", StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.Serialize(history);
        }

        history.Add(new RoutingHistoryEntry
        {
            Timestamp = startTime.AddMinutes(15),
            FromStage = "Recognized",
            ToStage = "Materials / QA Admin",
            Actor = inspectorName,
            Note = "Logged to Materials / QA Admin queue for disposition."
        });

        if (string.Equals(targetStage, "Materials / QA Admin", StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.Serialize(history);
        }

        history.Add(new RoutingHistoryEntry
        {
            Timestamp = startTime.AddMinutes(45),
            FromStage = "Materials / QA Admin",
            ToStage = "Project Manager",
            Actor = "Aaron Victoria",
            Note = $"Routed to PM ({pmName}) for technical / commercial assessment."
        });

        if (string.Equals(targetStage, "Project Manager", StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.Serialize(history);
        }

        history.Add(new RoutingHistoryEntry
        {
            Timestamp = startTime.AddHours(2),
            FromStage = "Project Manager",
            ToStage = "Vendor",
            Actor = pmName,
            Note = $"Issued NCR / inquiry to {vendorName} for corrective action."
        });

        if (string.Equals(targetStage, "Vendor", StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.Serialize(history);
        }

        history.Add(new RoutingHistoryEntry
        {
            Timestamp = startTime.AddHours(4),
            FromStage = "Vendor",
            ToStage = "Client",
            Actor = pmName,
            Note = $"Submitted vendor response to {clientName} Engineering for concession review."
        });

        if (string.Equals(targetStage, "Client", StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.Serialize(history);
        }

        history.Add(new RoutingHistoryEntry
        {
            Timestamp = startTime.AddHours(6),
            FromStage = "Client",
            ToStage = "Resolved",
            Actor = pmName,
            Note = $"{resolutionAction ?? "Approved for Use"}: Final disposition signed off."
        });

        return JsonSerializer.Serialize(history);
    }
}
