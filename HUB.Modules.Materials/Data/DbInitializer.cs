using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Data;

public static class DbInitializer
{
    public static void Initialize(AppDbContext context)
    {
        context.Database.EnsureCreated();

        var yards = UserPersonaService.AllYards; // "Shep North", "Shep South", "Fulton", "Leduc"
        string yy = (DateTime.Now.Year % 100).ToString("00");

        // 1. Seed Bills of Lading first so inter-yard ExpectedOrders & Outbound Materials can link to SourceBolId
        bool isInMemory = string.Equals(context.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.OrdinalIgnoreCase);
        BillOfLading? bol001 = null;
        BillOfLading? interYardOutboundBol = null;
        var shippingMockBolNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!context.BillsOfLading.Any())
        {
            var persistedBols = isInMemory ? null : BillOfLading.LoadPersistedBols();
            if (persistedBols != null && persistedBols.Count > 0)
            {
                foreach (var b in persistedBols)
                {
                    b.Id = 0;
                    if (string.IsNullOrWhiteSpace(b.OriginYard)) b.OriginYard = "Shep North";
                    if (b.LineItems != null)
                    {
                        foreach (var li in b.LineItems)
                        {
                            li.Id = 0;
                            li.BillOfLadingId = 0;
                        }
                    }
                }
                context.BillsOfLading.AddRange(persistedBols);
                context.SaveChanges();
                bol001 = context.BillsOfLading.FirstOrDefault(b =>
                    b.BolNumber == "BOL-251078-SN-S-0001" || b.BolNumber.EndsWith(".BOL001", StringComparison.OrdinalIgnoreCase));
                interYardOutboundBol = context.BillsOfLading.FirstOrDefault(b =>
                    b.BolNumber == "BOL-251078-SN-SS-0004" || b.BolNumber.EndsWith(".BOL004", StringComparison.OrdinalIgnoreCase))
                    ?? context.BillsOfLading.FirstOrDefault(b => !string.IsNullOrWhiteSpace(b.DestinationYard));
            }
            else
            {
                var seedBols = new List<BillOfLading>
                {
                    new BillOfLading
                    {
                        BolNumber = "BOL-251078-SN-S-0001",
                        JobNumber = "251078",
                        OrderSuffix = "C",
                        OriginYard = "Shep North",
                        DestinationYard = null,
                        ShipFrom = "Alstar Group - Shep North Yard\n8700 Venture Ave\nCalgary, AB T3S 0A2",
                        ShipTo = "Cenovus",
                        BatchId = 101,
                        Priorities = "101",
                        ControlNumber = "10101A",
                        Type = "Shiploose",
                        Kitter = "Marcus Vance",
                        PalletCount = 1,
                        CrateCount = 0,
                        Status = "Ready for Driver",
                        InventoryStaged = true,
                        InventoryDeducted = false,
                        DateCreated = DateTime.Now.AddDays(-2),
                        Notes = "Priority 101 shiploose valves and gaskets staged in Shep North Walkway for Cenovus.",
                        LineItems =
                        {
                            new BolLineItem
                            {
                                BolNumber = "BOL-251078-SN-S-0001",
                                BomId = "CNRL-CSS-026",
                                Description = "4\" HUB CONNECTION ANGLE CHOKE VALVE 1500# TAG# HV-XX05",
                                Category = "Valve",
                                Quantity = 2,
                                Unit = "EA",
                                HeatNumber = "1000353567",
                                SourceLocation = "1A11",
                                KittedLocation = "Pallet 1",
                                Notes = "Priority 101 Shiploose"
                            }
                        }
                    },
                    new BillOfLading
                    {
                        BolNumber = "BOL-251078-F-S-0002",
                        JobNumber = "251078",
                        OrderSuffix = "C",
                        OriginYard = "Fulton",
                        DestinationYard = null,
                        ShipFrom = "Alstar Group - Fulton Fab Yard\nEdmonton, AB",
                        ShipTo = "Cenovus",
                        BatchId = 102,
                        Priorities = "3, 7-10",
                        Type = "Assembly",
                        Kitter = "Devon Brooks",
                        PalletCount = 2,
                        CrateCount = 2,
                        Status = "Signed & Dispatched",
                        InventoryStaged = true,
                        InventoryDeducted = true,
                        DriverName = "D. Kowalski",
                        CarrierName = "Alstar Flatbed Fleet",
                        TruckNumber = "TRK-402",
                        DriverSignedAt = DateTime.Now.AddDays(-2),
                        ShipperSignedBy = "Devon Brooks",
                        DateCreated = DateTime.Now.AddDays(-3),
                        Notes = "Prefabricated pipe spool assemblies and pipe shoes secured on flatbed skids."
                    },
                    new BillOfLading
                    {
                        BolNumber = "BOL-251078-L-S-0003",
                        JobNumber = "251078",
                        OrderSuffix = "L",
                        OriginYard = "Leduc",
                        DestinationYard = null,
                        ShipFrom = "Alstar Group - Leduc Yard\nLeduc, AB",
                        ShipTo = "Cenovus",
                        BatchId = 104,
                        Priorities = "11-14, 18",
                        Type = "Shiploose",
                        Kitter = "Tasha Sterling",
                        PalletCount = 4,
                        CrateCount = 0,
                        Status = "Draft",
                        InventoryStaged = false,
                        InventoryDeducted = false,
                        DateCreated = DateTime.Now.AddDays(-1),
                        Notes = "Flange kits and spiral wound gaskets draft list awaiting line items."
                    },
                    new BillOfLading
                    {
                        BolNumber = "BOL-251078-SN-SS-0004",
                        JobNumber = "251078",
                        OrderSuffix = "C",
                        OriginYard = "Shep North",
                        DestinationYard = "Shep South",
                        ShipFrom = "Alstar Group - Shep North Yard\n8700 Venture Ave\nCalgary, AB",
                        ShipTo = "Alstar Group - Shep South Yard",
                        BatchId = 105,
                        Priorities = "101",
                        Type = "Shiploose",
                        Kitter = "Marcus Vance",
                        PalletCount = 1,
                        CrateCount = 0,
                        Status = "Signed & Dispatched",
                        InventoryStaged = true,
                        InventoryDeducted = true,
                        DriverName = "R. Henderson",
                        CarrierName = "Alstar Shuttle",
                        TruckNumber = "SH-12",
                        DriverSignedAt = DateTime.Now.AddHours(-3),
                        ShipperSignedBy = "Marcus Vance",
                        DateCreated = DateTime.Now.AddHours(-5),
                        Notes = "Inter-yard stock transfer from Shep North (1A11) to Shep South for spool 10101A kitting.",
                        LineItems =
                        {
                            new BolLineItem
                            {
                                BolNumber = "BOL-251078-SN-SS-0004",
                                BomId = "FLG2-1RFWNST350",
                                Description = "2\" 150# RF Weld Neck Std A350-LF2 CL.1",
                                Category = "Flange",
                                Quantity = 6,
                                Unit = "EA",
                                HeatNumber = "HT-SN-8812",
                                SourceLocation = "1A11",
                                KittedLocation = "Pallet 1",
                                Notes = "Pulled from Shep North bin 1A11 for Shep South fab bay"
                            }
                        }
                    }
                };

                var shippingMockBols = ShippingMockDataSeeder.BuildActiveJobsMockBols(DateTime.Now);
                foreach (var mb in shippingMockBols)
                {
                    if (!seedBols.Any(sb => string.Equals(sb.BolNumber, mb.BolNumber, StringComparison.OrdinalIgnoreCase)))
                    {
                        seedBols.Add(mb);
                        shippingMockBolNumbers.Add(mb.BolNumber);
                    }
                }

                context.BillsOfLading.AddRange(seedBols);
                context.SaveChanges();
                bol001 = seedBols[0];
                interYardOutboundBol = seedBols.FirstOrDefault(b => b.BolNumber == "BOL-251078-SN-SS-0004");
                if (!isInMemory)
                {
                    BillOfLading.SavePersistedBols(context.BillsOfLading.ToList());
                }
            }
        }

        // 2. Seed Materials Inventory distributed across all 4 Yards + overlapping bin names + Kitting & Outbound examples
        if (!context.Materials.Any())
        {
            var invService = new InventoryImportService();
            var materials = invService.LoadAllInventoryTransactions();
            if (materials.Count == 0)
            {
                var importService = new ShipmentImportService();
                materials = importService.LoadMaterialItems();
            }

            if (materials.Count > 0)
            {
                for (int i = 0; i < materials.Count; i++)
                {
                    var m = materials[i];
                    m.Id = 0;
                    // Deterministic multi-yard assignment by PO (FNV-1a hash, consistent across runs)
                    m.YardName = yards[UrlSafetyHelper.ComputeStableBucket(m.PoNumber, yards.Count)];

                    if (string.Equals(m.TransactionType, "Kitted // Issued", StringComparison.OrdinalIgnoreCase) &&
                        string.IsNullOrWhiteSpace(m.KittingType))
                    {
                        m.KittingType = (i % 3) switch
                        {
                            0 => "Fabrication",
                            1 => "Assembly",
                            _ => "Shiploose"
                        };
                        m.Priority = string.IsNullOrWhiteSpace(m.Priority) ? "101" : m.Priority;
                        if (m.KittingType == "Fabrication" && string.IsNullOrWhiteSpace(m.ControlNumber))
                        {
                            m.ControlNumber = $"101{(i % 25) + 1:00}A";
                        }
                    }
                }
                context.Materials.AddRange(materials);
            }

            // Explicit multi-yard showcase items demonstrating identical bin names ("1A11", "1W Pad", "Walkway", "Quarantine") in each yard
            foreach (var yard in yards)
            {
                var yardSuffix = HUB.Core.Services.JobNumberNormalizer.ResolveYardOrderSuffix(yard);
                context.Materials.AddRange(new[]
                {
                    new MaterialItem
                    {
                        JobNumber = "251078",
                        OrderSuffix = yardSuffix,
                        PoNumber = "251078C0435",
                        ReceiverId = $"REC-{yard.Replace(" ", "")}-01",
                        VendorName = "Comco Pipe and Supply Company",
                        Description = "2\" 150# RF Weld Neck Std A350-LF2 CL.1",
                        BomId = "FLG2-1RFWNST350",
                        QuantityShipped = 20,
                        QuantityReceived = 20,
                        Unit = "EA",
                        HeatNumber = $"HT-{yard.Replace(" ", "").ToUpperInvariant()}-01\nHT-{yard.Replace(" ", "").ToUpperInvariant()}-02",
                        BinLocation = "1A11",
                        YardName = yard,
                        ReceivedBy = "Receiver",
                        ReceivedDate = DateTime.Now.AddDays(-6),
                        Status = "Received",
                        TransactionType = "Rec",
                        FormNumber = $"PS-{yard.Substring(0, 2).ToUpperInvariant()}-1001",
                        Category = "Flange",
                        Subcategory = "RFWN",
                        Notes = $"Seeded on-hand flange stock at {yard} bin 1A11."
                    },
                    new MaterialItem
                    {
                        JobNumber = "251078",
                        OrderSuffix = yardSuffix,
                        PoNumber = "251078C0431",
                        ReceiverId = $"REC-{yard.Replace(" ", "")}-02",
                        VendorName = "CFP Industries",
                        Description = "2\" Std(3.9) BE x BE A333-Gr.6 SMLS",
                        BomId = "PIPE2ST333",
                        QuantityShipped = 12000,
                        QuantityReceived = 12000,
                        Unit = "MM",
                        HeatNumber = $"HT-PIPE-{yard.Substring(0, 2).ToUpperInvariant()}99",
                        BinLocation = "1W Pad",
                        YardName = yard,
                        ReceivedBy = "Yard Crew",
                        ReceivedDate = DateTime.Now.AddDays(-4),
                        Status = "Received",
                        TransactionType = "Rec",
                        FormNumber = $"PS-{yard.Substring(0, 2).ToUpperInvariant()}-1002",
                        Category = "Pipe",
                        Subcategory = "SMLS",
                        Notes = $"Seeded pipe stock in {yard} 1W Pad."
                    }
                });
            }

            // Explicit Kitting exit example for Spool 10101A (Priority 101 - Fabrication)
            context.Materials.Add(new MaterialItem
            {
                JobNumber = "251078",
                OrderSuffix = "C",
                PoNumber = "251078C0435",
                ReceiverId = "KIT-10101A",
                VendorName = "Alstar Fabrication",
                Description = "2\" 150# RF Weld Neck Std A350-LF2 CL.1",
                BomId = "FLG2-1RFWNST350",
                QuantityShipped = 4,
                QuantityReceived = 4,
                Unit = "EA",
                HeatNumber = "HT-SHEPNORTH-01",
                BinLocation = "1A11",
                YardName = "Shep North",
                ReceivedBy = "Kris",
                ReceivedDate = DateTime.Now.AddDays(-1),
                Status = "Issued",
                TransactionType = "Kitted // Issued",
                FormNumber = "KO-FAB-101",
                Category = "Flange",
                KittingType = "Fabrication",
                ControlNumber = "10101A",
                Priority = "101",
                Notes = "Kitted to Fabrication for Control # 10101A (Priority 101)."
            });

            // Matching Shep North Rec + Staged rows for seeded AOxx.BOL001 so signing BOL001 never drives Shep North negative
            if (bol001 != null)
            {
                context.Materials.Add(new MaterialItem
                {
                    JobNumber = "251078",
                    OrderSuffix = "C",
                    PoNumber = "251078C0013",
                    ReceiverId = "REC-SN-CHV01",
                    VendorName = "Master Flo Valve",
                    Description = "4\" HUB CONNECTION ANGLE CHOKE VALVE 1500# TAG# HV-XX05",
                    BomId = "CNRL-CSS-026",
                    QuantityShipped = 10,
                    QuantityReceived = 10,
                    Unit = "EA",
                    HeatNumber = "1000353567",
                    SerialNumber = "HV-XX05",
                    BinLocation = "1A11",
                    YardName = "Shep North",
                    ReceivedBy = "Marcus Vance",
                    ReceivedDate = DateTime.Now.AddDays(-10),
                    Status = "Received",
                    TransactionType = "Rec",
                    FormNumber = "80225923",
                    Category = "Valve",
                    Subcategory = "Choke",
                    Notes = "Seeded Shep North choke valve stock supporting AOxx.BOL001."
                });

                context.Materials.Add(new MaterialItem
                {
                    JobNumber = "251078",
                    OrderSuffix = "C",
                    PoNumber = bol001.BolNumber,
                    ReceiverId = bol001.BolNumber,
                    VendorName = "Master Flo Valve",
                    Description = "4\" HUB CONNECTION ANGLE CHOKE VALVE 1500# TAG# HV-XX05",
                    BomId = "CNRL-CSS-026",
                    QuantityShipped = 2,
                    QuantityReceived = 2,
                    Unit = "EA",
                    HeatNumber = "1000353567",
                    BinLocation = "Walkway",
                    PreviousBinLocation = "1A11",
                    YardName = "Shep North",
                    OriginYard = "Shep North",
                    LinkedBolId = bol001.Id,
                    SourceBolLineItemId = bol001.LineItems.FirstOrDefault()?.Id,
                    ReceivedBy = "Marcus Vance",
                    ReceivedDate = DateTime.Now.AddDays(-2),
                    Status = "Staged for Shipping",
                    TransactionType = "Staged",
                    FormNumber = bol001.BolNumber,
                    Category = "Valve",
                    Priority = "101",
                    ControlNumber = "10101A",
                    Notes = $"Staged in Shep North Walkway awaiting driver signature for {bol001.BolNumber}."
                });
            }

            // Active Outbound Inter-Yard Inventory entry (Shep North -> Shep South) linked to AOxx.BOL004
            if (interYardOutboundBol != null)
            {
                context.Materials.Add(new MaterialItem
                {
                    JobNumber = "251078",
                    OrderSuffix = "C",
                    PoNumber = interYardOutboundBol.BolNumber,
                    ReceiverId = interYardOutboundBol.BolNumber,
                    VendorName = "Alstar Yard Transfer (Shep North)",
                    Description = "2\" 150# RF Weld Neck Std A350-LF2 CL.1",
                    BomId = "FLG2-1RFWNST350",
                    QuantityShipped = 6,
                    QuantityReceived = 6,
                    Unit = "EA",
                    HeatNumber = "HT-SN-8812",
                    BinLocation = "Walkway",
                    PreviousBinLocation = "1A11",
                    YardName = "Shep North",
                    OriginYard = "Shep North",
                    DestinationYard = "Shep South",
                    IsOutboundCleared = false,
                    LinkedBolId = interYardOutboundBol.Id,
                    SourceBolLineItemId = interYardOutboundBol.LineItems.FirstOrDefault()?.Id,
                    ReceivedBy = "Marcus Vance",
                    ReceivedDate = DateTime.Now.AddHours(-3),
                    Status = "Outbound - In Transit",
                    TransactionType = "Outbound",
                    FormNumber = interYardOutboundBol.BolNumber,
                    Category = "Flange",
                    Priority = "101",
                    Notes = $"Signed by driver R. Henderson on {interYardOutboundBol.BolNumber}; en route from Shep North to Shep South."
                });
            }

            // Multi-client & multi-job inventory showcase records (CNRL Job 251082 & Cenovus Job 261073)
            context.Materials.AddRange(new[]
            {
                new MaterialItem
                {
                    JobNumber = "251082",
                    OrderSuffix = "C",
                    PoNumber = "251082C0105",
                    ReceiverId = "REC-CNRL2-01",
                    VendorName = "Trans Am Piping Products Ltd",
                    Description = "4\" 300# RF Weld Neck Flange Sch 40 A105N",
                    BomId = "FLG4-3RFWN40105",
                    QuantityShipped = 18,
                    QuantityReceived = 18,
                    Unit = "EA",
                    HeatNumber = "HT-82C-401\nHT-82C-402",
                    BinLocation = "2B14",
                    YardName = "Shep North",
                    ReceivedBy = "Marcus Vance",
                    ReceivedDate = DateTime.Now.AddDays(-3),
                    Status = "Received",
                    TransactionType = "Rec",
                    FormNumber = "PS-82C-105",
                    Category = "Flange",
                    Notes = "CNRL second job (251082C) stock at Shep North."
                },
                new MaterialItem
                {
                    JobNumber = "261073",
                    OrderSuffix = "C",
                    PoNumber = "261073C0088",
                    ReceiverId = "REC-CEN-01",
                    VendorName = "Master Flo Valve",
                    Description = "3\" 600# Ball Valve Flanged RF A216-WCB",
                    BomId = "VLV3-600BALL-CEN",
                    QuantityShipped = 8,
                    QuantityReceived = 8,
                    Unit = "EA",
                    HeatNumber = "HT-CEN-7701",
                    BinLocation = "1A11",
                    YardName = "Shep South",
                    ReceivedBy = "Elena Rostova",
                    ReceivedDate = DateTime.Now.AddDays(-2),
                    Status = "Received",
                    TransactionType = "Rec",
                    FormNumber = "PS-CEN-088",
                    Category = "Valve",
                    Notes = "Cenovus Job 261073C valve stock at Shep South."
                }
            });

            // Seed mock ledger items (Rec, Kitting exits, Staged, Outbound, Transfer In, Quarantine) across all 25 active jobs & 4 yards
            var mockSavedBols = shippingMockBolNumbers.Count > 0
                ? context.BillsOfLading.Where(b => shippingMockBolNumbers.Contains(b.BolNumber)).ToList()
                : context.BillsOfLading.Where(b =>
                    b.BolNumber != "BOL-251078-SN-S-0001" &&
                    b.BolNumber != "BOL-251078-F-S-0002" &&
                    b.BolNumber != "BOL-251078-L-S-0003" &&
                    b.BolNumber != "BOL-251078-SN-SS-0004").ToList();
            foreach (var bol in mockSavedBols)
            {
                bol.LineItems = context.BolLineItems.Where(li => li.BillOfLadingId == bol.Id).ToList();
            }
            var activeJobsMaterials = InventoryMockDataSeeder.BuildActiveJobsMockMaterials(mockSavedBols, DateTime.Now);
            if (activeJobsMaterials.Count > 0)
            {
                context.Materials.AddRange(activeJobsMaterials);
            }

            context.SaveChanges();
        }

        if (!context.ExpectedOrders.Any())
        {
            var importService = new ShipmentImportService();
            var expectedOrders = importService.LoadExpectedOrders();
            if (expectedOrders.Count > 0)
            {
                for (int i = 0; i < expectedOrders.Count; i++)
                {
                    expectedOrders[i].Id = 0;
                    expectedOrders[i].DestinationYard = yards[i % yards.Count];
                }
                context.ExpectedOrders.AddRange(expectedOrders);
            }

            var refDate = new DateTime(2026, 10, 5);
            // Guarantee active 3-day window deliveries exist in every single yard
            for (int y = 0; y < yards.Count; y++)
            {
                var yard = yards[y];
                context.ExpectedOrders.Add(new ExpectedOrder
                {
                    JobNumber = "251078",
                    OrderSuffix = HUB.Core.Services.JobNumberNormalizer.ResolveYardOrderSuffix(yard),
                    PoNumber = $"09{y + 1}0",
                    VendorName = y switch
                    {
                        0 => "Comco Pipe and Supply Company",
                        1 => "Master Flo Valve",
                        2 => "Trans Am Piping Products Ltd",
                        _ => "Spartan Controls"
                    },
                    PackingSlipNumber = $"PS-YD-{y + 1}01",
                    LoadType = y switch
                    {
                        0 => "Flanges & Fittings",
                        1 => "Valves",
                        2 => "Pipe",
                        _ => "Instrumentation"
                    },
                    ExpectedDate = refDate,
                    HasLandedInYard = false,
                    YardStatus = "In Transit",
                    ReceivingStatus = "Not Received",
                    ClientName = "CNRL",
                    ProjectManager = "Ryan Kallis",
                    DestinationYard = yard,
                    Notes = $"Scheduled vendor delivery routed directly to {yard}."
                });
            }

            // Active Inter-Yard incoming order signaled to Shep South from signed Shep North BOL004
            if (interYardOutboundBol != null)
            {
                context.ExpectedOrders.Add(new ExpectedOrder
                {
                    JobNumber = "251078",
                    OrderSuffix = "C",
                    PoNumber = interYardOutboundBol.BolNumber,
                    VendorName = "Alstar Yard Transfer (Shep North)",
                    PackingSlipNumber = interYardOutboundBol.BolNumber,
                    BolNumber = interYardOutboundBol.BolNumber,
                    LoadType = interYardOutboundBol.Type,
                    ExpectedDate = refDate,
                    HasLandedInYard = false,
                    YardStatus = "In Transit",
                    ReceivingStatus = "Not Received",
                    ClientName = "CNRL",
                    ProjectManager = "Ryan Kallis",
                    ShipmentNature = "Inter-Yard Transfer",
                    OriginYard = "Shep North",
                    DestinationYard = "Shep South",
                    SourceBolId = interYardOutboundBol.Id,
                    PalletCount = interYardOutboundBol.PalletCount,
                    CrateCount = interYardOutboundBol.CrateCount,
                    Notes = $"Inter-yard transfer dispatched from Shep North ({interYardOutboundBol.BolNumber}) awaiting arrival at Shep South."
                });
            }

            // Multi-client & multi-job expected deliveries (CNRL 251082 & Cenovus 261073)
            context.ExpectedOrders.AddRange(new[]
            {
                new ExpectedOrder
                {
                    JobNumber = "251082",
                    OrderSuffix = "C",
                    PoNumber = "0110",
                    VendorName = "Trans Am Piping Products Ltd",
                    PackingSlipNumber = "PS-82C-110",
                    LoadType = "Flanges & Fittings",
                    ExpectedDate = refDate,
                    YardStatus = "In Transit",
                    ReceivingStatus = "Not Received",
                    ClientName = "CNRL",
                    ProjectManager = "Ryan Kallis",
                    DestinationYard = "Shep North",
                    Notes = "CNRL Job 251082C flange delivery to Shep North."
                },
                new ExpectedOrder
                {
                    JobNumber = "261073",
                    OrderSuffix = "C",
                    PoNumber = "0092",
                    VendorName = "Spartan Controls",
                    PackingSlipNumber = "PS-CEN-092",
                    LoadType = "Instrumentation",
                    ExpectedDate = refDate,
                    YardStatus = "In Transit",
                    ReceivingStatus = "Not Received",
                    ClientName = "Cenovus",
                    ProjectManager = "S. Patel",
                    DestinationYard = "Shep South",
                    Notes = "Cenovus Job 261073C instrumentation delivery to Shep South."
                }
            });

            // Seed expected deliveries across all 25 active jobs + active inter-yard transfers (excluding BOL004 already seeded above)
            var mockSavedBolsForOrders = shippingMockBolNumbers.Count > 0
                ? context.BillsOfLading.Where(b => shippingMockBolNumbers.Contains(b.BolNumber)).ToList()
                : context.BillsOfLading.Where(b => b.BolNumber != "BOL-251078-SN-SS-0004").ToList();
            var activeJobOrders = OrderingMockDataSeeder.BuildActiveJobsMockOrders(mockSavedBolsForOrders, refDate);
            if (activeJobOrders.Count > 0)
            {
                context.ExpectedOrders.AddRange(activeJobOrders);
            }

            context.SaveChanges();
        }

        // 4. Seed Receiving Logs across all 4 Yards + all 25 Active Jobs (with in-progress inspection lists & lines)
        if (!context.ReceivingLogs.Any())
        {
            var importService = new ShipmentImportService();
            var recLogs = importService.LoadReceivingLogs();
            if (recLogs.Count > 0)
            {
                for (int i = 0; i < recLogs.Count; i++)
                {
                    recLogs[i].Id = 0;
                    recLogs[i].YardName = yards[i % yards.Count];
                }
                context.ReceivingLogs.AddRange(recLogs);
                context.SaveChanges();
            }

            var mockBundles = ReceivingMockDataSeeder.BuildActiveJobsMockReceiving(DateTime.Now);
            if (mockBundles.Count > 0)
            {
                var bolIdsByNumber = context.BillsOfLading
                    .Select(b => new { b.Id, b.BolNumber })
                    .ToList()
                    .ToDictionary(b => b.BolNumber, b => b.Id, StringComparer.OrdinalIgnoreCase);

                var mockEntries = mockBundles.Select(b =>
                {
                    b.Entry.Id = 0;
                    if (!b.Entry.SourceBolId.HasValue &&
                        !string.IsNullOrWhiteSpace(b.Entry.OriginYard) &&
                        !string.IsNullOrWhiteSpace(b.Entry.BolNumber) &&
                        bolIdsByNumber.TryGetValue(b.Entry.BolNumber, out int srcBolId))
                    {
                        b.Entry.SourceBolId = srcBolId;
                    }
                    return b.Entry;
                }).ToList();
                context.ReceivingLogs.AddRange(mockEntries);
                context.SaveChanges();

                var allBundleLines = new List<InspectionLineItem>();
                foreach (var bundle in mockBundles)
                {
                    foreach (var line in bundle.Lines)
                    {
                        line.Id = 0;
                        line.ReceivingLogEntryId = bundle.Entry.Id;
                        allBundleLines.Add(line);
                    }
                }
                if (allBundleLines.Count > 0)
                {
                    context.InspectionLines.AddRange(allBundleLines);
                    context.SaveChanges();
                }
            }
        }

        // 5. Seed Inspection Lines for baseline CSV 0270 & 0438 entries
        if (context.ReceivingLogs.Any())
        {
            var importService = new ShipmentImportService();

            var pendingApprovalEntry = context.ReceivingLogs.FirstOrDefault(r => r.JpKey == "251078C0270" || r.PoNumber == "0270");
            if (pendingApprovalEntry != null && !context.InspectionLines.Any(l => l.ReceivingLogEntryId == pendingApprovalEntry.Id))
            {
                var lines = importService.LoadVistaBomForPo("0270", "251078C0270", pendingApprovalEntry.Id);
                if (lines.Count > 0)
                {
                    foreach (var l in lines) l.Id = 0;
                    lines[0].QuantityReceivedThisShipment = 80;
                    lines[0].HasError = true;
                    lines[0].Notes = "Short 20 EA on shipment (received 80 of 100 EA)";
                    context.InspectionLines.AddRange(lines);
                    pendingApprovalEntry.InspectionDraftJson = System.Text.Json.JsonSerializer.Serialize(lines);
                }
            }

            var inspectingEntry = context.ReceivingLogs.FirstOrDefault(r => r.JpKey == "251078C0438" || r.PoNumber == "0438");
            if (inspectingEntry != null && !context.InspectionLines.Any(l => l.ReceivingLogEntryId == inspectingEntry.Id))
            {
                var lines = importService.LoadVistaBomForPo("0438", "251078C0438", inspectingEntry.Id);
                if (lines.Count > 0)
                {
                    foreach (var l in lines) l.Id = 0;
                    lines[0].QuantityReceivedThisShipment = 1;
                    lines[0].HasError = true;
                    lines[0].Notes = "Short 1 EA on shipment (received 1 of 2 EA)";
                    context.InspectionLines.AddRange(lines);
                    inspectingEntry.InspectionDraftJson = System.Text.Json.JsonSerializer.Serialize(lines);
                }
            }

            context.SaveChanges();
        }

        // 6. Seed Inspection Errors including baseline 251078C errors + all 25 active jobs / 4 yards / inter-yard discrepancies
        if (!context.InspectionErrors.Any())
        {
            var allRecEntries = context.ReceivingLogs.ToList();
            var recLogsById = allRecEntries.ToDictionary(r => r.Id);
            var quarantineMats = context.Materials.Where(m => m.TransactionType == "Quarantine").ToList();

            var activeJobErrors = ErrorLogMockDataSeeder.BuildActiveJobsMockErrors(allRecEntries, quarantineMats, DateTime.Now);
            var coveredReceivingIds = activeJobErrors
                .Where(e => e.ReceivingLogEntryId > 0)
                .Select(e => e.ReceivingLogEntryId)
                .ToHashSet();

            var errorLines = context.InspectionLines.Where(l => l.HasError).ToList();
            foreach (var line in errorLines)
            {
                if (coveredReceivingIds.Contains(line.ReceivingLogEntryId))
                    continue;
                if (!recLogsById.TryGetValue(line.ReceivingLogEntryId, out var entry))
                    continue;

                bool hasQtyShortage = line.QuantityReceivedThisShipment < line.QuantityDue && line.QuantityDue > 0;
                bool hasQtyOverage = line.QuantityReceivedThisShipment > line.QuantityDue;
                bool hasDescMismatch = !line.IsDescriptionMatched && line.QuantityReceivedThisShipment > 0;

                string errType = hasDescMismatch ? "Description Mismatch" :
                                 hasQtyShortage ? "Quantity Shortage" :
                                 hasQtyOverage ? "Quantity Overage" : "Inspection Error";

                string desc = hasQtyShortage
                    ? $"Quantity shortage on Line {line.PoLineNumber} ({line.ItemDescription}): expected {line.QuantityDue} {line.UnitOfMeasure}, received {line.QuantityReceivedThisShipment} {line.UnitOfMeasure} ({line.QuantityDue - line.QuantityReceivedThisShipment} short)."
                    : (!string.IsNullOrWhiteSpace(line.Notes)
                        ? $"Error on Line {line.PoLineNumber} ({line.ItemDescription}): {line.Notes}"
                        : $"Error flagged on Line {line.PoLineNumber} ({line.ItemDescription}) during receiving inspection.");

                context.InspectionErrors.Add(new InspectionError
                {
                    ReceivingLogEntryId = entry.Id,
                    JpKey = entry.JpKey,
                    JobNumber = entry.JobNumber ?? "251078",
                    PoNumber = entry.PoNumber,
                    VendorName = entry.VendorName,
                    PackingSlipNumber = entry.PackingSlipNumber,
                    InspectorName = entry.ReceiverName ?? "Receiver",
                    ArrivalDate = entry.ArrivalDateTime,
                    DateInspected = entry.ReceiveEndTime ?? entry.ReceiveStartTime ?? entry.ArrivalDateTime.AddHours(1),
                    IsQcChecked = entry.QcMtrCheck == "Complete",
                    QcNotes = entry.QcMtrComments,
                    IsSubmittedToScm = entry.IsSubmittedToScm,
                    ScmSubmittedAt = entry.ScmSubmittedAt,
                    ErrorType = errType,
                    ErrorDescription = desc,
                    Severity = hasQtyShortage || hasDescMismatch ? "High" : "Medium",
                    AffectedLineNumber = InspectionError.ParseLineNumber(line.PoLineNumber),
                    BomId = line.BomId,
                    ItemDescription = line.ItemDescription,
                    HeatNumber = line.HeatNumber,
                    QuantityOrdered = line.QuantityOrdered,
                    QuantityDue = line.QuantityDue,
                    QuantityReceived = line.QuantityReceivedThisShipment,
                    Status = "Open",
                    BallInCourt = "Materials / QA Admin",
                    IsResolved = false,
                    YardName = entry.YardName,
                    OriginYard = entry.OriginYard,
                    SourceBolId = entry.SourceBolId,
                    CreatedAt = DateTime.Now.AddHours(-2)
                });
            }

            if (activeJobErrors.Count > 0)
            {
                context.InspectionErrors.AddRange(activeJobErrors);
            }

            // Shared Inter-Yard Transit Discrepancy (from prior shuttle) visible in BOTH Shep North and Shep South Error Logs
            context.InspectionErrors.Add(new InspectionError
            {
                ReceivingLogEntryId = 0,
                JpKey = "251078C-XFER-01",
                JobNumber = "251078",
                OrderSuffix = "C",
                PoNumber = "BOL-251078-SN-SS-0000",
                VendorName = "Alstar Yard Transfer (Shep North)",
                PackingSlipNumber = "BOL-251078-SN-SS-0000",
                InspectorName = "Elena Rostova",
                ArrivalDate = DateTime.Now.AddDays(-1),
                DateInspected = DateTime.Now.AddHours(-20),
                ErrorType = "Damaged Goods",
                ErrorDescription = "Transit flange face gouge observed upon unloading prior inter-yard shuttle from Shep North at Shep South Walkway.",
                Severity = "High",
                AffectedLineNumber = 1,
                BomId = "FLG2-1RFWNST350",
                ItemDescription = "2\" 150# RF Weld Neck Std A350-LF2 CL.1",
                HeatNumber = "HT-SN-8801",
                QuantityOrdered = 4,
                QuantityDue = 4,
                QuantityReceived = 1,
                Status = "Open",
                BallInCourt = "Materials / QA Admin",
                IsResolved = false,
                YardName = "Shep South",
                OriginYard = "Shep North",
                SourceBolId = null,
                CreatedAt = DateTime.Now.AddMinutes(-45)
            });

            context.SaveChanges();

            // Backfill MaterialItem.LinkedErrorId on any Quarantine rows linked via QuarantineMaterialItemId
            var errorsWithQuarantine = context.InspectionErrors
                .Where(e => e.QuarantineMaterialItemId.HasValue)
                .ToList();
            if (errorsWithQuarantine.Count > 0)
            {
                var qIds = errorsWithQuarantine.Select(e => e.QuarantineMaterialItemId!.Value).Distinct().ToList();
                var qMatsById = context.Materials.Where(m => qIds.Contains(m.Id)).ToDictionary(m => m.Id);
                bool linkedChanged = false;
                foreach (var qErr in errorsWithQuarantine)
                {
                    if (qMatsById.TryGetValue(qErr.QuarantineMaterialItemId!.Value, out var qMat) && qMat.LinkedErrorId != qErr.Id)
                    {
                        qMat.LinkedErrorId = qErr.Id;
                        linkedChanged = true;
                    }
                }
                if (linkedChanged)
                {
                    context.SaveChanges();
                }
            }
        }

        // 4. Seed Kitting Log Pick Lists & linked Staged / Kitted // Issued records across all 4 yards
        KittingMockDataSeeder.Seed(context);

        // 5. Ensure all seeded entities carry canonical ORD-/INS-/ERR-/INV- Unique IDs and relational links
        BackfillCanonicalUniqueIds(context);
    }

    public static void BackfillCanonicalUniqueIds(AppDbContext context)
    {
        bool dirty = false;

        var orders = context.ExpectedOrders.ToList();
        var existingOrderIds = orders.Select(o => o.OrderId).Where(id => !string.IsNullOrWhiteSpace(id)).ToList();
        var orderById = new Dictionary<int, ExpectedOrder>();
        var orderByJpKey = new Dictionary<string, ExpectedOrder>(StringComparer.OrdinalIgnoreCase);

        foreach (var o in orders)
        {
            orderById[o.Id] = o;

            if (string.IsNullOrWhiteSpace(o.OrderingYard))
            {
                o.OrderingYard = UniqueIdService.ToYardCode(o.DestinationYard);
                dirty = true;
            }

            if (!o.ExpectedFulfillmentDate.HasValue && o.ExpectedDate.HasValue)
            {
                o.ExpectedFulfillmentDate = o.ExpectedDate;
                dirty = true;
            }

            if (!o.IsInterYardTransfer)
            {
                if (string.IsNullOrWhiteSpace(o.PurchaserType))
                {
                    o.PurchaserType = "AS";
                    dirty = true;
                }

                if (string.IsNullOrWhiteSpace(o.OrderId))
                {
                    o.OrderId = UniqueIdService.GenerateOrderId(existingOrderIds, o.JobNumber, o.PurchaserType, o.DestinationYard);
                    existingOrderIds.Add(o.OrderId);
                    dirty = true;
                }

                if (!string.IsNullOrWhiteSpace(o.JpKey) && !orderByJpKey.ContainsKey(o.JpKey))
                {
                    orderByJpKey[o.JpKey] = o;
                }
            }
        }

        var recs = context.ReceivingLogs.ToList();
        var existingInsIds = recs.Select(r => r.InspectionId).Where(id => !string.IsNullOrWhiteSpace(id)).ToList();
        var recById = new Dictionary<int, ReceivingLogEntry>();
        var recByRecId = new Dictionary<string, ReceivingLogEntry>(StringComparer.OrdinalIgnoreCase);
        var recByJpSlip = new Dictionary<string, ReceivingLogEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var r in recs)
        {
            bool isIy = r.SourceBolId.HasValue || !string.IsNullOrWhiteSpace(r.OriginYard);
            if (!r.ExpectedOrderId.HasValue && !string.IsNullOrWhiteSpace(r.JpKey) && orderByJpKey.TryGetValue(r.JpKey, out var linkedOrderByKey))
            {
                r.ExpectedOrderId = linkedOrderByKey.Id;
                dirty = true;
            }
            if (string.IsNullOrWhiteSpace(r.OrderId))
            {
                if (r.ExpectedOrderId.HasValue && orderById.TryGetValue(r.ExpectedOrderId.Value, out var eo) && !string.IsNullOrWhiteSpace(eo.OrderId))
                {
                    r.OrderId = eo.OrderId;
                    dirty = true;
                }
                else if (!string.IsNullOrWhiteSpace(r.JpKey) && orderByJpKey.TryGetValue(r.JpKey, out var eoByKey) && !string.IsNullOrWhiteSpace(eoByKey.OrderId))
                {
                    r.OrderId = eoByKey.OrderId;
                    dirty = true;
                }
            }

            string inferredPurchaser = isIy
                ? "IY"
                : (string.Equals(r.FreeIssue, "Y", StringComparison.OrdinalIgnoreCase) ? "CS" : r.PurchaserType);
            string normalizedPurchaser = UniqueIdService.ToPurchaserCode(inferredPurchaser, isIy);
            if (!string.Equals(r.PurchaserType, normalizedPurchaser, StringComparison.OrdinalIgnoreCase))
            {
                r.PurchaserType = normalizedPurchaser;
                dirty = true;
            }

            if (string.IsNullOrWhiteSpace(r.InspectionId))
            {
                r.InspectionId = UniqueIdService.GenerateInspectionId(existingInsIds, r.JobNumber, r.PurchaserType, r.YardName, isIy);
                existingInsIds.Add(r.InspectionId);
                dirty = true;
            }

            recById[r.Id] = r;
            if (!string.IsNullOrWhiteSpace(r.RecId) && !recByRecId.ContainsKey(r.RecId))
            {
                recByRecId[r.RecId] = r;
            }
            if (!string.IsNullOrWhiteSpace(r.PackingSlipNumber) && !string.IsNullOrWhiteSpace(r.PoNumber))
            {
                var slipKey = $"{r.YardName}|{r.PoNumber}|{r.PackingSlipNumber}".Trim();
                if (!recByJpSlip.ContainsKey(slipKey)) recByJpSlip[slipKey] = r;
            }
        }

        var inspLines = context.InspectionLines.ToList();
        foreach (var il in inspLines)
        {
            if (recById.TryGetValue(il.ReceivingLogEntryId, out var parentRec))
            {
                if (string.IsNullOrWhiteSpace(il.InspectionId) && !string.IsNullOrWhiteSpace(parentRec.InspectionId))
                {
                    il.InspectionId = parentRec.InspectionId;
                    dirty = true;
                }
                if (string.IsNullOrWhiteSpace(il.OrderId) && !string.IsNullOrWhiteSpace(parentRec.OrderId))
                {
                    il.OrderId = parentRec.OrderId;
                    dirty = true;
                }
            }
        }

        var errors = context.InspectionErrors.ToList();
        var existingErrIds = errors.Select(e => e.ErrorId).Where(id => !string.IsNullOrWhiteSpace(id)).ToList();
        foreach (var e in errors)
        {
            bool isIy = e.SourceBolId.HasValue || !string.IsNullOrWhiteSpace(e.OriginYard);
            if (e.ReceivingLogEntryId > 0 && recById.TryGetValue(e.ReceivingLogEntryId, out var parentRec))
            {
                if (!e.ExpectedOrderId.HasValue && parentRec.ExpectedOrderId.HasValue)
                {
                    e.ExpectedOrderId = parentRec.ExpectedOrderId;
                    dirty = true;
                }
                if (string.IsNullOrWhiteSpace(e.InspectionId))
                {
                    e.InspectionId = parentRec.InspectionId;
                    dirty = true;
                }
                if (string.IsNullOrWhiteSpace(e.OrderId) && !string.IsNullOrWhiteSpace(parentRec.OrderId))
                {
                    e.OrderId = parentRec.OrderId;
                    dirty = true;
                }
                if (!string.IsNullOrWhiteSpace(parentRec.PurchaserType) && !string.Equals(e.PurchaserType, parentRec.PurchaserType, StringComparison.OrdinalIgnoreCase))
                {
                    e.PurchaserType = parentRec.PurchaserType;
                    dirty = true;
                }
            }
            else if (!string.IsNullOrWhiteSpace(e.JpKey) && orderByJpKey.TryGetValue(e.JpKey, out var eo))
            {
                if (!e.ExpectedOrderId.HasValue)
                {
                    e.ExpectedOrderId = eo.Id;
                    dirty = true;
                }
                if (string.IsNullOrWhiteSpace(e.OrderId))
                {
                    e.OrderId = eo.OrderId;
                    dirty = true;
                }
            }

            string normalizedPurch = UniqueIdService.ToPurchaserCode(e.PurchaserType, isIy);
            if (!string.Equals(e.PurchaserType, normalizedPurch, StringComparison.OrdinalIgnoreCase))
            {
                e.PurchaserType = normalizedPurch;
                dirty = true;
            }

            if (string.IsNullOrWhiteSpace(e.ErrorId))
            {
                e.ErrorId = UniqueIdService.GenerateErrorId(existingErrIds, e.JobNumber, e.PurchaserType, e.YardName, isIy);
                existingErrIds.Add(e.ErrorId);
                dirty = true;
            }
        }

        var materials = context.Materials.ToList();
        var existingInvIds = materials.Select(m => m.InventoryId).Where(id => !string.IsNullOrWhiteSpace(id)).ToList();
        var invIdByMaterialId = new Dictionary<int, (string InvId, string OrderId)>();

        foreach (var m in materials)
        {
            bool isIy = !string.IsNullOrWhiteSpace(m.OriginYard) &&
                        (string.Equals(m.TransactionType, "Transfer In", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(m.TransactionType, "Outbound", StringComparison.OrdinalIgnoreCase) ||
                         m.LinkedBolId.HasValue);

            if (!string.IsNullOrWhiteSpace(m.JobNumber) && !string.IsNullOrWhiteSpace(m.PoNumber))
            {
                var jp = m.PoNumber.StartsWith(m.JobNumber, StringComparison.OrdinalIgnoreCase)
                    ? m.PoNumber
                    : $"{m.JobNumber}{m.PoNumber}";
                if (orderByJpKey.TryGetValue(jp, out var eo))
                {
                    if (string.IsNullOrWhiteSpace(m.OrderId))
                    {
                        m.OrderId = eo.OrderId;
                        dirty = true;
                    }
                    if (!m.ExpectedOrderId.HasValue)
                    {
                        m.ExpectedOrderId = eo.Id;
                        dirty = true;
                    }
                }
            }

            ReceivingLogEntry? matchedRec = null;
            if (!string.IsNullOrWhiteSpace(m.ReceiverId) && recByRecId.TryGetValue(m.ReceiverId, out var byRecId))
            {
                matchedRec = byRecId;
            }
            else if (!string.IsNullOrWhiteSpace(m.FormNumber) && !string.IsNullOrWhiteSpace(m.PoNumber) &&
                     recByJpSlip.TryGetValue($"{m.YardName}|{m.PoNumber}|{m.FormNumber}".Trim(), out var bySlip))
            {
                matchedRec = bySlip;
            }

            if (matchedRec != null)
            {
                if (!m.ReceivingLogEntryId.HasValue)
                {
                    m.ReceivingLogEntryId = matchedRec.Id;
                    dirty = true;
                }
                if (!m.ExpectedOrderId.HasValue && matchedRec.ExpectedOrderId.HasValue)
                {
                    m.ExpectedOrderId = matchedRec.ExpectedOrderId;
                    dirty = true;
                }
                if (string.IsNullOrWhiteSpace(m.InspectionId) && !string.IsNullOrWhiteSpace(matchedRec.InspectionId))
                {
                    m.InspectionId = matchedRec.InspectionId;
                    dirty = true;
                }
            }

            string normalizedPurch = UniqueIdService.ToPurchaserCode(m.PurchaserType, isIy);
            if (!string.Equals(m.PurchaserType, normalizedPurch, StringComparison.OrdinalIgnoreCase))
            {
                m.PurchaserType = normalizedPurch;
                dirty = true;
            }

            if (string.IsNullOrWhiteSpace(m.InventoryId))
            {
                m.InventoryId = UniqueIdService.GenerateInventoryId(existingInvIds, m.JobNumber, m.PurchaserType, m.YardName, isIy);
                existingInvIds.Add(m.InventoryId);
                dirty = true;
            }

            invIdByMaterialId[m.Id] = (m.InventoryId, m.OrderId);
        }

        foreach (var bl in context.BolLineItems.ToList())
        {
            if (bl.SourceMaterialItemId.HasValue && invIdByMaterialId.TryGetValue(bl.SourceMaterialItemId.Value, out var matInfo))
            {
                if (string.IsNullOrWhiteSpace(bl.InventoryId))
                {
                    bl.InventoryId = matInfo.InvId;
                    dirty = true;
                }
                if (string.IsNullOrWhiteSpace(bl.OrderId) && !string.IsNullOrWhiteSpace(matInfo.OrderId))
                {
                    bl.OrderId = matInfo.OrderId;
                    dirty = true;
                }
            }
        }

        foreach (var kl in context.KittingLines.ToList())
        {
            if (kl.SourceMaterialItemId.HasValue && invIdByMaterialId.TryGetValue(kl.SourceMaterialItemId.Value, out var matInfo))
            {
                if (string.IsNullOrWhiteSpace(kl.InventoryId))
                {
                    kl.InventoryId = matInfo.InvId;
                    dirty = true;
                }
                if (string.IsNullOrWhiteSpace(kl.OrderId) && !string.IsNullOrWhiteSpace(matInfo.OrderId))
                {
                    kl.OrderId = matInfo.OrderId;
                    dirty = true;
                }
            }
        }

        if (dirty)
        {
            context.SaveChanges();
        }
    }
}
