---
name: audit-log-scope
description: >-
  Scope rules, owned MVC/RCL files, QA/MTR and VISTA handshake rules, and verification gate
  for the audit-log module worker. Use when modifying AuditLogController, pressure
  classification routing, MTR sign-offs, or VISTA batch release flows.
---

# Audit Log Module Scope (`audit-log`)

## Owned Files (Read & Write)
- `HUB.Modules.Materials/Controllers/AuditLogController.cs`
- `HUB.Modules.Materials/Views/AuditLog/Index.cshtml`
- `HUB.Modules.Materials/ViewModels/AuditLogViewModel.cs`
- `HUB.Modules.Materials/Services/PressureClassificationService.cs`
- `wwwroot/css/audit-log.css`
- `MaterialsAlstar.Tests/AuditLogAndPressureTests.cs`

## Allowed Read-Only Contract Files
- `HUB.Modules.Materials/Models/ReceivingLogEntry.cs`, `InspectionLineItem.cs`, `MaterialItem.cs`
- `HUB.Modules.Materials/Services/UserPersonaService.cs` (`CanApproveQaAudit`, `CanApproveMaterialsAdminAudit`, `CanOverridePressure`)
- `HUB.Modules.Materials/Services/UrlSafetyHelper.cs` (`IsSafeAuditPdfPath`, `SanitizeCsvCell`)
- `HUB.Modules.Materials/Data/AppDbContext.cs`

## Off-Limits Files
- All other `HUB.Modules.Materials/Views/*/Index.cshtml` and `Controllers/*Controller.cs`
- Coordinator-owned files (`Program.cs`, `HUB.Core/**`, `HUB.Modules.Materials/MaterialsModule.cs`, `Data/AppDbContext.cs`, `Data/DbInitializer.cs`, `Services/ShipmentImportService.cs`, `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `wwwroot/js/site.js`)

## Key Capabilities & Domain Rules
- **Two-Track QA / VISTA Approval Gate:**
  - Pressurized fittings, valves, and flanges (`PressureClassificationService`) require **`CanApproveQaAudit`** (`QA Lead` / `DevAdmin`) for MTR verification and VISTA export release.
  - Non-pressurized materials require **`CanApproveMaterialsAdminAudit`** (Yard `Admin` / `DevAdmin`).
- Safe audit packet PDF paths validated via `UrlSafetyHelper.IsSafeAuditPdfPath`; CSV exports sanitized via `UrlSafetyHelper.SanitizeCsvCell`.
- Keep `.audit-table` fixed `<colgroup>` responsive layout intact.

## Red Flags
- Letting Yard Admin or floor personnel approve pressurized QA/MTR items without `CanApproveQaAudit`, or bypassing PDF path validation.

## Verification Gate
```powershell
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build --filter FullyQualifiedName~AuditLogAndPressureTests
```
