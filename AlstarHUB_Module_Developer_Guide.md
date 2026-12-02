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
$$\text{\`<modulename>_<tablename>\`}$$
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