---
name: ordering-dashboard-scope
description: >-
  Scope rules, owned MVC/RCL files, upstream procurement contracts, and verification gate
  for the ordering-dashboard module worker. Use when modifying OrderingDashboardController,
  upstream RFQ/PO staging, duplicate import protection, or BOM order tracking.
---

# Ordering Dashboard Module Scope (`ordering-dashboard`)

## Owned Files (Read & Write)
- `HUB.Modules.Materials/Controllers/OrderingDashboardController.cs`
- `HUB.Modules.Materials/Views/OrderingDashboard/Index.cshtml`
- `HUB.Modules.Materials/ViewModels/OrderingDashboardViewModel.cs`
- `wwwroot/css/ordering-dashboard.css`
- `MaterialsAlstar.Tests/OrderingDashboardAndDuplicateImportTests.cs`

## Allowed Read-Only Contract Files
- `HUB.Modules.Materials/Models/ExpectedOrder.cs`
- `HUB.Modules.Materials/Services/UserPersonaService.cs` (`CanManageScmOrders`, `IsUpstreamRole`)
- `HUB.Modules.Materials/Services/SpreadsheetImportEngine.cs`, `UrlSafetyHelper.cs`
- `HUB.Modules.Materials/Data/AppDbContext.cs`

## Off-Limits Files
- All other `HUB.Modules.Materials/Views/*/Index.cshtml` and `Controllers/*Controller.cs`
- Coordinator-owned files (`Program.cs`, `HUB.Core/**`, `HUB.Modules.Materials/MaterialsModule.cs`, `Data/AppDbContext.cs`, `Data/DbInitializer.cs`, `Services/ShipmentImportService.cs`, `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `wwwroot/js/site.js`)

## Key Capabilities & Domain Rules
- Upstream procurement workspace for Requests, Quotes, Purchase Orders, BOM tie-ins, and duplicate PO/import conflict prevention.
- Upstream roles (`SCM`, `PM`, `Drafting`) view global procurement pipelines (`IsUpstreamRole`), while only `CanManageScmOrders` roles (`SCM`, Yard `Admin`, `DevAdmin`) mutate PO scheduling and order stage transitions.
- Enforce strictly 6-digit `JobNumber` (e.g., `251078`) decoupled from `OrderSuffix` (`C` = Shep N/S/Fulton, `L` = Leduc, `A`/`B`/`S`/`U` = Site AB/BC/SK/USA), normalized via `JobNumberNormalizer`.
- CSV uploads into `ExpectedOrders` reject rows missing `JobNumber`, `PoNumber` (except `Requested`/`Quoting` or `CS`/`IY`), `VendorName`, or `LoadType`, exclude `Structural` rows, and ignore blank trailing Google Sheet `FALSE` checkbox rows.
- Enforce `<colgroup>` fixed table layout (`#orderingDashboardTable`) with no modals inside `<table>` elements.

## Red Flags
- Allowing non-authorized roles (`PM`/`Drafting`/floor workers) to mutate SCM order stages, or letting duplicate `JpKey` PO imports create unflagged collisions.

## Verification Gate
```powershell
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build --filter FullyQualifiedName~OrderingDashboardAndDuplicateImportTests
```
