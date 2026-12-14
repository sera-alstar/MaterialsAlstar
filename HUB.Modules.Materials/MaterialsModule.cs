using HUB.Core.Data;
using HUB.Core.Interfaces;
using HUB.Core.Models;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using MySql.EntityFrameworkCore.Extensions;

namespace HUB.Modules.Materials;

public class MaterialsModule : IHUBModule
{
    public const string ModulePrefix = "materials";

    public string ModuleId => ModulePrefix;
    public string DisplayName => "Materials & Logistics";
    public string IconClass => "bi-box-seam-fill";
    public string? RequiredRole => null;

    public IEnumerable<NavigationMenuItem> GetMenuItems()
    {
        return new[]
        {
            new NavigationMenuItem
            {
                Title = "Reporting Dashboard",
                Controller = "ReportingDashboard",
                Action = "Index",
                Icon = "bi-bar-chart-line-fill"
            },
            new NavigationMenuItem
            {
                Title = "Ordering Dashboard",
                Controller = "OrderingDashboard",
                Action = "Index",
                Icon = "bi-cart-plus-fill"
            },
            new NavigationMenuItem
            {
                Title = "Receiving Log",
                Controller = "OrderingLog",
                Action = "Index",
                Icon = "bi-clock-history"
            },
            new NavigationMenuItem
            {
                Title = "Inspection Log",
                Controller = "ReceivingLog",
                Action = "Index",
                Icon = "bi-geo-alt-fill",
                BadgeText = "Yard",
                BadgeClass = "bg-success"
            },
            new NavigationMenuItem
            {
                Title = "Audit Log",
                Controller = "AuditLog",
                Action = "Index",
                Icon = "bi-shield-check",
                BadgeText = "QA/VISTA",
                BadgeClass = "bg-info text-dark"
            },
            new NavigationMenuItem
            {
                Title = "Error Log",
                Controller = "ErrorLog",
                Action = "Index",
                Icon = "bi-exclamation-triangle-fill",
                BadgeText = "OS&D",
                BadgeClass = "bg-danger"
            },
            new NavigationMenuItem
            {
                Title = "Inventory Log",
                Controller = "InventoryLog",
                Action = "Index",
                Icon = "bi-boxes",
                SubMenuItems = new List<SubNavigationMenuItem>
                {
                    new SubNavigationMenuItem { Title = "BOM Stock Rollup", Controller = "InventoryLog", Action = "Index", Icon = "bi-layers" },
                    new SubNavigationMenuItem { Title = "Pick List Cart", Controller = "KittingLog", Action = "Index", Icon = "bi-cart-check" }
                }
            },
            new NavigationMenuItem
            {
                Title = "Kitting Log",
                Controller = "KittingLog",
                Action = "Index",
                Icon = "bi-box-seam-fill"
            },
            new NavigationMenuItem
            {
                Title = "Shipping Log",
                Controller = "Shipping",
                Action = "Index",
                Icon = "bi-truck"
            },
            new NavigationMenuItem
            {
                Title = "Pipeline Breakdown",
                Controller = "Materials",
                Action = "Index",
                Icon = "bi-diagram-3-fill",
                RequiredRole = "DevAdmin"
            }
        };
    }

    public IEnumerable<DashboardWidgetDefinition> GetDashboardWidgets()
    {
        return new[]
        {
            new DashboardWidgetDefinition
            {
                WidgetId = "materials_reporting_overview",
                ModuleId = ModuleId,
                Title = "Operations Reporting & Yard KPIs",
                Description = "Executive charts and 4-yard workload comparison across all logs.",
                IconClass = "bi-bar-chart-line-fill",
                Controller = "ReportingDashboard",
                Action = "Index",
                DefaultOrder = 5
            },
            new DashboardWidgetDefinition
            {
                WidgetId = "materials_expected_arrivals",
                ModuleId = ModuleId,
                Title = "Expected Material Arrivals",
                Description = "3-day expected vendor and inter-yard shipment window across yards.",
                IconClass = "bi-clock-history",
                Controller = "OrderingLog",
                Action = "Index",
                DefaultOrder = 10
            },
            new DashboardWidgetDefinition
            {
                WidgetId = "materials_receiving_queue",
                ModuleId = ModuleId,
                Title = "Yard Inspection & Unload Queue",
                Description = "Landed shipments awaiting physical count or Materials Admin approval.",
                IconClass = "bi-geo-alt-fill",
                Controller = "ReceivingLog",
                Action = "Index",
                DefaultOrder = 20
            },
            new DashboardWidgetDefinition
            {
                WidgetId = "materials_audit_gate",
                ModuleId = ModuleId,
                Title = "QA / MTR Audit & VISTA Gate",
                Description = "Pressurized QA releases, PDF audit packets, and VISTA batch exports.",
                IconClass = "bi-shield-check",
                Controller = "AuditLog",
                Action = "Index",
                DefaultOrder = 25
            },
            new DashboardWidgetDefinition
            {
                WidgetId = "materials_open_errors",
                ModuleId = ModuleId,
                Title = "Open OS&D & Quarantine Errors",
                Description = "Active inspection discrepancies and Ball-in-Court routing status.",
                IconClass = "bi-exclamation-triangle-fill",
                Controller = "ErrorLog",
                Action = "Index",
                DefaultOrder = 30
            },
            new DashboardWidgetDefinition
            {
                WidgetId = "materials_kitting_dispatch",
                ModuleId = ModuleId,
                Title = "Kitting & BOL Dispatch",
                Description = "Active pick lists, staged loads, and Bills of Lading ready for driver.",
                IconClass = "bi-truck",
                Controller = "Shipping",
                Action = "Index",
                DefaultOrder = 40
            }
        };
    }

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddMemoryCache();
        services.AddDataProtection();
        services.AddHttpClient();
        services.AddHttpContextAccessor();

        services.TryAddSingleton<IDatabaseModeService, DatabaseModeService>();
        services.TryAddSingleton<LiveDatabasePersistenceService>();
        services.TryAddSingleton<DatabaseSchemaCatalog>(sp =>
            new DatabaseSchemaCatalog(sp.GetRequiredService<IDatabaseModeService>()));
        services.TryAddSingleton<GoogleOAuthManager>();
        services.TryAddSingleton<IGoogleSheetsApiAdapter, GoogleSheetsHttpApiAdapter>();
        services.TryAddSingleton<GoogleSheetsSyncService>();

        services.TryAddScoped<SpreadsheetImportEngine>();
        services.TryAddScoped<IHubJobService, HubDirectoryService>();
        services.TryAddScoped<IHubUserService, HubDirectoryService>();
        services.TryAddScoped<IUserPersonaService>(sp =>
        {
            var accessor = sp.GetService<IHttpContextAccessor>();
            var env = sp.GetService<IWebHostEnvironment>();
            var hubDb = sp.GetService<HubDbContext>();
            var modeService = sp.GetService<IDatabaseModeService>();
            return accessor != null && env != null
                ? new UserPersonaService(accessor, env, hubDb, modeService)
                : new UserPersonaService(hubDb: hubDb, modeService: modeService);
        });
        services.TryAddScoped<IErrorLogService, ErrorLogService>();
        services.TryAddScoped<ShippingService>();
        services.TryAddScoped<KittingSyncService>();

        var connectionString = configuration.GetConnectionString("MaterialsConnection")
            ?? configuration.GetConnectionString("DefaultConnection");

        bool useMySql = !string.IsNullOrWhiteSpace(connectionString) &&
                        connectionString.Contains("Server=", StringComparison.OrdinalIgnoreCase);

        if (useMySql)
        {
            services.AddDbContext<AppDbContext>(options => options.UseMySQL(connectionString!));
            services.AddDbContext<HubDbContext>(options => options.UseMySQL(connectionString!));
        }
        else
        {
            services.AddDbContext<AppDbContext>((sp, options) =>
            {
                var modeService = sp.GetRequiredService<IDatabaseModeService>();
                options.UseInMemoryDatabase(modeService.ActiveStoreName);
            });

            services.AddDbContext<HubDbContext>((sp, options) =>
            {
                var modeService = sp.GetRequiredService<IDatabaseModeService>();
                options.UseInMemoryDatabase(modeService.ActiveHubStoreName);
            });

            services.AddScoped<AppDbContext>(sp =>
            {
                var opts = sp.GetRequiredService<DbContextOptions<AppDbContext>>();
                var ctx = new AppDbContext(opts);
                var modeService = sp.GetRequiredService<IDatabaseModeService>();
                if (modeService.IsLiveMode)
                {
                    var livePersistence = sp.GetRequiredService<LiveDatabasePersistenceService>();
                    ctx.OnSavedAsync = db => livePersistence.SaveFromLiveContextAsync(db);
                    ctx.OnSaved = db => livePersistence.SaveFromLiveContextAsync(db).GetAwaiter().GetResult();
                }
                return ctx;
            });

            services.AddScoped<HubDbContext>(sp =>
            {
                var opts = sp.GetRequiredService<DbContextOptions<HubDbContext>>();
                var ctx = new HubDbContext(opts);
                var modeService = sp.GetRequiredService<IDatabaseModeService>();
                if (modeService.IsLiveMode)
                {
                    var livePersistence = sp.GetRequiredService<LiveDatabasePersistenceService>();
                    ctx.OnSavedAsync = hdb => livePersistence.SaveFromHubLiveContextAsync(hdb);
                    ctx.OnSaved = hdb => livePersistence.SaveFromHubLiveContextAsync(hdb).GetAwaiter().GetResult();
                }
                return ctx;
            });
        }

        var autoInit = configuration.GetValue("MaterialsModule:AutoInitializeDatabase", true);
        if (autoInit)
        {
            if (configuration.GetValue("MaterialsModule:EnableBackgroundSync", true))
            {
                services.AddHostedService<GoogleSheetsSyncHostedService>();
            }

            using var serviceProvider = services.BuildServiceProvider();
            using var scope = serviceProvider.CreateScope();

            if (useMySql)
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                EnsureTablesCreated(db);
                DbInitializer.Initialize(db);

                var hubDb = scope.ServiceProvider.GetRequiredService<HubDbContext>();
                EnsureHubTablesCreated(hubDb);
                HubDbInitializer.Initialize(hubDb);
                HubDbInitializer.EnsureProtectedDevUser(hubDb);
            }
            else
            {
                var livePersistence = scope.ServiceProvider.GetRequiredService<LiveDatabasePersistenceService>();

                var testOpts = new DbContextOptionsBuilder<AppDbContext>()
                    .UseInMemoryDatabase(DatabaseModeService.TestStoreName)
                    .Options;
                using (var testContext = new AppDbContext(testOpts))
                {
                    DbInitializer.Initialize(testContext);
                }

                var hubTestOpts = new DbContextOptionsBuilder<HubDbContext>()
                    .UseInMemoryDatabase(DatabaseModeService.HubTestStoreName)
                    .Options;
                using (var hubTestContext = new HubDbContext(hubTestOpts))
                {
                    HubDbInitializer.Initialize(hubTestContext);
                }

                var liveOpts = new DbContextOptionsBuilder<AppDbContext>()
                    .UseInMemoryDatabase(DatabaseModeService.LiveStoreName)
                    .Options;
                using (var liveContext = new AppDbContext(liveOpts))
                {
                    livePersistence.LoadIntoLiveContext(liveContext);
                }

                var hubLiveOpts = new DbContextOptionsBuilder<HubDbContext>()
                    .UseInMemoryDatabase(DatabaseModeService.HubLiveStoreName)
                    .Options;
                using (var hubLiveContext = new HubDbContext(hubLiveOpts))
                {
                    livePersistence.LoadIntoHubLiveContext(hubLiveContext);
                }
            }
        }
    }

    public static void EnsureHubTablesCreated(HubDbContext hubDb)
    {
        if (string.Equals(hubDb.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.OrdinalIgnoreCase))
        {
            hubDb.Database.EnsureCreated();
            return;
        }

        var databaseCreator = hubDb.Database.GetService<IDatabaseCreator>() as RelationalDatabaseCreator;
        if (databaseCreator == null)
        {
            hubDb.Database.EnsureCreated();
            return;
        }

        if (!databaseCreator.Exists())
        {
            databaseCreator.Create();
        }

        try
        {
            databaseCreator.CreateTables();
        }
        catch
        {
            // Tables already exist in target MySQL schema
        }
    }

    public static void EnsureTablesCreated(AppDbContext db)
    {
        if (string.Equals(db.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.OrdinalIgnoreCase))
        {
            db.Database.EnsureCreated();
            return;
        }

        var databaseCreator = db.Database.GetService<IDatabaseCreator>() as RelationalDatabaseCreator;
        if (databaseCreator == null)
        {
            db.Database.EnsureCreated();
            return;
        }

        if (!databaseCreator.Exists())
        {
            databaseCreator.Create();
        }

        try
        {
            databaseCreator.CreateTables();
        }
        catch
        {
            // Tables already exist in target MySQL schema
        }
    }

    public void ConfigureRouting(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/persona/switch", (
            HttpContext http,
            IWebHostEnvironment env,
            IUserPersonaService personaService,
            [FromForm] string personaId,
            [FromForm] string? returnUrl) =>
        {
            if (!env.IsDevelopment())
            {
                return Results.Forbid();
            }

            UserPersona? resolved = null;
            var svcConcrete = personaService as UserPersonaService;
            bool isValid = svcConcrete != null
                ? svcConcrete.IsEffectivePersonaId(personaId)
                : personaService.AvailablePersonas.Any(p => string.Equals(p.Id, personaId?.Trim(), StringComparison.OrdinalIgnoreCase));

            if (isValid)
            {
                resolved = svcConcrete != null
                    ? svcConcrete.ResolveEffectivePersona(personaId)
                    : UserPersonaService.ResolvePersona(personaId);
                http.Response.Cookies.Append(
                    UserPersonaService.PersonaCookieName,
                    resolved.Id,
                    new CookieOptions
                    {
                        HttpOnly = true,
                        Secure = http.Request.IsHttps,
                        SameSite = SameSiteMode.Lax,
                        Expires = DateTimeOffset.UtcNow.AddDays(30)
                    });
            }

            var rawTarget = UrlSafetyHelper.IsSafeLocalReturnUrl(returnUrl)
                ? returnUrl!.Trim()
                : "/";
            var relativeTarget = StripPathBase(http, rawTarget);
            if (resolved != null &&
                !resolved.CanAccessHubModule("materials") &&
                !string.Equals(relativeTarget, "/", StringComparison.Ordinal) &&
                !relativeTarget.StartsWith("/Hub", StringComparison.OrdinalIgnoreCase) &&
                !relativeTarget.StartsWith("/Jobs", StringComparison.OrdinalIgnoreCase) &&
                !relativeTarget.StartsWith("/Users", StringComparison.OrdinalIgnoreCase) &&
                !relativeTarget.StartsWith("/DataStudio", StringComparison.OrdinalIgnoreCase))
            {
                relativeTarget = "/";
            }
            return Results.LocalRedirect(ResolveAppUrl(http, relativeTarget));
        });

        endpoints.MapPost("/scope/switch", (
            HttpContext http,
            [FromForm] string? client,
            [FromForm] string? job,
            [FromForm] string? returnUrl) =>
        {
            var cookieOpts = new CookieOptions
            {
                HttpOnly = true,
                Secure = http.Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                Expires = DateTimeOffset.UtcNow.AddDays(30)
            };

            var normClient = UserPersonaService.NormalizeClient(client);
            var normJob = UserPersonaService.NormalizeJobForClient(normClient, job);

            if (normClient == null && normJob != null)
            {
                normClient = UserPersonaService.InferClientForJob(normJob);
            }

            if (normClient != null)
                http.Response.Cookies.Append(UserPersonaService.ClientCookieName, normClient, cookieOpts);
            else
                http.Response.Cookies.Delete(UserPersonaService.ClientCookieName);

            if (normJob != null)
                http.Response.Cookies.Append(UserPersonaService.JobCookieName, normJob, cookieOpts);
            else
                http.Response.Cookies.Delete(UserPersonaService.JobCookieName);

            var rawTarget = UrlSafetyHelper.IsSafeLocalReturnUrl(returnUrl)
                ? returnUrl!.Trim()
                : "/";
            var relativeTarget = StripPathBase(http, rawTarget);
            return Results.LocalRedirect(ResolveAppUrl(http, relativeTarget));
        });

        endpoints.MapGet("/Index", (HttpContext http) => Results.LocalRedirect(ResolveAppUrl(http, "/PipelineBreakdown")));
        endpoints.MapGet("/api/search", HandleSearchAsync);
        endpoints.MapGet("/api/traceability", HandleTraceabilityAsync);
    }

    private static string ResolveAppUrl(HttpContext http, string appRelativePath)
    {
        var pathBase = http.Request.PathBase.HasValue
            ? http.Request.PathBase.Value!.TrimEnd('/')
            : string.Empty;
        var normalized = string.IsNullOrEmpty(appRelativePath)
            ? "/"
            : (appRelativePath.StartsWith('/') ? appRelativePath : "/" + appRelativePath);
        if (!string.IsNullOrEmpty(pathBase) &&
            (normalized.Equals(pathBase, StringComparison.OrdinalIgnoreCase) ||
             normalized.StartsWith(pathBase + "/", StringComparison.OrdinalIgnoreCase)))
        {
            return normalized;
        }
        return string.IsNullOrEmpty(pathBase) ? normalized : pathBase + normalized;
    }

    private static string StripPathBase(HttpContext http, string url)
    {
        var pathBase = http.Request.PathBase.HasValue
            ? http.Request.PathBase.Value!.TrimEnd('/')
            : string.Empty;
        if (string.IsNullOrEmpty(pathBase)) return url;
        if (url.Equals(pathBase, StringComparison.OrdinalIgnoreCase)) return "/";
        if (url.StartsWith(pathBase + "/", StringComparison.OrdinalIgnoreCase))
        {
            return url.Substring(pathBase.Length);
        }
        return url;
    }

    private static async Task<IResult> HandleSearchAsync(
        HttpContext http,
        string? q,
        AppDbContext db,
        IUserPersonaService persona)
    {
        var term = (q ?? string.Empty).Trim();
        if (term.Length < 2)
        {
            return Results.Ok(new { query = term, results = Array.Empty<object>() });
        }

        var results = new List<object>();

        var orders = (await db.ExpectedOrders.AsNoTracking().ToListAsync())
            .Where(o => persona.CanAccessYard(o.DestinationYard)
                && persona.MatchesClientJobScope(o.ClientName, o.JobNumber)
                && (Matches(o.OrderId, term) || Matches(o.JpKey, term) || Matches(o.PoNumber, term) || Matches(o.VendorName, term) || Matches(o.PackingSlipNumber, term) || Matches(o.JobNumber, term)))
            .Take(5);
        foreach (var o in orders)
        {
            var isRequestStage = string.Equals(o.OrderStage, "Requested", StringComparison.OrdinalIgnoreCase)
                || string.Equals(o.OrderStage, "Quoting", StringComparison.OrdinalIgnoreCase);
            results.Add(new
            {
                category = isRequestStage ? "Ordering Dashboard" : "Expected Receiving",
                icon = isRequestStage ? "bi-cart-plus-fill" : "bi-clock-history",
                title = $"{o.DisplayTrackingId} • {(string.IsNullOrWhiteSpace(o.VendorName) ? o.RequestedBy : o.VendorName)}",
                subtitle = $"PO {(string.IsNullOrWhiteSpace(o.PoNumber) ? "Pending" : o.PoNumber)} • {o.DestinationYard} • {(isRequestStage ? o.OrderStage : o.YardStatus)}",
                url = ResolveAppUrl(http, isRequestStage
                    ? $"/OrderingDashboard?SearchTerm={Uri.EscapeDataString(o.DisplayTrackingId)}"
                    : $"/OrderingLog?SearchTerm={Uri.EscapeDataString(o.DisplayTrackingId)}"),
                badge = isRequestStage ? o.OrderStage : o.YardStatus,
                heat = (string?)null
            });
        }

        var receipts = (await db.ReceivingLogs.AsNoTracking().ToListAsync())
            .Where(r => persona.CanAccessYard(r.YardName)
                && persona.MatchesClientJobScope(r.ClientName, r.JobNumber)
                && (Matches(r.InspectionId, term) || Matches(r.OrderId, term) || Matches(r.JpKey, term) || Matches(r.PoNumber, term) || Matches(r.VendorName, term) || Matches(r.PackingSlipNumber, term) || Matches(r.BolNumber, term)))
            .Take(5);
        foreach (var r in receipts)
        {
            var recKey = !string.IsNullOrWhiteSpace(r.InspectionId) ? r.InspectionId : r.JpKey;
            results.Add(new
            {
                category = "Ready to be Received",
                icon = "bi-geo-alt",
                title = $"{recKey} • {r.VendorName}",
                subtitle = $"PS {r.PackingSlipNumber} • {r.YardName} • {r.StagingLocation}",
                url = ResolveAppUrl(http, $"/ReceivingLog?SearchTerm={Uri.EscapeDataString(recKey)}"),
                badge = r.Status,
                heat = (string?)null
            });
        }

        var errors = (await db.InspectionErrors.AsNoTracking().ToListAsync())
            .Where(e => persona.CanAccessError(e.YardName, e.OriginYard)
                && persona.MatchesClientJobScope(null, e.JobNumber)
                && (Matches(e.ErrorId, term) || Matches(e.InspectionId, term) || Matches(e.OrderId, term) || Matches(e.JpKey, term) || Matches(e.VendorName, term) || Matches(e.BomId, term) || Matches(e.HeatNumber, term) || Matches(e.ErrorDescription, term)))
            .Take(5);
        foreach (var e in errors)
        {
            var errKey = !string.IsNullOrWhiteSpace(e.ErrorId) ? e.ErrorId : e.JpKey;
            results.Add(new
            {
                category = "Error Log",
                icon = "bi-exclamation-triangle",
                title = $"{errKey} • {e.ErrorType}",
                subtitle = $"{e.BomId} • Heat {e.HeatNumber} • {e.YardName}",
                url = ResolveAppUrl(http, $"/ErrorLog?SearchTerm={Uri.EscapeDataString(errKey)}"),
                badge = e.Status,
                heat = string.IsNullOrWhiteSpace(e.HeatNumber) ? null : e.HeatNumber
            });
        }

        var materials = (await db.Materials.AsNoTracking().ToListAsync())
            .Where(m => persona.CanAccessYard(m.YardName)
                && persona.MatchesClientJobScope(null, m.JobNumber)
                && (Matches(m.InventoryId, term) || Matches(m.OrderId, term) || Matches(m.InspectionId, term) || Matches(m.BomId, term) || Matches(m.Description, term) || Matches(m.HeatNumber, term) || Matches(m.BinLocation, term) || Matches(m.PoNumber, term) || Matches(m.ControlNumber, term)))
            .Take(6);
        foreach (var m in materials)
        {
            results.Add(new
            {
                category = "Inventory Log",
                icon = "bi-boxes",
                title = $"{(!string.IsNullOrWhiteSpace(m.InventoryId) ? m.InventoryId + " • " : "")}{m.BomId} • {m.Description}",
                subtitle = $"Bin {m.BinLocation} • Heat {m.HeatNumber} • {m.YardName} ({m.QuantityReceived:0.##} {m.Unit})",
                url = ResolveAppUrl(http, $"/InventoryLog?SearchTerm={Uri.EscapeDataString(m.BomId)}"),
                badge = m.Status,
                heat = string.IsNullOrWhiteSpace(m.HeatNumber) ? null : m.HeatNumber
            });
        }

        var kittingLogs = (await db.KittingLogs.AsNoTracking().ToListAsync())
            .Where(k => persona.CanAccessYard(k.OriginYard)
                && persona.MatchesClientJobScope(k.ClientName, k.JobNumber)
                && (Matches(k.BolNumber, term) || Matches(k.JobNumber, term) || Matches(k.ShipTo, term) || Matches(k.DestinationDepartment, term) || Matches(k.CustodyTransferredTo, term)))
            .Take(5);
        foreach (var k in kittingLogs)
        {
            results.Add(new
            {
                category = "Kitting Log",
                icon = "bi-box-seam",
                title = $"{k.BolNumber} • Job {k.JobNumber}",
                subtitle = $"{k.OriginYard} -> {k.DestinationDepartment} • {k.Status}",
                url = ResolveAppUrl(http, $"/KittingLog?SearchTerm={Uri.EscapeDataString(k.BolNumber)}"),
                badge = k.Status,
                heat = (string?)null
            });
        }

        var bols = (await db.BillsOfLading.AsNoTracking().ToListAsync())
            .Where(b => (persona.CanAccessYard(b.OriginYard) || (!string.IsNullOrEmpty(b.DestinationYard) && persona.CanAccessYard(b.DestinationYard)))
                && persona.MatchesClientJobScope(null, b.JobNumber)
                && (Matches(b.BolNumber, term) || Matches(b.ShipTo, term) || Matches(b.JobNumber, term) || Matches(b.Priorities, term) || Matches(b.CarrierName, term)))
            .Take(5);
        foreach (var b in bols)
        {
            results.Add(new
            {
                category = "Shipping Log",
                icon = "bi-truck",
                title = $"{b.BolNumber} → {b.ShipTo}",
                subtitle = $"Job {b.JobNumber} • {b.OriginYard} • {b.Status}",
                url = ResolveAppUrl(http, $"/Shipping?SearchTerm={Uri.EscapeDataString(b.BolNumber)}"),
                badge = b.Status,
                heat = (string?)null
            });
        }

        return Results.Ok(new { query = term, results });

        static bool Matches(string? value, string needle)
            => !string.IsNullOrEmpty(value) && value.Contains(needle, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<IResult> HandleTraceabilityAsync(
        HttpContext http,
        string? heat,
        string? bomId,
        AppDbContext db,
        IUserPersonaService persona)
    {
        var heatTerm = (heat ?? string.Empty).Trim();
        var bomTerm = (bomId ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(heatTerm) && string.IsNullOrEmpty(bomTerm))
        {
            return Results.BadRequest(new { error = "Provide heat or bomId." });
        }

        static bool ContainsHeat(string? heatStr, string needle)
        {
            if (string.IsNullOrWhiteSpace(heatStr) || string.IsNullOrWhiteSpace(needle)) return false;
            return heatStr.Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Any(tok => string.Equals(tok.Trim(), needle, StringComparison.OrdinalIgnoreCase));
        }

        var matchedMaterials = (await db.Materials.AsNoTracking().ToListAsync())
            .Where(m => persona.CanAccessYard(m.YardName)
                && persona.MatchesClientJobScope(null, m.JobNumber)
                && ((!string.IsNullOrEmpty(heatTerm) && ContainsHeat(m.HeatNumber, heatTerm))
                    || (!string.IsNullOrEmpty(bomTerm) && string.Equals(m.BomId, bomTerm, StringComparison.OrdinalIgnoreCase))))
            .ToList();

        var jpKeys = matchedMaterials
            .Select(m => $"{m.JobNumber}{m.PoNumber}")
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var matchedErrors = (await db.InspectionErrors.AsNoTracking().ToListAsync())
            .Where(e => persona.CanAccessError(e.YardName, e.OriginYard)
                && persona.MatchesClientJobScope(null, e.JobNumber)
                && ((!string.IsNullOrEmpty(heatTerm) && ContainsHeat(e.HeatNumber, heatTerm))
                    || (!string.IsNullOrEmpty(bomTerm) && string.Equals(e.BomId, bomTerm, StringComparison.OrdinalIgnoreCase))))
            .Select(e => new { e.Id, e.JpKey, e.ErrorType, e.Status, e.BallInCourt, e.YardName, e.OriginYard, e.ErrorDescription })
            .ToList();

        var recIds = matchedMaterials
            .Where(m => m.ReceivingLogEntryId.HasValue)
            .Select(m => m.ReceivingLogEntryId!.Value)
            .ToHashSet();

        var matchedReceipts = (await db.ReceivingLogs.AsNoTracking().ToListAsync())
            .Where(r => persona.CanAccessYard(r.YardName)
                && persona.MatchesClientJobScope(r.ClientName, r.JobNumber)
                && (recIds.Contains(r.Id) || jpKeys.Contains(r.JpKey)))
            .Select(r => new
            {
                r.Id,
                r.JpKey,
                Vendor = r.VendorName,
                r.PackingSlipNumber,
                r.YardName,
                r.Status,
                r.MaterialsMtrCheck,
                r.QcMtrCheck,
                r.MrrNumber,
                AuditPdfPath = UrlSafetyHelper.IsSafeAuditPdfPath(r.AuditPdfPath) ? ResolveAppUrl(http, r.AuditPdfPath!) : null,
                r.AuditStatus
            })
            .Take(6)
            .ToList();

        var matchedBols = (await db.BillsOfLading.Include(b => b.LineItems).AsNoTracking().ToListAsync())
            .Where(b => (persona.CanAccessYard(b.OriginYard) || (!string.IsNullOrEmpty(b.DestinationYard) && persona.CanAccessYard(b.DestinationYard)))
                && persona.MatchesClientJobScope(null, b.JobNumber)
                && b.LineItems.Any(li =>
                    (!string.IsNullOrEmpty(heatTerm) && ContainsHeat(li.HeatNumber, heatTerm))
                    || (!string.IsNullOrEmpty(bomTerm) && string.Equals(li.BomId, bomTerm, StringComparison.OrdinalIgnoreCase))))
            .Select(b => new { b.Id, b.BolNumber, b.OriginYard, b.ShipTo, b.Status, b.DriverName, SignedAt = b.DriverSignedAt })
            .Take(6)
            .ToList();

        return Results.Ok(new
        {
            heat = heatTerm,
            bomId = bomTerm,
            materials = matchedMaterials.Select(m => new
            {
                m.Id, m.JobNumber, m.PoNumber, m.BomId, m.Description, m.HeatNumber,
                m.YardName, m.BinLocation, AvailableOnHand = m.QuantityReceived, m.Unit,
                m.Status, m.TransactionType, KittingCategory = m.KittingType, m.ControlNumber, ProjectPriority = m.Priority
            }),
            receipts = matchedReceipts,
            errors = matchedErrors,
            bols = matchedBols
        });
    }
}
