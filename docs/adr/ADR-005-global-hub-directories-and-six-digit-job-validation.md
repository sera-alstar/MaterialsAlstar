# ADR-005: Global AlstarHUB Directories (`hub_jobs`, `hub_users`), Promoted Data Studio & 6-Digit Job # Validation

## Status
Accepted (Baseline — Active on `Redesign_v2_MVC`)

## Date
2026-12-06

## Context
MaterialsAlstar originally embedded Active Job lists (`ActiveJobsCatalog`), persona/role records (`UserPersonaService`), and CSV/XML/Google Sheets ingestion (`DeveloperDatabaseController`) strictly inside the `HUB.Modules.Materials` RCL module. In addition, legacy CSV sheets (`Materials Master Log - Calgary - Expected Receiving.csv` and `ALSTAR JOB BOARD (ACTIVE) - JOB BOARD DATA.csv`) stored 7-character job+suffix tokens (e.g. `251078C`, `251078A`, `241079B`) directly inside `JobNumber`, carried Excel formula/duration errors (`#REF!`, `40:34:00`), included trailing blank Google Sheet `FALSE` checkbox rows, and permitted incomplete `ExpectedOrders` imports missing required fields (`JobNumber`, `PoNumber`, `VendorName`, `LoadType`).

## Decision
1. **Shared `HubDbContext` in `HUB.Core` (`hub_jobs`, `hub_users`):**
   - Added `HubJobRecord`, `HubUserRecord`, `HubDbContext` (calling `ApplyModuleTableNamingConvention("hub")` with `OnSaved`/`OnSavedAsync` hooks), and `IHubJobService` / `IHubUserService` in `HUB.Core` so future departmental modules (`Estimating`, `Fabrication`, `Administration`, `ITHelpdesk`) consume one enterprise directory without coupling to `AppDbContext` (`materials_*`).
   - Added `LiveDatabasePersistenceService` snapshot persistence (`HubJobs` & `HubUsers` in `App_Data/live_database.json`) alongside `MySql.EntityFrameworkCore` support (zero SQLite per ADR-002).
2. **Strictly 6-Digit `JobNumber` Decoupled from `OrderSuffix` / `RegionSuffix` (`JobNumberNormalizer`):**
   - Enforced `^\d{6}$` on `JobNumber` (e.g., `251078`, never `251078C`) across `HubJobRecord`, Materials entities (`OrderSuffix`), mock seeders, controllers, UI inputs, and CSV ingestion.
   - Modeled billing, shop/yard, and geographic province/country codes in dedicated fields (`OrderSuffix`, `RegionSuffix`, `ActiveSuffixes`, `ProvinceOrCountry`):
     - `C` = Calgary & Edmonton Shop/Yard orders (`Shep North`, `Shep South`, `Fulton`)
     - `L` = `Leduc` Yard orders
     - `A` = `Alberta` site orders
     - `B` = `BC` site orders
     - `S` = `Saskatchewan` site orders
     - `U` = `United States` site orders
     - `Z` = Alstar Internal / Capex
   - Normalized `PoNumber` by stripping embedded `251078C` or suffix prefixes while preserving `XFER`/`BOL-`/`PO-CF-*` tokens, and standardized `BuildJpKey(JobNumber, OrderSuffix, PoNumber)` (e.g. `251078C0435`, `251078L0088`).
3. **Enterprise Global Controllers & Promoted AlstarHUB Data Studio (`CanAccessHubModule` + RBAC):**
   - Added **Global Job Log** (`/HubJobs`, `/Jobs` — `HubJobsController`): readable by all authenticated HUB roles; editable by `DevAdmin`, `IT`, `Admin`, `PM`, `SCM`, and `Estimating`.
   - Added **Global User Log** (`/HubUsers`, `/Users` — `HubUsersController`): GET and POST restricted strictly to `HR`, `IT`, and `DevAdmin` (`CanManageHubUsers`).
   - Promoted **AlstarHUB Data Studio** (`[Route("DataStudio")]` with `/DeveloperDatabase` & `/Materials/DeveloperDatabase` aliases): restricted to `IT` and `DevAdmin` (`CanAccessDataStudio`), managing all 11 tables (`HubJobs`, `HubUsers`, + 9 Materials tables) and updating `_Layout.cshtml` so the AlstarHUB portal rail persists across `/HubHome`, `/HubJobs`, `/HubUsers`, and `/DataStudio`.
4. **Strict CSV / Google Sheets Validation & Cleaning (`SpreadsheetImportEngine` + `DatabaseSchemaCatalog`):**
   - Rejected/skipped rows missing required fields (e.g., `ExpectedOrders`: `JobNumber`, `PoNumber`, `VendorName`, `LoadType`, allowing blank `PoNumber` only for `Requested`/`Quoting` stages or `CS`/`IY` purchases, and rejecting `Structural` loads) with itemized `RejectedRows` reports and `AutoCleanedValuesCount`.
   - Ignored trailing Google Sheet blank `FALSE` checkbox rows, auto-detected Row-2 Job Board headers beneath Row-1 export banners, scrubbed `#REF!`/`40:34:00` corrupt strings, and merged Shop+Field rows sharing a 6-digit `CONTRACT NUMBER` into unified `HubJobRecord` entries.

## Alternatives Considered
- **Adding `HubJobs` and `HubUsers` directly to `AppDbContext`:** Rejected because `AppDbContext` owns `materials_*` operational tables (ADR-003), whereas `HubJobs` and `HubUsers` are enterprise-wide assets needed by non-Materials RCLs.
- **Auto-imputing missing `VendorName` / `PoNumber` / `LoadType` defaults during CSV upload:** Rejected because silent placeholders pollute procurement logs and hide upstream spreadsheet omissions.

## Consequences
- Every module and CSV ingestion pipeline relies on `JobNumberNormalizer` so `251078` + `OrderSuffix` (`C`/`L`/`A`/`B`/`S`/`U`/`Z`) stays consistent across yards, site builds, and `JpKey` joins.
- Adding future RCL modules (`Estimating`, `Fabrication`, `Administration`) simply injects `IHubJobService` and `IHubUserService` from `HUB.Core`.
