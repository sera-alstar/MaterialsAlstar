using HUB.Core.Data;
using HUB.Core.Interfaces;
using MaterialsAlstar.Data;
using MaterialsAlstar.Services;
using MaterialsAlstar.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MaterialsAlstar.Controllers;

public class HubHomeController : Controller
{
    private readonly IModuleRegistry _registry;
    private readonly IUserPersonaService _personaService;
    private readonly IDatabaseModeService _modeService;
    private readonly AppDbContext _context;
    private readonly HubDbContext? _hubContext;

    public HubHomeController(
        IModuleRegistry registry,
        IUserPersonaService personaService,
        IDatabaseModeService modeService,
        AppDbContext context,
        HubDbContext? hubContext = null)
    {
        _registry = registry;
        _personaService = personaService;
        _modeService = modeService;
        _context = context;
        _hubContext = hubContext;
    }

    [HttpGet("/")]
    [HttpGet("/Hub")]
    [HttpGet("/HubHome")]
    [HttpGet("/HubHome/Index")]
    public async Task<IActionResult> Index()
    {
        var persona = _personaService.CurrentPersona;
        var timeclock = BuildTimeclockStatus(persona);

        var scopedOrders = (await _context.ExpectedOrders.AsNoTracking().ToListAsync())
            .Where(o => !o.IsStructural &&
                        _personaService.CanAccessYard(o.DestinationYard) &&
                        _personaService.MatchesClientJobScope(o.ClientName, o.JobNumber))
            .ToList();

        var scopedRecs = (await _context.ReceivingLogs.AsNoTracking().ToListAsync())
            .Where(r => _personaService.CanAccessYard(r.YardName) &&
                        _personaService.MatchesClientJobScope(r.ClientName, r.JobNumber))
            .ToList();

        var scopedErrors = (await _context.InspectionErrors.AsNoTracking().ToListAsync())
            .Where(e => _personaService.CanAccessError(e.YardName, e.OriginYard) &&
                        _personaService.MatchesClientJobScope(null, ExtractErrorJob(e)))
            .ToList();

        var scopedBols = (await _context.BillsOfLading.AsNoTracking().ToListAsync())
            .Where(b => (_personaService.CanAccessYard(b.OriginYard) ||
                         (b.IsInterYardTransfer && _personaService.CanAccessYard(b.DestinationYard))) &&
                        _personaService.MatchesClientJobScope(null, b.JobNumber))
            .ToList();

        int activeOrdersCount = scopedOrders.Count(o =>
            !string.Equals(o.OrderStage, "Cancelled", StringComparison.OrdinalIgnoreCase) &&
            !o.HasLandedInYard);

        int recQueueCount = scopedRecs.Count(r =>
            !string.Equals(r.Status, "Approved", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(r.Status, "Approved - Pending QA", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(r.Status, "Approved for VISTA", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(r.Status, "Complete", StringComparison.OrdinalIgnoreCase));

        int pendingAuditCount = scopedRecs.Count(r =>
            string.Equals(r.AuditStatus, "Pending Audit", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(r.AuditStatus, "QA Hold", StringComparison.OrdinalIgnoreCase));

        int openErrorsCount = scopedErrors.Count(e => !e.IsResolved);

        int readyBolsCount = scopedBols.Count(b =>
            !string.Equals(b.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase));

        var vm = new HubPortalViewModel
        {
            CurrentPersona = persona,
            TimeclockStatus = timeclock,
            IsLiveDatabase = _modeService.IsLiveMode,
            ActiveDatabaseLabel = _modeService.IsLiveMode ? "LIVE DB" : "TEST DB",
            HrisNotices = new List<HrisNoticeVm>
            {
                new()
                {
                    Category = "Safety & HSE",
                    BadgeClass = "bg-warning text-dark",
                    Title = "Morning Yard Toolbox Talk & Overhead Crane Exclusion Zone Check",
                    Summary = "All yard receivers and kitters must confirm forklift spotter coverage prior to offloading incoming pipe trucks.",
                    PostedAgo = "Today • 7:00 AM"
                },
                new()
                {
                    Category = "QA / ABSA",
                    BadgeClass = "bg-info-subtle text-info-emphasis border border-info-subtle",
                    Title = "Pressurized Fittings & Valves MTR Sign-Off Rule",
                    Summary = "Pressurized materials route automatically to QA Lead approval in Audit Log before kitting unless overridden for client-approved site dispatch.",
                    PostedAgo = "Yesterday"
                },
                new()
                {
                    Category = "AlstarHUB Timeclock",
                    BadgeClass = "bg-success-subtle text-success-emphasis border border-success-subtle",
                    Title = "Gatehouse & Shop Terminal #101/#102 Synchronized",
                    Summary = "Active SSO & timeclock telemetry synced cleanly across Calgary (Shep North/South), Edmonton (Fulton), and Leduc yards.",
                    PostedAgo = "Live Sync"
                }
            }
        };

        // 1. Dynamically discover loaded IHUBModule assemblies from IModuleRegistry
        foreach (var module in _registry.Modules)
        {
            if (!_registry.IsModuleEnabled(module.ModuleId)) continue;
            if (!persona.CanAccessHubModule(module.ModuleId)) continue;
            if (!string.IsNullOrWhiteSpace(module.RequiredRole) &&
                string.Equals(module.RequiredRole, "DevAdmin", StringComparison.OrdinalIgnoreCase) &&
                !persona.IsDevAdmin)
            {
                continue;
            }

            var menuItems = module.GetMenuItems()
                .Where(m => string.IsNullOrWhiteSpace(m.RequiredRole) ||
                            !string.Equals(m.RequiredRole, "DevAdmin", StringComparison.OrdinalIgnoreCase) ||
                            persona.IsDevAdmin)
                .ToList();

            var firstEntry = menuItems.FirstOrDefault();

            vm.ModuleCards.Add(new HubModuleCardVm
            {
                ModuleId = module.ModuleId,
                DisplayName = module.DisplayName,
                IconClass = module.IconClass,
                Description = "End-to-end Ordering Dashboard, Expected Receiving, Dock Inspection, QA/MTR Audit Log, OS&D Error Tracking, Inventory Ledger, Kitting & Shipping BOL Dispatch.",
                AccentColor = "#f59e0b",
                IsInstalledAndActive = true,
                StatusBadge = "ACTIVE RCL MODULE",
                EntryController = firstEntry?.Controller ?? "ReportingDashboard",
                EntryAction = firstEntry?.Action ?? "Index",
                PrimaryMetricText = $"{activeOrdersCount} Expected • {recQueueCount} Inspection Queue • {readyBolsCount} Ready BOLs",
                AllowedRolesSummary = "Materials Admin, Unloader, Receiver, Kitter, SCM/PM/Drafting, QA & Dev",
                TopLinks = menuItems
            });
        }

        // 2. Ecosystem preview cards matching AlstarHUB_Module_Developer_Guide.md, filtered to authorized role
        var previewModules = new[]
        {
            new HubModuleCardVm
            {
                ModuleId = "ithelpdesk",
                DisplayName = "Information Technology",
                IconClass = "bi-headset",
                Description = "ITSM support tickets, hardware & software asset directory, self-service KB, and scheduled outage tracking.",
                AccentColor = "#0ea5e9",
                IsInstalledAndActive = false,
                StatusBadge = "AlstarHUB Host Module",
                PrimaryMetricText = "HUB.Modules.ITHelpdesk • ithelpdesk_*",
                AllowedRolesSummary = "Dev & IT"
            },
            new HubModuleCardVm
            {
                ModuleId = "administration",
                DisplayName = "Administration & Governance",
                IconClass = "bi-shield-lock-fill",
                Description = "Google SSO (@alstargroup.ca), role-based access governance, dynamic module enable/disable states, SMTP, HR & Payroll notices.",
                AccentColor = "#8b5cf6",
                IsInstalledAndActive = false,
                StatusBadge = "AlstarHUB Host Module",
                PrimaryMetricText = "HUB.Modules.Administration • admin_*",
                AllowedRolesSummary = "HR, Payroll & Dev"
            },
            new HubModuleCardVm
            {
                ModuleId = "estimating",
                DisplayName = "Estimating & Proposals",
                IconClass = "bi-calculator-fill",
                Description = "Client RFQs, material takeoffs, bid quotes, vendor Accounts Payable invoicing, and shared core_projects handoffs.",
                AccentColor = "#10b981",
                IsInstalledAndActive = false,
                StatusBadge = "AlstarHUB Host Module",
                PrimaryMetricText = "HUB.Modules.Estimating • estimating_*",
                AllowedRolesSummary = "Estimating, Accounts Payable & Dev"
            },
            new HubModuleCardVm
            {
                ModuleId = "fabrication",
                DisplayName = "Shop Fabrication",
                IconClass = "bi-tools",
                Description = "Spool tracking, bay work orders, weld inches, and shop-floor completion handoffs to Shipping.",
                AccentColor = "#3b82f6",
                IsInstalledAndActive = false,
                StatusBadge = "AlstarHUB Host Module",
                PrimaryMetricText = "HUB.Modules.Fabrication • fabrication_*",
                AllowedRolesSummary = "Shop Fabrication & Dev"
            }
        };
        vm.ModuleCards.AddRange(previewModules.Where(m => persona.CanAccessHubModule(m.ModuleId)));

        if (_hubContext != null)
        {
            vm.ActiveHubJobsCount = await _hubContext.HubJobs.CountAsync();
            vm.ActiveHubUsersCount = await _hubContext.HubUsers.CountAsync(u => u.IsActive);
        }

        vm.GlobalDirectoryCards.AddRange(new[]
        {
            new HubModuleCardVm
            {
                ModuleId = "hub_jobs",
                DisplayName = "Global Job Log",
                IconClass = "bi-briefcase-fill",
                Description = "Enterprise Active Job master directory enforcing strictly 6-digit Job #s (e.g. 251078) decoupled from billing & province suffixes (C, L, A, B, S, U, Z).",
                AccentColor = "#0284c7",
                IsInstalledAndActive = true,
                StatusBadge = "Enterprise Master",
                EntryController = "HubJobs",
                EntryAction = "Index",
                PrimaryMetricText = $"{vm.ActiveHubJobsCount} Global Jobs • hub_jobs",
                AllowedRolesSummary = "Readable by All HUB Roles • Editable by PM, SCM, Admin, Estimating, IT & Dev"
            },
            new HubModuleCardVm
            {
                ModuleId = "hub_users",
                DisplayName = "Global User Log",
                IconClass = "bi-people-fill",
                Description = "Enterprise employee, role category, module launcher, yard scope, SCM write permission, and custody/QA approval gate governance.",
                AccentColor = "#8b5cf6",
                IsInstalledAndActive = persona.CanManageHubUsers,
                StatusBadge = persona.CanManageHubUsers ? "HR / IT / Dev Access" : "Restricted to HR, IT & Dev Admin",
                EntryController = "HubUsers",
                EntryAction = "Index",
                PrimaryMetricText = $"{vm.ActiveHubUsersCount} Active Employees • hub_users",
                AllowedRolesSummary = "Restricted strictly to HR, IT & Dev Admin"
            },
            new HubModuleCardVm
            {
                ModuleId = "hub_data_studio",
                DisplayName = "AlstarHUB Data Studio",
                IconClass = "bi-database-fill-gear",
                Description = "Enterprise Live / Test DB toggle, smart CSV/XML uploader with required-field rejection & auto-cleaning, and live Google Sheets sync across all 11 global & module tables.",
                AccentColor = "#10b981",
                IsInstalledAndActive = persona.CanAccessDataStudio,
                StatusBadge = persona.CanAccessDataStudio ? "Live & Test DB Governance" : "Restricted to IT & Dev Admin",
                EntryController = "DeveloperDatabase",
                EntryAction = "Index",
                PrimaryMetricText = $"{(_modeService.IsLiveMode ? "LIVE DB" : "TEST DB")} Active • /DataStudio",
                AllowedRolesSummary = "Restricted strictly to IT & Dev Admin"
            }
        });

        // 3. Dynamically populate live KPI widgets from enabled & role-authorized IHUBModules
        var widgets = _registry.Modules
            .Where(m => _registry.IsModuleEnabled(m.ModuleId) && persona.CanAccessHubModule(m.ModuleId))
            .SelectMany(m => m.GetDashboardWidgets()
                .Where(w => w.EnabledByDefault &&
                            (string.IsNullOrWhiteSpace(w.RequiredRole) ||
                             !string.Equals(w.RequiredRole, "DevAdmin", StringComparison.OrdinalIgnoreCase) ||
                             persona.IsDevAdmin))
                .Select(w => new { Module = m, Widget = w }))
            .OrderBy(x => x.Widget.DefaultOrder)
            .ToList();

        foreach (var entry in widgets)
        {
            var (metricVal, metricSub, accent) = entry.Widget.WidgetId switch
            {
                "materials_reporting_overview" => (
                    $"{activeOrdersCount + recQueueCount + openErrorsCount}",
                    $"{(_modeService.IsLiveMode ? "Live DB" : "Test Mock DB")} active operational items",
                    "#f59e0b"),
                "materials_expected_arrivals" => (
                    activeOrdersCount.ToString(),
                    "Open vendor POs & inter-yard transfers",
                    "#0284c7"),
                "materials_receiving_queue" => (
                    recQueueCount.ToString(),
                    "Landed shipments at dock inspection",
                    "#059669"),
                "materials_audit_gate" => (
                    pendingAuditCount.ToString(),
                    "Pending QA / Admin MTR audit release",
                    "#7c3aed"),
                "materials_open_errors" => (
                    openErrorsCount.ToString(),
                    "Active OS&D / quarantine exceptions",
                    "#dc2626"),
                "materials_kitting_dispatch" => (
                    readyBolsCount.ToString(),
                    "Pick lists & BOLs pending driver dispatch",
                    "#10b981"),
                _ => ("Live", entry.Module.DisplayName, "#64748b")
            };

            vm.Widgets.Add(new HubWidgetCardVm
            {
                Definition = entry.Widget,
                ModuleDisplayName = entry.Module.DisplayName,
                MetricValue = metricVal,
                MetricSubtext = metricSub,
                AccentColor = accent
            });
        }

        return View(vm);
    }

    [HttpGet("/api/timeclock-status")]
    public IActionResult TimeclockStatus()
        => Json(BuildTimeclockStatus(_personaService.CurrentPersona));

    private static TimeclockUserStatus BuildTimeclockStatus(UserPersona persona)
    {
        var emailHandle = persona.DisplayName.ToLowerInvariant().Replace(' ', '.');
        return new TimeclockUserStatus
        {
            UserEmail = $"{emailHandle}@alstargroup.ca",
            FullName = persona.DisplayName,
            Status = "Clocked In",
            ClockInTime = DateTime.Today.AddHours(7),
            ClockId = string.IsNullOrWhiteSpace(persona.AssignedYard) ? "TERM-101" : "TERM-102",
            ClockLocation = string.IsNullOrWhiteSpace(persona.AssignedYard)
                ? "Corporate HQ — Portal Session"
                : $"{persona.AssignedYard} Yard — Gate Terminal #102",
            LastSyncTime = DateTime.Now
        };
    }

    private static string ExtractErrorJob(Models.InspectionError err)
    {
        if (!string.IsNullOrWhiteSpace(err.JobNumber)) return err.JobNumber;
        if (!string.IsNullOrWhiteSpace(err.JpKey) && err.JpKey.Length >= 7) return err.JpKey.Substring(0, 7);
        return err.JpKey;
    }
}
