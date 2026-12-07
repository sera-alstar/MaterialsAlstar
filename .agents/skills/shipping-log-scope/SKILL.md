---
name: shipping-log-scope
description: >-
  Scope rules, owned MVC/RCL files, BOL contracts, and verification gate
  for the shipping-log module worker. Use when modifying BillOfLading CRUD, pick-list
  creation/editing, driver signature dispatch, or shipping exports.
---

# Shipping Log Module Scope (`shipping-log`)

## Owned Files (Read & Write)
- `HUB.Modules.Materials/Controllers/ShippingController.cs`
- `HUB.Modules.Materials/Views/Shipping/Index.cshtml`
- `HUB.Modules.Materials/ViewModels/ShippingViewModel.cs`
- `HUB.Modules.Materials/Models/BillOfLading.cs` (additive changes only — preserve `BolNumber` / `GenerateNextBolNumber` & properties)
- `HUB.Modules.Materials/Models/BolLineItem.cs` (additive changes only)
- `HUB.Modules.Materials/Services/ShippingService.cs`
- `HUB.Modules.Materials/Services/ShippingMockDataSeeder.cs`
- `wwwroot/css/shipping-log.css`
- `MaterialsAlstar.Tests/ShippingLogTests.cs`

## Allowed Read-Only Contract Files
- `HUB.Modules.Materials/Models/MaterialItem.cs`, `KittingLogEntry.cs`
- `HUB.Modules.Materials/Services/KittingSyncService.cs`, `UrlSafetyHelper.cs`, `UserPersonaService.cs`
- `HUB.Modules.Materials/Data/AppDbContext.cs`
- Header preview ONLY (`StartLine: 1, EndLine: 25`) of `Data/Imports/251078 MMT - Item Report - ASSM.csv` and `Data/Imports/251078 MMT - Item Report - FAB.csv`

## Off-Limits Files
- All other `HUB.Modules.Materials/Views/*/Index.cshtml` and `Controllers/*Controller.cs`
- Coordinator-owned files (`Program.cs`, `HUB.Core/**`, `HUB.Modules.Materials/MaterialsModule.cs`, `Data/AppDbContext.cs`, `Data/DbInitializer.cs`, `Services/KittingSyncService.cs`, `Services/ShipmentImportService.cs`, `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `wwwroot/js/site.js`)

## Key Capabilities & Domain Rules
- `BillOfLading` CRUD (`CreateBol`, `EditBol`, `EditPickList`) with `AO{yy}.BOL###` sequence, `JobNumber`, `ShipFrom`, `ShipTo`, `Priorities`, `Type` (`Shiploose` | `Assembly`), driver signature dispatch (`SignAndDispatch`), and inter-yard transfers (`IsInterYardTransfer` visible to both Origin & Destination yards).
- **UI Button & Modal Rules:** Keep descriptive row buttons (`View BOL` with `bi-eye`, `Edit BOL`, `Edit Pick List`, `Sign & Dispatch`, `View Signature`, `Review Kit`, `Open Kit`), keep `#viewBolModal` outside `#bolTable`, and keep `<colgroup>` + `table-layout: fixed`.
- **RBAC & Safety:** Pick-list edits require `CanEditActivePickList(yard)`; department exit dispatch requires `CanApproveDepartmentExit(yard)`; CSV exports sanitize cells with `UrlSafetyHelper.SanitizeCsvCell`.

## Red Flags
- Placing modals inside `#bolTable`, using `min-width:` in `<thead>`, or reverting `bi-eye` on `View BOL`.

## Verification Gate
```powershell
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build --filter FullyQualifiedName~ShippingLogTests
```
