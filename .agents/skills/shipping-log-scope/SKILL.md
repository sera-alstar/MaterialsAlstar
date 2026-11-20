---
name: shipping-log-scope
description: Scope rules, owned files, and data contracts exclusively for the shipping-log swarm worker.
---

# Shipping Log Agent Scope (`shipping-log`)

## Owned Files (Read/Write)
- `Pages/Shipping.cshtml`
- `Pages/Shipping.cshtml.cs`
- `Models/BillOfLading.cs` (additive changes only — preserve existing properties & `GenerateNextBolNumber` / persistence helpers)
- `Models/Bol*.cs` (e.g., `BolLineItem.cs` for kitted/shipped items on a BOL)
- `Services/ShippingService.cs` (create if adding inventory/assembly lookup or manifest helpers)
- `wwwroot/css/shipping-log.css` (optional scoped styles)

## Allowed Read-Only Contract Files
- `Models/MaterialItem.cs` (and any `Models/Inventory*.cs` shared contract)
- `Data/AppDbContext.cs`
- Header preview ONLY (`StartLine: 1, EndLine: 25`) of `Data/Imports/251078 MMT - Item Report - ASSM.csv` and `Data/Imports/251078 MMT - Item Report - FAB.csv`

## Off-Limits Files
- All other `Pages/*` (`Index`, `InventoryLog`, `OrderingLog`, `ReceivingLog`, `ErrorLog`, `Shared/_Layout.cshtml`)
- Coordinator-owned files (`Program.cs`, `Data/AppDbContext.cs`, `Data/DbInitializer.cs`, `Services/ShipmentImportService.cs`, `wwwroot/css/site.css`)

## Key Existing Capabilities
- `BillOfLading` CRUD (`OnPostCreateBolAsync`, `OnPostEditBolAsync`) with `AO{yy}.BOL###` auto-sequence, `JobNumber`, `ShipFrom`, `ShipTo`, `BatchId`, `Priorities` (normalized integer/range tokens e.g. `3, 7-10`), `Type` (`Shiploose` | `Assembly`), `Kitter`, `PalletCount`, `CrateCount`, `DateCreated`, `Notes`, JSON local persistence (`bills_of_lading.json`), KPI cards, and CSV export.
