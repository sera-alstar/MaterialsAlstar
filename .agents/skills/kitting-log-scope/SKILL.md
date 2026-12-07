---
name: kitting-log-scope
description: >-
  Scope rules, owned MVC/RCL files, staging/revision contracts, and verification gate
  for the kitting-log module worker. Use when modifying KittingLog pick execution,
  container staging, live revision polling, or admin custody-exit approval.
---

# Kitting Log Module Scope (`kitting-log`)

## Owned Files (Read & Write)
- `HUB.Modules.Materials/Controllers/KittingLogController.cs`
- `HUB.Modules.Materials/Views/KittingLog/Index.cshtml`
- `HUB.Modules.Materials/ViewModels/KittingLogViewModel.cs`
- `HUB.Modules.Materials/Models/KittingLogEntry.cs` (additive changes only)
- `HUB.Modules.Materials/Models/KittingLineItem.cs` (additive changes only)
- `HUB.Modules.Materials/Services/KittingMockDataSeeder.cs`
- `wwwroot/css/kitting-log.css`
- `MaterialsAlstar.Tests/KittingLogTests.cs`

## Allowed Read-Only Contract Files
- `HUB.Modules.Materials/Models/BillOfLading.cs`, `BolLineItem.cs`, `MaterialItem.cs`
- `HUB.Modules.Materials/Services/KittingSyncService.cs`, `ShippingService.cs`, `UserPersonaService.cs`, `YardLocationsCatalog.cs`
- `HUB.Modules.Materials/Data/AppDbContext.cs`

## Off-Limits Files
- All other `HUB.Modules.Materials/Views/*/Index.cshtml` and `Controllers/*Controller.cs`
- Coordinator-owned files (`Program.cs`, `HUB.Core/**`, `HUB.Modules.Materials/MaterialsModule.cs`, `Data/AppDbContext.cs`, `Data/DbInitializer.cs`, `Services/KittingSyncService.cs`, `Services/ShipmentImportService.cs`, `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `wwwroot/js/site.js`)

## Key Capabilities & Domain Rules
- Reverse Receiving Log workflow keyed by `BOL #` (`AOxx.BOLxxx`) and single `JobNumber`; tracks source bin location and Heat #s.
- Container/Staging metadata: `KitContainerType` (`Assembly Cart`, `Pallet`, `Crate`, `Box`), `KitLocation`, canonical 23-option `StageLocation` + conditional detail (`Warehouse Floor`, `Warehouse Bin`, `Other`).
- Live `Staged` ledger sync via `KittingSyncService.UpdatePickProgressAsync` and Admin revision polling (`CheckRevision` conflict highlighting: `WasAddedByAdmin`, `WasModifiedByAdmin`, `WasRemovedByAdmin`, `HasPickedConflict`).
- **Custody Exit Gate:** Floor roles (`Unloader`, `Receiver`, `Kitter`, `Admin`) can kit/stage (`"Staged - Pending Admin Review"`), while **ONLY** `Admin`/`DevAdmin` (`CanApproveDepartmentExit`) can finalize exit to Driver, Assembly, Fabrication, Hydro, Structural, Paint, QA, or Subcontractor.

## Red Flags
- Allowing non-admin floor roles to bypass `"Staged - Pending Admin Review"` straight into driver dispatch or out-of-department custody.

## Verification Gate
```powershell
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build --filter FullyQualifiedName~KittingLogTests
```
