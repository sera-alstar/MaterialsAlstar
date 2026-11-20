---
name: inventory-log-scope
description: Scope rules, owned files, 251078 CSV schema, and data contracts exclusively for the inventory-log swarm worker.
---

# Inventory Log Agent Scope (`inventory-log`)

## Owned Files (Read/Write)
- `Pages/Index.cshtml` and `Pages/Index.cshtml.cs` (or `Pages/InventoryLog.cshtml*` per Coordinator instructions)
- `Models/MaterialItem.cs` (**CRITICAL**: keep all existing property names & types intact because `ReceivingLog.cshtml.cs` instantiates `MaterialItem`; add new properties with safe defaults)
- `Models/Inventory*.cs` (e.g., transaction/stock summary models if needed)
- `Services/InventoryImportService.cs` (new service for full `CNRL - Inventory - 251078.csv` parsing & stock calculations)
- `wwwroot/css/inventory-log.css` (optional scoped styles)

## Allowed Read-Only Contract Files
- `Models/BillOfLading.cs`, `Models/ReceivingLogEntry.cs`, `Models/InspectionLineItem.cs`
- `Data/AppDbContext.cs`
- Header preview ONLY (`StartLine: 1, EndLine: 25`) of `Data/Imports/CNRL - Inventory - 251078.csv` and `Data/Imports/251078 MMT - Master Material Data.csv`

## Off-Limits Files
- All other `Pages/*` (`OrderingLog`, `ReceivingLog`, `ErrorLog`, `Shipping`, `Shared/_Layout.cshtml`)
- Coordinator-owned files (`Program.cs`, `Data/AppDbContext.cs`, `Data/DbInitializer.cs`, `Services/ShipmentImportService.cs`, `wwwroot/css/site.css`)

## Local CSV Schema (`Data/Imports/CNRL - Inventory - 251078.csv` — 3,269 rows)
- **Columns**: `Type, Form, Date Logged, PO, Category, Subcategory, Item Description, BOMID, Qty, Tag #, Heat #, Dimensions, Location, Notes, Receiver/Kitter` (contains embedded newlines inside quoted `Heat #` and `Item Description` fields — use RFC-4180 streaming CSV parsing, never `String.Split('\n')`).
- **`Type` Breakdown**:
  - `Rec`: 1,850 rows (currently the ONLY type imported by `ShipmentImportService.LoadMaterialItems()`)
  - `Kitted // Issued`: 1,370 rows
  - `Transfer Out`: 27 rows
  - `Surplus`: 9 rows
  - `Quarantine`: 7 rows
  - `Transfer In`: 6 rows
- **Categories**: Electrical, Fittings, Bolt-Up & Gaskets, Support, Flange, Structural (exclude per project rule unless instructed otherwise), Instrument, Valve, Misc, Pipe, Grayloc, Flange Protector.
