---
name: receiving-log-scope
description: >-
  Scope rules, owned MVC/RCL files, data contracts, and verification gate
  for the receiving-log module worker (Inspection Log). Use when modifying
  physical inspection, draft auto-save, error flagging, or admin receiving approval.
---

# Receiving Log Module Scope (`receiving-log`)

## Owned Files (Read & Write)
- `HUB.Modules.Materials/Controllers/ReceivingLogController.cs`
- `HUB.Modules.Materials/Views/ReceivingLog/Index.cshtml` (large view — read targeted line ranges only)
- `HUB.Modules.Materials/ViewModels/ReceivingLogViewModel.cs`
- `HUB.Modules.Materials/Models/ReceivingLogEntry.cs` (additive changes only)
- `HUB.Modules.Materials/Models/InspectionLineItem.cs` (additive changes only)
- `HUB.Modules.Materials/Services/ReceivingMockDataSeeder.cs`
- `wwwroot/css/receiving-log.css`
- `MaterialsAlstar.Tests/ReceivingLogTests.cs`

## Allowed Read-Only Contract Files
- `HUB.Modules.Materials/Models/ExpectedOrder.cs`, `InspectionError.cs`, `MaterialItem.cs`
- `HUB.Modules.Materials/Services/ErrorLogService.cs`, `PressureClassificationService.cs`, `UniqueIdService.cs`, `YardLocationsCatalog.cs`
- `HUB.Modules.Materials/Data/AppDbContext.cs`
- First 25 lines only (`StartLine: 1, EndLine: 25`) of `Data/Imports/MML - RecLog2.csv` and `Data/Imports/251078 MMT - VISTA BOM.csv`

## Off-Limits Files
- All other `HUB.Modules.Materials/Views/*/Index.cshtml` and `Controllers/*Controller.cs`
- Coordinator-owned files (`Program.cs`, `HUB.Core/**`, `HUB.Modules.Materials/MaterialsModule.cs`, `Data/AppDbContext.cs`, `Data/DbInitializer.cs`, `Services/ShipmentImportService.cs`, `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `wwwroot/js/site.js`)

## Key Capabilities & Domain Rules
- Yard queue sorting/filtering, Yard Admin verification of unscheduled shipments, receiving drawer (`INS-yyyy-####` unique inspection IDs).
- Physical Inspection Modal (`#inspectionModal`): responsive desktop `<colgroup>` table + mobile touch cards, VISTA BOM ingestion, Heat#/Serial#/Bin autocomplete, draft auto-save, photo upload allowlist via `UrlSafetyHelper`.
- `SyncInspectionLinesAndErrors` syncing flagged discrepancies to `InspectionErrors`.
- Admin Review Modal (`ApproveInspection` -> routes pressurized items to `Approved - Pending QA` and non-pressurized items to inventory; `ReturnInspection` -> returns for revision).

## Red Flags
- Posting `MaterialItem` ledger rows or overriding custody without `CanApproveDepartmentExit` / Yard Admin checks on approval endpoints.
- Putting `<div class="modal">` elements inside `<table>` tags (breaks fixed table layout).

## Verification Gate
```powershell
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build --filter FullyQualifiedName~ReceivingLogTests
```
