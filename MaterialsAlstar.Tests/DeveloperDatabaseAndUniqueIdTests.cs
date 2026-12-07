using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Xunit;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Pages;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Tests;

public class DeveloperDatabaseAndUniqueIdTests
{
    private static AppDbContext CreateInMemoryDb(string dbName)
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        return new AppDbContext(opts);
    }

    [Fact]
    public void UniqueIdService_GeneratesExpectedSyntaxAndIncrementsPerJobAcrossYards()
    {
        var orderIds = new List<string>();
        var id1 = UniqueIdService.GenerateOrderId(orderIds, "251078C", "AS", "Shep North");
        Assert.Equal("ORD-251078-AS-SN-0001", id1);
        orderIds.Add(id1);

        // Same job, different purchaser & yard -> increments to 0002 per job
        var id2 = UniqueIdService.GenerateOrderId(orderIds, "251078C", "CS", "Fulton");
        Assert.Equal("ORD-251078-CS-F-0002", id2);
        orderIds.Add(id2);

        // Different job starts cleanly at 0001
        var id3 = UniqueIdService.GenerateOrderId(orderIds, "261030C", "AS", "Leduc");
        Assert.Equal("ORD-261030-AS-L-0001", id3);

        // Inspection IDs (Vendor AS, Client CS, Inter-Yard IY, Blind UNKN)
        var insIds = new List<string>();
        var ins1 = UniqueIdService.GenerateInspectionId(insIds, "251078C", "AS", "Shephard North", isInterYard: false);
        Assert.Equal("INS-251078-AS-SN-0001", ins1);
        insIds.Add(ins1);

        var insIy = UniqueIdService.GenerateInspectionId(insIds, "251078C", "AS", "Shep South", isInterYard: true);
        Assert.Equal("INS-251078-IY-SS-0002", insIy);

        var insBlind = UniqueIdService.GenerateInspectionId(insIds, null, "CS", "Site", isInterYard: false);
        Assert.Equal("INS-UNKN-CS-S-0001", insBlind);

        // Error & Inventory IDs
        var err1 = UniqueIdService.GenerateErrorId(Array.Empty<string>(), "251078C", "AS", "Leduc");
        Assert.Equal("ERR-251078-AS-L-0001", err1);

        var inv1 = UniqueIdService.GenerateInventoryId(Array.Empty<string>(), "251078C", "IY", "Fulton", isInterYard: true);
        Assert.Equal("INV-251078-IY-F-0001", inv1);

        // Shared Kitting & Shipping BOL IDs
        var bols = new List<string>();
        var bolSite = UniqueIdService.GenerateBolId(bols, "251078C", "Shep North", "Driver / External Client", null);
        Assert.Equal("BOL-251078-SN-S-0001", bolSite);
        bols.Add(bolSite);

        var bolXfer = UniqueIdService.GenerateBolId(bols, "251078C", "Shep North", "Driver / Inter-Yard", "Fulton");
        Assert.Equal("BOL-251078-SN-F-0002", bolXfer);
        bols.Add(bolXfer);

        var bolAsm = UniqueIdService.GenerateBolId(bols, "251078C", "Shep South", "Assembly", null);
        Assert.Equal("BOL-251078-SS-ASM-0003", bolAsm);
    }

    [Fact]
    public async Task ExpectedReceiving_UsesNextExpectedReceivingDate_WithFallbackToFulfillmentDate()
    {
        var dbName = $"ExpRecDatePriority_{Guid.NewGuid()}";
        await using var db = CreateInMemoryDb(dbName);

        var refDate = new DateTime(2026, 12, 1); // Tuesday

        // Order A: ExpectedFulfillmentDate is next week, but NextExpectedReceivingDate is Today -> must appear in 3-day window
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            OrderId = "ORD-251078-AS-SN-0001",
            JobNumber = "251078C",
            PoNumber = "0801",
            VendorName = "Comco",
            DestinationYard = "Shep North",
            NextExpectedReceivingDate = refDate,
            ExpectedFulfillmentDate = refDate.AddDays(10),
            YardStatus = "In Transit",
            ReceivingStatus = "Not Received",
            ClientName = "CNRL"
        });

        // Order B: NextExpectedReceivingDate is null, ExpectedFulfillmentDate is past due -> must appear in pastdue
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            OrderId = "ORD-251078-AS-SN-0002",
            JobNumber = "251078C",
            PoNumber = "0802",
            VendorName = "Spartan",
            DestinationYard = "Shep North",
            NextExpectedReceivingDate = null,
            ExpectedFulfillmentDate = refDate.AddDays(-5),
            YardStatus = "Past Due",
            ReceivingStatus = "Not Received",
            ClientName = "CNRL"
        });

        // Order C: ExpectedFulfillmentDate is next week Tuesday -> appears in future
        db.ExpectedOrders.Add(new ExpectedOrder
        {
            OrderId = "ORD-251078-AS-SN-0003",
            JobNumber = "251078C",
            PoNumber = "0803",
            VendorName = "Garlock",
            DestinationYard = "Shep North",
            NextExpectedReceivingDate = null,
            ExpectedFulfillmentDate = refDate.AddDays(7),
            YardStatus = "In Transit",
            ReceivingStatus = "Not Received",
            ClientName = "CNRL"
        });

        await db.SaveChangesAsync();

        var page3Day = new OrderingLogModel(db, null!, new UserPersonaService("shep-north"))
        {
            ReferenceDateStr = "2026-12-01",
            ViewMode = "3day"
        };
        await page3Day.OnGetAsync();
        Assert.Single(page3Day.Orders);
        Assert.Equal("ORD-251078-AS-SN-0001", page3Day.Orders[0].OrderId);
        Assert.Equal(1, page3Day.PastDueCount);
        Assert.Equal(1, page3Day.NextWeekCount);

        var pagePast = new OrderingLogModel(db, null!, new UserPersonaService("shep-north"))
        {
            ReferenceDateStr = "2026-12-01",
            ViewMode = "pastdue"
        };
        await pagePast.OnGetAsync();
        Assert.Single(pagePast.Orders);
        Assert.Equal("ORD-251078-AS-SN-0002", pagePast.Orders[0].OrderId);

        var pageFuture = new OrderingLogModel(db, null!, new UserPersonaService("shep-north"))
        {
            ReferenceDateStr = "2026-12-01",
            ViewMode = "future"
        };
        await pageFuture.OnGetAsync();
        Assert.Single(pageFuture.Orders);
        Assert.Equal("ORD-251078-AS-SN-0003", pageFuture.Orders[0].OrderId);
    }

    [Fact]
    public async Task LiveDatabase_StartsBlankByDefault_PersistsSnapshotAndIsolatesTestMockDb()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"AlstarDbTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var modeSvc = new DatabaseModeService(tempDir);
            Assert.Equal(DatabaseMode.Live, modeSvc.ActiveMode);
            Assert.Equal(DatabaseModeService.LiveStoreName, modeSvc.ActiveStoreName);

            var snapshotPath = Path.Combine(tempDir, "live_database.json");
            var persistence = new LiveDatabasePersistenceService(modeSvc, snapshotPath);

            var liveDbName = $"LiveBlank_{Guid.NewGuid()}";
            await using (var liveDb = CreateInMemoryDb(liveDbName))
            {
                persistence.LoadIntoLiveContext(liveDb);
                Assert.Equal(0, await liveDb.ExpectedOrders.CountAsync());
                Assert.Equal(0, await liveDb.ReceivingLogs.CountAsync());
                Assert.Equal(0, await liveDb.Materials.CountAsync());
                Assert.Equal(0, await liveDb.BillsOfLading.CountAsync());

                // Save one BOL + line + KittingLog + line and verify clean snapshot reload (no duplicate tracking errors)
                var bol = new BillOfLading
                {
                    BolNumber = "BOL-251078-SN-S-0001",
                    JobNumber = "251078C",
                    OriginYard = "Shep North",
                    ShipTo = "Site",
                    Type = "Shiploose",
                    Kitter = "AV",
                    Priorities = ""
                };
                liveDb.BillsOfLading.Add(bol);
                await liveDb.SaveChangesAsync();
                liveDb.BolLineItems.Add(new BolLineItem
                {
                    BillOfLadingId = bol.Id,
                    BolNumber = bol.BolNumber,
                    BomId = "FLG-1",
                    Description = "Test Flange",
                    Quantity = 4m
                });
                liveDb.ExpectedOrders.Add(new ExpectedOrder
                {
                    OrderId = "ORD-251078-AS-SN-0001",
                    JobNumber = "251078C",
                    PoNumber = "0435",
                    VendorName = "Comco",
                    DestinationYard = "Shep North"
                });
                await liveDb.SaveChangesAsync();
                await persistence.SaveFromLiveContextAsync(liveDb);
            }

            // Reload into fresh store and confirm persisted live rows restored intact
            var reloadedDbName = $"LiveReloaded_{Guid.NewGuid()}";
            await using (var reloadedDb = CreateInMemoryDb(reloadedDbName))
            {
                persistence.LoadIntoLiveContext(reloadedDb);
                Assert.Equal(1, await reloadedDb.ExpectedOrders.CountAsync());
                Assert.Equal("ORD-251078-AS-SN-0001", (await reloadedDb.ExpectedOrders.SingleAsync()).OrderId);
                Assert.Equal(1, await reloadedDb.BillsOfLading.CountAsync());
                Assert.Equal(1, await reloadedDb.BolLineItems.CountAsync());

                // Wipe live DB returns it to 0 rows and removes snapshot file
                await persistence.ClearLiveDatabaseAsync(reloadedDb, "all");
                Assert.Equal(0, await reloadedDb.ExpectedOrders.CountAsync());
                Assert.False(File.Exists(snapshotPath));
            }

            // Mode switching persists & selects Test Mock store without touching Live store
            modeSvc.SetMode(DatabaseMode.Test);
            Assert.Equal(DatabaseMode.Test, new DatabaseModeService(tempDir).ActiveMode);
            Assert.Equal(DatabaseModeService.TestStoreName, modeSvc.ActiveStoreName);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task SpreadsheetImportEngine_SupportsCsvBounds_OneToManyMapping_AndXmlFormats()
    {
        var cache = new MemoryCache(new MemoryCacheOptions());
        var catalog = new DatabaseSchemaCatalog();
        var engine = new SpreadsheetImportEngine(cache, catalog);

        // 1. CSV with banner metadata rows, empty Col A spacer, multiline quoted header on Row 3, and bounds Col 2..Col 7
        var csvContent = new StringBuilder();
        csvContent.AppendLine(",MASTER MATERIAL EXPORT,,,,");
        csvContent.AppendLine(",Generated 2026-12-01,,,,");
        csvContent.AppendLine(",Job #,\"Vendor\n(Primary)\",\"PO\nNumber\",Purchased By,\"Expected By\",\"BOM Description\"");
        csvContent.AppendLine(",251078C,Comco Pipe,0435,AS,\"Oct 01, 2025\",\"2\"\" Flange CL150\"");
        csvContent.AppendLine(",261030C,Spartan Controls,0512,CS,\"Dec 15, 2026\",\"Pressure Transmitter\"");
        csvContent.AppendLine(",999999C,OutOfBoundsVendor,9999,AS,\"Dec 30, 2026\",\"Ignored Footer Row\"");

        using var csvStream = new MemoryStream(Encoding.UTF8.GetBytes(csvContent.ToString()));
        var csvSession = engine.ParseAndCreateSession("orders_export.csv", csvStream);

        Assert.Equal("CSV", csvSession.Format);
        Assert.Equal(6, csvSession.RowCount);

        var scanned = engine.ScanHeaderRow(csvSession.SessionId, headerRow1Based: 3, startRow1Based: 4, endRow1Based: 5, startCol1Based: 2, endCol1Based: 7);
        Assert.Equal(6, scanned.Count);
        Assert.Equal("B", scanned[0].ColumnLetter);
        Assert.Equal("Vendor (Primary)", scanned[1].HeaderText);

        await using var db = CreateInMemoryDb($"CsvImport_{Guid.NewGuid()}");

        // Map BOM Description (Col 7) 1-to-Many into ExpectedOrders.Notes AND ExpectedOrders.LoadType!
        var result = await engine.ExecuteImportAsync(db, csvSession.SessionId, new ImportExecutionRequest
        {
            SessionId = csvSession.SessionId,
            HeaderRow1Based = 3,
            StartRow1Based = 4,
            EndRow1Based = 5,
            StartCol1Based = 2,
            EndCol1Based = 7,
            DefaultYard = "Shep North",
            Mappings = new List<ColumnMappingDto>
            {
                new() { SourceCol1Based = 2, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "JobNumber" } } },
                new() { SourceCol1Based = 3, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "VendorName" } } },
                new() { SourceCol1Based = 4, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "PoNumber" } } },
                new() { SourceCol1Based = 5, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "PurchaserType" } } },
                new() { SourceCol1Based = 6, Targets = { new() { TableKey = "ExpectedOrders", FieldName = "ExpectedFulfillmentDate" } } },
                new()
                {
                    SourceCol1Based = 7,
                    Targets =
                    {
                        new() { TableKey = "ExpectedOrders", FieldName = "Notes" },
                        new() { TableKey = "ExpectedOrders", FieldName = "LoadType" }
                    }
                }
            }
        }, persistLiveSnapshot: false);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(2, result.RowsCreatedByTable["ExpectedOrders"]);
        Assert.Equal(14, result.CellsScanned); // 2 rows x 7 target bindings (including 1-to-many Col 7)

        var importedOrders = await db.ExpectedOrders.OrderBy(o => o.Id).ToListAsync();
        Assert.Equal(2, importedOrders.Count);
        Assert.Equal("ORD-251078-AS-SN-0001", importedOrders[0].OrderId);
        Assert.Equal("ORD-261030-CS-SN-0001", importedOrders[1].OrderId);
        Assert.Equal("2\" Flange CL150", importedOrders[0].Notes);
        Assert.Equal("Flanges & Fittings", importedOrders[0].LoadType);
        Assert.DoesNotContain(importedOrders, o => o.JobNumber == "999999" || o.JobNumber == "999999C");

        // 2. Verify SpreadsheetML Excel XML parsing with ss:Index
        var excelXml = @"<?xml version=""1.0""?>
<Workbook xmlns=""urn:schemas-microsoft-com:office:spreadsheet"" xmlns:ss=""urn:schemas-microsoft-com:office:spreadsheet"">
  <Worksheet ss:Name=""Inventory"">
    <Table>
      <Row ss:Index=""2"">
        <Cell ss:Index=""2""><Data ss:Type=""String"">Job</Data></Cell>
        <Cell><Data ss:Type=""String"">BOMID</Data></Cell>
        <Cell><Data ss:Type=""String"">Description</Data></Cell>
        <Cell><Data ss:Type=""String"">Qty</Data></Cell>
      </Row>
      <Row>
        <Cell ss:Index=""2""><Data ss:Type=""String"">251078C</Data></Cell>
        <Cell><Data ss:Type=""String"">VLV-XML-10</Data></Cell>
        <Cell><Data ss:Type=""String"">XML Ball Valve</Data></Cell>
        <Cell><Data ss:Type=""Number"">12</Data></Cell>
      </Row>
    </Table>
  </Worksheet>
</Workbook>";

        using var xmlStream = new MemoryStream(Encoding.UTF8.GetBytes(excelXml));
        var xmlSession = engine.ParseAndCreateSession("stock.xml", xmlStream);
        Assert.Equal("XML", xmlSession.Format);

        var xmlHeaders = engine.ScanHeaderRow(xmlSession.SessionId, 2, 3, 3, 2, 5);
        Assert.Equal(4, xmlHeaders.Count);
        Assert.Equal("BOMID", xmlHeaders[1].HeaderText);

        var xmlRes = await engine.ExecuteImportAsync(db, xmlSession.SessionId, new ImportExecutionRequest
        {
            SessionId = xmlSession.SessionId,
            HeaderRow1Based = 2,
            StartRow1Based = 3,
            EndRow1Based = 3,
            StartCol1Based = 2,
            EndCol1Based = 5,
            DefaultYard = "Fulton",
            Mappings = new List<ColumnMappingDto>
            {
                new() { SourceCol1Based = 2, Targets = { new() { TableKey = "Materials", FieldName = "JobNumber" } } },
                new() { SourceCol1Based = 3, Targets = { new() { TableKey = "Materials", FieldName = "BomId" } } },
                new() { SourceCol1Based = 4, Targets = { new() { TableKey = "Materials", FieldName = "Description" } } },
                new() { SourceCol1Based = 5, Targets = { new() { TableKey = "Materials", FieldName = "QuantityReceived" } } }
            }
        }, persistLiveSnapshot: false);

        Assert.True(xmlRes.Success, xmlRes.ErrorMessage);
        var mat = await db.Materials.SingleAsync();
        Assert.Equal("INV-251078-AS-F-0001", mat.InventoryId);
        Assert.Equal("VLV-XML-10", mat.BomId);
        Assert.Equal(12m, mat.QuantityReceived);
    }

    [Fact]
    public void DatabaseSchemaCatalog_ProvidesDescriptionsAndPipelineUsageForAllTables()
    {
        var catalog = new DatabaseSchemaCatalog();
        Assert.Equal(11, catalog.Tables.Count);
        Assert.Contains(catalog.Tables, t => t.TableKey == "HubJobs");
        Assert.Contains(catalog.Tables, t => t.TableKey == "HubUsers");
        Assert.All(catalog.Fields, f =>
        {
            Assert.False(string.IsNullOrWhiteSpace(f.Description));
            Assert.False(string.IsNullOrWhiteSpace(f.PipelineUsage));
        });
    }
}
