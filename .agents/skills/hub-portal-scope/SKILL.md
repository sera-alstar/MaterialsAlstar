---
name: hub-portal-scope
description: >-
  Scope rules, owned Host MVC files, role-based launcher contracts, and verification gate
  for the hub-portal module worker (AlstarHUB Employee Dashboard Host). Use when modifying
  HubHomeController, HubPortalViewModel, Views/HubHome/Index.cshtml, or alstar-hub.css.
---

# AlstarHUB Employee Portal Scope (`hub-portal`)

## Owned Files (Read & Write)
- `Controllers/HubHomeController.cs`, `Controllers/HubJobsController.cs`, `Controllers/HubUsersController.cs`
- `ViewModels/HubPortalViewModel.cs`, `ViewModels/HubJobsViewModel.cs`, `ViewModels/HubUsersViewModel.cs`
- `Views/HubHome/Index.cshtml`, `Views/HubJobs/Index.cshtml`, `Views/HubUsers/Index.cshtml`
- `wwwroot/css/alstar-hub.css`
- `MaterialsAlstar.Tests/SharedContractSmokeTests.cs`, `MaterialsAlstar.Tests/HubGlobalLogsAndCsvValidationTests.cs`

## Allowed Read-Only Contract Files
- `HUB.Core/Interfaces/IHUBModule.cs`, `HUB.Core/Interfaces/IHubDirectoryServices.cs`, `HUB.Core/Models/HubNavigationModels.cs`, `HUB.Core/Models/HubJobRecord.cs`, `HUB.Core/Models/HubUserRecord.cs`, `HUB.Core/Data/HubDbContext.cs`, `HUB.Core/Services/JobNumberNormalizer.cs`
- `HUB.Modules.Materials/Services/UserPersonaService.cs` (`CanAccessHubModule`, `CanManageHubUsers`, `CanEditHubJobs`, `CanAccessDataStudio`, `HubDepartmentBadge`)
- `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `wwwroot/js/site.js` (Host shell files — coordinate edits carefully)

## Off-Limits Files
- All `HUB.Modules.Materials/Controllers/*` and `HUB.Modules.Materials/Views/*`
- Business logic inside `HUB.Modules.Materials/Services/*.cs`

## Key Capabilities & Domain Rules
- Employee Dashboard (`/`): dynamically discovers enabled `IHUBModule` plugins via `IModuleRegistry` and filters module cards, quick links, and KPI widgets strictly via `persona.CanAccessHubModule(moduleId)`:
  - `DevAdmin` / `IT`: all 5 modules + live Materials widgets
  - Materials roles (`Admin`, `Unloader`, `Receiver`, `Kitter`, `SCM`, `PM`, `Drafting`, `QA`): `materials` only + live Materials widgets
  - `HR` / `Payroll`: `administration` only, `0` Materials widgets
  - `Estimating` / `AccountsPayable`: `estimating` only, `0` Materials widgets
  - `Fabrication`: `fabrication` only, `0` Materials widgets
- Keep `.hub-modules-single` clean for single-module users and preserve `#hubHrisSidebarTrigger` + `#alstarHrisFlyout` collapse behavior.
- Global Directory & Governance RBAC:
  - `/HubJobs` (`hub_jobs`, 6-digit `JobNumber` + `C`/`L`/`A`/`B`/`S`/`U`/`Z` suffixes): readable by all HUB roles, editable only by `CanEditHubJobs` (`PM`, `SCM`, `Admin`, `Estimating`, `IT`, `DevAdmin`).
  - `/HubUsers` (`hub_users`): GET and POST restricted strictly to `CanManageHubUsers` (`HR`, `IT`, `DevAdmin`).
  - `/DataStudio` (promoted `DeveloperDatabaseController`): restricted strictly to `CanAccessDataStudio` (`IT`, `DevAdmin`).

## Red Flags
- Showing Materials widgets or links to `IsHubDepartmentOnlyRole` users, or letting `.hub-hris-sidebar-box` squish inside `.alstar-shell.sidebar-collapsed`.

## Verification Gate
```powershell
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build --filter FullyQualifiedName~SharedContractSmokeTests
```
