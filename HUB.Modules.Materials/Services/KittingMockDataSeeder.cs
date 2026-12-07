using System.Text.Json;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;

namespace MaterialsAlstar.Services;

/// <summary>
/// Idempotent seeder for Kitting Log Pick Lists, linked Bills of Lading,
/// live Admin-edit conflict cases, and matching Staged / Kitted // Issued inventory rows across all 4 yards.
/// </summary>
public static class KittingMockDataSeeder
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };

    public static void Seed(AppDbContext context)
    {
        if (context.KittingLogs.Any()) return;

        var existingBolNumbers = new HashSet<string>(
            context.BillsOfLading.Select(b => b.BolNumber),
            StringComparer.OrdinalIgnoreCase);

        string NextBolNumber(string jobNumber, string originYard, string destDept, string? destYard)
        {
            string num = UniqueIdService.GenerateBolId(existingBolNumbers, jobNumber, originYard, destDept, destYard);
            existingBolNumbers.Add(num);
            return num;
        }

        // Track existing Rec stock keys so standalone calls (without full DbInitializer) still have valid AvailableOnHand
        var existingStockKeys = new HashSet<string>(
            context.Materials
                .Where(m => m.TransactionType == "Rec" || m.TransactionType == "Transfer In")
                .AsEnumerable()
                .Select(m => $"{(m.YardName ?? "Shep North").ToUpperInvariant()}|{ShippingService.GetMaterialGroupKey(m.BomId, m.Description, m.JobNumber)}"),
            StringComparer.OrdinalIgnoreCase);

        void EnsureReceivingStock(
            string yard,
            string jobNumber,
            string bomId,
            string description,
            string category,
            string unit,
            string binLocation,
            string heatNumbers,
            decimal qty)
        {
            string key = $"{yard.ToUpperInvariant()}|{ShippingService.GetMaterialGroupKey(bomId, description, jobNumber)}";
            if (!existingStockKeys.Add(key)) return;

            context.Materials.Add(new MaterialItem
            {
                JobNumber = jobNumber,
                OrderSuffix = HUB.Core.Services.JobNumberNormalizer.ResolveYardOrderSuffix(yard),
                PoNumber = "251078C0435",
                ReceiverId = $"REC-KIT-{bomId}",
                VendorName = "Alstar Approved Vendor",
                Description = description,
                BomId = bomId,
                Category = category,
                Unit = unit,
                QuantityShipped = qty,
                QuantityReceived = qty,
                HeatNumber = heatNumbers,
                BinLocation = binLocation,
                YardName = yard,
                OriginYard = yard,
                ReceivedBy = "System Kitting Seed",
                ReceivedDate = DateTime.Now.AddDays(-5),
                TransactionType = "Rec",
                FormNumber = $"PS-KIT-{bomId}",
                Status = "Received",
                Priority = "101",
                Notes = "Baseline receiving stock supporting Kitting Pick Lists."
            });
        }

        string MakeTrail(params CustodyPaperTrailEvent[] events)
            => JsonSerializer.Serialize(events, JsonOpts);

        var nowUtc = DateTime.UtcNow;

        var seeds = new SeedEntry[]
        {
            // 1. Open Pick List (Shep North - CNRL 251078C -> External Client)
            new(
                BolNumber: NextBolNumber("251078", "Shep North", "Driver / External Client", null),
                ClientName: "CNRL",
                JobNumber: "251078",
                OriginYard: "Shep North",
                DestYard: null,
                DestDept: "Driver / External Client",
                ShipTo: "CNRL Kirby South Pad 14",
                Type: "Shiploose",
                Priorities: "101, 102",
                BolStatus: "Pick List",
                KitStatus: "Open - Pending Kitting",
                AssignedKitter: null,
                StartedBy: null,
                StartedAt: null,
                SubmittedBy: null,
                SubmittedAt: null,
                ApprovedBy: null,
                ApprovedAt: null,
                CustodyTo: null,
                InventoryStaged: false,
                InventoryDeducted: false,
                Rev: 1,
                LastAdminBy: null,
                LastAdminAt: null,
                AdminSummary: null,
                Trail: MakeTrail(new CustodyPaperTrailEvent
                {
                    TimestampUtc = nowUtc.AddHours(-6),
                    ActorName = "Marcus Vance",
                    ActorRole = "Admin (Shep North)",
                    Action = "Pick List Created",
                    Details = "Released open Pick List for CNRL Kirby South field tie-in."
                }),
                Lines: new[]
                {
                    new SeedLine("TEE6-STDWPHY52", "6\" STD Seamless Tee WPHY-52", "Fittings", 4m, 0m, "EA", "1W Pad", "HT-251078C-01, HT-251078C-02", "HT-251078C-01", "Pallet", "", "", false, null, false, false, false, false, null),
                    new SeedLine("GSK4-300SW316L", "4\" 300# Spiral Wound Gasket 316L/FG/CS", "SNG", 12m, 0m, "EA", "Warehouse Bin: 2B14", "HT-GSK-881, HT-GSK-882", "HT-GSK-881", "Box", "", "", false, null, false, false, false, false, null)
                }
            ),

            // 2. Open Pick List (Fulton - Enbridge 261030 -> Fabrication)
            new(
                BolNumber: NextBolNumber("261030", "Fulton", "Fabrication", null),
                ClientName: "Enbridge",
                JobNumber: "261030",
                OriginYard: "Fulton",
                DestYard: null,
                DestDept: "Fabrication",
                ShipTo: "Fulton Fab Bay 3",
                Type: "Department Issue",
                Priorities: "105",
                BolStatus: "Pick List",
                KitStatus: "Open - Pending Kitting",
                AssignedKitter: null,
                StartedBy: null,
                StartedAt: null,
                SubmittedBy: null,
                SubmittedAt: null,
                ApprovedBy: null,
                ApprovedAt: null,
                CustodyTo: null,
                InventoryStaged: false,
                InventoryDeducted: false,
                Rev: 1,
                LastAdminBy: null,
                LastAdminAt: null,
                AdminSummary: null,
                Trail: MakeTrail(new CustodyPaperTrailEvent
                {
                    TimestampUtc = nowUtc.AddHours(-5),
                    ActorName = "Devon Brooks",
                    ActorRole = "Admin (Fulton)",
                    Action = "Pick List Created",
                    Details = "Created shop issue Pick List for Fulton Fabrication Bay 3."
                }),
                Lines: new[]
                {
                    new SeedLine("ELB3-90LRSTD-Y52", "3\" 90 Deg LR Elbow STD WPHY-52", "Fittings", 8m, 0m, "EA", "1W Pad", "HT-261030C-01", "HT-261030C-01", "Pallet", "", "", false, null, false, false, false, false, null)
                }
            ),

            // 3. In-Progress Kitting Pick List WITH Live Admin-Edited Conflict Line (Shep North - CNRL 251078C)
            new(
                BolNumber: NextBolNumber("251078", "Shep North", "Driver / External Client", null),
                ClientName: "CNRL",
                JobNumber: "251078",
                OriginYard: "Shep North",
                DestYard: null,
                DestDept: "Driver / External Client",
                ShipTo: "CNRL Horizon Module Yard",
                Type: "Shiploose",
                Priorities: "101",
                BolStatus: "Pick List",
                KitStatus: "In Progress - Kitting",
                AssignedKitter: "Cole Mercer",
                StartedBy: "Cole Mercer",
                StartedAt: nowUtc.AddHours(-2),
                SubmittedBy: null,
                SubmittedAt: null,
                ApprovedBy: null,
                ApprovedAt: null,
                CustodyTo: null,
                InventoryStaged: true,
                InventoryDeducted: false,
                Rev: 2,
                LastAdminBy: "Marcus Vance",
                LastAdminAt: nowUtc.AddMinutes(-15),
                AdminSummary: "FLG2-1RFWNST350: 6 -> 4 | Added INST2-PT316SS (2 EA)",
                Trail: MakeTrail(
                    new CustodyPaperTrailEvent
                    {
                        TimestampUtc = nowUtc.AddHours(-3),
                        ActorName = "Marcus Vance",
                        ActorRole = "Admin (Shep North)",
                        Action = "Pick List Created",
                        Details = "Created Pick List for CNRL Horizon Module Yard."
                    },
                    new CustodyPaperTrailEvent
                    {
                        TimestampUtc = nowUtc.AddHours(-2),
                        ActorName = "Cole Mercer",
                        ActorRole = "Kitter (Shep North)",
                        Action = "Kitting Started",
                        Details = "Began kitting onto Pallet 1 and Assembly Cart 1."
                    },
                    new CustodyPaperTrailEvent
                    {
                        TimestampUtc = nowUtc.AddMinutes(-15),
                        ActorName = "Marcus Vance",
                        ActorRole = "Admin (Shep North)",
                        Action = "Admin Edited Active Pick List",
                        Details = "Rev v2: FLG2-1RFWNST350: 6 -> 4 | Added INST2-PT316SS (2 EA)"
                    }
                ),
                Lines: new[]
                {
                    new SeedLine("FLG2-1RFWNST350", "2\" 150# RF Weld Neck Flange Std A350-LF2 CL.1", "Flange", 4m, 6m, "EA", "Warehouse Bin: 1A11", "HT-FLG-101, HT-FLG-102", "HT-FLG-101", "Pallet", "Pallet 1", "Walkway", false, 6m, true, false, false, true, "Admin Marcus Vance changed qty 6 -> 4 (already kitted 6)"),
                    new SeedLine("VLV3-600BALL-WCB", "3\" 600# Ball Valve Flanged RF A216-WCB NACE", "Valve", 4m, 4m, "EA", "Warehouse Bin: 2B14", "HT-VLV-410, HT-VLV-411", "HT-VLV-410", "Assembly Cart", "Assembly Cart 1", "Warehouse Bin: 1C23", false, null, false, false, false, false, null),
                    new SeedLine("INST2-PT316SS", "Pressure Transmitter Manifold 316SS 1/2\" NPT", "Instrumentation", 2m, 0m, "EA", "Warehouse Bin: 1A11", "HT-INST-90", "HT-INST-90", "Box", "", "", false, null, false, false, true, false, "Added by Admin Marcus Vance")
                }
            ),

            // 4. Staged - Pending Admin Review (Shep South - Cenovus 251079 -> Assembly)
            new(
                BolNumber: NextBolNumber("251079", "Shep South", "Assembly", null),
                ClientName: "Cenovus",
                JobNumber: "251079",
                OriginYard: "Shep South",
                DestYard: null,
                DestDept: "Assembly",
                ShipTo: "Shep South Assembly",
                Type: "Assembly",
                Priorities: "103",
                BolStatus: "Pick List",
                KitStatus: "Staged - Pending Admin Review",
                AssignedKitter: "Derek Solis",
                StartedBy: "Derek Solis",
                StartedAt: nowUtc.AddHours(-4),
                SubmittedBy: "Derek Solis",
                SubmittedAt: nowUtc.AddMinutes(-25),
                ApprovedBy: null,
                ApprovedAt: null,
                CustodyTo: null,
                InventoryStaged: true,
                InventoryDeducted: false,
                Rev: 1,
                LastAdminBy: null,
                LastAdminAt: null,
                AdminSummary: null,
                Trail: MakeTrail(
                    new CustodyPaperTrailEvent
                    {
                        TimestampUtc = nowUtc.AddHours(-5),
                        ActorName = "Elena Rostova",
                        ActorRole = "Admin (Shep South)",
                        Action = "Pick List Created",
                        Details = "Created Assembly Pick List for Cenovus 251079C."
                    },
                    new CustodyPaperTrailEvent
                    {
                        TimestampUtc = nowUtc.AddHours(-4),
                        ActorName = "Derek Solis",
                        ActorRole = "Kitter (Shep South)",
                        Action = "Kitting Started",
                        Details = "Started picking assembly hardware."
                    },
                    new CustodyPaperTrailEvent
                    {
                        TimestampUtc = nowUtc.AddMinutes(-25),
                        ActorName = "Derek Solis",
                        ActorRole = "Kitter (Shep South)",
                        Action = "Submitted as Staged",
                        Details = "All active lines kitted & staged. Awaiting Shep South Materials Admin approval before custody leaves Materials Department."
                    }
                ),
                Lines: new[]
                {
                    new SeedLine("VLV2-800GATE-LF2", "2\" 800# Gate Valve Socket Weld A350-LF2", "Valve", 6m, 6m, "EA", "Warehouse Bin: 2B14", "HT-251079C-01, HT-251079C-02", "HT-251079C-01", "Assembly Cart", "Assembly Cart 1", "1W Tent", false, null, false, false, false, false, null),
                    new SeedLine("GSK4-300SW316L", "4\" 300# Spiral Wound Gasket 316L/FG/CS", "SNG", 10m, 10m, "EA", "Warehouse Bin: 2B22", "HT-251079C-G1", "HT-251079C-G1", "Crate", "Crate 1", "Warehouse Floor: Aisle 2", false, null, false, false, false, false, null)
                }
            ),

            // 5. Approved - Ready for Driver (Fulton - Enbridge 261030 -> Driver / External Client)
            new(
                BolNumber: NextBolNumber("261030", "Fulton", "Driver / External Client", null),
                ClientName: "Enbridge",
                JobNumber: "261030",
                OriginYard: "Fulton",
                DestYard: null,
                DestDept: "Driver / External Client",
                ShipTo: "Enbridge Edmonton Terminal",
                Type: "Shiploose",
                Priorities: "102",
                BolStatus: "Ready for Driver",
                KitStatus: "Approved - Ready for Driver",
                AssignedKitter: "Brett Kowalski",
                StartedBy: "Brett Kowalski",
                StartedAt: nowUtc.AddHours(-7),
                SubmittedBy: "Brett Kowalski",
                SubmittedAt: nowUtc.AddHours(-3),
                ApprovedBy: "Devon Brooks",
                ApprovedAt: nowUtc.AddHours(-1),
                CustodyTo: "Staged for Driver Dispatch (Enbridge Edmonton Terminal)",
                InventoryStaged: true,
                InventoryDeducted: false,
                Rev: 1,
                LastAdminBy: null,
                LastAdminAt: null,
                AdminSummary: null,
                Trail: MakeTrail(
                    new CustodyPaperTrailEvent
                    {
                        TimestampUtc = nowUtc.AddHours(-8),
                        ActorName = "Devon Brooks",
                        ActorRole = "Admin (Fulton)",
                        Action = "Pick List Created",
                        Details = "Created Enbridge 261030C outbound Pick List."
                    },
                    new CustodyPaperTrailEvent
                    {
                        TimestampUtc = nowUtc.AddHours(-3),
                        ActorName = "Brett Kowalski",
                        ActorRole = "Kitter (Fulton)",
                        Action = "Submitted as Staged",
                        Details = "All lines staged at Walkway."
                    },
                    new CustodyPaperTrailEvent
                    {
                        TimestampUtc = nowUtc.AddHours(-1),
                        ActorName = "Devon Brooks",
                        ActorRole = "Admin (Fulton)",
                        Action = "Admin Approved for Driver",
                        Details = "Approved for driver pickup (Enbridge Edmonton Terminal)."
                    }
                ),
                Lines: new[]
                {
                    new SeedLine("PIPE4-80SMLS333", "4\" Sch 80 Seamless Pipe A333-Gr.6 NACE", "Pipe", 5m, 5m, "EA", "1W Pad", "HT-261030C-P1", "HT-261030C-P1", "Pallet", "Pallet 1", "Walkway", false, null, false, false, false, false, null)
                }
            ),

            // 6. Complete - Custody Transferred (Shep North - CNRL 251078C -> Assembly)
            new(
                BolNumber: NextBolNumber("251078", "Shep North", "Assembly", null),
                ClientName: "CNRL",
                JobNumber: "251078",
                OriginYard: "Shep North",
                DestYard: null,
                DestDept: "Assembly",
                ShipTo: "Shep North Assembly Shop",
                Type: "Department Issue",
                Priorities: "101",
                BolStatus: "Released to Assembly",
                KitStatus: "Complete - Custody Transferred",
                AssignedKitter: "Cole Mercer",
                StartedBy: "Cole Mercer",
                StartedAt: nowUtc.AddDays(-1),
                SubmittedBy: "Cole Mercer",
                SubmittedAt: nowUtc.AddHours(-20),
                ApprovedBy: "Marcus Vance",
                ApprovedAt: nowUtc.AddHours(-18),
                CustodyTo: "Assembly: Peter M. (Assembly)",
                InventoryStaged: true,
                InventoryDeducted: true,
                Rev: 1,
                LastAdminBy: null,
                LastAdminAt: null,
                AdminSummary: null,
                Trail: MakeTrail(
                    new CustodyPaperTrailEvent
                    {
                        TimestampUtc = nowUtc.AddDays(-1),
                        ActorName = "Cole Mercer",
                        ActorRole = "Kitter (Shep North)",
                        Action = "Submitted as Staged",
                        Details = "Kitted onto Assembly Cart 1 and staged at Assembly."
                    },
                    new CustodyPaperTrailEvent
                    {
                        TimestampUtc = nowUtc.AddHours(-18),
                        ActorName = "Marcus Vance",
                        ActorRole = "Admin (Shep North)",
                        Action = "Custody Transferred Outside Department",
                        Details = "Finalized handoff to Assembly: Peter M. (Assembly)."
                    }
                ),
                Lines: new[]
                {
                    new SeedLine("VLV3-600BALL-WCB", "3\" 600# Ball Valve Flanged RF A216-WCB NACE", "Valve", 3m, 3m, "EA", "Warehouse Bin: 2B14", "HT-VLV-410", "HT-VLV-410", "Assembly Cart", "Assembly Cart 1", "Assembly", false, null, false, false, false, false, null)
                }
            ),

            // 7. Complete - Custody Transferred (Leduc - AltaGas 251048 -> Hydro)
            new(
                BolNumber: NextBolNumber("251048", "Leduc", "Hydro", null),
                ClientName: "AltaGas",
                JobNumber: "251048",
                OriginYard: "Leduc",
                DestYard: null,
                DestDept: "Hydro",
                ShipTo: "Leduc Hydro Test Bay",
                Type: "Department Issue",
                Priorities: "104",
                BolStatus: "Released to Hydro",
                KitStatus: "Complete - Custody Transferred",
                AssignedKitter: "Wyatt Dempsey",
                StartedBy: "Wyatt Dempsey",
                StartedAt: nowUtc.AddDays(-1),
                SubmittedBy: "Wyatt Dempsey",
                SubmittedAt: nowUtc.AddHours(-19),
                ApprovedBy: "Tasha Sterling",
                ApprovedAt: nowUtc.AddHours(-16),
                CustodyTo: "Hydro: Tyler W. (Hydro)",
                InventoryStaged: true,
                InventoryDeducted: true,
                Rev: 1,
                LastAdminBy: null,
                LastAdminAt: null,
                AdminSummary: null,
                Trail: MakeTrail(
                    new CustodyPaperTrailEvent
                    {
                        TimestampUtc = nowUtc.AddHours(-19),
                        ActorName = "Wyatt Dempsey",
                        ActorRole = "Kitter (Leduc)",
                        Action = "Submitted as Staged",
                        Details = "Staged hydro test blinds and gaskets at Hydro bay."
                    },
                    new CustodyPaperTrailEvent
                    {
                        TimestampUtc = nowUtc.AddHours(-16),
                        ActorName = "Tasha Sterling",
                        ActorRole = "Admin (Leduc)",
                        Action = "Custody Transferred Outside Department",
                        Details = "Finalized handoff to Hydro: Tyler W. (Hydro)."
                    }
                ),
                Lines: new[]
                {
                    new SeedLine("FLG2-1RFWNST350", "2\" 150# RF Weld Neck Flange Std A350-LF2 CL.1", "Flange", 4m, 4m, "EA", "Warehouse Bin: 1A11", "HT-251048C-01", "HT-251048C-01", "Crate", "Crate 1", "Hydro", false, null, false, false, false, false, null)
                }
            ),

            // 8. Open Inter-Yard Pick List (Leduc -> Shep North)
            new(
                BolNumber: NextBolNumber("251048", "Leduc", "Driver / Inter-Yard", "Shep North"),
                ClientName: "AltaGas",
                JobNumber: "251048",
                OriginYard: "Leduc",
                DestYard: "Shep North",
                DestDept: "Driver / Inter-Yard",
                ShipTo: "Alstar Shep North Yard",
                Type: "Shiploose",
                Priorities: "104",
                BolStatus: "Pick List",
                KitStatus: "Open - Pending Kitting",
                AssignedKitter: null,
                StartedBy: null,
                StartedAt: null,
                SubmittedBy: null,
                SubmittedAt: null,
                ApprovedBy: null,
                ApprovedAt: null,
                CustodyTo: null,
                InventoryStaged: false,
                InventoryDeducted: false,
                Rev: 1,
                LastAdminBy: null,
                LastAdminAt: null,
                AdminSummary: null,
                Trail: MakeTrail(new CustodyPaperTrailEvent
                {
                    TimestampUtc = nowUtc.AddHours(-2),
                    ActorName = "Tasha Sterling",
                    ActorRole = "Admin (Leduc)",
                    Action = "Pick List Created",
                    Details = "Created inter-yard shuttle Pick List Leduc -> Shep North."
                }),
                Lines: new[]
                {
                    new SeedLine("TEE6-STDWPHY52", "6\" STD Seamless Tee WPHY-52", "Fittings", 2m, 0m, "EA", "1W Pad", "HT-251048C-T1", "HT-251048C-T1", "Pallet", "", "", false, null, false, false, false, false, null)
                }
            )
        };

        foreach (var s in seeds)
        {
            foreach (var l in s.Lines)
            {
                if (!l.IsCustomLine)
                {
                    EnsureReceivingStock(
                        s.OriginYard,
                        s.JobNumber,
                        l.BomId,
                        l.Description,
                        l.Category,
                        l.Unit,
                        l.SourceBin,
                        l.AvailableHeats,
                        Math.Max(30m, Math.Max(l.Ordered, l.Picked) + 20m));
                }
            }

            var activePicked = s.Lines
                .Where(l => !l.WasRemoved && l.Picked > 0)
                .Select(l => ((string?)l.ContainerType, (string?)l.KitLocation));
            var (carts, pallets, crates, boxes) = ShippingService.ComputeAllContainerCounts(activePicked);

            var bol = new BillOfLading
            {
                BolNumber = s.BolNumber,
                JobNumber = s.JobNumber,
                OrderSuffix = HUB.Core.Services.JobNumberNormalizer.ResolveYardOrderSuffix(s.OriginYard),
                OriginYard = s.OriginYard,
                DestinationYard = s.DestYard,
                DestinationDepartment = s.DestDept,
                ShipFrom = $"Alstar Group - {s.OriginYard}",
                ShipTo = s.ShipTo,
                Priorities = s.Priorities,
                Type = s.Type,
                Kitter = s.AssignedKitter ?? "Materials Kitting",
                Status = s.BolStatus,
                PickListStatus = s.KitStatus,
                InventoryStaged = s.InventoryStaged,
                InventoryDeducted = s.InventoryDeducted,
                AssemblyCartCount = carts,
                PalletCount = pallets,
                CrateCount = crates,
                BoxCount = boxes,
                RevisionVersion = s.Rev,
                LastAdminEditedBy = s.LastAdminBy,
                LastAdminEditedAt = s.LastAdminAt,
                AdminApprovedBy = s.ApprovedBy,
                AdminApprovedAt = s.ApprovedAt,
                CustodyTransferredTo = s.CustodyTo,
                CustodyPaperTrailJson = s.Trail,
                DateCreated = DateTime.Now.AddHours(-4)
            };

            context.BillsOfLading.Add(bol);
            context.SaveChanges();

            var bolLines = new List<BolLineItem>();
            foreach (var l in s.Lines)
            {
                var bl = new BolLineItem
                {
                    BillOfLadingId = bol.Id,
                    BolNumber = bol.BolNumber,
                    BomId = l.BomId,
                    Description = l.Description,
                    Category = l.Category,
                    Quantity = l.Ordered,
                    QuantityPicked = l.Picked,
                    Unit = l.Unit,
                    HeatNumber = l.SelectedHeat,
                    SourceLocation = l.SourceBin,
                    KitContainerType = l.ContainerType,
                    KittedLocation = l.KitLocation,
                    StageLocation = l.StageLocation,
                    IsCustomLine = l.IsCustomLine,
                    PreviousOrderedQuantity = l.PrevOrdered,
                    WasModifiedByAdmin = l.WasModified,
                    WasRemovedByAdmin = l.WasRemoved,
                    WasAddedByAdmin = l.WasAdded,
                    HasPickedConflict = l.HasConflict,
                    AdminEditNote = l.AdminEditNote
                };
                bolLines.Add(bl);
                context.BolLineItems.Add(bl);
            }
            context.SaveChanges();

            var kitEntry = new KittingLogEntry
            {
                BillOfLadingId = bol.Id,
                BolNumber = bol.BolNumber,
                ClientName = s.ClientName,
                JobNumber = s.JobNumber,
                OrderSuffix = HUB.Core.Services.JobNumberNormalizer.ResolveYardOrderSuffix(s.OriginYard),
                OriginYard = s.OriginYard,
                DestinationYard = s.DestYard,
                DestinationDepartment = s.DestDept,
                ShipTo = s.ShipTo,
                Type = s.Type,
                Priorities = s.Priorities,
                Status = s.KitStatus,
                AssignedKitter = s.AssignedKitter,
                StartedByKitter = s.StartedBy,
                StartedAt = s.StartedAt,
                SubmittedByKitter = s.SubmittedBy,
                SubmittedAt = s.SubmittedAt,
                ApprovedByAdmin = s.ApprovedBy,
                ApprovedAt = s.ApprovedAt,
                CustodyTransferredTo = s.CustodyTo,
                CustodyPaperTrailJson = s.Trail,
                AssemblyCartCount = carts,
                PalletCount = pallets,
                CrateCount = crates,
                BoxCount = boxes,
                RevisionVersion = s.Rev,
                LastAdminEditedBy = s.LastAdminBy,
                LastAdminEditedAt = s.LastAdminAt,
                AdminChangeSummary = s.AdminSummary,
                DateCreated = DateTime.UtcNow.AddHours(-4)
            };
            context.KittingLogs.Add(kitEntry);
            context.SaveChanges();

            bol.KittingLogEntryId = kitEntry.Id;

            for (int i = 0; i < s.Lines.Length; i++)
            {
                var l = s.Lines[i];
                var bl = bolLines[i];

                context.KittingLines.Add(new KittingLineItem
                {
                    KittingLogEntryId = kitEntry.Id,
                    BolLineItemId = bl.Id,
                    BomId = l.BomId,
                    Description = l.Description,
                    Category = l.Category,
                    QuantityOrdered = l.Ordered,
                    QuantityPicked = l.Picked,
                    Unit = l.Unit,
                    SourceBinLocation = l.SourceBin,
                    AvailableHeatNumbers = l.AvailableHeats,
                    SelectedHeatNumber = l.SelectedHeat,
                    KitContainerType = l.ContainerType,
                    KitLocation = l.KitLocation,
                    StageLocation = l.StageLocation,
                    IsCustomLine = l.IsCustomLine,
                    PreviousOrderedQuantity = l.PrevOrdered,
                    WasModifiedByAdmin = l.WasModified,
                    WasRemovedByAdmin = l.WasRemoved,
                    WasAddedByAdmin = l.WasAdded,
                    HasPickedConflict = l.HasConflict,
                    AdminEditNote = l.AdminEditNote,
                    LastPickedBy = l.Picked > 0 ? s.AssignedKitter : null,
                    LastPickedAt = l.Picked > 0 ? nowUtc.AddMinutes(-30) : null
                });

                // Seed matching Staged or Kitted // Issued MaterialItem rows for live Inventory sync
                if (!l.IsCustomLine && !l.WasRemoved && l.Picked > 0)
                {
                    bool isIssuedComplete = string.Equals(s.KitStatus, "Complete - Custody Transferred", StringComparison.OrdinalIgnoreCase);
                    context.Materials.Add(new MaterialItem
                    {
                        JobNumber = s.JobNumber,
                        PoNumber = $"BOL-{bol.BolNumber}",
                        Description = l.Description,
                        BomId = l.BomId,
                        Category = l.Category,
                        Unit = l.Unit,
                        QuantityReceived = l.Picked,
                        QuantityShipped = l.Picked,
                        HeatNumber = l.SelectedHeat,
                        YardName = s.OriginYard,
                        OriginYard = s.OriginYard,
                        DestinationYard = s.DestYard,
                        BinLocation = l.StageLocation,
                        PreviousBinLocation = l.SourceBin,
                        TransactionType = isIssuedComplete ? "Kitted // Issued" : "Staged",
                        FormNumber = bol.BolNumber,
                        LinkedBolId = bol.Id,
                        SourceBolLineItemId = bl.Id,
                        KittingType = s.DestDept,
                        Priority = s.Priorities,
                        ReceivedBy = isIssuedComplete ? (s.CustodyTo ?? s.ApprovedBy ?? "Materials Admin") : (s.AssignedKitter ?? "Kitter"),
                        ReceivedDate = DateTime.Now.AddHours(-1),
                        Status = isIssuedComplete ? $"Issued to {s.DestDept}" : "Staged in Kitting",
                        Notes = isIssuedComplete
                            ? $"Custody transferred out of Materials to {s.CustodyTo} via {bol.BolNumber}."
                            : $"Live kitted to {l.KitLocation} staged at {l.StageLocation} for {bol.BolNumber} ({s.DestDept})"
                    });
                }
            }

            context.SaveChanges();
        }
    }

    private sealed record SeedEntry(
        string BolNumber,
        string ClientName,
        string JobNumber,
        string OriginYard,
        string? DestYard,
        string DestDept,
        string ShipTo,
        string Type,
        string Priorities,
        string BolStatus,
        string KitStatus,
        string? AssignedKitter,
        string? StartedBy,
        DateTime? StartedAt,
        string? SubmittedBy,
        DateTime? SubmittedAt,
        string? ApprovedBy,
        DateTime? ApprovedAt,
        string? CustodyTo,
        bool InventoryStaged,
        bool InventoryDeducted,
        int Rev,
        string? LastAdminBy,
        DateTime? LastAdminAt,
        string? AdminSummary,
        string Trail,
        SeedLine[] Lines);

    private sealed record SeedLine(
        string BomId,
        string Description,
        string Category,
        decimal Ordered,
        decimal Picked,
        string Unit,
        string SourceBin,
        string AvailableHeats,
        string SelectedHeat,
        string ContainerType,
        string KitLocation,
        string StageLocation,
        bool IsCustomLine,
        decimal? PrevOrdered,
        bool WasModified,
        bool WasRemoved,
        bool WasAdded,
        bool HasConflict,
        string? AdminEditNote);
}
