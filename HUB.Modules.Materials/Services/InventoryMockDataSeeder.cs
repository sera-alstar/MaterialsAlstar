using MaterialsAlstar.Models;

namespace MaterialsAlstar.Services;

/// <summary>
/// Builds realistic non-structural MaterialItem ledger rows for all 25 active jobs in ActiveJobsCatalog
/// across all 4 yards (Shep North, Shep South, Fulton, Leduc), aligned with seeded BOLs and inter-yard transfers.
/// </summary>
public static class InventoryMockDataSeeder
{
    public static List<MaterialItem> BuildActiveJobsMockMaterials(
        IEnumerable<BillOfLading> seededBols,
        DateTime now)
    {
        var items = new List<MaterialItem>();
        var bolList = seededBols?.ToList() ?? new List<BillOfLading>();
        string yy = (now.Year % 100).ToString("00");
        var transferTemplates = ActiveJobsCatalog.GetInterYardTransferTemplates(yy);

        // Track reserved/outbound quantities per (Yard, Job, BomId) so AvailableOnHand always stays > 0
        var reservedQtyMap = new Dictionary<(string Yard, string Job, string BomId), (string OrigYard, string OrigJob, string OrigBomId, string Desc, string Cat, string Unit, string Heat, string Loc, decimal Qty)>();
        void AddReserved(string yard, string job, string bomId, string desc, string cat, string unit, string heat, string loc, decimal qty)
        {
            var key = (yard.Trim().ToUpperInvariant(), job.Trim().ToUpperInvariant(), bomId.Trim().ToUpperInvariant());
            if (reservedQtyMap.TryGetValue(key, out var existing))
            {
                reservedQtyMap[key] = existing with { Qty = existing.Qty + qty };
            }
            else
            {
                reservedQtyMap[key] = (yard.Trim(), job.Trim(), bomId.Trim(), desc, cat, unit, heat, loc, qty);
            }
        }
        decimal GetReserved(string yard, string job, string bomId)
        {
            var key = (yard.Trim().ToUpperInvariant(), job.Trim().ToUpperInvariant(), bomId.Trim().ToUpperInvariant());
            return reservedQtyMap.TryGetValue(key, out var v) ? v.Qty : 0m;
        }

        // 1. Pre-index Staged and Outbound commitments from seededBols & inter-yard templates
        var completedBolNumbers = transferTemplates
            .Where(t => t.IsCompleted)
            .Select(t => t.BolNumber)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var bol in bolList)
        {
            bool isReadyForDriver = string.Equals(bol.Status, "Ready for Driver", StringComparison.OrdinalIgnoreCase);
            bool isSignedInterYard = string.Equals(bol.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase) && bol.IsInterYardTransfer;

            if (!isReadyForDriver && !isSignedInterYard) continue;

            var tplMatch = transferTemplates.FirstOrDefault(t => string.Equals(t.BolNumber, bol.BolNumber, StringComparison.OrdinalIgnoreCase));
            if (bol.LineItems.Count > 0)
            {
                foreach (var li in bol.LineItems)
                {
                    AddReserved(
                        bol.OriginYard,
                        bol.JobNumber,
                        li.BomId,
                        li.Description,
                        string.IsNullOrWhiteSpace(li.Category) ? "Flange" : li.Category,
                        string.IsNullOrWhiteSpace(li.Unit) ? "EA" : li.Unit,
                        li.HeatNumber,
                        string.IsNullOrWhiteSpace(li.SourceLocation) ? "1A11" : li.SourceLocation,
                        li.Quantity);
                }
            }
            else if (tplMatch != null)
            {
                AddReserved(
                    tplMatch.OriginYard,
                    tplMatch.JobNumber,
                    tplMatch.BomId,
                    tplMatch.Description,
                    tplMatch.Category,
                    tplMatch.Unit,
                    tplMatch.HeatNumber,
                    tplMatch.SourceLocation,
                    tplMatch.Quantity);
            }
        }

        // Also ensure completed templates reserve origin stock
        foreach (var tpl in transferTemplates.Where(t => t.IsCompleted))
        {
            if (!bolList.Any(b => string.Equals(b.BolNumber, tpl.BolNumber, StringComparison.OrdinalIgnoreCase)))
            {
                AddReserved(tpl.OriginYard, tpl.JobNumber, tpl.BomId, tpl.Description, tpl.Category, tpl.Unit, tpl.HeatNumber, tpl.SourceLocation, tpl.Quantity);
            }
        }

        // 2. Seed Rec & Kitted // Issued rows for all 25 ActiveJobsCatalog jobs
        string[] kittingTypes = { "Fabrication", "Assembly", "Shiploose" };
        var seededRecKeys = new HashSet<(string Yard, string Job, string BomId)>();

        foreach (var job in ActiveJobsCatalog.Jobs)
        {
            string fullPo = job.PrimaryJpKey;
            string packingSlip = $"PS-{job.JobNumber}-{job.PrimaryPoNumber}";
            string heatPrimary = $"{job.HeatPrefix}-01\n{job.HeatPrefix}-02";
            decimal reserved = GetReserved(job.PrimaryYard, job.JobNumber, job.BomId);

            // Guarantee Rec quantity comfortably covers any staged/outbound transfers while keeping AvailableOnHand > 0
            decimal recQty = Math.Max(job.InitialStockQty, reserved + 12m);
            seededRecKeys.Add((job.PrimaryYard.Trim().ToUpperInvariant(), job.JobNumber.Trim().ToUpperInvariant(), job.BomId.Trim().ToUpperInvariant()));

            items.Add(new MaterialItem
            {
                JobNumber = job.JobNumber,
                OrderSuffix = job.PrimaryOrderSuffix,
                PoNumber = fullPo,
                ReceiverId = $"REC-{job.JobNumber}-01",
                VendorName = job.VendorName,
                Description = job.ItemDescription,
                BomId = job.BomId,
                QuantityShipped = recQty,
                QuantityReceived = recQty,
                Unit = job.Unit,
                HeatNumber = heatPrimary,
                SerialNumber = $"TAG-{job.JobNumber}-01",
                BinLocation = job.BinLocation,
                YardName = job.PrimaryYard,
                ReceivedBy = "Yard Receiver",
                ReceivedDate = now.AddDays(-(14 + (job.Index % 10))),
                Status = "Received",
                TransactionType = "Rec",
                FormNumber = packingSlip,
                Category = job.Category,
                Subcategory = job.Subcategory,
                Dimensions = job.Dimensions,
                Notes = $"Primary stock for {job.ClientName} Job {job.JobNumber} at {job.PrimaryYard} ({job.BinLocation})."
            });

            // Keep index 0 (261037C at Shep North) clean at 64 Rec - 10 Outbound = 54 AvailableOnHand
            // Add realistic Kitted // Issued exits for jobs with sufficient headroom
            decimal remainingHeadroom = recQty - reserved;
            if (job.Index > 0 && remainingHeadroom > 8m)
            {
                string kitType = kittingTypes[job.Index % kittingTypes.Length];
                decimal kitQty = Math.Min(4m, Math.Floor((remainingHeadroom - 4m) / 2m));
                if (kitQty >= 1m)
                {
                    string? ctrlNum = kitType == "Fabrication" ? $"{101 + job.Index:D3}01A" : (kitType == "Assembly" ? $"ASM-{200 + job.Index}" : null);
                    string priority = $"{101 + (job.Index % 5)}";
                    string kitDestBin = kitType == "Fabrication" ? "Fabrication" : (kitType == "Assembly" ? "Assembly" : "Walkway");

                    items.Add(new MaterialItem
                    {
                        JobNumber = job.JobNumber,
                        OrderSuffix = job.PrimaryOrderSuffix,
                        PoNumber = fullPo,
                        ReceiverId = ctrlNum != null ? $"KIT-{ctrlNum}" : $"KIT-{job.JobNumber}",
                        VendorName = "Alstar Shop Kitting",
                        Description = job.ItemDescription,
                        BomId = job.BomId,
                        QuantityShipped = kitQty,
                        QuantityReceived = kitQty,
                        Unit = job.Unit,
                        HeatNumber = $"{job.HeatPrefix}-01",
                        PreviousBinLocation = job.BinLocation,
                        BinLocation = kitDestBin,
                        YardName = job.PrimaryYard,
                        ReceivedBy = "Kris",
                        ReceivedDate = now.AddDays(-(2 + (job.Index % 5))),
                        Status = "Issued",
                        TransactionType = "Kitted // Issued",
                        FormNumber = ctrlNum ?? $"PRI-{priority}",
                        Category = job.Category,
                        Subcategory = job.Subcategory,
                        Dimensions = job.Dimensions,
                        KittingType = kitType,
                        ControlNumber = ctrlNum,
                        Priority = priority,
                        Notes = $"Kitted to {kitType} for {job.ClientName} Job {job.JobNumber}."
                    });
                }
            }

            // Add secondary yard stock every 3rd job so every job family has multi-yard presence without colliding with primary
            if (job.Index % 3 == 1)
            {
                string secPo = job.SecondaryJpKey;
                string secBom = $"{job.BomId}-SEC";
                decimal secQty = 16m;
                items.Add(new MaterialItem
                {
                    JobNumber = job.JobNumber,
                    OrderSuffix = job.SecondaryOrderSuffix,
                    PoNumber = secPo,
                    ReceiverId = $"REC-{job.JobNumber}-02",
                    VendorName = job.VendorName,
                    Description = $"{job.ItemDescription} (Spool Spare)",
                    BomId = secBom,
                    QuantityShipped = secQty,
                    QuantityReceived = secQty,
                    Unit = job.Unit,
                    HeatNumber = $"{job.HeatPrefix}-S1",
                    BinLocation = "1W Pad",
                    YardName = job.SecondaryYard,
                    ReceivedBy = "Yard Crew",
                    ReceivedDate = now.AddDays(-7),
                    Status = "Received",
                    TransactionType = "Rec",
                    FormNumber = $"PS-{job.JobNumber}-{job.SecondaryPoNumber}",
                    Category = job.Category,
                    Subcategory = job.Subcategory,
                    Dimensions = job.Dimensions,
                    Notes = $"Secondary stock at {job.SecondaryYard} for {job.ClientName} Job {job.JobNumber}."
                });
            }
        }

        // 2b. Guarantee backing Rec stock in the exact OriginYard for any BOL/transfer originating outside a job's PrimaryYard
        foreach (var kvp in reservedQtyMap)
        {
            if (seededRecKeys.Contains(kvp.Key)) continue;

            var r = kvp.Value;
            var job = ActiveJobsCatalog.FindByJob(r.OrigJob);
            decimal backingQty = r.Qty + 12m;
            items.Add(new MaterialItem
            {
                JobNumber = r.OrigJob,
                PoNumber = job != null ? $"{job.JobNumber}{job.SecondaryPoNumber}" : $"{r.OrigJob}9900",
                ReceiverId = $"REC-{r.OrigJob}-XFER",
                VendorName = job?.VendorName ?? "CNRL Supplier",
                Description = string.IsNullOrWhiteSpace(r.Desc) ? (job?.ItemDescription ?? r.OrigBomId) : r.Desc,
                BomId = r.OrigBomId,
                QuantityShipped = backingQty,
                QuantityReceived = backingQty,
                Unit = r.Unit,
                HeatNumber = string.IsNullOrWhiteSpace(r.Heat) ? $"{job?.HeatPrefix ?? "HT"}-01" : r.Heat,
                BinLocation = string.IsNullOrWhiteSpace(r.Loc) ? (job?.BinLocation ?? "1A11") : r.Loc,
                YardName = r.OrigYard,
                ReceivedBy = "Yard Receiver",
                ReceivedDate = now.AddDays(-12),
                Status = "Received",
                TransactionType = "Rec",
                FormNumber = $"PS-{r.OrigJob}-XFER",
                Category = r.Cat,
                Subcategory = job?.Subcategory ?? string.Empty,
                Dimensions = job?.Dimensions ?? string.Empty,
                Notes = $"Origin yard stock in {r.OrigYard} supporting outbound/staged BOL transfers."
            });
            seededRecKeys.Add(kvp.Key);
        }

        // 3. Seed Staged rows for non-completed Ready for Driver BOLs
        foreach (var bol in bolList.Where(b => string.Equals(b.Status, "Ready for Driver", StringComparison.OrdinalIgnoreCase)))
        {
            if (bol.LineItems.Count > 0)
            {
                foreach (var li in bol.LineItems)
                {
                    items.Add(new MaterialItem
                    {
                        JobNumber = bol.JobNumber,
                        PoNumber = bol.BolNumber,
                        ReceiverId = bol.BolNumber,
                        VendorName = bol.ShipFrom,
                        Description = li.Description,
                        BomId = li.BomId,
                        QuantityShipped = li.Quantity,
                        QuantityReceived = li.Quantity,
                        Unit = string.IsNullOrWhiteSpace(li.Unit) ? "EA" : li.Unit,
                        HeatNumber = li.HeatNumber,
                        SerialNumber = li.SerialOrTagNumber,
                        PreviousBinLocation = string.IsNullOrWhiteSpace(li.SourceLocation) ? "1A11" : li.SourceLocation,
                        BinLocation = "Walkway",
                        YardName = bol.OriginYard,
                        OriginYard = bol.OriginYard,
                        DestinationYard = bol.DestinationYard,
                        LinkedBolId = bol.Id > 0 ? bol.Id : null,
                        SourceBolLineItemId = li.Id > 0 ? li.Id : null,
                        ReceivedBy = bol.Kitter,
                        ReceivedDate = bol.DateCreated,
                        Status = "Staged for Shipping",
                        TransactionType = "Staged",
                        FormNumber = bol.BolNumber,
                        Category = string.IsNullOrWhiteSpace(li.Category) ? "Flange" : li.Category,
                        Priority = bol.Priorities,
                        ControlNumber = bol.ControlNumber,
                        Notes = $"Staged in {bol.OriginYard} Walkway awaiting driver signature for {bol.BolNumber}."
                    });
                }
            }
        }

        // 4. Seed Active Outbound rows (IsOutboundCleared == false) for active Signed & Dispatched inter-yard BOLs
        foreach (var bol in bolList.Where(b =>
            string.Equals(b.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase) &&
            b.IsInterYardTransfer &&
            !completedBolNumbers.Contains(b.BolNumber)))
        {
            var tplMatch = transferTemplates.FirstOrDefault(t => string.Equals(t.BolNumber, bol.BolNumber, StringComparison.OrdinalIgnoreCase));
            if (bol.LineItems.Count > 0)
            {
                foreach (var li in bol.LineItems)
                {
                    items.Add(new MaterialItem
                    {
                        JobNumber = bol.JobNumber,
                        PoNumber = bol.BolNumber,
                        ReceiverId = bol.BolNumber,
                        VendorName = $"Alstar Yard Transfer ({bol.OriginYard})",
                        Description = li.Description,
                        BomId = li.BomId,
                        QuantityShipped = li.Quantity,
                        QuantityReceived = li.Quantity,
                        Unit = string.IsNullOrWhiteSpace(li.Unit) ? "EA" : li.Unit,
                        HeatNumber = li.HeatNumber,
                        SerialNumber = li.SerialOrTagNumber,
                        PreviousBinLocation = string.IsNullOrWhiteSpace(li.SourceLocation) ? "1A11" : li.SourceLocation,
                        BinLocation = "Walkway",
                        YardName = bol.OriginYard,
                        OriginYard = bol.OriginYard,
                        DestinationYard = bol.DestinationYard,
                        IsOutboundCleared = false,
                        LinkedBolId = bol.Id > 0 ? bol.Id : null,
                        SourceBolLineItemId = li.Id > 0 ? li.Id : null,
                        ReceivedBy = bol.Kitter,
                        ReceivedDate = bol.DriverSignedAt ?? bol.DateCreated,
                        Status = "Outbound - In Transit",
                        TransactionType = "Outbound",
                        FormNumber = bol.BolNumber,
                        Category = string.IsNullOrWhiteSpace(li.Category) ? "Flange" : li.Category,
                        Priority = bol.Priorities,
                        ControlNumber = bol.ControlNumber,
                        Notes = $"Signed on {bol.BolNumber}; en route from {bol.OriginYard} to {bol.DestinationYard}."
                    });
                }
            }
            else if (tplMatch != null)
            {
                items.Add(new MaterialItem
                {
                    JobNumber = tplMatch.JobNumber,
                    PoNumber = tplMatch.BolNumber,
                    ReceiverId = tplMatch.BolNumber,
                    VendorName = $"Alstar Yard Transfer ({tplMatch.OriginYard})",
                    Description = tplMatch.Description,
                    BomId = tplMatch.BomId,
                    QuantityShipped = tplMatch.Quantity,
                    QuantityReceived = tplMatch.Quantity,
                    Unit = tplMatch.Unit,
                    HeatNumber = tplMatch.HeatNumber,
                    PreviousBinLocation = tplMatch.SourceLocation,
                    BinLocation = "Walkway",
                    YardName = tplMatch.OriginYard,
                    OriginYard = tplMatch.OriginYard,
                    DestinationYard = tplMatch.DestinationYard,
                    IsOutboundCleared = false,
                    LinkedBolId = bol.Id > 0 ? bol.Id : null,
                    ReceivedBy = bol.Kitter,
                    ReceivedDate = bol.DriverSignedAt ?? bol.DateCreated,
                    Status = "Outbound - In Transit",
                    TransactionType = "Outbound",
                    FormNumber = tplMatch.BolNumber,
                    Category = tplMatch.Category,
                    Priority = tplMatch.Priority,
                    Notes = $"Signed on {tplMatch.BolNumber}; en route from {tplMatch.OriginYard} to {tplMatch.DestinationYard}."
                });
            }
        }

        // 5. Seed Completed Inter-Yard Outbound (IsOutboundCleared = true) + Destination Transfer In (e.g. AOxx.BOL105)
        foreach (var tpl in transferTemplates.Where(t => t.IsCompleted))
        {
            var completedBol = bolList.FirstOrDefault(b => string.Equals(b.BolNumber, tpl.BolNumber, StringComparison.OrdinalIgnoreCase));
            int? bolId = completedBol != null && completedBol.Id > 0 ? completedBol.Id : null;
            int? lineId = completedBol?.LineItems.FirstOrDefault()?.Id is > 0 ? completedBol!.LineItems.First().Id : null;

            items.Add(new MaterialItem
            {
                JobNumber = tpl.JobNumber,
                PoNumber = tpl.BolNumber,
                ReceiverId = tpl.BolNumber,
                VendorName = $"Alstar Yard Transfer ({tpl.OriginYard})",
                Description = tpl.Description,
                BomId = tpl.BomId,
                QuantityShipped = tpl.Quantity,
                QuantityReceived = tpl.Quantity,
                Unit = tpl.Unit,
                HeatNumber = tpl.HeatNumber,
                PreviousBinLocation = tpl.SourceLocation,
                BinLocation = "Walkway",
                YardName = tpl.OriginYard,
                OriginYard = tpl.OriginYard,
                DestinationYard = tpl.DestinationYard,
                IsOutboundCleared = true,
                LinkedBolId = bolId,
                SourceBolLineItemId = lineId,
                ReceivedBy = "Devon Brooks",
                ReceivedDate = now.AddDays(-2),
                Status = $"Delivered to {tpl.DestinationYard}",
                TransactionType = "Outbound",
                FormNumber = tpl.BolNumber,
                Category = tpl.Category,
                Priority = tpl.Priority,
                Notes = $"Completed inter-yard transfer {tpl.BolNumber}: received & cleared at {tpl.DestinationYard}."
            });

            items.Add(new MaterialItem
            {
                JobNumber = tpl.JobNumber,
                PoNumber = tpl.BolNumber,
                ReceiverId = $"XFER-IN-{tpl.BolNumber}",
                VendorName = $"Alstar Yard Transfer ({tpl.OriginYard})",
                Description = tpl.Description,
                BomId = tpl.BomId,
                QuantityShipped = tpl.Quantity,
                QuantityReceived = tpl.Quantity,
                Unit = tpl.Unit,
                HeatNumber = tpl.HeatNumber,
                PreviousBinLocation = tpl.SourceLocation,
                BinLocation = tpl.SourceLocation,
                YardName = tpl.DestinationYard,
                OriginYard = tpl.OriginYard,
                LinkedBolId = bolId,
                SourceBolLineItemId = lineId,
                ReceivedBy = "Marcus Vance",
                ReceivedDate = now.AddDays(-1),
                Status = "Received",
                TransactionType = "Transfer In",
                FormNumber = tpl.BolNumber,
                Category = tpl.Category,
                Priority = tpl.Priority,
                Notes = $"Received from {tpl.OriginYard} on completed inter-yard BOL {tpl.BolNumber}."
            });
        }

        // 6. Seed Quarantine showcase rows across all 4 yards on discrepancy-active primary-yard jobs
        //    so ErrorLogMockDataSeeder links every Quarantine row 1:1 with open OS&D discrepancies
        var quarantineShowcases = new (string JobNumber, decimal Qty, string Reason)[]
        {
            ("251079", 2m, "Short count and damaged gasket face flagged during Shep North inspection."),
            ("251054", 3m, "Missing MTR paperwork for heat verification during Shep South receiving."),
            ("241143", 2m, "Damaged bevel end noticed during Fulton receiving inspection."),
            ("261041", 1m, "Hydrotest seal nick awaiting admin disposition at Leduc.")
        };

        foreach (var q in quarantineShowcases)
        {
            var job = ActiveJobsCatalog.FindByJob(q.JobNumber);
            if (job == null) continue;

            string primaryYard = job.PrimaryYard;
            string packingSlip = $"PS-{job.JobNumber}-{job.PrimaryPoNumber}";
            string poNumber = job.PrimaryJpKey;

            var quarRecKey = (primaryYard, job.JobNumber, job.BomId);
            if (seededRecKeys.Add(quarRecKey))
            {
                decimal recQty = Math.Max(12m, q.Qty + 10m);
                items.Add(new MaterialItem
                {
                    JobNumber = job.JobNumber,
                    PoNumber = poNumber,
                    ReceiverId = $"REC-{job.JobNumber}-Q",
                    VendorName = job.VendorName,
                    Description = job.ItemDescription,
                    BomId = job.BomId,
                    QuantityShipped = recQty + q.Qty,
                    QuantityReceived = recQty,
                    Unit = job.Unit,
                    HeatNumber = $"{job.HeatPrefix}-01",
                    BinLocation = job.BinLocation,
                    YardName = primaryYard,
                    ReceivedBy = "Yard Receiver",
                    ReceivedDate = now.AddDays(-2),
                    Status = "Received",
                    TransactionType = "Rec",
                    FormNumber = packingSlip,
                    Category = job.Category,
                    Subcategory = job.Subcategory,
                    Dimensions = job.Dimensions,
                    Notes = $"Accepted stock from {packingSlip} alongside quarantined unit in {primaryYard}."
                });
            }

            items.Add(new MaterialItem
            {
                JobNumber = job.JobNumber,
                PoNumber = poNumber,
                ReceiverId = $"QUAR-{job.JobNumber}",
                VendorName = job.VendorName,
                Description = job.ItemDescription,
                BomId = job.BomId,
                QuantityShipped = q.Qty,
                QuantityReceived = q.Qty,
                Unit = job.Unit,
                HeatNumber = $"{job.HeatPrefix}-Q1",
                BinLocation = "Quarantine",
                YardName = primaryYard,
                OriginYard = null,
                ReceivedBy = "QA Inspector",
                ReceivedDate = now.AddDays(-1),
                Status = "Quarantine",
                TransactionType = "Quarantine",
                FormNumber = packingSlip,
                Category = job.Category,
                Subcategory = job.Subcategory,
                Dimensions = job.Dimensions,
                Notes = q.Reason
            });
        }

        return items;
    }
}
