---
name: error-log-scope
description: >-
  Scope rules, owned MVC/RCL files, data contracts, and verification gate
  for the error-log module worker (OS&D and Quarantine discrepancies). Use when
  working on ErrorLogController, InspectionError models, or SCM resolution flows.
---

# Error Log Module Scope (`error-log`)

## Owned Files (Read & Write)
- `HUB.Modules.Materials/Controllers/ErrorLogController.cs`
- `HUB.Modules.Materials/Views/ErrorLog/Index.cshtml`
- `HUB.Modules.Materials/ViewModels/ErrorLogViewModel.cs`
- `HUB.Modules.Materials/Models/InspectionError.cs` (additive changes only)
- `HUB.Modules.Materials/Services/ErrorLogService.cs`
- `HUB.Modules.Materials/Services/ErrorLogMockDataSeeder.cs`
- `wwwroot/css/error-log.css`
- `MaterialsAlstar.Tests/ErrorLogTests.cs`

## Allowed Read-Only Contract Files
- `HUB.Modules.Materials/Models/ReceivingLogEntry.cs`, `InspectionLineItem.cs`, `ExpectedOrder.cs`, `MaterialItem.cs`
- `HUB.Modules.Materials/Services/UserPersonaService.cs` (`CanAccessError(yardName, originYard)` dual-yard visibility for inter-yard discrepancies)
- `HUB.Modules.Materials/Data/AppDbContext.cs`

## Off-Limits Files
- All other `HUB.Modules.Materials/Views/*/Index.cshtml` and `Controllers/*Controller.cs`
- Coordinator-owned files (`Program.cs`, `HUB.Core/**`, `HUB.Modules.Materials/MaterialsModule.cs`, `Data/AppDbContext.cs`, `Data/DbInitializer.cs`, `Services/ShipmentImportService.cs`, `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `wwwroot/js/site.js`)

## Key Capabilities & Domain Rules
- `ReconcileErrorsWithInspectionLinesAsync` auto-syncs `InspectionLineItem.HasError` discrepancies (`Quantity Shortage`, `Quantity Overage`, `Description Mismatch`, `Damaged Goods`, `Admin Audit Return`).
- Collapsible KPI summary cards & status breakdown; filters by Status, QC Check, SCM Submission, Error Type, and Search.
- Endpoints: `ResolveError`, `ReopenError`, `UpdateScmStatus`, `CreateManualError` (`ERR-yyyy-####` IDs), updating quarantine status coherently with `MaterialItem.IsQuarantinedInInventory`.

## Red Flags
- Dropping dual-yard error visibility (`CanAccessError`) for inter-yard transfer discrepancies.
- Placing detail modals inside `#errorLogTable`.

## Verification Gate
```powershell
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build --filter FullyQualifiedName~ErrorLogTests
```
