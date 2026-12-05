---
name: reporting-dashboard-scope
description: >-
  Scope rules, owned MVC/RCL files, analytics contracts, and verification gate
  for the reporting-dashboard module worker (Reporting Dashboard & Pipeline Breakdown).
  Use when modifying ReportingDashboardController, MaterialsController, or KPI charts.
---

# Reporting Dashboard & Pipeline Breakdown Scope (`reporting-dashboard`)

## Owned Files (Read & Write)
- `HUB.Modules.Materials/Controllers/ReportingDashboardController.cs`
- `HUB.Modules.Materials/Controllers/MaterialsController.cs` (Dev-only Pipeline Breakdown educational reference)
- `HUB.Modules.Materials/Views/ReportingDashboard/Index.cshtml`
- `HUB.Modules.Materials/Views/Materials/Index.cshtml`
- `HUB.Modules.Materials/ViewModels/ReportingDashboardViewModel.cs`
- `HUB.Modules.Materials/ViewModels/MaterialsViewModels.cs`
- `wwwroot/css/reporting-dashboard.css`
- `wwwroot/css/pipeline-home.css`
- `MaterialsAlstar.Tests/PipelineReportingAndRelationalTests.cs`

## Allowed Read-Only Contract Files
- `HUB.Modules.Materials/Models/*.cs`, `Data/AppDbContext.cs`, `Services/UserPersonaService.cs`

## Off-Limits Files
- All other operational `HUB.Modules.Materials/Views/*/Index.cshtml` and `Controllers/*Controller.cs`
- Coordinator-owned files (`Program.cs`, `HUB.Core/**`, `HUB.Modules.Materials/MaterialsModule.cs`, `Data/AppDbContext.cs`, `Data/DbInitializer.cs`, `Services/ShipmentImportService.cs`, `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `wwwroot/js/site.js`)

## Key Capabilities & Domain Rules
- `ReportingDashboard` is the primary landing page inside the Materials & Logistics module; aggregate KPIs and 4-yard metrics must respect `CanAccessYard`, `MatchesClientJobScope`, and `AsNoTracking()` read-only queries.
- `MaterialsController.Index` (`Pipeline Breakdown`) is DevAdmin-gated (`IsDevAdmin` -> `Forbid()` otherwise) and serves as an educational reference for Unique IDs, `JpKey` relations, and custody gates.

## Red Flags
- Exposing `Pipeline Breakdown` to non-DevAdmin personas or leaking cross-yard/cross-client figures outside active persona/client/job filters.

## Verification Gate
```powershell
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build --filter FullyQualifiedName~PipelineReportingAndRelationalTests
```
