# MaterialsAlstar [02] — MVC Controllers, Services & Workflows

- **Repository:** https://github.com/sera-alstar/MaterialsAlstar/blob/Redesign_v2_MVC
- **Active Branch:** `Redesign_v2_MVC`

## 1. End-to-End Materials & Logistics Lifecycle

| Stage | MVC Controller | Primary Responsibility | Key Gate / Key |
| :--- | :--- | :--- | :--- |
| Portal Home | `HubHomeController` | Role-scoped AlstarHUB Employee Dashboard, HRIS Feed, KPI widgets | `CanAccessHubModule` |
| 1. Analytics | `ReportingDashboardController` | Default Materials landing page, KPI charts, 4-yard workload | `CanAccessYard`, `MatchesClientJobScope` |
| 2. Procurement | `OrderingDashboardController` | RFQs, quotes, vendor PO staging, duplicate PO protection | `CanManageScmOrders` |
| 3. Receiving | `OrderingLogController` | Expected vendor/transfer arrivals (3-day business window) | `JpKey` (Job + PO), `CanPerformFloorOps` |
| 4. Inspection | `ReceivingLogController` | Physical inspection modal, draft auto-save, discrepancy flagging, Admin post | `INS-yyyy-####`, `CanApproveDepartmentExit` |
| 5. QA / Audit | `AuditLogController` | Pressurized vs non-pressurized routing, MTR PDF audit, VISTA release | `CanApproveQaAudit`, `CanApproveMaterialsAdminAudit` |
| 6. OS&D / Error | `ErrorLogController` | Shortages, overages, damages, quarantine, Ball-in-Court resolution | `ERR-yyyy-####`, `CanAccessError` |
| 7. Inventory | `InventoryLogController` | Ledger + stock rollups, surplus/quarantine, Pick List builder | `MaterialItem`, `CanOverridePressure` |
| 8. Kitting | `KittingLogController` | Container staging, live ledger `Staged` sync, admin revision polling | `CanApproveDepartmentExit` |
| 9. Shipping | `ShippingController` | BOL CRUD (`AOyy.BOL###`), pick-list edits, driver signature dispatch | `CanEditActivePickList`, `CanApproveDepartmentExit` |
| Dev Tools | `MaterialsController`, `DeveloperDatabaseController` | Pipeline Breakdown reference & Dev-only Live/Test DB Studio + Sheets Sync | `IsDevAdmin` (`403` via `AlstarPersona`) |

## 2. User Personas & Role-Based Module Visibility (`UserPersonaService.cs`)

| Persona Group | `RoleCategory` Values | Visible AlstarHUB Modules | Materials Yard Permissions |
| :--- | :--- | :--- | :--- |
| Dev & IT Admin | `DevAdmin`, `IT` | All 5 Modules (`materials`, `ithelpdesk`, `administration`, `estimating`, `fabrication`) | Global + Dev Admin + Custody Exit + QA Audit |
| Yard Admin (4 Yards) | `Admin` | `materials` only | Yard Floor Ops + `CanApproveDepartmentExit` + Non-Pressurized Audit |
| Yard Floor Team (4 Yards) | `Unloader`, `Receiver`, `Kitter` | `materials` only | Assigned-Yard Floor Ops (no custody exit / no QA override) |
| Upstream Ordering | `SCM`, `PM`, `Drafting` | `materials` only | Global read; `SCM` can manage procurement scheduling |
| Quality Assurance | `QA` | `materials` only | Global read; `CanApproveQaAudit` (Pressurized MTR / VISTA) |
| HR & Payroll | `HR`, `Payroll` | `administration` only (0 Materials widgets) | No Materials floor/route access (redirects to `/`) |
| Estimating & AP | `Estimating`, `AccountsPayable` | `estimating` only (0 Materials widgets) | No Materials floor/route access (redirects to `/`) |
| Shop Fabrication | `Fabrication` | `fabrication` only (0 Materials widgets) | No Materials floor/route access (redirects to `/`) |

## 3. Controller & Endpoint Surface Summary

### `Controllers/HubHomeController.cs`
- Type: `public class HubHomeController : Controller`
  - `[HttpGet("/")]` -> `public async Task<IActionResult> Index()`
  - `[HttpGet("/Hub")]` -> `public async Task<IActionResult> Index()`
  - `[HttpGet("/HubHome")]` -> `public async Task<IActionResult> Index()`
  - `[HttpGet("/HubHome/Index")]` -> `public async Task<IActionResult> Index()`
  - `[HttpGet("/api/timeclock-status")]` -> `public IActionResult TimeclockStatus()`

### `HUB.Modules.Materials/Controllers/AuditLogController.cs`
- Type: `public class AuditLogController : Controller`
  - `[HttpGet("")]` -> `public async Task<IActionResult> Index(`
  - `[HttpGet("Index")]` -> `public async Task<IActionResult> Index(`
  - `[HttpPost("ApproveSubmission")]` -> `public async Task<IActionResult> ApproveSubmission(`
  - `[HttpPost("RaiseQaError")]` -> `public async Task<IActionResult> RaiseQaError(`
  - `[HttpPost("ExportToVista")]` -> `public async Task<IActionResult> ExportToVista(`
  - `[HttpPost("UploadAuditPdf")]` -> `public async Task<IActionResult> UploadAuditPdf(`

### `HUB.Modules.Materials/Controllers/DeveloperDatabaseController.cs`
- Type: `public class DeveloperDatabaseController : Controller`
  - `[HttpGet("")]` -> `public async Task<IActionResult> Index(`
  - `[HttpGet("Index")]` -> `public async Task<IActionResult> Index(`
  - `[HttpPost("SwitchMode")]` -> `public IActionResult SwitchMode(string mode, string ActiveTableKey = "ExpectedOrders")`
  - `[HttpPost("ClearLiveDatabase")]` -> `public async Task<IActionResult> ClearLiveDatabase(string? tableKey = null, string ActiveTableKey = "ExpectedOrders")`
  - `[HttpPost("ResetTestDatabase")]` -> `public async Task<IActionResult> ResetTestDatabase(string ActiveTableKey = "ExpectedOrders")`
  - `[HttpPost("DeleteRow")]` -> `public async Task<IActionResult> DeleteRow(string tableKey, int id)`
  - `[HttpPost("UpdateCell")]` -> `public async Task<IActionResult> UpdateCell([FromBody] UpdateCellRequest? req)`
  - `[HttpPost("CreateCustomField")]` -> `public IActionResult CreateCustomField([FromBody] CreateCustomFieldRequest? req)`
  - `[HttpPost("SaveGoogleOAuthClient")]` -> `public IActionResult SaveGoogleOAuthClient([FromBody] SaveOAuthClientRequest? req)`
  - `[HttpPost("UploadGoogleOAuthJson")]` -> `public async Task<IActionResult> UploadGoogleOAuthJson(IFormFile? clientJsonFile, string ActiveTableKey = "ExpectedOrders")`
  - `[HttpGet("StartGoogleOAuth")]` -> `public IActionResult StartGoogleOAuth(string ActiveTableKey = "ExpectedOrders")`
  - `[HttpGet("GoogleOAuthCallback")]` -> `public async Task<IActionResult> GoogleOAuthCallback(string? code, string? state, string? error, string ActiveTableKey = "ExpectedOrders")`
  - `[HttpPost("DisconnectGoogleAccount")]` -> `public async Task<IActionResult> DisconnectGoogleAccount(string ActiveTableKey = "ExpectedOrders")`
  - `[HttpPost("FetchGoogleSheetTabs")]` -> `public async Task<IActionResult> FetchGoogleSheetTabs([FromBody] FetchTabsRequest? req)`
  - `[HttpPost("LoadGoogleSheetPreview")]` -> `public async Task<IActionResult> LoadGoogleSheetPreview([FromBody] LoadSheetTabRequest? req)`
  - `[HttpPost("SaveGoogleSheetIntegration")]` -> `public async Task<IActionResult> SaveGoogleSheetIntegration([FromBody] SaveGoogleSheetIntegrationRequest? req)`
  - `[HttpPost("SyncGoogleSheetNow")]` -> `public async Task<IActionResult> SyncGoogleSheetNow([FromBody] ProfileActionRequest? req)`
  - `[HttpPost("ToggleGoogleSheetPause")]` -> `public IActionResult ToggleGoogleSheetPause([FromBody] ProfileActionRequest? req)`
  - `[HttpPost("DeleteGoogleSheetIntegration")]` -> `public IActionResult DeleteGoogleSheetIntegration([FromBody] ProfileActionRequest? req)`
  - `[HttpPost("UploadPreview")]` -> `public IActionResult UploadPreview(IFormFile? file)`
  - `[HttpPost("UploadFile")]` -> `public IActionResult UploadPreview(IFormFile? file)`
  - `[HttpPost("ScanHeaders")]` -> `public IActionResult ScanHeaders([FromBody] ScanHeadersRequest? req)`
  - `[HttpPost("CheckDuplicates")]` -> `public async Task<IActionResult> CheckDuplicates([FromBody] ImportApiRequest? req)`
  - `[HttpPost("ExecuteImport")]` -> `public async Task<IActionResult> ExecuteImport([FromBody] ImportApiRequest? req)`
- Type: `public sealed class UpdateCellRequest`
- Type: `public sealed class ScanHeadersRequest`
- Type: `public sealed class ImportApiRequest`
- Type: `public sealed class CreateCustomFieldRequest`
- Type: `public sealed class SaveOAuthClientRequest`
- Type: `public sealed class FetchTabsRequest`
- Type: `public sealed class LoadSheetTabRequest`
- Type: `public sealed class ProfileActionRequest`

### `HUB.Modules.Materials/Controllers/ErrorLogController.cs`
- Type: `public class ErrorLogController : Controller`
  - `[HttpGet("")]` -> `public async Task<IActionResult> Index(`
  - `[HttpGet("Index")]` -> `public async Task<IActionResult> Index(`
  - `[HttpPost("RouteError")]` -> `public async Task<IActionResult> RouteError(`
  - `[HttpPost("ResolveError")]` -> `public async Task<IActionResult> ResolveError(`
  - `[HttpPost("ReopenError")]` -> `public async Task<IActionResult> ReopenError(`
  - `[HttpPost("UpdateScmStatus")]` -> `public async Task<IActionResult> UpdateScmStatus(`
  - `[HttpPost("CreateManualError")]` -> `public async Task<IActionResult> CreateManualError(`

### `HUB.Modules.Materials/Controllers/InventoryLogController.cs`
- Type: `public class InventoryLogController : Controller`
  - `[HttpGet("")]` -> `public async Task<IActionResult> Index(`
  - `[HttpGet("Index")]` -> `public async Task<IActionResult> Index(`
  - `[HttpPost("LogKitting")]` -> `public async Task<IActionResult> LogKitting(`
  - `[HttpPost("CreateBolFromSelection")]` -> `public async Task<IActionResult> CreateBolFromSelection(`
  - `[HttpPost("TogglePressureOverride")]` -> `public async Task<IActionResult> TogglePressureOverride(`

### `HUB.Modules.Materials/Controllers/KittingLogController.cs`
- Type: `public class KittingLogController : Controller`
  - `[HttpGet("")]` -> `public async Task<IActionResult> Index(`
  - `[HttpGet("Index")]` -> `public async Task<IActionResult> Index(`
  - `[HttpGet("Workbench")]` -> `public async Task<IActionResult> Workbench(int id)`
  - `[HttpGet("CheckRevision")]` -> `public async Task<IActionResult> CheckRevision(int id, int rev)`
  - `[HttpPost("StartKitting")]` -> `public async Task<IActionResult> StartKitting(`
  - `[HttpPost("SavePickProgress")]` -> `public async Task<IActionResult> SavePickProgress(`
  - `[HttpPost("SubmitStaged")]` -> `public async Task<IActionResult> SubmitStaged(`
  - `[HttpPost("ApproveExit")]` -> `public async Task<IActionResult> ApproveExit(`
  - `[HttpPost("ReturnToKitter")]` -> `public async Task<IActionResult> ReturnToKitter(`

### `HUB.Modules.Materials/Controllers/MaterialsController.cs`
- Type: `public class MaterialsController : Controller`
  - `[HttpGet("/PipelineBreakdown")]` -> `public async Task<IActionResult> Index()`
  - `[HttpGet("/Materials")]` -> `public async Task<IActionResult> Index()`
  - `[HttpGet("/Materials/Index")]` -> `public async Task<IActionResult> Index()`
  - `[HttpGet("/Materials/PipelineBreakdown")]` -> `public async Task<IActionResult> Index()`
  - `[HttpGet("/Privacy")]` -> `public IActionResult Privacy() => View();`
  - `[HttpGet("/Materials/Privacy")]` -> `public IActionResult Privacy() => View();`
  - `[HttpGet("/Error")]` -> `public IActionResult Error()`
  - `[HttpGet("/Materials/Error")]` -> `public IActionResult Error()`

### `HUB.Modules.Materials/Controllers/OrderingDashboardController.cs`
- Type: `public class OrderingDashboardController : Controller`
  - `[HttpGet("")]` -> `public async Task<IActionResult> Index(`
  - `[HttpGet("Index")]` -> `public async Task<IActionResult> Index(`
  - `[HttpGet("OrderDetails")]` -> `public async Task<IActionResult> OrderDetails(int id)`
  - `[HttpPost("CreateOrder")]` -> `public async Task<IActionResult> CreateOrder(`
  - `[HttpPost("UpdateOrder")]` -> `public async Task<IActionResult> UpdateOrder(`
  - `[HttpPost("CancelOrder")]` -> `public async Task<IActionResult> CancelOrder(`

### `HUB.Modules.Materials/Controllers/OrderingLogController.cs`
- Type: `public class OrderingLogController : Controller`
  - `[HttpGet("")]` -> `public async Task<IActionResult> Index(`
  - `[HttpGet("Index")]` -> `public async Task<IActionResult> Index(`
  - `[HttpPost("AcceptShipment")]` -> `public async Task<IActionResult> AcceptShipment(`
  - `[HttpPost("CreateNewShipment")]` -> `public async Task<IActionResult> CreateNewShipment(`

### `HUB.Modules.Materials/Controllers/ReceivingLogController.cs`
- Type: `public class ReceivingLogController : Controller`
  - `[HttpGet("")]` -> `public async Task<IActionResult> Index(`
  - `[HttpGet("Index")]` -> `public async Task<IActionResult> Index(`
  - `[HttpPost("ApproveQaMtr")]` -> `public async Task<IActionResult> ApproveQaMtr(`
  - `[HttpPost("ApproveShipment")]` -> `public async Task<IActionResult> ApproveShipment(`
  - `[HttpPost("StartInspection")]` -> `public async Task<IActionResult> StartInspection(`
  - `[HttpPost("UpdateStaging")]` -> `public async Task<IActionResult> UpdateStaging(`
  - `[HttpGet("InspectionData")]` -> `public async Task<IActionResult> InspectionData(int entryId, string? receiverName)`
  - `[HttpPost("SaveInspectionDraft")]` -> `public async Task<IActionResult> SaveInspectionDraft([FromBody] ReceivingLogViewModel.InspectionDraftRequest request)`
  - `[HttpPost("SubmitInspection")]` -> `public async Task<IActionResult> SubmitInspection([FromBody] ReceivingLogViewModel.InspectionSubmitRequest request, string? YardFilter = null)`
  - `[HttpPost("ApproveInspection")]` -> `public async Task<IActionResult> ApproveInspection(`
  - `[HttpPost("ReturnInspection")]` -> `public async Task<IActionResult> ReturnInspection(`

### `HUB.Modules.Materials/Controllers/ReportingDashboardController.cs`
- Type: `public class ReportingDashboardController : Controller`
  - `[HttpGet("")]` -> `public async Task<IActionResult> Index(string YardFilter = "all")`
  - `[HttpGet("Index")]` -> `public async Task<IActionResult> Index(string YardFilter = "all")`

### `HUB.Modules.Materials/Controllers/ShippingController.cs`
- Type: `public class ShippingController : Controller`
  - `[HttpGet("")]` -> `public async Task<IActionResult> Index(`
  - `[HttpGet("Index")]` -> `public async Task<IActionResult> Index(`
  - `[HttpPost("CreateBol")]` -> `public async Task<IActionResult> CreateBol(`
  - `[HttpPost("EditBol")]` -> `public async Task<IActionResult> EditBol(`
  - `[HttpPost("SignAndDispatch")]` -> `public async Task<IActionResult> SignAndDispatch(`
  - `[HttpPost("DeductInventory")]` -> `public async Task<IActionResult> DeductInventory(`
  - `[HttpGet("AvailableStock")]` -> `public async Task<IActionResult> AvailableStock(string? search, string? yard = null, string? jobNumber = null)`
  - `[HttpGet("AssemblyItems")]` -> `public async Task<IActionResult> AssemblyItems(string? priority, string? kittingOrder, string? search)`
  - `[HttpPost("SaveLineItems")]` -> `public async Task<IActionResult> SaveLineItems(int id, string lineItemsJson)`
  - `[HttpPost("CreatePickList")]` -> `public async Task<IActionResult> CreatePickList(`
  - `[HttpGet("PickListDetails")]` -> `public async Task<IActionResult> PickListDetails(int bolId)`
  - `[HttpPost("EditPickList")]` -> `public async Task<IActionResult> EditPickList(`

## 4. Module Services & Helpers Inventory

### `HUB.Modules.Materials/Services/ActiveJobsCatalog.cs`

### `HUB.Modules.Materials/Services/CustomFieldHelper.cs`

### `HUB.Modules.Materials/Services/DatabaseModeService.cs`
- Type: `public enum DatabaseMode`
- Type: `public interface IDatabaseModeService`
- Type: `public sealed class DatabaseModeService : IDatabaseModeService`

### `HUB.Modules.Materials/Services/DatabaseSchemaCatalog.cs`
- Type: `public sealed class DatabaseSchemaCatalog`

### `HUB.Modules.Materials/Services/ErrorLogMockDataSeeder.cs`

### `HUB.Modules.Materials/Services/ErrorLogService.cs`
- Type: `public class RoutingHistoryEntry`
- Type: `public interface IErrorLogService`
- Type: `public class ErrorLogService : IErrorLogService`

### `HUB.Modules.Materials/Services/GoogleSheetsIntegrationService.cs`
- Type: `public sealed class GoogleOAuthStatusView`
- Type: `public sealed class GoogleSheetTabInfo`
- Type: `public sealed class GoogleSpreadsheetMetadata`
- Type: `public sealed class HeaderFingerprintSnapshot`
- Type: `public sealed class GoogleSheetSyncLogEntry`
- Type: `public sealed class GoogleSheetSyncProfile`
- Type: `public sealed class SaveGoogleSheetIntegrationRequest`
- Type: `public sealed class GoogleSheetSyncRunOutcome`
- Type: `public interface IGoogleSheetsApiAdapter`
- Type: `public sealed class GoogleOAuthException : Exception`
- Type: `public sealed class GoogleOAuthManager`
- Type: `public sealed class GoogleSheetsHttpApiAdapter : IGoogleSheetsApiAdapter`
- Type: `public sealed class GoogleSheetsSyncService`
- Type: `public sealed class GoogleSheetsSyncHostedService : BackgroundService`

### `HUB.Modules.Materials/Services/HubDirectoryService.cs`
- Type: `public sealed class HubDirectoryService : IHubJobService, IHubUserService`

### `HUB.Modules.Materials/Services/InventoryImportService.cs`
- Type: `public class InventoryImportService`

### `HUB.Modules.Materials/Services/InventoryMockDataSeeder.cs`

### `HUB.Modules.Materials/Services/KittingMockDataSeeder.cs`

### `HUB.Modules.Materials/Services/KittingSyncService.cs`
- Type: `public class PickListLineInput`
- Type: `public class PickListCreateRequest`
- Type: `public class KittingPickLineUpdate`
- Type: `public class CustodyPaperTrailEvent`
- Type: `public class KittingSyncService`

### `HUB.Modules.Materials/Services/LiveDatabasePersistenceService.cs`
- Type: `public sealed class LiveDatabasePersistenceService`
- Type: `public sealed class LiveDatabaseSnapshot`

### `HUB.Modules.Materials/Services/LoadTypeTagHelper.cs`

### `HUB.Modules.Materials/Services/OrderingMockDataSeeder.cs`

### `HUB.Modules.Materials/Services/PressureClassificationService.cs`

### `HUB.Modules.Materials/Services/ReceivingMockDataSeeder.cs`
- Type: `public record MockReceivingBundle(ReceivingLogEntry Entry, List<InspectionLineItem> Lines);`

### `HUB.Modules.Materials/Services/ShipmentImportService.cs`
- Type: `public class ShipmentImportService`

### `HUB.Modules.Materials/Services/ShippingMockDataSeeder.cs`

### `HUB.Modules.Materials/Services/ShippingService.cs`
- Type: `public class ShippingService`
- Type: `public class AvailableStockItem`
- Type: `public class AssemblySpoolItem`

### `HUB.Modules.Materials/Services/SpreadsheetImportEngine.cs`
- Type: `public sealed class SpreadsheetUploadSession`
- Type: `public sealed class SpreadsheetPreviewWindow`
- Type: `public sealed class ScannedHeaderColumn`
- Type: `public sealed class TargetFieldBindingDto`
- Type: `public sealed class ColumnMappingDto`
- Type: `public sealed class ImportExecutionRequest`
- Type: `public sealed class DuplicateCandidateDto`
- Type: `public sealed class RejectedImportRowDto`
- Type: `public sealed class DuplicateCheckResult`
- Type: `public sealed class ImportExecutionResult`
- Type: `public sealed class SyncedRowState`
- Type: `public sealed class IncrementalSyncRequest`
- Type: `public sealed class IncrementalSyncExecutionResult`
- Type: `public sealed class SpreadsheetImportEngine`

### `HUB.Modules.Materials/Services/UniqueIdService.cs`

### `HUB.Modules.Materials/Services/UrlSafetyHelper.cs`

### `HUB.Modules.Materials/Services/UserPersonaService.cs`
- Type: `public class UserPersona`
- Type: `public interface IUserPersonaService`
- Type: `public class UserPersonaService : IUserPersonaService`
- Type: `public sealed class PersonaForbidAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>`

### `HUB.Modules.Materials/Services/YardLocationsCatalog.cs`

## 5. Key Registration & Module Discovery (`MaterialsModule.cs`)
```csharp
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

            var target = UrlSafetyHelper.IsSafeLocalReturnUrl(returnUrl)
                ? returnUrl!.Trim()
                : "/";
            if (resolved != null &&
                !resolved.CanAccessHubModule("materials") &&
                !string.Equals(target, "/", StringComparison.Ordinal) &&
                !target.StartsWith("/Hub", StringComparison.OrdinalIgnoreCase) &&
                !target.StartsWith("/Jobs", StringComparison.OrdinalIgnoreCase) &&
                !target.StartsWith("/Users", StringComparison.OrdinalIgnoreCase) &&
                !target.StartsWith("/DataStudio", StringComparison.OrdinalIgnoreCase))
            {
                target = "/";
            }
            return Results.LocalRedirect(target);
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

            var target = UrlSafetyHelper.IsSafeLocalReturnUrl(returnUrl)
                ? returnUrl!.Trim()
                : "/";
            return Results.LocalRedirect(target);
        });

        endpoints.MapGet("/Index", () => Results.Redirect("/PipelineBreakdown"));
        endpoints.MapGet("/api/search", HandleSearchAsync);
        endpoints.MapGet("/api/traceability", HandleTraceabilityAsync);
    }

    private static async Task<IResult> HandleSearchAsync(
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
                url = isRequestStage
                    ? $"/OrderingDashboard?SearchTerm={Uri.EscapeDataString(o.DisplayTrackingId)}"
                    : $"/OrderingLog?SearchTerm={Uri.EscapeDataString(o.DisplayTrackingId)}",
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
                url = $"/ReceivingLog?SearchTerm={Uri.EscapeDataString(recKey)}",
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
                url = $"/ErrorLog?SearchTerm={Uri.EscapeDataString(errKey)}",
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
                url = $"/InventoryLog?SearchTerm={Uri.EscapeDataString(m.BomId)}",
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
                url = $"/KittingLog?SearchTerm={Uri.EscapeDataString(k.BolNumber)}",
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
                url = $"/Shipping?SearchTerm={Uri.EscapeDataString(b.BolNumber)}",
                badge = b.Status,
                heat = (string?)null
            });
        }

        return Results.Ok(new { query = term, results });

        static bool Matches(string? value, string needle)
            => !string.IsNullOrEmpty(value) && value.Contains(needle, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<IResult> HandleTraceabilityAsync(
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
                AuditPdfPath = UrlSafetyHelper.IsSafeAuditPdfPath(r.AuditPdfPath) ? r.AuditPdfPath : null,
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
```
