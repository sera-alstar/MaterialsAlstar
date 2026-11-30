---
name: kitting-log-scope
description: Scope rules, owned files, and data contracts exclusively for the kitting-log swarm worker.
---

# Kitting Log Agent Scope (`kitting-log`)

## Owned Files (Read/Write)
- `Pages/KittingLog.cshtml`
- `Pages/KittingLog.cshtml.cs`
- `Models/KittingLogEntry.cs` (additive changes only)
- `Models/KittingLineItem.cs` (additive changes only)
- `Services/KittingMockDataSeeder.cs`
- `wwwroot/css/kitting-log.css`
- `MaterialsAlstar.Tests/KittingLogTests.cs`

## Allowed Read-Only Contract Files
- `Models/BillOfLading.cs`, `Models/BolLineItem.cs`, `Models/MaterialItem.cs`
- `Services/KittingSyncService.cs`, `Services/ShippingService.cs`, `Services/UserPersonaService.cs`, `Services/YardLocationsCatalog.cs`
- `Data/AppDbContext.cs`

## Off-Limits Files
- All other `Pages/*` (`Index`, `OrderingLog`, `ReceivingLog`, `ErrorLog`, `InventoryLog`, `Shipping`, `Shared/_Layout.cshtml`)
- Coordinator-owned files (`Program.cs`, `Data/AppDbContext.cs`, `Data/DbInitializer.cs`, `Services/ShipmentImportService.cs`, `wwwroot/css/site.css`, `wwwroot/js/site.js`)

## Key Capabilities
- Reverse Receiving Log workflow keyed by `BOL #` (`AOxx.BOLxxx` Packing Slip #) and single `JobNumber`.
- Shows ordered qty, source bin location, and available Heat #s.
- Kitter records `KitContainerType` (`Assembly Cart`, `Pallet`, `Crate`, `Box`), `KitLocation`, and canonical 23-option `StageLocation` + conditional detail (`Warehouse Floor`, `Warehouse Bin`, `Other`).
- Live inventory `Staged` sync via `KittingSyncService.UpdatePickProgressAsync`.
- Live Admin edit revision polling (`CheckRevision`) and diff/conflict highlighting (`WasAddedByAdmin`, `WasModifiedByAdmin`, `WasRemovedByAdmin`, `HasPickedConflict`).
- Floor roles (`Unloader`, `Receiver`, `Kitter`, `Admin`) can kit and submit `"Staged - Pending Admin Review"`; ONLY `Admin` (`CanApproveDepartmentExit`) can finalize custody exit to Driver, Assembly, Fabrication, Hydro, Structural, Paint, QA, or Subcontractor.
