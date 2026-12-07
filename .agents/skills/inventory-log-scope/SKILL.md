---
name: inventory-log-scope
description: >-
  Scope rules, owned MVC/RCL files, CNRL 251078 CSV schema, and verification gate
  for the inventory-log module worker. Use when modifying stock rollups, ledger rows,
  surplus/quarantine handling, or pick-list builder flows.
---

# Inventory Log Module Scope (`inventory-log`)

## Owned Files (Read & Write)
- `HUB.Modules.Materials/Controllers/InventoryLogController.cs`
- `HUB.Modules.Materials/Views/InventoryLog/Index.cshtml`
- `HUB.Modules.Materials/ViewModels/InventoryLogViewModel.cs`
- `HUB.Modules.Materials/Models/MaterialItem.cs` (**CRITICAL**: additive changes only — preserve all existing property names/types used across Receiving, Kitting, Audit, and Shipping)
- `HUB.Modules.Materials/Services/InventoryImportService.cs`
- `HUB.Modules.Materials/Services/InventoryMockDataSeeder.cs`
- `wwwroot/css/inventory-log.css`
- `MaterialsAlstar.Tests/InventoryLogTests.cs`

## Allowed Read-Only Contract Files
- `HUB.Modules.Materials/Models/BillOfLading.cs`, `ReceivingLogEntry.cs`, `InspectionLineItem.cs`, `KittingLogEntry.cs`
- `HUB.Modules.Materials/Services/KittingSyncService.cs`, `PressureClassificationService.cs`, `YardLocationsCatalog.cs`
- `HUB.Modules.Materials/Data/AppDbContext.cs`
- First 25 lines only (`StartLine: 1, EndLine: 25`) of `Data/Imports/CNRL - Inventory - 251078.csv` and `Data/Imports/251078 MMT - Master Material Data.csv`

## Off-Limits Files
- All other `HUB.Modules.Materials/Views/*/Index.cshtml` and `Controllers/*Controller.cs`
- Coordinator-owned files (`Program.cs`, `HUB.Core/**`, `HUB.Modules.Materials/MaterialsModule.cs`, `Data/AppDbContext.cs`, `Data/DbInitializer.cs`, `Services/ShipmentImportService.cs`, `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `wwwroot/js/site.js`)

## Local CSV Schema (`Data/Imports/CNRL - Inventory - 251078.csv` — 3,269 rows)
- **Columns:** `Type, Form, Date Logged, PO, Category, Subcategory, Item Description, BOMID, Qty, Tag #, Heat #, Dimensions, Location, Notes, Receiver/Kitter` (use RFC-4180 streaming CSV parsing — embedded newlines exist in quoted fields).
- **`Type` Breakdown:** `Rec` (1,850), `Kitted // Issued` (1,370), `Transfer Out` (27), `Surplus` (9), `Quarantine` (7), `Transfer In` (6).
- **Structural Steel Rule:** Exclude structural steel unless explicitly requested.
- **RBAC:** Pressure classification overrides require `CanOverridePressure(yardName)` (Yard Admin / Dev Admin).

## Red Flags
- Using naive `String.Split('\n')` on inventory CSV files or rendering `#invLedgerDetailModal` inside `ledgerTable`.
- Letting non-admin floor users override pressurized/MTR status.

## Verification Gate
```powershell
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build --filter FullyQualifiedName~InventoryLogTests
```
