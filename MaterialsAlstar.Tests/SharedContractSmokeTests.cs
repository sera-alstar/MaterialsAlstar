using HUB.Core.Interfaces;
using HUB.Core.Services;
using HUB.Modules.Materials;
using MaterialsAlstar.Controllers;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;
using MaterialsAlstar.ViewModels;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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

        // Verify seeded BOL-251078-SN-S-0001 has matching Shep North Staged rows
        var bol001 = db.BillsOfLading.First(b => b.BolNumber == "BOL-251078-SN-S-0001" || b.BolNumber.EndsWith(".BOL001"));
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
    public void UserPersonaService_DefaultUserIsAaronVictoriaAdmin_AndBlocksQueryOverrideOnPost()
    {
        // 1. Default unauthenticated user in Production resolves to Aaron Victoria (dev-admin) with full admin rights
        var prodCtx = new DefaultHttpContext();
        prodCtx.Request.Method = "GET";
        prodCtx.Request.QueryString = new QueryString("?persona=shep-north-unloader");
        var prodAccessor = new HttpContextAccessor { HttpContext = prodCtx };
        var prodSvc = new UserPersonaService(prodAccessor, new FakeEnv("Production"));

        Assert.False(prodSvc.IsPersonaSwitcherEnabled);
        Assert.Equal("dev-admin", prodSvc.CurrentPersona.Id);
        Assert.Equal("Aaron Victoria", prodSvc.CurrentPersona.DisplayName);
        Assert.True(prodSvc.CurrentPersona.IsDevAdmin);
        Assert.True(prodSvc.CurrentPersona.IsYardOrDevAdmin);
        Assert.True(prodSvc.CanAccessDataStudio);
        Assert.True(prodSvc.CanManageHubUsers);
        Assert.True(prodSvc.CanEditHubJobs);
        Assert.True(prodSvc.CanApproveDepartmentExit("Shep North"));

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

    [Fact]
    public void AlstarHub_MaterialsModule_ImplementsIHUBModuleContract_MenusAndWidgets()
    {
        IHUBModule module = new MaterialsModule();
        Assert.Equal("materials", module.ModuleId);
        Assert.False(string.IsNullOrWhiteSpace(module.DisplayName));
        Assert.False(string.IsNullOrWhiteSpace(module.IconClass));

        var menus = module.GetMenuItems().ToList();
        Assert.Equal(10, menus.Count);
        Assert.Equal(
            new[]
            {
                "ReportingDashboard",
                "OrderingDashboard",
                "OrderingLog",
                "ReceivingLog",
                "AuditLog",
                "ErrorLog",
                "InventoryLog",
                "KittingLog",
                "Shipping",
                "Materials"
            },
            menus.Select(m => m.Controller).ToArray());
        Assert.All(menus, m => Assert.Equal("Index", m.Action));
        Assert.Equal("DevAdmin", menus.Single(m => m.Controller == "Materials").RequiredRole);
        Assert.DoesNotContain(menus, m => m.Controller == "DeveloperDatabase");

        var invMenu = menus.Single(m => m.Controller == "InventoryLog");
        Assert.NotEmpty(invMenu.SubMenuItems);

        var widgets = module.GetDashboardWidgets().ToList();
        Assert.Equal(6, widgets.Count);
        Assert.All(widgets, w =>
        {
            Assert.Equal("materials", w.ModuleId);
            Assert.StartsWith("materials_", w.WidgetId);
            Assert.False(string.IsNullOrWhiteSpace(w.Controller));
        });
    }

    [Fact]
    public void AlstarHub_AppDbContext_EnforcesMaterialsSnakeCaseTableNamingConvention()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"TableConvention_{Guid.NewGuid()}")
            .Options;

        using var db = new AppDbContext(options);

        Assert.Equal("materials_items", db.Model.FindEntityType(typeof(MaterialItem))!.GetTableName());
        Assert.Equal("materials_expected_orders", db.Model.FindEntityType(typeof(ExpectedOrder))!.GetTableName());
        Assert.Equal("materials_receiving_logs", db.Model.FindEntityType(typeof(ReceivingLogEntry))!.GetTableName());
        Assert.Equal("materials_inspection_lines", db.Model.FindEntityType(typeof(InspectionLineItem))!.GetTableName());
        Assert.Equal("materials_inspection_errors", db.Model.FindEntityType(typeof(InspectionError))!.GetTableName());
        Assert.Equal("materials_bills_of_lading", db.Model.FindEntityType(typeof(BillOfLading))!.GetTableName());
        Assert.Equal("materials_bol_line_items", db.Model.FindEntityType(typeof(BolLineItem))!.GetTableName());
        Assert.Equal("materials_kitting_logs", db.Model.FindEntityType(typeof(KittingLogEntry))!.GetTableName());
        Assert.Equal("materials_kitting_lines", db.Model.FindEntityType(typeof(KittingLineItem))!.GetTableName());

        foreach (var entityType in db.Model.GetEntityTypes())
        {
            var tableName = entityType.GetTableName();
            Assert.NotNull(tableName);
            Assert.StartsWith("materials_", tableName!);
            Assert.Equal(tableName!.ToLowerInvariant(), tableName);

            foreach (var prop in entityType.GetProperties())
            {
                if (prop.ClrType == typeof(decimal) || prop.ClrType == typeof(decimal?))
                {
                    Assert.Equal(18, prop.GetPrecision());
                    Assert.Equal(4, prop.GetScale());
                }
            }
        }
    }

    [Fact]
    public void AlstarHub_ConfigureServices_SupportsMySqlAndInMemory_NeverSqlite_AndRegistersDiscovery()
    {
        // 1. MySQL connection string selects MySql.EntityFrameworkCore provider (never SQLite)
        var mySqlConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:MaterialsConnection"] = "Server=localhost;Port=3306;Database=alstar_hub;Uid=root;Pwd=example;",
                ["MaterialsModule:AutoInitializeDatabase"] = "false"
            })
            .Build();

        var mySqlServices = new ServiceCollection();
        mySqlServices.AddSingleton<IWebHostEnvironment>(new FakeEnv("Development"));
        mySqlServices.AddControllersWithViews().DiscoverAndRegisterModules(mySqlServices, mySqlConfig);

        using (var sp = mySqlServices.BuildServiceProvider())
        {
            var registry = sp.GetRequiredService<IModuleRegistry>();
            Assert.NotNull(registry.GetModule("materials"));
            Assert.True(registry.IsModuleEnabled("materials"));

            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Contains("MySql", db.Database.ProviderName ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Sqlite", db.Database.ProviderName ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        // 2. Empty connection string falls back cleanly to InMemory provider (never SQLite)
        var inMemConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MaterialsModule:AutoInitializeDatabase"] = "false"
            })
            .Build();

        var inMemServices = new ServiceCollection();
        inMemServices.AddSingleton<IWebHostEnvironment>(new FakeEnv("Development"));
        inMemServices.AddControllersWithViews().DiscoverAndRegisterModules(inMemServices, inMemConfig);

        using (var sp = inMemServices.BuildServiceProvider())
        {
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal("Microsoft.EntityFrameworkCore.InMemory", db.Database.ProviderName);
        }
    }

    [Fact]
    public async Task AlstarHub_AllElevenMvcControllers_ReturnStronglyTypedViewModels()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"MvcControllersSmoke_{Guid.NewGuid()}")
            .Options;

        await using var db = new AppDbContext(options);
        DbInitializer.Initialize(db);
        var env = new FakeEnv("Development");
        var persona = new UserPersonaService("dev-admin");
        var shipSvc = new ShippingService(db);
        var kitSync = new KittingSyncService(db, shipSvc);
        var errSvc = new ErrorLogService(db);

        var repRes = Assert.IsType<ViewResult>(await new ReportingDashboardController(db, persona).Index());
        Assert.IsType<ReportingDashboardViewModel>(repRes.Model);

        var ordDashRes = Assert.IsType<ViewResult>(await new OrderingDashboardController(db, persona).Index());
        Assert.IsType<OrderingDashboardViewModel>(ordDashRes.Model);

        var homeRes = Assert.IsType<ViewResult>(await new MaterialsController(db, persona).Index());
        Assert.IsType<MaterialsIndexViewModel>(homeRes.Model);

        var orderRes = Assert.IsType<ViewResult>(await new OrderingLogController(db, env, persona).Index());
        Assert.IsType<OrderingLogViewModel>(orderRes.Model);

        var recRes = Assert.IsType<ViewResult>(await new ReceivingLogController(db, env, persona).Index());
        Assert.IsType<ReceivingLogViewModel>(recRes.Model);

        var auditRes = Assert.IsType<ViewResult>(await new AuditLogController(db, persona, env).Index());
        Assert.IsType<AuditLogViewModel>(auditRes.Model);

        var errRes = Assert.IsType<ViewResult>(await new ErrorLogController(db, errSvc, persona).Index());
        Assert.IsType<ErrorLogViewModel>(errRes.Model);

        var invRes = Assert.IsType<ViewResult>(await new InventoryLogController(db, persona, kitSync).Index());
        Assert.IsType<InventoryLogViewModel>(invRes.Model);

        var kitRes = Assert.IsType<ViewResult>(await new KittingLogController(db, kitSync, shipSvc, persona).Index());
        Assert.IsType<KittingLogViewModel>(kitRes.Model);

        var shipRes = Assert.IsType<ViewResult>(await new ShippingController(db, persona, kitSync).Index());
        Assert.IsType<ShippingViewModel>(shipRes.Model);

        var tempDir = Path.Combine(Path.GetTempPath(), $"AlstarSmokeDevDb_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var modeSvc = new DatabaseModeService(tempDir);
            var persistence = new LiveDatabasePersistenceService(modeSvc);
            var catalog = new DatabaseSchemaCatalog(modeSvc);
            using var cache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
            var engine = new SpreadsheetImportEngine(cache, catalog, persistence);
            var devRes = Assert.IsType<ViewResult>(await new DeveloperDatabaseController(db, modeSvc, persistence, catalog, engine, persona, env).Index());
            Assert.IsType<DeveloperDatabaseViewModel>(devRes.Model);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task AlstarHub_HubHomeController_DiscoversMaterialsModuleAndHydratesWidgets()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"HubHomeSmoke_{Guid.NewGuid()}")
            .Options;

        await using var db = new AppDbContext(options);
        DbInitializer.Initialize(db);

        var registry = new ModuleRegistry();
        registry.RegisterModule(new MaterialsModule());

        var tempDir = Path.Combine(Path.GetTempPath(), $"AlstarHubHomeTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var modeSvc = new DatabaseModeService(tempDir);
            var persona = new UserPersonaService("dev-admin");
            var controller = new HubHomeController(registry, persona, modeSvc, db);

            var res = Assert.IsType<ViewResult>(await controller.Index());
            var vm = Assert.IsType<HubPortalViewModel>(res.Model);

            Assert.Contains(vm.ModuleCards, m =>
                m.ModuleId == "materials" &&
                m.IsInstalledAndActive &&
                m.EntryController == "ReportingDashboard" &&
                m.EntryAction == "Index");
            Assert.Equal(5, vm.ModuleCards.Count); // 1 active RCL + 4 sibling AlstarHUB module previews
            Assert.Equal(6, vm.Widgets.Count);
            Assert.All(vm.Widgets, w => Assert.StartsWith("materials_", w.Definition.WidgetId));

            var tcRes = Assert.IsType<JsonResult>(controller.TimeclockStatus());
            var tcStatus = Assert.IsType<TimeclockUserStatus>(tcRes.Value);
            Assert.Equal("Clocked In", tcStatus.Status);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task AlstarHub_HubHomeController_FiltersModulesAndWidgetsByUserRole()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"HubHomeRoleScope_{Guid.NewGuid()}")
            .Options;

        await using var db = new AppDbContext(options);
        DbInitializer.Initialize(db);

        var registry = new ModuleRegistry();
        registry.RegisterModule(new MaterialsModule());

        var tempDir = Path.Combine(Path.GetTempPath(), $"AlstarHubRoleScope_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var modeSvc = new DatabaseModeService(tempDir);

            async Task<HubPortalViewModel> RenderForAsync(string personaId)
            {
                var persona = new UserPersonaService(personaId);
                var controller = new HubHomeController(registry, persona, modeSvc, db);
                var res = Assert.IsType<ViewResult>(await controller.Index());
                return Assert.IsType<HubPortalViewModel>(res.Model);
            }

            // 1. Dev Admin sees all 5 modules (Materials + IT + Administration + Estimating + Shop Fab) and 6 widgets
            var devVm = await RenderForAsync("dev-admin");
            Assert.Equal(
                new[] { "materials", "ithelpdesk", "administration", "estimating", "fabrication" },
                devVm.ModuleCards.Select(m => m.ModuleId).ToArray());
            Assert.Equal(6, devVm.Widgets.Count);

            // 2. Materials Admin, Unloader, Receiver, Kitter, SCM, PM, Drafting & QA see ONLY Materials & Logistics
            foreach (var matPersonaId in new[] { "shep-north", "shep-north-unloader", "shep-north-receiver", "shep-north-kitter", "scm-lead", "pm-lead", "drafting-lead", "qa-lead" })
            {
                var matVm = await RenderForAsync(matPersonaId);
                var single = Assert.Single(matVm.ModuleCards);
                Assert.Equal("materials", single.ModuleId);
                Assert.Equal(6, matVm.Widgets.Count);
            }

            // 3. HR & Payroll see ONLY Administration & Governance and 0 Materials widgets
            foreach (var adminDeptId in new[] { "hr-specialist", "payroll-specialist" })
            {
                var adminVm = await RenderForAsync(adminDeptId);
                var single = Assert.Single(adminVm.ModuleCards);
                Assert.Equal("administration", single.ModuleId);
                Assert.Empty(adminVm.Widgets);
            }

            // 4. Estimating & Accounts Payable see ONLY Estimating & Proposals and 0 Materials widgets
            foreach (var estDeptId in new[] { "estimating-lead", "accounts-payable" })
            {
                var estVm = await RenderForAsync(estDeptId);
                var single = Assert.Single(estVm.ModuleCards);
                Assert.Equal("estimating", single.ModuleId);
                Assert.Empty(estVm.Widgets);
            }

            // 5. Shop Fabrication sees ONLY Shop Fabrication and 0 Materials widgets
            var fabVm = await RenderForAsync("shop-fab");
            var fabOnly = Assert.Single(fabVm.ModuleCards);
            Assert.Equal("fabrication", fabOnly.ModuleId);
            Assert.Empty(fabVm.Widgets);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void WorkspaceCustomizations_SkillsAgentsMdAndAdrs_HaveValidFrontmatterAndMvcPaths()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        var root = dir!.FullName;

        // 1. Verify AGENTS.md size, rules format, MVC branch/module paths, and MySQL invariant
        var agentsPath = Path.Combine(root, "AGENTS.md");
        var agentsBytes = File.ReadAllBytes(agentsPath);
        Assert.InRange(agentsBytes.Length, 1000, 23_999);
        var agentsText = File.ReadAllText(agentsPath);
        Assert.False(agentsText.TrimStart().StartsWith("---", StringComparison.Ordinal), "AGENTS.md must not contain YAML frontmatter.");
        Assert.Contains("Redesign_v2_MVC", agentsText);
        Assert.Contains("HUB.Modules.Materials", agentsText);
        Assert.Contains("Zero SQLite", agentsText);

        // 2. Verify all 17 expected skills (10 MVC module scopes + 7 Priority 1 workflow skills)
        var scopeSkills = new[]
        {
            "order-log-scope",
            "ordering-dashboard-scope",
            "receiving-log-scope",
            "audit-log-scope",
            "error-log-scope",
            "inventory-log-scope",
            "kitting-log-scope",
            "shipping-log-scope",
            "reporting-dashboard-scope",
            "hub-portal-scope"
        };
        var workflowSkills = new[]
        {
            "test-driven-development",
            "frontend-ui-engineering",
            "deprecation-and-migration",
            "security-and-hardening",
            "code-review-and-quality",
            "debugging-and-error-recovery",
            "documentation-and-adrs",
            "notebooklm-sync"
        };

        var skillsRoot = Path.Combine(root, ".agents", "skills");
        foreach (var skillName in scopeSkills.Concat(workflowSkills))
        {
            var skillFile = Path.Combine(skillsRoot, skillName, "SKILL.md");
            Assert.True(File.Exists(skillFile), $"Missing expected SKILL.md for '{skillName}'.");
            var content = File.ReadAllText(skillFile);
            Assert.StartsWith("---", content.TrimStart());
            Assert.Contains($"name: {skillName}", content);
            Assert.Contains("description:", content);
        }

        // Scope skills must point Owned Files to MVC/RCL paths (not legacy Razor Pages/)
        foreach (var scopeName in scopeSkills)
        {
            var content = File.ReadAllText(Path.Combine(skillsRoot, scopeName, "SKILL.md"));
            var ownedStart = content.IndexOf("## Owned Files", StringComparison.Ordinal);
            var nextSection = content.IndexOf("## Allowed Read-Only", ownedStart, StringComparison.Ordinal);
            Assert.True(ownedStart > 0 && nextSection > ownedStart, $"Invalid Owned Files section in {scopeName}.");
            var ownedBlock = content[ownedStart..nextSection];
            Assert.DoesNotContain("Pages/", ownedBlock);
        }

        // Verify all 8 excluded Priority 3 skills were omitted cleanly
        foreach (var excluded in new[]
        {
            "git-workflow-and-versioning",
            "idea-refine",
            "spec-driven-development",
            "source-driven-development",
            "code-simplification",
            "ci-cd-and-automation",
            "observability-and-instrumentation",
            "shipping-and-launch"
        })
        {
            Assert.False(Directory.Exists(Path.Combine(skillsRoot, excluded)), $"Excluded Priority 3 skill '{excluded}' should not exist.");
        }

        // 3. Verify all 5 baseline ADRs exist with required architecture record sections
        var adrDir = Path.Combine(root, "docs", "adr");
        foreach (var adrFile in new[]
        {
            "ADR-001-modular-rcl-architecture.md",
            "ADR-002-mysql-provider-and-zero-sqlite.md",
            "ADR-003-module-prefixed-snake-case-tables.md",
            "ADR-004-rbac-module-visibility-and-custody-gates.md",
            "ADR-005-global-hub-directories-and-six-digit-job-validation.md"
        })
        {
            var adrPath = Path.Combine(adrDir, adrFile);
            Assert.True(File.Exists(adrPath), $"Missing baseline ADR: {adrFile}");
            var adr = File.ReadAllText(adrPath);
            Assert.Contains("## Status", adr);
            Assert.Contains("## Context", adr);
            Assert.Contains("## Decision", adr);
            Assert.Contains("## Consequences", adr);
        }

        // 4. Verify NotebookLM sync manifest, ecosystem journal, LF pre-push hook, and 5 generated source bundles
        var journalPath = Path.Combine(root, "docs", "ENGINEERING_JOURNAL_AND_PLAYBOOK.md");
        Assert.True(File.Exists(journalPath), "Missing docs/ENGINEERING_JOURNAL_AND_PLAYBOOK.md");

        var hookPath = Path.Combine(root, ".githooks", "pre-push");
        Assert.True(File.Exists(hookPath), "Missing .githooks/pre-push");
        var hookText = File.ReadAllText(hookPath);
        Assert.DoesNotContain("\r\n", hookText);
        Assert.Contains("sync-notebooklm-docs.ps1", hookText);

        var nlmManifestPath = Path.Combine(root, "docs", "notebooklm", "notebooklm-sync.json");
        Assert.True(File.Exists(nlmManifestPath), "Missing docs/notebooklm/notebooklm-sync.json");
        var nlmManifestJson = System.Text.Json.JsonDocument.Parse(File.ReadAllText(nlmManifestPath));
        var nlmDocs = nlmManifestJson.RootElement.GetProperty("documents").EnumerateArray().ToList();
        Assert.Equal(5, nlmDocs.Count);
        foreach (var entry in nlmDocs)
        {
            var localRel = entry.GetProperty("localPath").GetString()!;
            var docId = entry.GetProperty("documentId").GetString()!;
            var docUrl = entry.GetProperty("url").GetString()!;
            Assert.False(string.IsNullOrWhiteSpace(docId));
            Assert.StartsWith("https://docs.google.com/document/d/", docUrl);
            var localFull = Path.Combine(root, localRel);
            Assert.True(File.Exists(localFull), $"Missing NotebookLM bundle: {localRel}");
            Assert.DoesNotContain("file:///", File.ReadAllText(localFull));
        }
    }

    [Fact]
    public void SubPathHosting_AllViewsAndSiteJs_UsePathBaseRelativeUris()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MaterialsAlstar.csproj")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        var root = dir!.FullName;
        var layoutPath = Path.Combine(root, "Views", "Shared", "_Layout.cshtml");
        var layout = File.ReadAllText(layoutPath);
        Assert.Contains("window.ALSTAR_BASE_PATH", layout);
        Assert.Contains("window.alstarUrl", layout);
        Assert.Contains("Context.Request.PathBase", layout);

        var forbiddenPattern = new System.Text.RegularExpressions.Regex(
            @"(?:href|action|src)=[""']/(?!/)|\bfetch\(['""`]/|\blocation\.href\s*=\s*['""`]/|\.(?:href|action)\s*=\s*['""`]/",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        var targetFiles = Directory.GetFiles(Path.Combine(root, "Views"), "*.cshtml", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.Combine(root, "HUB.Modules.Materials", "Views"), "*.cshtml", SearchOption.AllDirectories))
            .Concat(new[] { Path.Combine(root, "wwwroot", "js", "site.js") });

        var violations = new List<string>();
        foreach (var file in targetFiles)
        {
            var rel = Path.GetRelativePath(root, file);
            var lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (forbiddenPattern.IsMatch(lines[i]))
                {
                    violations.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        Assert.True(violations.Count == 0,
            "Found root-absolute URIs that break sub-path hosting (e.g. /MaterialsAlstar/):\n" + string.Join("\n", violations));
    }
}
