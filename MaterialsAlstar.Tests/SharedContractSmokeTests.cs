using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace MaterialsAlstar.Tests;

public class SharedContractSmokeTests
{
    [Fact]
    public async Task AppDbContext_RoundTripsAllCrossLogEntities()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"SmokeTest_{Guid.NewGuid()}")
            .Options;

        await using var db = new AppDbContext(options);

        var order = new ExpectedOrder
        {
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Comco Pipe & Supply"
        };
        db.ExpectedOrders.Add(order);

        var rec = new ReceivingLogEntry
        {
            JpKey = "251078C0435",
            JobNumber = "251078C",
            PoNumber = "0435",
            VendorName = "Comco Pipe & Supply",
            PackingSlipNumber = "PS-100",
            BolNumber = "BOL-100"
        };
        db.ReceivingLogs.Add(rec);

        var err = new InspectionError
        {
            JpKey = "251078C0435",
            PoNumber = "0435",
            VendorName = "Comco Pipe & Supply",
            PackingSlipNumber = "PS-100",
            BallInCourt = "Project Manager",
            ItemDescription = "2\" Gate Valve",
            HeatNumber = "HT-123",
            IsQuarantinedInInventory = true
        };
        db.InspectionErrors.Add(err);

        var mat = new MaterialItem
        {
            JobNumber = "251078",
            PoNumber = "251078C0435",
            Description = "2\" Gate Valve",
            BomId = "VLV-200",
            QuantityReceived = 4,
            TransactionType = "Rec",
            FormNumber = "PS-100",
            Category = "Valve"
        };
        db.Materials.Add(mat);

        var bol = new BillOfLading
        {
            BolNumber = "AO26.BOL999",
            JobNumber = "251078C",
            Priorities = "11",
            Kitter = "Kris",
            Status = "Ready for Driver",
            LineItems =
            {
                new BolLineItem
                {
                    BolNumber = "AO26.BOL999",
                    BomId = "VLV-200",
                    Description = "2\" Gate Valve",
                    Quantity = 2,
                    KittedLocation = "Pallet 1"
                }
            }
        };
        db.BillsOfLading.Add(bol);

        await db.SaveChangesAsync();

        Assert.Equal(1, await db.ExpectedOrders.CountAsync());
        Assert.Equal(1, await db.ReceivingLogs.CountAsync());
        Assert.Equal(1, await db.InspectionErrors.CountAsync());
        Assert.Equal(1, await db.Materials.CountAsync());
        Assert.Equal(1, await db.BillsOfLading.CountAsync());
        Assert.Equal(1, await db.BolLineItems.CountAsync());
    }

    [Fact]
    public void DbInitializer_SeedsAllFourYardsWithoutIdentityConflicts()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"DbInitSmoke_{Guid.NewGuid()}")
            .Options;

        using var db = new AppDbContext(options);
        DbInitializer.Initialize(db);

        Assert.True(db.Materials.Any());
        Assert.True(db.ExpectedOrders.Any());
        Assert.True(db.ReceivingLogs.Any());
        Assert.True(db.InspectionErrors.Any());
        Assert.True(db.BillsOfLading.Any());

        foreach (var yard in new[] { "Shep North", "Shep South", "Fulton", "Leduc" })
        {
            Assert.Contains(db.Materials, m => m.YardName == yard);
            Assert.Contains(db.ExpectedOrders, o => o.DestinationYard == yard);
        }

        // Verify seeded BOL-251078-SN-S-0001 has matching Shep North Rec + Staged rows
        var bol001 = db.BillsOfLading.First(b => b.BolNumber == "BOL-251078-SN-S-0001");
        Assert.Contains(db.Materials, m => m.LinkedBolId == bol001.Id && m.TransactionType == "Staged" && m.YardName == "Shep North");
    }

    private class FakeEnv : IWebHostEnvironment
    {
        public FakeEnv(string envName) => EnvironmentName = envName;
        public string ApplicationName { get; set; } = "MaterialsAlstar";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = "";
        public string EnvironmentName { get; set; }
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Fact]
    public void UserPersonaService_ProductionNeverEscalatesToDevAdmin_AndBlocksQueryOverrideOnPost()
    {
        // 1. Production environment must NEVER default to dev-admin
        var prodCtx = new DefaultHttpContext();
        prodCtx.Request.Method = "GET";
        prodCtx.Request.QueryString = new QueryString("?persona=dev-admin");
        var prodAccessor = new HttpContextAccessor { HttpContext = prodCtx };
        var prodSvc = new UserPersonaService(prodAccessor, new FakeEnv("Production"));

        Assert.False(prodSvc.IsPersonaSwitcherEnabled);
        Assert.False(prodSvc.CurrentPersona.IsDevAdmin);
        Assert.False(prodSvc.CurrentPersona.IsYardOrDevAdmin);
        Assert.Equal("Shep North", prodSvc.CurrentPersona.AssignedYard);

        // 1b. Authenticated Production user with only a "yard" claim resolves to least-privilege Unloader (never Yard Admin!)
        var claimCtx = new DefaultHttpContext
        {
            User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                new[] { new System.Security.Claims.Claim("yard", "Fulton") },
                authenticationType: "TestSso"))
        };
        var claimSvc = new UserPersonaService(new HttpContextAccessor { HttpContext = claimCtx }, new FakeEnv("Production"));
        Assert.Equal("fulton-unloader", claimSvc.CurrentPersona.Id);
        Assert.False(claimSvc.CurrentPersona.IsYardOrDevAdmin);
        Assert.True(claimSvc.CanPerformFloorOps("Fulton"));
        Assert.False(claimSvc.CanApproveDepartmentExit("Fulton"));

        // 2. Development POST must ignore ?persona=dev-admin query string escalation
        var devPostCtx = new DefaultHttpContext();
        devPostCtx.Request.Method = "POST";
        devPostCtx.Request.QueryString = new QueryString("?persona=dev-admin");
        devPostCtx.Request.Headers["Cookie"] = $"{UserPersonaService.PersonaCookieName}=shep-south";
        var devAccessor = new HttpContextAccessor { HttpContext = devPostCtx };
        var devSvc = new UserPersonaService(devAccessor, new FakeEnv("Development"));

        Assert.Equal("shep-south", devSvc.CurrentPersona.Id);
        Assert.False(devSvc.CurrentPersona.IsDevAdmin);
    }

    [Fact]
    public void UrlSafetyHelper_BlocksOpenRedirectsSsrfXssAndFormulaInjection()
    {
        Assert.True(UrlSafetyHelper.IsSafeLocalReturnUrl("/InventoryLog?SelectedTab=outbound"));
        Assert.False(UrlSafetyHelper.IsSafeLocalReturnUrl("//evil.com"));
        Assert.False(UrlSafetyHelper.IsSafeLocalReturnUrl("/\\evil.com"));
        Assert.False(UrlSafetyHelper.IsSafeLocalReturnUrl("Shipping"));

        Assert.True(UrlSafetyHelper.IsSafeExternalSpreadsheetUrl("https://docs.google.com/spreadsheets/d/abc123"));
        Assert.False(UrlSafetyHelper.IsSafeExternalSpreadsheetUrl("javascript:alert(1)"));
        Assert.False(UrlSafetyHelper.IsSafeExternalSpreadsheetUrl("http://docs.google.com/spreadsheets/d/abc123"));
        Assert.False(UrlSafetyHelper.IsSafeExternalSpreadsheetUrl("https://169.254.169.254/latest/meta-data"));
        Assert.False(UrlSafetyHelper.IsSafeExternalSpreadsheetUrl("https://127.0.0.1/internal"));

        Assert.Equal("\"'=CMD|' /C calc'!A0\"", UrlSafetyHelper.SanitizeCsvCell("=CMD|' /C calc'!A0"));
        Assert.Equal("\"'+1+1\"", UrlSafetyHelper.SanitizeCsvCell("+1+1"));
        Assert.Equal("\"Normal Text\"", UrlSafetyHelper.SanitizeCsvCell("Normal Text"));

        Assert.True(UrlSafetyHelper.IsAllowedPhotoExtension("yard_photo.jpg"));
        Assert.False(UrlSafetyHelper.IsAllowedPhotoExtension("payload.svg"));
        Assert.False(UrlSafetyHelper.IsAllowedPhotoExtension("evil.html"));

        Assert.Equal(UrlSafetyHelper.ComputeStableBucket("251078C0435", 4), UrlSafetyHelper.ComputeStableBucket("251078C0435", 4));
    }

    [Fact]
    public void UserPersonaService_ClientAndJobCascadingScope_FiltersProperly()
    {
        // Client-level view ("CNRL", all jobs): matches both 251078C and 251082C, excludes Cenovus 261073C
        var cnrlAll = new UserPersonaService("dev-admin", true, activeClient: "CNRL", activeJob: null);
        Assert.True(cnrlAll.MatchesClientJobScope("CNRL", "251078C"));
        Assert.True(cnrlAll.MatchesClientJobScope(null, "251078"));
        Assert.True(cnrlAll.MatchesClientJobScope(null, "251082C"));
        Assert.False(cnrlAll.MatchesClientJobScope("Cenovus", "261073C"));

        // Job-level view ("CNRL", "251078C"): matches 251078/251078C only, excludes 251082C and 261073C
        var cnrlJob = new UserPersonaService("dev-admin", true, activeClient: "CNRL", activeJob: "251078C");
        Assert.True(cnrlJob.MatchesClientJobScope("CNRL", "251078C"));
        Assert.True(cnrlJob.MatchesClientJobScope("CNRL", "251078"));
        Assert.False(cnrlJob.MatchesClientJobScope("CNRL", "251082C"));
        Assert.False(cnrlJob.MatchesClientJobScope("Cenovus", "261073C"));
    }
}
