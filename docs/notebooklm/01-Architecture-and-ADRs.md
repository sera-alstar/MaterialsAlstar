# MaterialsAlstar [01] — Architecture, AlstarHUB Spec & ADRs

- **Repository:** https://github.com/sera-alstar/MaterialsAlstar/blob/Redesign_v2_MVC
- **Active Branch:** `Redesign_v2_MVC`

## 1. Solution Structure & Project Responsibilities

| Project | Role | Key Contents |
| :--- | :--- | :--- |
| **HUB.Core** | Shared Module Contracts | `IHUBModule`, `NavigationMenuItem`, `DashboardWidgetDefinition`, `DynamicModuleDiscovery`, `ModelBuilderExtensions` |
| **HUB.Modules.Materials** | Standalone Materials RCL | `MaterialsModule`, 11 MVC Controllers, 11 ViewModels, 13 Views, 9 Models, `AppDbContext`, Services |
| **MaterialsAlstar** (Host) | AlstarHUB Enterprise Host | `Program.cs`, `HubHomeController`, `HubPortalViewModel`, `Views/HubHome/Index.cshtml`, `_Layout.cshtml`, CSS/JS |
| **MaterialsAlstar.Tests** | xUnit Verification Suite | 14 test files covering cross-log custody, RBAC, MySQL/InMemory parity, responsive UI, and workspace skills |

## 2. Host Wiring & Module Startup (`Program.cs` & `MaterialsModule.cs`)

### `Program.cs`
```csharp
using HUB.Core.Services;
using HUB.Modules.Materials;

var builder = WebApplication.CreateBuilder(args);

// Ensure HUB.Modules.Materials assembly is loaded for DynamicModuleDiscovery
_ = typeof(MaterialsModule).Assembly;

builder.Services.AddAuthentication(MaterialsAlstar.Services.PersonaForbidAuthenticationHandler.SchemeName)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, MaterialsAlstar.Services.PersonaForbidAuthenticationHandler>(
        MaterialsAlstar.Services.PersonaForbidAuthenticationHandler.SchemeName,
        _ => { });

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "RequestVerificationToken";
});

builder.Services
    .AddControllersWithViews()
    .DiscoverAndRegisterModules(builder.Services, builder.Configuration);

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

// Backward-compatible rewrite for any ?handler=<Action> query URLs targeting controllers
var queryRewriteRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "/ReportingDashboard",
    "/PipelineBreakdown",
    "/Materials",
    "/OrderingDashboard",
    "/OrderingLog",
    "/ReceivingLog",
    "/AuditLog",
    "/ErrorLog",
    "/InventoryLog",
    "/KittingLog",
    "/Shipping",
    "/DeveloperDatabase",
    "/DataStudio"
};

// Routes gated strictly to Materials & Logistics module access (Data Studio lives at AlstarHUB global level)
var materialsModuleRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "/ReportingDashboard",
    "/PipelineBreakdown",
    "/Materials",
    "/OrderingDashboard",
    "/OrderingLog",
    "/ReceivingLog",
    "/AuditLog",
    "/ErrorLog",
    "/InventoryLog",
    "/KittingLog",
    "/Shipping"
};

app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value?.TrimEnd('/');
    if (!string.IsNullOrEmpty(path) &&
        queryRewriteRoots.Contains(path) &&
        context.Request.Query.TryGetValue("handler", out var handlerValues))
    {
        var handler = handlerValues.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(handler))
        {
            context.Request.Path = $"{path}/{handler}";
        }
    }

    await next();
});

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value?.TrimEnd('/');
    if (!string.IsNullOrEmpty(path) && materialsModuleRoots.Contains(path))
    {
        var personaSvc = context.RequestServices.GetService<MaterialsAlstar.Services.IUserPersonaService>();
        if (personaSvc != null && !personaSvc.CanAccessHubModule("materials"))
        {
            if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
            {
                context.Response.Redirect("/");
                return;
            }
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
    }

    await next();
});
app.UseAntiforgery();

app.MapStaticAssets();
app.MapDiscoveredModules();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=HubHome}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();

public partial class Program { }
```

### `AlstarHUB_Module_Developer_Guide.md`

AlstarHUB Enterprise Ecosystem — Module Developer Guide & Architecture Specification
**Target Audience:**AlstarHUB Engineering Team & Module Developers**Version:**2.4 (SMTP Relay, Dynamic Module Enable/Disable Governance, 16 Managed MySQL Tables)**Stack:**.NET 10 (ASP.NET Core MVC), Entity Framework Core 10, MySQL (`MySql.EntityFrameworkCore`), Bootstrap 5, Google SSO & Identity Services
---

1. Modular Architecture Overview
AlstarHUB is built as a**Modular Monolith**. Each departmental feature set (e.g., Information Technology, Site Administration, HRIS, Quality) is implemented as a standalone Razor Class Library (RCL) implementing the`IHUBModule`core contract.
flowchart TD
    Host["HUB.Host (ASP.NET Core 10 Web App)"]
    Core["HUB.Core (Contracts, Extension Conventions & Base Models)"]
    IT["HUB.Modules.ITHelpdesk (RCL)"]
    Admin["HUB.Modules.Administration (RCL)"]
    DB[(MySQL Enterprise Database)]

    Host -->|Loads & Discovers| IT
    Host -->|Loads & Discovers| Admin
    IT -->|Implements| Core
    Admin -->|Implements| Core
    IT -->|EF Core MySQL| DB
    Admin -->|EF Core MySQL| DB
### The`IHUBModule`Interface Contract
Every module must implement`IHUBModule`from`HUB.Core.Interfaces`:
```
public interface IHUBModule
{
    string ModuleId { get; }
    string DisplayName { get; }
    string IconClass { get; }
    string? RequiredRole { get; }
    
    IEnumerable<NavigationMenuItem> GetMenuItems();
    IEnumerable<DashboardWidgetDefinition> GetDashboardWidgets();
    void ConfigureServices(IServiceCollection services, IConfiguration configuration);
    void ConfigureRouting(IEndpointRouteBuilder endpoints);
}
```
---

2. Global Database Table Naming Standard (`<modulename>_<tablename>`)
To maintain clean separation, prevent naming collisions, and enforce global standards across all present and future modules in the MySQL database,**all database tables must adhere to the standard format:**
`\text{\`<modulename>_<tablename>\`}`
### Enforcing the Standard via EF Core Extension
`HUB.Core`provides a global extension method`ApplyModuleTableNamingConvention(this ModelBuilder modelBuilder, string modulePrefix)`in`HUB.Core.Extensions`. Every module`DbContext`must call this method inside`OnModelCreating`:
using HUB.Core.Extensions;
```
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    base.OnModelCreating(modelBuilder);

    // Entity configuration...
    
    // Globally enforce <modulename>_<tablename> snake_case table naming convention
    modelBuilder.ApplyModuleTableNamingConvention("ithelpdesk");
}
```
---

3. Complete Managed MySQL Database Schema (16 Tables)
Running database initialization automatically generates the following 16 standardized tables in MySQL (`alstarhub_db`):
### `Administration & Governance Subsystem (AdministrationDbContext)`
admin_users: User directory, cryptographic PBKDF2 password hashes, approval status, Google SSO flags, email verification tokens, system/module roles.
admin_access_requests: Pending & historical non-Google user registration requests, email verification codes, approval logs.
admin_security_policies: Global system policies (e.g., 6-month password expiration policy, verification flags).
admin_dashboard_preferences: Per-user customized dashboard KPI widget visibility & order preferences.
admin_widget_definitions: Metadata definitions for active KPI widgets across modules.
admin_security: Security audit log records.
admin_smtp_settings: Corporate SMTP relay settings (Host, Port, EnableSsl, UseAuthentication, Username, Password, SenderEmail, SenderName).
admin_module_states: Dynamic module governance states (ModuleId, IsEnabled, UpdatedAt, UpdatedBy).
### `HRIS Information Subsystem (AdministrationDbContext / HRISNotificationService)`
hris_notifications: Persistent HRIS employee notices, category tags, posted timestamps, and action URLs displayed in the left navigation banner ticker and dashboard.
### `Timeclock & Attendance Subsystem (AdministrationDbContext / TimeclockStatusService)`
timeclock_punches: Synchronized timeclock records populated by external timeclock systems. Tracks UserEmail, FullName, Status ("Clocked In", "Clocked Out"), ClockInTime, ClockOutTime, ClockId (terminal hardware ID), ClockLocation (site/shop location), and LastSyncTime.
### `Information Technology Subsystem (ITHelpdeskDbContext)`
ithelpdesk_tickets: ITSM tickets, categories, priority, SLA status, submitter/technician assignments.
ithelpdesk_ticket_comments: Public and internal technician discussion notes per ticket.
ithelpdesk_assets: Hardware and software license inventory (tags, serial numbers, assignments, status).
ithelpdesk_asset_requests: User hardware/software requests.
ithelpdesk_kb_articles: Self-service KB articles & categories.
ithelpdesk_system_health: Outage tracking, planned downtime logs, availability metrics.
---

4. Module`DbContext`Setup & Zero-Touch Table Creation
Each module manages its own schema using EF Core.`ConfigureServices`inspects the connection string and initializes the MySQL database automatically using`RelationalDatabaseCreator.CreateTables()`:
```
public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
{
    var connectionString = configuration.GetConnectionString("AdministrationConnection") 
        ?? configuration.GetConnectionString("DefaultConnection");

    services.AddDbContext<AdministrationDbContext>(options =>
    {
        if (!string.IsNullOrEmpty(connectionString) && connectionString.Contains("Server=", StringComparison.OrdinalIgnoreCase))
        {
            options.UseMySQL(connectionString);
        }
        else if (!string.IsNullOrEmpty(connectionString) && connectionString.Contains("Data Source=", StringComparison.OrdinalIgnoreCase))
        {
            options.UseSqlite(connectionString);
        }
        else
        {
            options.UseInMemoryDatabase("AdministrationModuleDb");
        }
    });

    // Zero-Touch Auto Schema Creation & Seeding
    var serviceProvider = services.BuildServiceProvider();
    using var scope = serviceProvider.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AdministrationDbContext>();
    EnsureTablesCreated(db);
    SeedInitialData(db);
}
```
---

5. Security, Authentication & Role-Based Access Control (RBAC)
### Navigation & Unauthenticated UI
Unauthenticated State: When a user is not logged in, the entire sidebar navigation is hidden. Only the clean Sign In interface with the official company logo is rendered.
Google SSO Restrictions: Google OAuth authentication is enforced for @alstargroup.ca domain accounts.
### Cryptographic Password Hashing (PBKDF2)
No Plain-Text Storage: All user passwords (initial seeds, user-submitted passwords, temporary passwords, and password changes) are cryptographically hashed using ASP.NET Core PasswordHasher<TUser> via PasswordSecurityService.
Salt & Algorithm: Uses PBKDF2 with HMAC-SHA256 and a unique cryptographically random salt per password to protect against rainbow table and hash collision attacks.
---

6. HRIS & External System Integration Components
### Persistent HRIS Notice Ticker (`hris_notifications`)
The top of the left navigation contains an HRIS notification ticker backed by the`hris_notifications`MySQL table:
Rotates automatically every 15 seconds.
Provides manual Previous / Next control buttons.
Reads directly from MySQL hris_notifications with fallback seed generation.
### Timeclock Status & Hardware Sync (`timeclock_punches`)
The topbar status badge, user popover, and dashboard header subtitle render live timeclock punch data queried from`timeclock_punches`:
External System Integration: External timeclock software pushes hardware punches into timeclock_punches (ClockInTime, ClockOutTime, ClockId, ClockLocation).
Live Status Calculation: TimeclockStatusService queries the latest record per user email and provides status badge state ("Clocked In", "Clocked Out"), active clock device ID, and physical location (e.g., Main Shop - Terminal #102).
API Endpoints: /api/timeclock-status provides JSON status metrics and allows status updates.
---

8. Navigation Architecture & Module Menu Implementation
AlstarHUB features a**Two-Tier Dynamic Navigation System**consisting of a primary topbar with rollover dropdowns and a contextual Left-Hand Side (LHS) module sidebar.
### **Navigation System Structure**
Top Navigation Bar (Tier 1 & Tier 2 Rollover):
Employee Dashboard: Main landing page with personalized KPI widgets and timeclock status.
Modules Flyout: Hovering or clicking Modules expands a 2nd-tier grid powered dynamically by IModuleRegistry. It lists all active departmental modules along with their top-level menu items.
User Management & System Configuration: Dedicated governance dropdowns.
Employee Dashboard: Main landing page with personalized KPI widgets and timeclock status.
Modules Flyout: Hovering or clicking Modules expands a 2nd-tier grid powered dynamically by IModuleRegistry. It lists all active departmental modules along with their top-level menu items.
User Management & System Configuration: Dedicated governance dropdowns.
Contextual LHS Module Sidebar:
When an employee enters a module route (e.g., /ITHelpdesk or /Users), the sidebar dynamically transforms into that module's Contextual Sidebar.
It displays the module title, module icon, role requirements, and renders the exact list of NavigationMenuItem objects returned by GetMenuItems().
When an employee enters a module route (e.g., /ITHelpdesk or /Users), the sidebar dynamically transforms into that module's Contextual Sidebar.
It displays the module title, module icon, role requirements, and renders the exact list of NavigationMenuItem objects returned by GetMenuItems().
---

### **How Module Developers Implement Navigation**
Every module implements`IEnumerable<NavigationMenuItem> GetMenuItems()`on its`IHUBModule`class.`NavigationMenuItem Data Model (HUB.Core.Models)`
```
public class NavigationMenuItem
{
    public string Title { get; set; } = string.Empty;
    public string Controller { get; set; } = string.Empty;
    public string Action { get; set; } = "Index";
    public string Icon { get; set; } = "bi-app"; // Bootstrap Icon class
    public string? BadgeText { get; set; }
    public string? BadgeClass { get; set; } = "bg-primary";
    public string? RequiredRole { get; set; }
    public List<SubNavigationMenuItem> SubMenuItems { get; set; } = new List<SubNavigationMenuItem>();
}
```
`Implementation Example (IHUBModule.GetMenuItems)`
```
public class ITHelpdeskModule : IHUBModule
{
    public string ModuleId => "ithelpdesk";
    public string DisplayName => "Information Technology";
    public string IconClass => "bi-headset";
    public string? RequiredRole => "ITUser";

    public IEnumerable<NavigationMenuItem> GetMenuItems()
    {
        return new[]
        {
            new NavigationMenuItem
            {
                Title = "Helpdesk Overview",
                Controller = "ITHelpdesk",
                Action = "Index",
                Icon = "bi-grid-1x2"
            },
            new NavigationMenuItem
            {
                Title = "Support Tickets",
                Controller = "ITHelpdesk",
                Action = "Tickets",
                Icon = "bi-ticket-perforated",
                BadgeText = "Live",
                BadgeClass = "bg-success"
            },
            new NavigationMenuItem
            {
                Title = "IT Asset Inventory",
                Controller = "ITHelpdesk",
                Action = "Assets",
                Icon = "bi-laptop",
                SubMenuItems = new List<SubNavigationMenuItem>
                {
                    new SubNavigationMenuItem { Title = "Hardware Directory", Controller = "ITHelpdesk", Action = "Assets", Icon = "bi-pc-display" },
                    new SubNavigationMenuItem { Title = "Hardware Requests", Controller = "ITHelpdesk", Action = "Requests", Icon = "bi-cart-plus" }
                }
            }
        };
    }
}
```
### **Role-Based Access Control (RBAC) in Navigation**
If module.RequiredRole is specified, users without the required role will not see the module in navigation menus or sidebar views.
Individual NavigationMenuItem elements can also specify RequiredRole to restrict specific actions/views within a module.
---

9. Developer Guidelines & Zero-Touch Dynamic Module Auto-Discovery
AlstarHUB uses**Zero-Touch Dynamic Reflection Auto-Discovery**(`DynamicModuleDiscovery.cs`).`No code modifications are required in the core HUB Program.cs file`when development teams add new modules!
### **How Auto-Discovery Works**:
Module Package: Development teams compile their Razor Class Library into HUB.Modules.<ModuleName>.dll.
Assembly Scanning: On startup, DynamicModuleDiscovery scans all referenced assemblies and .dll files matching HUB.Modules.*.dll in the application execution directory (AppContext.BaseDirectory).
Auto-Instantiation & Registration:
Any non-abstract class implementing IHUBModule is automatically instantiated.
The module is registered with IModuleRegistry.
ConfigureServices(...) is called automatically.
The module assembly is registered as an ASP.NET Core MVC Application Part (mvcBuilder.AddApplicationPart).
Any non-abstract class implementing IHUBModule is automatically instantiated.
The module is registered with IModuleRegistry.
ConfigureServices(...) is called automatically.
The module assembly is registered as an ASP.NET Core MVC Application Part (mvcBuilder.AddApplicationPart).
Database & UI Auto-Creation: EF Core creates any missing module tables (<modulename>_<tablename>), and the topbar/sidebar navigation menus automatically populate!
### **Steps for Development Teams**:
Create Razor Class Library: Project named HUB.Modules.<ModuleName>.
Implement IHUBModule: Define ModuleId, DisplayName, IconClass, GetMenuItems(), and GetDashboardWidgets().
Configure Database: Call modelBuilder.ApplyModuleTableNamingConvention("yourmodulename") in your DbContext.
Deploy: Build and drop HUB.Modules.<ModuleName>.dll into the application directory (or add as a project reference). The HUB automatically discovers and loads it on startup!
---

10. Inter-Module Data Sharing & Shared Core Contracts
AlstarHUB enforces modular encapsulation while providing three clean architectural patterns for sharing data between departmental modules:
### `Pattern 1: Core Service Interfaces (HUB.Core.Interfaces)`
Shared Services: System-wide capabilities (SMTP Email, User Directory, Security Policies, Timeclock Telemetry) expose interfaces in HUB.Core.Interfaces (e.g. IEmailService, ITimeclockStatusService, IUserManagementService).
Implementation & Consumption:
The Administration module implements SmtpEmailService (mapping admin_smtp_settings) and registers IEmailService.
Any module (e.g. Estimating, ITHelpdesk, Fabrication) injects IEmailService directly in its controllers or services to dispatch emails without needing direct dependency on the Administration assembly!
The Administration module implements SmtpEmailService (mapping admin_smtp_settings) and registers IEmailService.
Any module (e.g. Estimating, ITHelpdesk, Fabrication) injects IEmailService directly in its controllers or services to dispatch emails without needing direct dependency on the Administration assembly!
```
public class EstimatingController : Controller
{
    private readonly IEmailService _emailService;

    public EstimatingController(IEmailService emailService)
    {
        _emailService = emailService;
    }

    public async Task<IActionResult> SubmitEstimateQuote(string customerEmail)
    {
        await _emailService.SendEmailAsync(customerEmail, "Fabrication Quote", "<p>Your estimate is attached.</p>");
        return RedirectToAction("Index");
    }
}
```
---

### **Pattern 2: Shared Master Entities vs. Departmental Extended Tables**
Shared Master Key (ProjectId): For shared domain concepts (like Projects shared between Estimating and Fabrication), the master record is stored in a core table (core_projects or shared entity in HUB.Core.Models).
Departmental Isolation:
HUB.Modules.Estimating manages estimating_quotes referencing ProjectId (bid amounts, estimator notes, takeoff files).
HUB.Modules.Fabrication manages fabrication_work_orders referencing the same ProjectId (spool counts, shop bay assignment, weld inches).
HUB.Modules.Estimating manages estimating_quotes referencing ProjectId (bid amounts, estimator notes, takeoff files).
HUB.Modules.Fabrication manages fabrication_work_orders referencing the same ProjectId (spool counts, shop bay assignment, weld inches).
Cross-Module Queries: Modules can query shared master entities via a shared DbContext or core service (IProjectService) while keeping their own module-specific data fully isolated in their own tables (<modulename>_<tablename>).

## 3. Architecture Decision Records (`docs/adr/`)

# ADR-001: Modular Monolith & Standalone Materials RCL (`IHUBModule`)

## Status
Accepted (Baseline — Active on `Redesign_v2_MVC`)

## Date
2026-12-04

## Context
MaterialsAlstar originated as a standalone ASP.NET Core Razor Pages application on `Redesign_v2`. To embed cleanly inside the enterprise **AlstarHUB** host portal (`Adam.md`) alongside sibling department modules (IT Helpdesk, Administration & HRIS, Estimating, Shop Fabrication) without merge conflicts or host tight-coupling, the Materials domain needed clear module boundaries, MVC routing compatibility, and dynamic portal discovery.

## Decision
Structure the solution into three decoupled projects:
1. **`HUB.Core`** — Pure contracts (`IHUBModule`, `NavigationMenuItem`, `DashboardWidgetDefinition`), `ModelBuilderExtensions`, and `DynamicModuleDiscovery`.
2. **`HUB.Modules.Materials`** — Self-contained ASP.NET Core **Razor Class Library (RCL)** implementing `IHUBModule` (`MaterialsModule`), owning all 11 MVC Controllers, ViewModels, Views, Models, `AppDbContext`, and domain Services.
3. **`MaterialsAlstar` (AlstarHUB Host Shell)** — Minimal host (`Program.cs`, `HubHomeController`, `_Layout.cshtml`, shared static CSS/JS) that discovers modules dynamically via `DiscoverAndRegisterModules` and `MapDiscoveredModules`.

## Alternatives Considered
- **Monolithic merge directly into host folders (`Controllers/`, `Pages/`):** Rejected because direct file mixing causes high-conflict upgrades with `Adam.md` and prevents plug-and-play module enable/disable governance.
- **Separate microservices per department:** Rejected because AlstarHUB shares one enterprise MySQL database and synchronous cross-log transactions (`ExpectedOrder` → `ReceivingLog` → `MaterialItem` → `BillOfLading`) are simpler and safer in a modular monolith.

## Consequences
- `HUB.Modules.Materials` can be dropped into `Adam.md` or another AlstarHUB host with minimal host wiring.
- Business logic, EF models, and controllers must live in `HUB.Modules.Materials`, never in host-root `Controllers/` (which only owns `HubHomeController`).
- Model and contract changes in `HUB.Core` or shared `Models/*.cs` must remain additive and backward compatible.

# ADR-002: Strictly MySQL (`MySql.EntityFrameworkCore`) + InMemory Test Fallback — Zero SQLite

## Status
Accepted (Baseline — Active & Mandatory)

## Date
2026-12-04

## Context
Legacy Razor Pages prototypes and several standard `.NET` templates default to `Microsoft.EntityFrameworkCore.Sqlite` for local development. However, the AlstarHUB enterprise ecosystem (`AlstarHUB_Module_Developer_Guide.md` v2.4) standardizes on centralized **MySQL** (`alstarhub_db`) in staging and production, and SQLite's relaxed typing (lack of strict `DECIMAL(18,4)` enforcement and differing DDL locking semantics) previously introduced behavioral drift and SQLite dependency leaks.

## Decision
1. Production/staging persistence uses **`MySql.EntityFrameworkCore`** configured via `MaterialsConnection` or `DefaultConnection` (`Server=...`) with explicit **`DECIMAL(18,4)`** precision on all decimal properties (`ApplyModuleTableNamingConvention` + `OnModelCreating`).
2. Local/automated unit testing without a MySQL server falls back **only** to **EF Core InMemory** (`UseInMemoryDatabase`) backed by `DatabaseModeService` (`TEST` vs `LIVE` persistence snapshots in `App_Data/`).
3. **SQLite is strictly prohibited** (`UseSqlite`, `Microsoft.EntityFrameworkCore.Sqlite`, and `.db` file connection strings must never exist in packages, code, or configuration).

## Alternatives Considered
- **Local SQLite (`Data Source=...`):** Rejected due to explicit engineering standard, deployment parity drift from MySQL, and risk of reintroducing SQLite packages into `HUB.Modules.Materials`.
- **Requiring live MySQL for every unit test:** Rejected because CI/local unit tests must execute deterministically in seconds without external DB setup; live MySQL smoke checks handle schema verification.

## Consequences
- Schema initialization uses `RelationalDatabaseCreator.Exists()` / `CreateTables()` with idempotent fallback so existing MySQL tables are respected without destructive resets.
- Any automated schema/contract test suite asserts `db.Database.ProviderName` selects `MySql` when `Server=` is configured and `Microsoft.EntityFrameworkCore.InMemory` otherwise — never `Sqlite`.

# ADR-003: Module-Prefixed Snake-Case Table Naming (`materials_*`)

## Status
Accepted (Baseline — Active on `Redesign_v2_MVC`)

## Date
2026-12-04

## Context
Multiple AlstarHUB modules (`ITHelpdesk`, `Administration`, `Estimating`, `Fabrication`, `Materials`) share a single enterprise MySQL schema (`alstarhub_db`). Unprefixed EF Core table names (such as `AuditLogs`, `Items`, `Errors`, or `Users`) risk table-name collisions across modules and break cross-platform MySQL case-sensitivity conventions between Windows development and Linux database servers.

## Decision
Enforce `<modulename>_<tablename>` lowercase `snake_case` table naming globally in `HUB.Core.Extensions.ModelBuilderExtensions.ApplyModuleTableNamingConvention("materials")`:
- All `HUB.Modules.Materials` entities map cleanly to `materials_items`, `materials_expected_orders`, `materials_receiving_logs`, `materials_inspection_lines`, `materials_inspection_errors`, `materials_bills_of_lading`, `materials_bol_line_items`, `materials_kitting_logs`, and `materials_kitting_lines`.
- All decimal quantities and currency/metric columns specify `HasPrecision(18, 4)` inside `AppDbContext.OnModelCreating`.

## Alternatives Considered
- **Separate MySQL databases/schemas per module:** Rejected because cross-module reporting (`core_projects` joins and unified backups in AlstarHUB) runs cleaner inside one `alstarhub_db` catalog with strict prefix namespacing.
- **EF Core default PascalCase table names:** Rejected due to MySQL Linux `lower_case_table_names` friction and name collision risk with sibling modules.

## Consequences
- Every new `DbSet<T>` added to `AppDbContext` automatically receives the `materials_` prefix when `ApplyModuleTableNamingConvention("materials")` runs at the end of `OnModelCreating`.
- `SharedContractSmokeTests.AlstarHub_AppDbContext_EnforcesMaterialsSnakeCaseTableNamingConvention` fails immediately if any entity bypasses the lowercase `materials_` convention or omits `(18, 4)` decimal precision.

# ADR-004: Role-Based AlstarHUB Module Visibility & Intra-Module Custody Gates

## Status
Accepted (Baseline — Active on `Redesign_v2_MVC`)

## Date
2026-12-04

## Context
AlstarHUB serves distinct corporate groups — Developers/IT, HR & Payroll, Estimating & Accounts Payable, Shop Fabrication, Upstream SCM/PM/Drafting, QA Lead, Yard Admins, and Yard Floor personnel (Unloaders, Receivers, Kitters). Exposing all departmental modules or unguarded Materials custody transitions creates both UX clutter and operational/compliance risk (e.g., releasing un-audited pressurized materials or bypassing Yard Admin dispatch sign-off).

## Decision
Enforce two complementary authorization layers in `UserPersonaService` and `Program.cs`:
1. **Portal-Level Module Visibility (`CanAccessHubModule`):**
   - `DevAdmin` / `IT` see all AlstarHUB modules; Materials roles (`Admin`, `Unloader`, `Receiver`, `Kitter`, `SCM`, `PM`, `Drafting`, `QA`) see **Materials & Logistics** only; `HR` / `Payroll` see **Administration & Governance** only; `Estimating` / `AccountsPayable` see **Estimating & Proposals** only; `Fabrication` sees **Shop Fabrication** only.
   - Direct requests to `/ReportingDashboard` or operational Materials routes by non-Materials roles redirect to `/` (`403` for non-GET/HEAD requests).
2. **Intra-Module Materials Custody & Quality Gates:**
   - **Floor Ops (`CanPerformFloorOps`):** Shared across Unloader, Receiver, Kitter, and Admin within their assigned yard; denied to Upstream/QA/Non-Materials roles.
   - **Custody Exit Gate (`CanApproveDepartmentExit`):** Only `Admin` (within yard) or `DevAdmin` can finalize custody exits (Driver BOL dispatch, Assembly, Fab, Hydro, Subcontractor).
   - **Pressurized QA/MTR Gate (`CanApproveQaAudit`):** Only `QA Lead` or `DevAdmin` can release pressurized items (`Approved - Pending QA` -> VISTA).
   - **Dev-Only Guard (`PersonaForbidAuthenticationHandler`):** `IsDevAdmin` failure returns clean `HTTP 403 Forbidden` via the registered `AlstarPersona` auth scheme without throwing missing-scheme `500` errors.
3. **Production Least-Privilege Fallback:** In non-Development environments, the persona switcher is disabled and unauthenticated/yard-only claims resolve strictly to `shep-north-unloader` (or `<yard>-unloader`), never `dev-admin`.

## Alternatives Considered
- **UI-only hiding of module cards/buttons:** Rejected because direct URL navigation or raw POST requests could bypass hidden controls.
- **Single flat Admin/User boolean:** Rejected because Materials Admins cannot sign off pressurized QA MTRs, and QA Lead / Upstream SCM cannot execute yard floor picks.

## Consequences
- Every new hub module or Materials mutation endpoint must declare both its `CanAccessHubModule` category and specific operational gate (`CanPerformFloorOps`, `CanApproveDepartmentExit`, `CanApproveQaAudit`, or `IsDevAdmin`).
- Development-mode test personas (`hr-specialist`, `payroll-specialist`, `estimating-lead`, `accounts-payable`, `shop-fab`) allow live testing across all department roles while staying locked down in non-Development builds.

# ADR-005: Global AlstarHUB Directories (`hub_jobs`, `hub_users`), Promoted Data Studio & 6-Digit Job # Validation

## Status
Accepted (Baseline — Active on `Redesign_v2_MVC`)

## Date
2026-12-06

## Context
MaterialsAlstar originally embedded Active Job lists (`ActiveJobsCatalog`), persona/role records (`UserPersonaService`), and CSV/XML/Google Sheets ingestion (`DeveloperDatabaseController`) strictly inside the `HUB.Modules.Materials` RCL module. In addition, legacy CSV sheets (`Materials Master Log - Calgary - Expected Receiving.csv` and `ALSTAR JOB BOARD (ACTIVE) - JOB BOARD DATA.csv`) stored 7-character job+suffix tokens (e.g. `251078C`, `251078A`, `241079B`) directly inside `JobNumber`, carried Excel formula/duration errors (`#REF!`, `40:34:00`), included trailing blank Google Sheet `FALSE` checkbox rows, and permitted incomplete `ExpectedOrders` imports missing required fields (`JobNumber`, `PoNumber`, `VendorName`, `LoadType`).

## Decision
1. **Shared `HubDbContext` in `HUB.Core` (`hub_jobs`, `hub_users`):**
   - Added `HubJobRecord`, `HubUserRecord`, `HubDbContext` (calling `ApplyModuleTableNamingConvention("hub")` with `OnSaved`/`OnSavedAsync` hooks), and `IHubJobService` / `IHubUserService` in `HUB.Core` so future departmental modules (`Estimating`, `Fabrication`, `Administration`, `ITHelpdesk`) consume one enterprise directory without coupling to `AppDbContext` (`materials_*`).
   - Added `LiveDatabasePersistenceService` snapshot persistence (`HubJobs` & `HubUsers` in `App_Data/live_database.json`) alongside `MySql.EntityFrameworkCore` support (zero SQLite per ADR-002).
2. **Strictly 6-Digit `JobNumber` Decoupled from `OrderSuffix` / `RegionSuffix` (`JobNumberNormalizer`):**
   - Enforced `^\d{6}$` on `JobNumber` (e.g., `251078`, never `251078C`) across `HubJobRecord`, Materials entities (`OrderSuffix`), mock seeders, controllers, UI inputs, and CSV ingestion.
   - Modeled billing, shop/yard, and geographic province/country codes in dedicated fields (`OrderSuffix`, `RegionSuffix`, `ActiveSuffixes`, `ProvinceOrCountry`):
     - `C` = Calgary & Edmonton Shop/Yard orders (`Shep North`, `Shep South`, `Fulton`)
     - `L` = `Leduc` Yard orders
     - `A` = `Alberta` site orders
     - `B` = `BC` site orders
     - `S` = `Saskatchewan` site orders
     - `U` = `United States` site orders
     - `Z` = Alstar Internal / Capex
   - Normalized `PoNumber` by stripping embedded `251078C` or suffix prefixes while preserving `XFER`/`BOL-`/`PO-CF-*` tokens, and standardized `BuildJpKey(JobNumber, OrderSuffix, PoNumber)` (e.g. `251078C0435`, `251078L0088`).
3. **Enterprise Global Controllers & Promoted AlstarHUB Data Studio (`CanAccessHubModule` + RBAC):**
   - Added **Global Job Log** (`/HubJobs`, `/Jobs` — `HubJobsController`): readable by all authenticated HUB roles; editable by `DevAdmin`, `IT`, `Admin`, `PM`, `SCM`, and `Estimating`.
   - Added **Global User Log** (`/HubUsers`, `/Users` — `HubUsersController`): GET and POST restricted strictly to `HR`, `IT`, and `DevAdmin` (`CanManageHubUsers`).
   - Promoted **AlstarHUB Data Studio** (`[Route("DataStudio")]` with `/DeveloperDatabase` & `/Materials/DeveloperDatabase` aliases): restricted to `IT` and `DevAdmin` (`CanAccessDataStudio`), managing all 11 tables (`HubJobs`, `HubUsers`, + 9 Materials tables) and updating `_Layout.cshtml` so the AlstarHUB portal rail persists across `/HubHome`, `/HubJobs`, `/HubUsers`, and `/DataStudio`.
4. **Strict CSV / Google Sheets Validation & Cleaning (`SpreadsheetImportEngine` + `DatabaseSchemaCatalog`):**
   - Rejected/skipped rows missing required fields (e.g., `ExpectedOrders`: `JobNumber`, `PoNumber`, `VendorName`, `LoadType`, allowing blank `PoNumber` only for `Requested`/`Quoting` stages or `CS`/`IY` purchases, and rejecting `Structural` loads) with itemized `RejectedRows` reports and `AutoCleanedValuesCount`.
   - Ignored trailing Google Sheet blank `FALSE` checkbox rows, auto-detected Row-2 Job Board headers beneath Row-1 export banners, scrubbed `#REF!`/`40:34:00` corrupt strings, and merged Shop+Field rows sharing a 6-digit `CONTRACT NUMBER` into unified `HubJobRecord` entries.

## Alternatives Considered
- **Adding `HubJobs` and `HubUsers` directly to `AppDbContext`:** Rejected because `AppDbContext` owns `materials_*` operational tables (ADR-003), whereas `HubJobs` and `HubUsers` are enterprise-wide assets needed by non-Materials RCLs.
- **Auto-imputing missing `VendorName` / `PoNumber` / `LoadType` defaults during CSV upload:** Rejected because silent placeholders pollute procurement logs and hide upstream spreadsheet omissions.

## Consequences
- Every module and CSV ingestion pipeline relies on `JobNumberNormalizer` so `251078` + `OrderSuffix` (`C`/`L`/`A`/`B`/`S`/`U`/`Z`) stays consistent across yards, site builds, and `JpKey` joins.
- Adding future RCL modules (`Estimating`, `Fabrication`, `Administration`) simply injects `IHubJobService` and `IHubUserService` from `HUB.Core`.

