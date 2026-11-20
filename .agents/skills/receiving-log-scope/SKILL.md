---
name: receiving-log-scope
description: Scope rules, owned files, and data contracts exclusively for the receiving-log swarm worker.
---

# Receiving Log Agent Scope (`receiving-log`)

## Owned Files (Read/Write)
- `Pages/ReceivingLog.cshtml` (large file ~2,400 lines — read targeted line ranges, never the whole file repeatedly)
- `Pages/ReceivingLog.cshtml.cs`
- `Models/ReceivingLogEntry.cs` (additive changes only)
- `Models/InspectionLineItem.cs` (additive changes only)
- `Services/ReceivingLogService.cs` (create if adding new service logic)
- `wwwroot/css/receiving-log.css` (optional scoped styles)

## Allowed Read-Only Contract Files
- `Models/ExpectedOrder.cs`, `Models/InspectionError.cs`, `Models/MaterialItem.cs`
- `Data/AppDbContext.cs`
- First 25 lines only of `Data/Imports/MML - RecLog2.csv` and `Data/Imports/251078 MMT - VISTA BOM.csv`

## Off-Limits Files
- All other `Pages/*` (`Index`, `OrderingLog`, `ErrorLog`, `Shipping`, `Shared/_Layout.cshtml`)
- Coordinator-owned files (`Program.cs`, `Data/AppDbContext.cs`, `Data/DbInitializer.cs`, `Services/ShipmentImportService.cs`, `wwwroot/css/site.css`)

## Key Existing Capabilities
- Yard queue sorting/filtering, admin verification of unscheduled shipments, receiving drawer.
- Responsive Physical Inspection Modal (`#inspectionModal` with desktop table + mobile touch cards, VISTA BOM line ingestion, hide/show fully received lines, Heat#/Serial#/Bin autocomplete chips from Job `251078` inventory, debounced draft auto-save, `ReceiveStartTime` / `ReceiveEndTime` metadata).
- `SyncInspectionLinesAndErrors` syncing flagged lines to `InspectionErrors`.
- Materials Admin Review Modal (`#adminInspectionReviewModal`: `OnPostApproveInspectionAsync` -> `Approved - Pending QA` & posts `MaterialItem` records; `OnPostReturnInspectionAsync` -> returns for revision).
