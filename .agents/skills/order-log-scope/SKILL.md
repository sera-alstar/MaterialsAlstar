---
name: order-log-scope
description: Scope rules, owned files, and data contracts exclusively for the order-log swarm worker.
---

# Order Log Agent Scope (`order-log`)

## Owned Files (Read/Write)
- `Pages/OrderingLog.cshtml`
- `Pages/OrderingLog.cshtml.cs`
- `Models/ExpectedOrder.cs` (additive changes only — keep existing properties intact)
- `Services/OrderingLogService.cs` (create if adding new import/business logic)
- `wwwroot/css/ordering-log.css` (optional scoped styles)

## Allowed Read-Only Contract Files
- `Models/ReceivingLogEntry.cs` (used when `OnPostAcceptShipmentAsync` / `OnPostCreateNewShipmentAsync` creates a yard arrival entry)
- `Data/AppDbContext.cs` (read-only check of `DbSet` names)
- First 25 lines only of `Data/Imports/MML - Expected Receiving.csv` and `Data/Imports/251078 MMT - Unreceived Report.csv`

## Off-Limits Files
- All other `Pages/*` (`Index`, `ReceivingLog`, `ErrorLog`, `Shipping`, `Shared/_Layout.cshtml`)
- Coordinator-owned files (`Program.cs`, `Data/AppDbContext.cs`, `Data/DbInitializer.cs`, `Services/ShipmentImportService.cs`, `wwwroot/css/site.css`)

## Key Existing Capabilities
- 3-business-day arrival window (Yesterday, Today, Tomorrow; Mon–Fri only), Past Due (>1 business day), Future/Next Week tabs.
- `JpKey` search across all open orders (`251078` only, structural steel excluded).
- `OnPostAcceptShipmentAsync` (creates verified `ReceivingLogEntry` with `Status = "Landed - Pending Inspection"`) and `OnPostCreateNewShipmentAsync` (creates unscheduled `ReceivingLogEntry` with `Status = "Pending Admin Verification"`, `IsAdminVerified = false`).
