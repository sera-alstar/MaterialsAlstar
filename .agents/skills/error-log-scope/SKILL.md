---
name: error-log-scope
description: Scope rules, owned files, and data contracts exclusively for the error-log swarm worker.
---

# Error Log Agent Scope (`error-log`)

## Owned Files (Read/Write)
- `Pages/ErrorLog.cshtml`
- `Pages/ErrorLog.cshtml.cs`
- `Models/InspectionError.cs` (additive changes only)
- `Services/ErrorLogService.cs` (create if adding downstream workflow helpers)
- `wwwroot/css/error-log.css` (optional scoped styles)

## Allowed Read-Only Contract Files
- `Models/ReceivingLogEntry.cs`, `Models/InspectionLineItem.cs`, `Models/ExpectedOrder.cs`, `Models/MaterialItem.cs`
- `Data/AppDbContext.cs`

## Off-Limits Files
- All other `Pages/*` (`Index`, `OrderingLog`, `ReceivingLog`, `Shipping`, `Shared/_Layout.cshtml`)
- Coordinator-owned files (`Program.cs`, `Data/AppDbContext.cs`, `Data/DbInitializer.cs`, `Services/ShipmentImportService.cs`, `wwwroot/css/site.css`)

## Key Existing Capabilities
- `ReconcileErrorsWithInspectionLinesAsync` auto-syncs `InspectionLineItem.HasError` discrepancies (Quantity Shortage, Quantity Overage, Description Mismatch, Damaged Goods, Admin Audit Return).
- Collapsible KPI summary cards & status breakdown, filters by Status / QC Check / SCM Submission / Error Type / Search.
- Handlers: `OnPostResolveErrorAsync`, `OnPostReopenErrorAsync`, `OnPostUpdateScmStatusAsync`, `OnPostCreateManualErrorAsync`.
