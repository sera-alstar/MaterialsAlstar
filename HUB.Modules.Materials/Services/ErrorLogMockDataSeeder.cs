using System.Text.Json;
using MaterialsAlstar.Models;

namespace MaterialsAlstar.Services;

/// <summary>
/// Deterministic mock data seeder for Error Log discrepancies across all 25 active non-structural jobs,
/// all 7 clients, all 4 yards, all 6 Ball-in-Court workflow stages, and landed inter-yard transfers.
/// </summary>
public static class ErrorLogMockDataSeeder
{
    private static readonly JsonSerializerOptions DraftJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed class DraftLineProxy
    {
        public string? PoLineNumber { get; set; }
        public string? BomId { get; set; }
        public string? ItemDescription { get; set; }
        public decimal? QuantityOrdered { get; set; }
        public decimal? QuantityDue { get; set; }
        public decimal? QuantityReceivedThisShipment { get; set; }
        public string? HeatNumber { get; set; }
        public string? Notes { get; set; }
        public bool HasError { get; set; }
    }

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

            // Deserialize InspectionDraftJson to grab the exact HasError == true line so ReconcileErrorsWithInspectionLinesAsync
            // matches AffectedLineNumber ("2") and never creates a duplicate error on first GET /ErrorLog
            var flaggedLine = ExtractFlaggedDraftLine(entry.InspectionDraftJson);
            var matchedQuarantine = FindMatchingQuarantine(entry.JobNumber, entry.YardName, entry.PackingSlipNumber, entry.PoNumber, quarantineList, claimedQuarantines);

            var tpl = ResolveDiscrepancyTemplate(flaggedLine?.Notes ?? entry.InspectionNotes, seq);
            string affectedLineNumber = !string.IsNullOrWhiteSpace(flaggedLine?.PoLineNumber)
                ? flaggedLine.PoLineNumber.Trim()
                : "2";
            var bomId = !string.IsNullOrWhiteSpace(flaggedLine?.BomId)
                ? flaggedLine.BomId.Trim()
                : (matchedQuarantine?.BomId ?? jobDef?.BomId ?? $"BOM-{entry.PoNumber}");
            var itemDesc = !string.IsNullOrWhiteSpace(flaggedLine?.ItemDescription)
                ? flaggedLine.ItemDescription.Trim()
                : (matchedQuarantine?.Description ?? jobDef?.ItemDescription ?? $"{entry.LoadType} Line Item");
            var heatNumber = !string.IsNullOrWhiteSpace(flaggedLine?.HeatNumber)
                ? flaggedLine.HeatNumber.Trim()
                : (matchedQuarantine?.HeatNumber ?? (jobDef != null ? $"{jobDef.HeatPrefix}-ERR{seq + 1:D2}" : $"HT-ERR-{seq + 1:D3}"));

            var isShortage = string.Equals(tpl.ErrorType, "Quantity Shortage", StringComparison.OrdinalIgnoreCase);
            decimal qtyOrdered = flaggedLine?.QuantityOrdered ?? 10m;
            decimal qtyDue = flaggedLine?.QuantityDue ?? 10m;
            decimal qtyReceived = flaggedLine?.QuantityReceivedThisShipment ?? (isShortage ? 8m : (matchedQuarantine?.QuantityReceived ?? 4m));

            var err = new InspectionError
            {
                ReceivingLogEntryId = entry.Id,
                JpKey = entry.JpKey,
                JobNumber = entry.JobNumber,
                OrderSuffix = entry.OrderSuffix,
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
                ErrorDescription = !string.IsNullOrWhiteSpace(flaggedLine?.Notes)
                    ? $"Error on Line {affectedLineNumber} ({itemDesc}): {flaggedLine.Notes}"
                    : (!string.IsNullOrWhiteSpace(entry.InspectionNotes)
                        ? entry.InspectionNotes
                        : string.Format(tpl.DetailTemplate, itemDesc, heatNumber)),
                Severity = tpl.Severity,
                AffectedLineNumber = affectedLineNumber,
                BomId = bomId,
                ItemDescription = itemDesc,
                HeatNumber = heatNumber,
                QuantityOrdered = qtyOrdered,
                QuantityDue = qtyDue,
                QuantityReceived = qtyReceived,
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

            // Prefer matching any unclaimed Quarantine row for this job (across any yard) so all seeded Quarantines are claimed cleanly
            var matchedQuarantine = FindMatchingQuarantine(job.JobNumber, job.PrimaryYard, string.Empty, job.SecondaryPoNumber, quarantineList, claimedQuarantines, allowCrossYardJobFallback: true);

            var stage = BallInCourtStages[seq % BallInCourtStages.Length];
            bool isResolved = matchedQuarantine == null && string.Equals(stage, "Resolved", StringComparison.OrdinalIgnoreCase);
            if (matchedQuarantine != null && string.Equals(stage, "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                stage = "Materials / QA Admin";
            }

            var tpl = DiscrepancyTemplates[seq % DiscrepancyTemplates.Length];
            if (matchedQuarantine != null && string.Equals(tpl.ErrorType, "Quantity Shortage", StringComparison.OrdinalIgnoreCase))
            {
                tpl = DiscrepancyTemplates[2]; // Damaged Goods for quarantined physical stock
            }

            string? resolutionAction = isResolved ? ResolutionDispositions[seq % ResolutionDispositions.Length] : null;
            string poNumber = !string.IsNullOrWhiteSpace(matchedQuarantine?.PoNumber) ? matchedQuarantine.PoNumber : job.SecondaryPoNumber;
            string jpKey = job.SecondaryJpKey;
            string packingSlip = !string.IsNullOrWhiteSpace(matchedQuarantine?.FormNumber) ? matchedQuarantine.FormNumber : $"PS-{job.JobNumber}-{poNumber}";
            string effectiveYard = !string.IsNullOrWhiteSpace(matchedQuarantine?.YardName) ? matchedQuarantine.YardName : job.PrimaryYard;
            string? originYard = string.IsNullOrWhiteSpace(matchedQuarantine?.OriginYard) ? null : matchedQuarantine.OriginYard.Trim();

            var heatNumber = matchedQuarantine?.HeatNumber ?? $"{job.HeatPrefix}-Q{seq + 1:D2}";
            var isShortage = string.Equals(tpl.ErrorType, "Quantity Shortage", StringComparison.OrdinalIgnoreCase);

            var err = new InspectionError
            {
                ReceivingLogEntryId = 0, // Secondary PO / standalone error — kept distinct from PrimaryPoNumber ReceivingLogEntry
                JpKey = jpKey,
                JobNumber = job.JobNumber,
                OrderSuffix = job.SecondaryOrderSuffix,
                PoNumber = poNumber,
                VendorName = !string.IsNullOrWhiteSpace(originYard) ? $"Alstar Yard Transfer ({originYard})" : job.VendorName,
                PackingSlipNumber = packingSlip,
                InspectorName = GetYardLeadName(effectiveYard),
                ArrivalDate = now.AddDays(-(seq % 5 + 1)),
                DateInspected = now.AddHours(-(seq + 3)),
                IsQcChecked = isResolved || seq % 2 == 0,
                QcCheckedAt = (isResolved || seq % 2 == 0) ? now.AddHours(-(seq + 2)) : null,
                QcNotes = isResolved ? "QA disposition closed" : "Awaiting final QA sign-off",
                IsSubmittedToScm = isResolved || seq % 3 == 0,
                ScmSubmittedAt = (isResolved || seq % 3 == 0) ? now.AddHours(-(seq + 1)) : null,
                ErrorType = tpl.ErrorType,
                ErrorDescription = !string.IsNullOrWhiteSpace(matchedQuarantine?.Notes)
                    ? matchedQuarantine.Notes
                    : string.Format(tpl.DetailTemplate, job.ItemDescription, heatNumber),
                Severity = tpl.Severity,
                AffectedLineNumber = "1.00",
                BomId = matchedQuarantine?.BomId ?? job.BomId,
                ItemDescription = matchedQuarantine?.Description ?? job.ItemDescription,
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
                YardName = effectiveYard,
                OriginYard = originYard,
                QuarantineMaterialItemId = (!isResolved && matchedQuarantine != null && matchedQuarantine.Id > 0) ? matchedQuarantine.Id : null,
                IsQuarantinedInInventory = !isResolved && matchedQuarantine != null,
                RoutingHistoryJson = BuildRoutingHistoryJson(
                    stage,
                    GetYardLeadName(effectiveYard),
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

        // 3. Seed shuttle transit discrepancy errors ONLY on landed / completed transfers (t.IsCompleted, e.g. AOxx.BOL105)
        //    so unlanded In Transit shuttles (BOL101..BOL104) never spawn premature errors or phantom quarantine rows before delivery.
        string yy = now.ToString("yy");
        var landedTransfers = ActiveJobsCatalog.GetInterYardTransferTemplates(yy)
            .Where(t => t.IsCompleted)
            .ToList();

        for (int i = 0; i < landedTransfers.Count; i++)
        {
            var t = landedTransfers[i];
            var xferJpKey = $"{t.JobNumber}-XFER-LANDED-{i + 1:D2}";
            if (!coveredJpKeys.Add(xferJpKey)) continue;

            var matchedEntry = entriesList.FirstOrDefault(e =>
                string.Equals(e.OriginYard, t.OriginYard, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.YardName, t.DestinationYard, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.JobNumber, t.JobNumber, StringComparison.OrdinalIgnoreCase));

            var matchedQuarantine = FindMatchingQuarantine(t.JobNumber, t.DestinationYard, t.BolNumber, t.BolNumber, quarantineList, claimedQuarantines, allowCrossYardJobFallback: false);
            var jobDef = ActiveJobsCatalog.FindByJob(t.JobNumber);

            var xferErr = new InspectionError
            {
                ReceivingLogEntryId = 0, // Keep distinct from clean BOL105 ReceivingLines so Reconcile does not remove this post-receipt audit item
                JpKey = xferJpKey,
                JobNumber = t.JobNumber,
                PoNumber = t.BolNumber,
                VendorName = $"Alstar Yard Transfer ({t.OriginYard})",
                PackingSlipNumber = t.BolNumber,
                InspectorName = GetYardLeadName(t.DestinationYard),
                ArrivalDate = now.AddHours(-(i + 3)),
                DateInspected = now.AddHours(-(i + 2)),
                IsQcChecked = true,
                QcCheckedAt = now.AddHours(-(i + 1)),
                IsSubmittedToScm = false,
                ErrorType = "Missing MTR / Paperwork",
                ErrorDescription = $"Post-receipt MTR packet audit on landed inter-yard shuttle {t.BolNumber} ({t.OriginYard} -> {t.DestinationYard}) for {t.Description} ({t.HeatNumber}).",
                Severity = "Medium",
                AffectedLineNumber = "1.00",
                BomId = t.BomId,
                ItemDescription = t.Description,
                HeatNumber = t.HeatNumber,
                QuantityOrdered = t.Quantity,
                QuantityDue = t.Quantity,
                QuantityReceived = 1m,
                BallInCourt = "Project Manager",
                Status = "In Review",
                IsResolved = false,
                YardName = t.DestinationYard,
                OriginYard = t.OriginYard,
                SourceBolId = matchedEntry?.SourceBolId,
                QuarantineMaterialItemId = matchedQuarantine != null && matchedQuarantine.Id > 0 ? matchedQuarantine.Id : null,
                IsQuarantinedInInventory = matchedQuarantine != null,
                RoutingHistoryJson = BuildRoutingHistoryJson(
                    "Project Manager",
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

        // 4. Claim any remaining unclaimed Quarantine MaterialItem (e.g. when a job had an entry in Section 1 at its PrimaryYard
        //    and an additional Quarantine item at another yard such as 251048C Shep South -> Leduc)
        int extraQ = 1;
        foreach (var q in quarantineList)
        {
            if (claimedQuarantines.Contains(q)) continue;
            var jobDef = ActiveJobsCatalog.FindByJob(q.JobNumber);
            var effectiveYard = string.IsNullOrWhiteSpace(q.YardName) ? "Shep North" : q.YardName.Trim();
            var originYard = string.IsNullOrWhiteSpace(q.OriginYard) ? null : q.OriginYard.Trim();
            var jpKey = $"{q.JobNumber}-QUAR-{extraQ:D2}";
            while (!coveredJpKeys.Add(jpKey))
            {
                extraQ++;
                jpKey = $"{q.JobNumber}-QUAR-{extraQ:D2}";
            }

            errors.Add(new InspectionError
            {
                ReceivingLogEntryId = 0,
                JpKey = jpKey,
                JobNumber = q.JobNumber,
                PoNumber = q.PoNumber,
                VendorName = !string.IsNullOrWhiteSpace(originYard) ? $"Alstar Yard Transfer ({originYard})" : q.VendorName,
                PackingSlipNumber = q.FormNumber,
                InspectorName = GetYardLeadName(effectiveYard),
                ArrivalDate = q.ReceivedDate ?? now.AddDays(-1),
                DateInspected = now.AddHours(-4),
                IsQcChecked = false,
                ErrorType = "Damaged Goods",
                ErrorDescription = !string.IsNullOrWhiteSpace(q.Notes) ? q.Notes : $"Material quarantined at {effectiveYard} for {q.JobNumber}.",
                Severity = "High",
                AffectedLineNumber = "1.00",
                BomId = q.BomId,
                ItemDescription = q.Description,
                HeatNumber = q.HeatNumber,
                QuantityOrdered = q.QuantityShipped > 0 ? q.QuantityShipped : q.QuantityReceived,
                QuantityDue = q.QuantityShipped > 0 ? q.QuantityShipped : q.QuantityReceived,
                QuantityReceived = q.QuantityReceived,
                BallInCourt = "Materials / QA Admin",
                Status = "Open",
                IsResolved = false,
                YardName = effectiveYard,
                OriginYard = originYard,
                QuarantineMaterialItemId = q.Id > 0 ? q.Id : null,
                IsQuarantinedInInventory = true,
                RoutingHistoryJson = BuildRoutingHistoryJson(
                    "Materials / QA Admin",
                    GetYardLeadName(effectiveYard),
                    jobDef?.ProjectManager ?? "Ryan Kallis",
                    q.VendorName,
                    jobDef?.ClientName ?? "CNRL",
                    null,
                    now.AddHours(-5)),
                CreatedAt = now.AddHours(-4)
            });

            claimedQuarantines.Add(q);
            extraQ++;
        }

        return errors;
    }

    private static DraftLineProxy? ExtractFlaggedDraftLine(string? draftJson)
    {
        if (string.IsNullOrWhiteSpace(draftJson)) return null;
        try
        {
            var lines = JsonSerializer.Deserialize<List<DraftLineProxy>>(draftJson, DraftJsonOptions);
            return lines?.FirstOrDefault(l => l.HasError);
        }
        catch
        {
            return null;
        }
    }

    private static (string ErrorType, string Severity, string DetailTemplate) ResolveDiscrepancyTemplate(string? notes, int seq)
    {
        if (!string.IsNullOrWhiteSpace(notes))
        {
            if (notes.Contains("short", StringComparison.OrdinalIgnoreCase))
                return DiscrepancyTemplates[7]; // Quantity Shortage
            if (notes.Contains("damage", StringComparison.OrdinalIgnoreCase))
                return DiscrepancyTemplates[2]; // Damaged Goods
            if (notes.Contains("mtr", StringComparison.OrdinalIgnoreCase) || notes.Contains("paperwork", StringComparison.OrdinalIgnoreCase))
                return DiscrepancyTemplates[3]; // Missing MTR
            if (notes.Contains("chem", StringComparison.OrdinalIgnoreCase))
                return DiscrepancyTemplates[0]; // Failed Chem
            if (notes.Contains("aml", StringComparison.OrdinalIgnoreCase))
                return DiscrepancyTemplates[1]; // Not on AML
        }

        return DiscrepancyTemplates[seq % DiscrepancyTemplates.Length];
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
        HashSet<MaterialItem> claimed,
        bool allowCrossYardJobFallback = false)
    {
        var effectiveYard = string.IsNullOrWhiteSpace(yardName) ? "Shep North" : yardName.Trim();

        // 1. Exact Packing Slip + PO + Yard match
        var match = quarantineList.FirstOrDefault(m =>
            !claimed.Contains(m) &&
            string.Equals(m.YardName, effectiveYard, StringComparison.OrdinalIgnoreCase) &&
            ((!string.IsNullOrWhiteSpace(packingSlip) && string.Equals(m.FormNumber, packingSlip, StringComparison.OrdinalIgnoreCase)) ||
             (!string.IsNullOrWhiteSpace(poNumber) && string.Equals(m.PoNumber, poNumber, StringComparison.OrdinalIgnoreCase))));

        if (match != null) return match;

        // 2. Fallback: same JobNumber + YardName
        match = quarantineList.FirstOrDefault(m =>
            !claimed.Contains(m) &&
            string.Equals(m.YardName, effectiveYard, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(m.JobNumber?.TrimEnd('C', 'c'), jobNumber.TrimEnd('C', 'c'), StringComparison.OrdinalIgnoreCase));

        if (match != null || !allowCrossYardJobFallback) return match;

        // 3. Optional cross-yard fallback for secondary-yard Quarantine showcases (e.g. 261072C at Fulton)
        return quarantineList.FirstOrDefault(m =>
            !claimed.Contains(m) &&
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
