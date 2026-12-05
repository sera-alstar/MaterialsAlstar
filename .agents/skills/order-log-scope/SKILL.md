---
name: order-log-scope
description: >-
  Scope rules, owned MVC/RCL files, data contracts, and verification gate
  for the order-log module worker (Expected Receiving). Use when editing OrderingLog
  workflows, ExpectedOrder models, or arrival window logic.
---

# Order Log Module Scope (`order-log`)

## Owned Files (Read & Write)
- `HUB.Modules.Materials/Controllers/OrderingLogController.cs`
- `HUB.Modules.Materials/Views/OrderingLog/Index.cshtml`
- `HUB.Modules.Materials/ViewModels/OrderingLogViewModel.cs`
- `HUB.Modules.Materials/Models/ExpectedOrder.cs` (additive changes only — keep existing properties intact)
- `HUB.Modules.Materials/Services/OrderingMockDataSeeder.cs`
- `wwwroot/css/ordering-log.css`
- `MaterialsAlstar.Tests/OrderingLogTests.cs`

## Allowed Read-Only Contract Files
- `HUB.Modules.Materials/Models/ReceivingLogEntry.cs` (target record created by `AcceptShipment` / `CreateNewShipment`)
- `HUB.Modules.Materials/Data/AppDbContext.cs` (`ExpectedOrders`, `ReceivingLogs` DbSets)
- `HUB.Modules.Materials/Services/UniqueIdService.cs` & `UrlSafetyHelper.cs`
- First 25 lines only (`StartLine: 1, EndLine: 25`) of `Data/Imports/MML - Expected Receiving.csv` and `Data/Imports/251078 MMT - Unreceived Report.csv`

## Off-Limits Files
- All other `HUB.Modules.Materials/Views/*/Index.cshtml` and `Controllers/*Controller.cs`
- Coordinator-owned files (`Program.cs`, `HUB.Core/**`, `HUB.Modules.Materials/MaterialsModule.cs`, `Data/AppDbContext.cs`, `Data/DbInitializer.cs`, `Services/ShipmentImportService.cs`, `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `wwwroot/js/site.js`)

## Key Capabilities & Domain Rules
- 3-business-day arrival window (Yesterday, Today, Tomorrow; Mon–Fri only), Past Due (>1 business day), Future/Next Week tabs, scoped to non-structural items (`!o.IsStructural`) and `MatchesClientJobScope`.
- Cross-log relational key: `JpKey` (`JobNumber + PoNumber`, e.g. `251078C0435`).
- `AcceptShipment`: creates verified `ReceivingLogEntry` (`Status = "Landed - Pending Inspection"`, `IsAdminVerified = true`).
- `CreateNewShipment`: creates unscheduled `ReceivingLogEntry` (`Status = "Pending Admin Verification"`, `IsAdminVerified = false`).

## Red Flags
- Reading full CSV files (`EndLine > 30`) or dropping/renaming `ExpectedOrder` properties.
- Allowing floor actions without `CanPerformFloorOps(yardName)` or trusting raw imported CSV fields without sanitization.

## Verification Gate
```powershell
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build --filter FullyQualifiedName~OrderingLogTests
```
