# MaterialsAlstar [05] — AlstarHUB Ecosystem, Startup Playbook & Live Dev Journal

- **Repository:** https://github.com/sera-alstar/MaterialsAlstar/blob/Redesign_v2_MVC
- **Active Branch:** `Redesign_v2_MVC`
- **HEAD Commit:** `369193c` (2026-12-09)

# AlstarHUB Ecosystem Vision, Project Startup Playbook & Engineering Journal

**Document Purpose:** A living educational reference for current and future AlstarHUB engineering projects. It documents our company-wide modular architecture, how departments and RCL modules feed into one another, critical shortcomings discovered during the MaterialsAlstar build, a Day-0 startup playbook for launching new modules cleanly, and a cross-referenced chronicle of how every milestone evolved from initial prototype to enterprise AlstarHUB integration.

---

## 1. AlstarHUB Company-Wide Vision & Inter-Module Architecture

AlstarHUB is built as an enterprise **Modular Monolith** on `.NET 10` (`ASP.NET Core MVC`) backed by a unified **MySQL (`alstarhub_db`)** database (`MySql.EntityFrameworkCore`). Rather than splitting each department into fragile separate web apps with duplicated logins or brittle microservices, every corporate domain ships as a self-contained **Razor Class Library (`HUB.Modules.<Department>`)** implementing `IHUBModule` from `HUB.Core`.

### Structural Separation (`HUB.Host` + `HUB.Core` + `HUB.Modules.*`)

| Layer | Responsibility | Rule of Isolation |
| :--- | :--- | :--- |
| **`HUB.Host` (`MaterialsAlstar` Host Shell)** | Authentication (`@alstargroup.ca` Google SSO), top-level `HubHomeController` Employee Dashboard, sticky Context Bar, two-tier navigation shell, and `DynamicModuleDiscovery`. | Contains **zero** domain business logic, domain EF entities, or module-specific workflows. |
| **`HUB.Core`** | Shared `IHUBModule` contract, `NavigationMenuItem`, `DashboardWidgetDefinition`, `ModelBuilderExtensions.ApplyModuleTableNamingConvention(prefix)`, and cross-module core interfaces (`IEmailService`, `ITimeclockStatusService`, `IProjectService`). | Backward-compatible additive changes only; zero dependencies on downstream modules. |
| **`HUB.Modules.<ModuleName>` (RCL)** | Owns its MVC Controllers, ViewModels, Views, domain Models, Services, `DbContext`, and `<modulename>_*` lowercase snake_case MySQL tables (`DECIMAL(18,4)`). | Communicates across modules **only** via `HUB.Core` interfaces or master shared keys (`JobNumber`, `JpKey`, `BolNumber`), never by tightly coupling to another module's internal assemblies. |

### How Current & Future AlstarHUB Modules Feed Into One Another

All operational work across Alstar shares one horizontal data backbone anchored by **Global User Identity (`hub_users` / `/HubUsers`)** and **Global Active Job Identity (`hub_jobs` / `/HubJobs` — strictly 6-digit `JobNumber` e.g. `251078` decoupled from `OrderSuffix` `C`/`L`/`A`/`B`/`S`/`U`/`Z`)**:

1. **Corporate Backbone (`Administration & Governance`, `HRIS`, `Timeclock`, `ITHelpdesk`):**
   - **Identity & Access (`admin_users`, `admin_module_states`):** Manages Google SSO (`@alstargroup.ca`), RBAC roles, dynamic enable/disable module toggles, and corporate SMTP relay (`IEmailService`).
   - **HRIS & Yard Telemetry (`hris_notifications`, `timeclock_punches`):** Drives the persistent HRIS live feed on the Employee Dashboard and collapsed sidebar antenna flyout, plus real-time gatehouse/shop terminal clock-in status (`/api/timeclock-status`) consumed across every module header.
   - **IT Support (`ithelpdesk_*`):** Tracks shop/yard scanner hardware, iPad tablets, software licenses, and outage health for Dev & IT teams.

2. **Upstream Commercial & Financial Loop (`Estimating & Proposals` + `Accounts Payable`):**
   - **Bid & Award Handoff:** `Estimating` manages client RFQs, material takeoffs (`MTO`), and bid proposals (`estimating_*`). Once awarded, a project registers into the master project catalog (`JobNumber`, `ClientName`, `Priority`), seeding downstream procurement and fabrication visibility.
   - **Accounts Payable (3-Way Match):** AP matches vendor invoices against **Materials: OrderingDashboard** Purchase Orders (`PoNumber`), **ReceivingLog** packing slips & dock counts (`INS-yyyy-####`), and **AuditLog** QA/VISTA export approvals — blocking invoice release whenever an open **ErrorLog** OS&D discrepancy (`ERR-yyyy-####`) remains unresolved.

3. **Engineering, Procurement & Expected Logistics (`Materials: OrderingDashboard` → `OrderingLog`):**
   - **Drafting / PM / SCM Handshake:** Drafting loads IFC BOMs (`BomId`, `ControlNumber`, `Priority`); SCM converts requisitions into vendor POs keyed cleanly by **`JpKey` (`JobNumber + PoNumber`, e.g. `251078C0435`)** while excluding structural steel (managed by a separate receiving group).
   - **Expected Arrivals (`OrderingLog`):** Projects a 3-business-day Mon–Fri arrival window across all 4 yards (`Shep North`, `Shep South`, `Fulton`, `Leduc`), handing landed trucks into **ReceivingLog** (`AcceptShipment`) or unscheduled admin verification (`CreateNewShipment`).

4. **Physical Inspection, Discrepancies & Quality Gate (`ReceivingLog` → `ErrorLog` → `AuditLog`):**
   - **Yard Receiving (`ReceivingLog`):** Floor unloaders/receivers perform line-by-line physical counts (`HeatNumber`, `Dimensions`, bin/yard location using canonical 23-location catalogs, dock photos, auto-saved drafts). Yard Admin approval (`CanApproveDepartmentExit`) posts verified receipts to inventory.
   - **Automated Discrepancy Routing (`ErrorLog`):** Shortages, overages, damages, and admin returns auto-sync into `InspectionError` records (`ERR-yyyy-####`) and flag `IsQuarantinedInInventory = true` until SCM/PM/Vendor resolution closes the loop.
   - **ABSA / B31.3 Compliance Split (`AuditLog`):** `PressureClassificationService` automatically splits pressurized components (valves, flanges, high-pressure fittings) to **QA Lead (`CanApproveQaAudit`)** for MTR/MRR verification & PDF packet release, while non-pressurized items route to **Materials Admin (`CanApproveMaterialsAdminAudit`)** prior to VISTA ERP export.

5. **Inventory Custody, Kitting & Bidirectional Shop Handoff (`InventoryLog` → `KittingLog` ↔ `Shop Fabrication` → `Shipping`):**
   - **Stock Rollups & Pick List Cart (`InventoryLog`):** Reconciles all movements (`Rec`, `Staged`, `Kitted // Issued`, `Transfer Out`, `Transfer In`, `Surplus`, `Quarantine`) strictly keyed by `(YardName, JobNumber, BomId)` and enforces `CanOverridePressure` for pressure status overrides.
   - **Kitting Workbench (`KittingLog`) & Custody Exit Gate:** Kitters stage items into containers (`Assembly Cart`, `Pallet`, `Crate`, `Box`) across canonical bay locations while `KittingSyncService` synchronizes live inventory `Staged` rows and highlights concurrent Admin pick-list revisions. Floor roles can stage `"Staged - Pending Admin Review"`, but **ONLY Yard Admin or Dev Admin (`CanApproveDepartmentExit`)** can release custody out of the Materials Department.
   - **Interlock with Future `Shop Fabrication` Module (`fabrication_*`):** Materials Kitting issues cut-ready pipe, fittings, flanges, and valves on internal custody-exit transfers directly into Shop Fabrication bay work orders (`ProjectId` / `ControlNumber` / `Priority`). Completed fabricated pipe spools and skids return to **Materials: Shipping** with shop weld/NDE sign-off attached to `Heat #` traceability.
   - **Dispatch & Site Turnover (`Shipping`):** Multi-copy Bills of Lading (`AOyy.BOL###`), inter-yard shuttles (visible to both Origin & Destination yards), touch-canvas Driver Signature kiosk mode, and instant `Ctrl+K` / `Heat #` chain-of-custody drawer.

---

## 2. Shortcomings Discovered During Build & How We Permanently Fixed Them

Documenting what broke (and *why*) prevents future teams and modules from hitting the same traps:

| # | Shortcoming Discovered | Real Impact Observed | Permanent Architectural Fix |
| :--- | :--- | :--- | :--- |
| **1** | **Tight Host Coupling in Razor Pages** | Standalone `MaterialsAlstar` Pages mixed domain logic, layout navigation, and root `/` routing (`Redesign_v2`), making drop-in integration into `Adam.md` error-prone. | Split into `HUB.Core`, `HUB.Modules.Materials` RCL (`IHUBModule`), and slim `HUB.Host` shell (`HubHomeController` at `/`, Materials at `/ReportingDashboard`). |
| **2** | **SQLite Prototype Trap** | Early SQLite defaults masked MySQL `DECIMAL(18,4)` precision, snake_case table naming rules, and `RelationalDatabaseCreator` schema behavior. | Strictly outlawed SQLite (**ADR-002**): `MySql.EntityFrameworkCore` only + `UseInMemoryDatabase` for fast unit tests, verified by automated schema contract tests. |
| **3** | **Single-Job `BomId` Grouping Collisions** | Keys built solely on `BomId` or `PoNumber` worked on single-job `251078C` data, then silently collided when scaled to 25 active jobs across 7 clients (`e362190`). | Partitioned every rollup, availability query, BOM link, and pick check by `(YardName, JobNumber, BomId)` and `JpKey` (`JobNumber + PoNumber`). |
| **4** | **Unbounded Multi-Agent Edits & Huge CSV Token Blowouts** | Concurrent agents editing `_Layout.cshtml` / `AppDbContext.cs` caused merge conflicts; reading 36,000-line import CSVs overflowed context windows and naive `.Split('\n')` broke quoted `Heat #` fields. | Created `AGENTS.md` strict module ownership matrix + `*-scope` skills, Coordinator-owned shared files, `EndLine: 30` CSV rules, and RFC-4180 streaming CSV parsing. |
| **5** | **Flat Role Model & Unscoped Portal Dashboard** | Exposing Dev tools, Materials KPIs, and custody-exit actions to everyone risked compliance violations and cluttered HR/Estimating/Fab employee views. | Implemented two-tier RBAC (**ADR-004**): portal module scoping (`CanAccessHubModule`), route guard middleware, intra-module custody/QA gates, and Production least-privilege (`*-unloader`) fallback. |
| **6** | **Responsive UI, Overflow Clipping & `<1200px` Mobile Blackout** | Early desktop-only CSS hid all navigation below `1200px`, placed modals inside `<table>`, clipped expanded sidebar titles with `white-space: nowrap`, overlapped logo/toggle when collapsed, and clipped child tooltips inside `overflow: hidden` rails. | Adopted 3-tier `<colgroup>` fixed tables + externalized modals, mobile bottom bar + card morphing, `--sidebar-width: 272px` wrapping (`min-width: 0`), stacked collapsed header, and `position: fixed` flyouts anchored via `getBoundingClientRect()`. |
| **7** | **Missing Authentication Scheme on `Forbid()`** | Returning MVC `Forbid()` on `[DevAdmin]` endpoints crashed with `HTTP 500: No authenticationScheme was specified` because no default forbid scheme existed. | Registered `PersonaForbidAuthenticationHandler` (`AlstarPersona`) in `Program.cs` + `UseAuthentication()`, turning unauthorized access cleanly into `HTTP 403`. |
| **8** | **EF Core InMemory Seed ID & Fixup Bugs** | Reusing explicit primary key IDs across seeded InMemory test stores or adding child items without clearing tracked references threw `InvalidOperationException` tracking conflicts (`ab5be1f`, `05e340e`). | Always reset entity IDs deterministically per fresh `DbContext` and update child collections cleanly within tracked scope. |
| **9** | **Shallow GitHub Scraping & Stale Docs in NotebookLM** | Giving NotebookLM the GitHub repository URL only scraped the root HTML page; standalone `.md` files stale quickly and mix Razor vs. MVC branches. | Automated compilation (`build-notebooklm-sources.ps1`) + live `.githooks/pre-push` Google Docs sync so NotebookLM stays anchored to the real codebase in 1 click. |
| **10** | **7-Character `251078C` Job Suffix Contamination & Permissive CSV Uploads** | Embedding suffix letters inside `JobNumber` (`251078C`), accepting `ExpectedOrders` CSV rows missing `JobNumber`/`PO#`/`Vendor`/`LoadType`, and scanning Google Sheets' 846 trailing `FALSE` checkbox rows corrupted keys, imported empty procurement records, and stalled on `#REF!`/`40:34:00`. | Enforced strictly 6-digit `JobNumber` (`^\d{6}$`) via `JobNumberNormalizer` + decoupled `OrderSuffix`/`RegionSuffix` (`C`/`L`/`A`/`B`/`S`/`U`/`Z`), promoted `HubJobs`/`HubUsers`/`/DataStudio` to AlstarHUB level (`hub_*` tables), and upgraded `SpreadsheetImportEngine` to scrub dirty syntax, ignore blank `FALSE` rows, and reject incomplete rows with an itemized report (**ADR-005**). |

---

## 3. New-Project & New-AlstarHUB-Module Startup Playbook (Day-0 Guide)

Follow these 8 steps before writing business logic for any future module (`HUB.Modules.Estimating`, `HUB.Modules.Fabrication`, `HUB.Modules.Administration`, or new Alstar software):

1. **Bootstrap the RCL Skeleton Early:** Put domain Controllers, Models, Views, and Services inside `HUB.Modules.<ModuleName>` implementing `IHUBModule` (`HUB.Core`), never inside the Host project. Reserve `/` for `HubHomeController` so your module embeds seamlessly via `DynamicModuleDiscovery`.
2. **Lock Database Provider & Table Naming on Commit #1:** Wire `MySql.EntityFrameworkCore` (`Server=...` -> MySQL; empty -> EF Core `UseInMemoryDatabase`), apply `modelBuilder.ApplyModuleTableNamingConvention("<modulename>")`, enforce `HasPrecision(18, 4)` on every decimal, and verify zero SQLite packages exist (`ADR-002`, `ADR-003`).
3. **Define Composite Domain Keys & Additive Contracts Before Coding:** Decide canonical keys upfront (such as `JobNumber`, `JpKey`, `ControlNumber`, `ProjectId`), keep all shared `Models/*.cs` updates strictly additive (`CustomFieldsJson` for ad-hoc fields), and never key multi-client rollups on a bare item code.
4. **Design Two-Tier RBAC + `403` Auth Scheme Day 0:** Define both portal visibility (`CanAccessHubModule`) and domain approval boundaries (e.g., Floor vs. Department Admin vs. QA/Finance Sign-Off), register `Forbid()` handling (`PersonaForbidAuthenticationHandler`), ensure non-Development environments default to least-privilege, and sanitize all external URLs, uploads, and CSV exports (`UrlSafetyHelper`).
5. **Enforce Responsive Containment Patterns from First Markup:** Use CSS theme tokens (`daylight` / `control-room`), `table-layout: fixed` with `<colgroup>`, modals **outside** `<table>`, `min-width: 0` wrapping inside flex sidebars, mobile `data-label` cards under `768px`, and `position: fixed` outside `overflow: hidden` rails for floating tooltips/flyouts.
6. **Guard Concurrency & Offline Resilience:** Protect state-changing POST actions (`Receive`, `Approve`, `Kit`, `Dispatch`, `Create`) with server-side idempotency checks and auto-save drafts for field/tablet operators on intermittent yard Wi-Fi.
7. **Establish `AGENTS.md`, Scoped Skills & ADRs Immediately:** Partition module ownership rules, 30-line large-fixture caps, `.agents/skills/*`, and `docs/adr/ADR-001..NNN` before parallel or AI-assisted work begins — paired with state-asserting xUnit tests (`Prove-It` bug-fix rule).
8. **Connect Live Documentation & Git-Push Sync:** Register a `docs/notebooklm/` bundle + `.githooks/pre-push` Google Docs sync so architecture decisions, schemas, and commit history stay queryable by the whole team in NotebookLM.

---

## 4. Cross-Referenced Development Evolution Journal

Each entry below captures the intent, tradeoffs, and follow-on adjustments made across our pushes — explicitly referencing earlier decisions as the system grew.

### Entry #01 — Foundation: Initial Razor Pages Prototype & Inventory CRM UI
- **Commits:** `e303e79` → `cf79ca6` (2026-09-28 to 2026-10-05)
- **Summary:** Initialized `.NET 10` ASP.NET Core Razor Pages with local test seeding, expanded `MaterialItem` to capture QC receiving packing-slip fields, and introduced a HubSpot-inspired CRM table, slide-out drawer, tabs, filtering, bulk actions, and CSV export (`Pages/Index.cshtml`).
- **Architectural Lesson Carried Forward:** Proved the visual concept fast, but kept all UI/data logic coupled inside a single `Index` Razor Page and raw table dump — later refactored in **Entry #05** and **Entry #06**.

### Entry #02 — Multi-Stage Operational Intake: Ordering, Receiving & Initial Error/Shipping Logs
- **Commits:** `784679a` → `29978ed` (2026-10-05 to 2026-11-12)
- **Builds On:** Entry #01 (`MaterialItem` inventory foundation).
- **Summary:** Added `OrderingLog` (expected shipments + 3-day arrival window + CSV import), `ReceivingLog` (`MML - RecLog2.csv` + yard check-in + admin queue + mobile responsive inspection cards + sortable columns), plus initial `ErrorLog` and `Shipping` pages via team PRs `#1`–`#3`.
- **Shortcoming Revealed:** Pages were built semi-independently with limited cross-log relational wiring, single-yard assumptions, and large ~2,400-line `.cshtml` files that risked merge conflicts under concurrent changes.

### Entry #03 — Multi-Agent Swarm Architecture & Unified Cross-Log Pipeline
- **Commits:** `007110d` → `c2e4713` (2026-11-20 to 2026-11-21)
- **Builds On:** Entry #02 (connecting the separate log pages into one pipeline).
- **Summary:** Introduced `AGENTS.md` and `.agents/skills/*-log-scope/` isolated swarm boundaries, created shared model contracts across all 5 operational logs, built `InventoryImportService` (full CNRL `251078` 3,269-row RFC-4180 ingestion), `ShippingService` (`AOyy.BOL###` + driver signature pad), automatic `ErrorLog` ↔ `Quarantine` sync, and the xUnit integration harness.

### Entry #04 — 4-Yard Isolation, Security Audit & Cascading Client/Job Context
- **Commits:** `219a62a` → `404fffa` (2026-11-21)
- **Builds On / Hardens:** Entry #03 (`Inventory` & `Shipping` pipelines) — fixed cross-yard gaps uncovered during audit.
- **Summary:** Partitioned operations across **4 Calgary/Edmonton-area yards** (`Shep North`, `Shep South`, `Fulton`, `Leduc`) with inter-yard shuttle BOL pre-hydration, added `UserPersonaService` (`dev-admin` + yard roles, production least-privilege default), hardened security (`UrlSafetyHelper` SSRF/XSS/CSV-formula/upload guards, antiforgery, SQL decimal precision), fixed EF Core InMemory seed ID tracking (`ab5be1f`), and wired global `Client → Job` cascading filtering across all modules.

### Entry #05 — "Industrial Precision" UI Redesign (`Redesign_v2`) & Multi-Client Scaling
- **Commits:** `eafdb14` → `10b9d8c` (2026-11-21 to 2026-11-29)
- **Refines / Replaces:** Entry #01 CRM pastel shell and Entry #02 large modal sprawl.
- **Summary:** Launched Dual Adaptive Themes (`Field Daylight` WCAG AAA & `Control Room` dark), collapsible desktop rail, mobile thumb-zone bottom bar (fixing the `<1200px` blackout), `Ctrl+K` Command Palette + `Heat #` traceability drawer, and scaled seeding across all **25 Active Jobs & 7 Clients** (`ActiveJobsCatalog`).
- **Shortcoming Fixed Mid-Flight (`e362190`–`a095d4d`):** Discovered multi-client `BomId` collisions when scaling beyond CNRL `251078C`; enforced `(YardName, JobNumber, BomId)` isolation everywhere.

### Entry #06 — 21 Personas, Canonical Yard Locations, KittingLog Workbench & QA/Dashboard Suite
- **Commits:** `9ed6635` → `154097a` (2026-11-30 to 2026-12-03)
- **Builds On:** Entry #04 (4-yard RBAC) and Entry #05 (25-job precision UI).
- **Summary:** Added granular floor vs. Admin custody-exit gates (`CanApproveDepartmentExit`), standardized **23 canonical yard/staging locations** (`YardLocationsCatalog`), built the **KittingLog** reverse-receiving workbench + `KittingSyncService` live admin revision conflict detection, promoted **ReportingDashboard** (`/`), added **AuditLog** (`PressureClassificationService` QA vs. Materials Admin MTR/PDF/VISTA split), **OrderingDashboard**, **DeveloperDatabase Studio** (`403`-gated), Custom Fields (`CustomFieldsJson`), "Do Not Import" column skipping, and Corporate Google Sheets OAuth live sync with schema-drift auto-pause (`222/222` tests passing).

### Entry #07 — Modular MVC RCL Conversion (`HUB.Core` + `HUB.Modules.Materials`) & Zero-SQLite Enforcement
- **Commits:** `88e4d4f` (2026-12-03)
- **Refines / Supersedes:** Entry #01–#06 standalone Razor Pages hosting model so the codebase drops cleanly into the AlstarHUB host (`Adam.md`).
- **Summary:** Created `Redesign_v2_MVC`, decoupled contracts into `HUB.Core` (`IHUBModule`), ported all 11 modules cleanly into `HUB.Modules.Materials` MVC Controllers/ViewModels/Views, enforced **MySQL (`MySql.EntityFrameworkCore`)** + `materials_*` snake_case naming + explicit `DECIMAL(18,4)` precision (zero SQLite), added `PersonaForbidAuthenticationHandler` (`AlstarPersona` resolving `HTTP 500` `Forbid()` crashes), and validated parity across `226/226` passing tests.

### Entry #08 — AlstarHUB Enterprise Employee Dashboard, Two-Tier Nav, UI Polish & Role-Based Module Scoping
- **Commits:** `2f810f3` → `a6c5d02` (2026-12-04)
- **Builds On / Integrates:** Entry #07 (`IHUBModule` discovery) + Entry #06 (`UserPersonaService` matrix).
- **Summary:** Built `HubHomeController` (`/`) with dynamic module/widget discovery, sibling department previews (`ITHelpdesk`, `Administration`, `Estimating`, `Shop Fabrication`), HRIS ticker, and timeclock telemetry; moved Materials landing to `/ReportingDashboard`. Fixed three sidebar UI/UX flaws (`e9211ee`, `a6c5d02`: vertical collapsed logo/toggle stack, centered rail icons, `position: fixed` HRIS antenna hover flyout outside overflow clipping, `--sidebar-width: 272px` clean text wrapping). Scoped module cards, widgets, nav menus, and Materials route guards by role (`68fd0ee`), adding 5 HUB department test personas (`hr-specialist`, `payroll-specialist`, `estimating-lead`, `accounts-payable`, `shop-fab`; `230/230` tests passing).

### Entry #09 — Engineering Governance: Priority 1 Workflow Skills, MVC Scope Matrix & Baseline ADRs
- **Commits:** `2a2998b` (2026-12-04)
- **Refines:** Entry #03 (`AGENTS.md` and the original 6 Razor `*-log-scope` skills).
- **Summary:** Migrated all workspace skills to `Redesign_v2_MVC` RCL paths, expanded module scopes to all 10 modules, added 7 `.NET 10 / MySQL / AlstarHUB`-tailored workflow skills (`test-driven-development`, `frontend-ui-engineering`, `deprecation-and-migration`, `security-and-hardening`, `code-review-and-quality`, `debugging-and-error-recovery`, `documentation-and-adrs`) plus Addy-inspired trust/unbiased-review upgrades, seeded `ADR-001`–`ADR-004` in `docs/adr/`, and added automated customization validation tests (`231/231` tests passing).

### Entry #10 — Live NotebookLM Source Pack & Automatic `git push` Google Docs Sync
- **Commits:** `5b4c9e6` → `e7f1b4e` (2026-12-05)
- **Builds On:** Entry #07–#09 (codifying both code and governance into living documentation).
- **Summary:** Replaced shallow GitHub URL scraping and 17 static `.md` uploads with 5 compiled Google Docs (`01-Architecture-and-ADRs`, `02-MVC-Controllers-and-Workflows`, `03-Data-Models-and-Schema`, `04-Agent-Rules-and-Skills`, and this `[05]` Ecosystem Vision, Startup Playbook & Live Dev Journal) plus `scripts/build-notebooklm-sources.ps1`, `scripts/sync-notebooklm-docs.ps1`, and `.githooks/pre-push` SHA-256 change-sync so every `git push` keeps NotebookLM automatically current with zero manual re-uploads.

### Entry #11 — Global AlstarHUB Job & User Directories (`hub_jobs` / `hub_users`), Promoted Data Studio & 6-Digit Job / CSV Validation
- **Commits:** current push (2026-12-06)
- **Builds On:** Entry #07 (`HUB.Core` RCL separation), Entry #08 (AlstarHUB portal & role scoping), and Entry #10 (live docs/ADR governance).
- **Refines:** Entry #05 (25 Active Jobs baseline) and Entry #06 (Data Studio CSV & Google Sheets sync).
- **Summary:** Promoted enterprise master data into `HUB.Core.Data.HubDbContext` (`hub_jobs`, `hub_users` + `MySql.EntityFrameworkCore` & Live JSON persistence), launched **Global Job Log (`/HubJobs`)** and **Global User Log (`/HubUsers`, HR/IT/DevAdmin)**, and promoted **AlstarHUB Data Studio (`/DataStudio`, IT/DevAdmin)** across the portal rail to manage all 11 global and module tables. Added `JobNumberNormalizer` enforcing strictly **6-digit `JobNumber`** (`251078`, zero trailing suffix letters) paired with `OrderSuffix`/`RegionSuffix` (`C` = Shep N/S/Fulton, `L` = Leduc, `A` = Alberta, `B` = BC, `S` = Saskatchewan, `U` = United States, `Z` = Internal). Upgraded `SpreadsheetImportEngine` from the real `ALSTAR JOB BOARD` (737-row Row-2 header + Shop/Field pair merge) and `Materials Master Log` (6,403-row) CSV schemas to ignore trailing `FALSE` checkbox rows, scrub `#REF!`/`40:34:00`/`251078C0435` values, and reject incomplete `ExpectedOrders`/`Structural` rows with itemized `RejectedRows` feedback (**ADR-005**).

### Entry #12 — Ordering Dashboard Multi-Load-Type Selection, Separate PM/Notes, Job+PO VISTA BOM Auto-Sync & Cross-Log Tag Palette
- **Commits:** `fc39f18` → current push (2026-12-10)
- **Builds On:** Entry #06 (`OrderingDashboard`, `OrderingLog`, `ReceivingLog`), Entry #08 (dual-theme UI polish), and Entry #11 (`JobNumberNormalizer` 6-digit integrity).
- **Summary:** Upgraded `OrderingDashboard` to support multi-select `.alstar-load-chip-group` load types, removed obsolete `Long Lead` tags/checkboxes and manual BOM line entry forms (replacing them with `LoadVistaBomForJobAndPo` in `ShipmentImportService` wired into `OrderingLogController.AcceptShipment` and `ReceivingLogController.ApproveShipment`/`InspectionData`, strictly scoped by both 6-digit `JobNumber` and normalized `PoNumber`), and separated `ProjectManager`, `RequestedBy`, `DriveLink`, and `Notes` in the Manage Order modal. Introduced shared `LoadTypeTagHelper` + dual-theme `.alstar-load-tag` / `.lt-*` palettes across all logs (`OrderingDashboard`, `OrderingLog`, `ReceivingLog`, `AuditLog`, `InventoryLog`, `KittingLog`, `Shipping`), and reconciled pulled Inspection Log clutter-reduction, integer `AffectedLineNumber` (`InspectionError`), and combobox updates (`fc39f18`–`369193c`).

## 5. Complete Chronological Git Push & Commit Ledger (Auto-Updated on Push)

Below is every commit pushed onto the active integration lineage (`Redesign_v2_MVC`), compiled automatically from repository commit messages so architectural decisions, fixes, and feature rollouts remain permanently traceable.

### 2026-09-28 — Commit e303e79 (sera-alstar)
**Initial commit**


### 2026-09-30 — Commit 25dd1d7 (Aaron Victoria)
**Initialize ASP.NET Core 10 Razor Pages webapp with EF Core local test data**


### 2026-09-30 — Commit c4d6fb0 (Aaron Victoria)
**Update Index.cshtml with Materials inventory table and live search UI**


### 2026-09-30 — Commit b8b8a80 (Aaron Victoria)
**Update MaterialItem model and Razor UI to track QC receiving fields from packing slips**


### 2026-09-30 — Commit 84b8142 (Aaron Victoria)
**Redesign frontend into HubSpot-style CRM with slide-out drawer, view tabs, and bulk actions**


### 2026-10-05 — Commit cf79ca6 (Aaron Victoria)
**Wire up interactive table filtering, slide-out drawer, bulk actions, and CSV export**


### 2026-10-05 — Commit 784679a (Aaron Victoria)
**feat: Add Ordering Log view for expected shipments with 3-day window and CSV data import**


### 2026-10-06 — Commit 6b8f4fd (Aaron Victoria)
**Implement yard landing check-in and receiving log with load type grouping and admin verification queue**


### 2026-10-06 — Commit b2202e4 (Aaron Victoria)
**Fix ReceivingLogEntry reference, seed test data from MML - RecLog2.csv, and enrich receiving drawer**


### 2026-10-08 — Commit e9975da (Sera Vallee)
**removed unused nav, added searchable job drop down**


### 2026-10-08 — Commit dd8a966 (Sera Vallee)
**add sorting on table columns**


### 2026-10-08 — Commit 6f6ed88 (sera-alstar)
**Merge pull request #1 from sera-alstar/RecLogFilter**
add sorting on table columns

### 2026-10-10 — Commit e448b61 (Aaron Victoria)
**Enhance inspection modals with mobile responsive cards, touch steppers, and remove broken JP key test entries**


### 2026-10-15 — Commit 0cb116e (Sera Vallee)
**moved queue and remove  groups**


### 2026-10-28 — Commit 8839627 (Sera Vallee)
**add sort order**


### 2026-11-02 — Commit 521b34b (Sera Vallee)
**add shipment qol**


### 2026-11-02 — Commit 509e546 (sera-alstar)
**Merge pull request #2 from sera-alstar/feature/initial-project-setup**
Initial frontend

### 2026-11-12 — Commit cd1564e (Sera Vallee)
**Made changes to error log and inspection modals**


### 2026-11-12 — Commit 9afe2c0 (Sera Vallee)
**added shipping page**


### 2026-11-12 — Commit 29978ed (sera-alstar)
**Merge pull request #3 from sera-alstar/ErrorLogShipmentLog**
Error log shipment log

### 2026-11-20 — Commit 007110d (Aaron Victoria)
**Configure 5-agent swarm scope rules and progressive-disclosure skills**


### 2026-11-20 — Commit 4830e47 (Aaron Victoria)
**chore: add shared cross-log model contracts, InventoryLog nav tab, and xUnit test harness**


### 2026-11-21 — Commit 393c641 (Aaron Victoria)
**feat(ordering-log): verify pipeline, fix pastdue filter and load badges, add unit tests**


### 2026-11-21 — Commit 482263a (Aaron Victoria)
**feat(receiving-log): cross-log handoffs for quarantine material, error metadata, and expected order status**


### 2026-11-21 — Commit 396f740 (Aaron Victoria)
**Implement 3-stage Error Log workflow, horizontal routing, and automatic Quarantine inventory sync**


### 2026-11-21 — Commit 8426b21 (Aaron Victoria)
**feat(inventory-log): implement InventoryImportService, dual-tab InventoryLog page, multi-select BOL workflow, and unit tests**


### 2026-11-21 — Commit 249d700 (Aaron Victoria)
**feat(shipping-log): outgoing shipments queue, itemized BOL builder, digital signature pad, multi-copy manifest print, and unit tests**


### 2026-11-21 — Commit def9de9 (Aaron Victoria)
**Merge branch 'swarm-receiving-log-2ff25c0c' into Refinements_v1**


### 2026-11-21 — Commit c57d6ae (Aaron Victoria)
**Merge branch 'swarm-error-log-8286e6d6' into Refinements_v1**


### 2026-11-21 — Commit 1f95ff7 (Aaron Victoria)
**Merge branch 'swarm-inventory-log-7d9d0042' into Refinements_v1**


### 2026-11-21 — Commit 9deda93 (Aaron Victoria)
**Merge branch 'swarm-shipping-log-133c9261' into Refinements_v1**


### 2026-11-21 — Commit c2e4713 (Aaron Victoria)
**feat: integrate 5-log swarm modules, seed full 251078 inventory ledger, and add cross-log E2E tests**


### 2026-11-21 — Commit 219a62a (Aaron Victoria)
**feat: add 4-yard domain contracts, dev-only user persona switcher, and multi-yard seed distribution**


### 2026-11-21 — Commit 179239f (Aaron Victoria)
**feat(receiving-log): multi-yard persona scoping, inter-yard transfer receipt, and outbound clearance**


### 2026-11-21 — Commit 9501f07 (Aaron Victoria)
**feat(ordering-log): multi-yard persona scoping, inter-yard BOL pre-hydration, and XSS/nullability hardening**


### 2026-11-21 — Commit 2caf616 (Aaron Victoria)
**Add bi-directional multi-yard error visibility, yard-scoped quarantine sync/release, and XSS/reconcile hardening**


### 2026-11-21 — Commit 0101595 (Aaron Victoria)
**feat(inventory-log): add multi-yard persona scoping, 3-tab outbound/kitting ledger, and BOL staging rule**


### 2026-11-21 — Commit d60cd58 (Aaron Victoria)
**feat(shipping-log): multi-yard closed loop, persona scoping, driver signature handoff, and Hydrogen review**


### 2026-11-21 — Commit 479dae0 (Aaron Victoria)
**Merge branch 'swarm-receiving-log-2ff25c0c' into Refinements_v1**


### 2026-11-21 — Commit 54cd9e8 (Aaron Victoria)
**Merge branch 'swarm-error-log-8286e6d6' into Refinements_v1**


### 2026-11-21 — Commit 6381893 (Aaron Victoria)
**Merge branch 'swarm-inventory-log-7d9d0042' into Refinements_v1**


### 2026-11-21 — Commit f34db42 (Aaron Victoria)
**Merge branch 'swarm-shipping-log-133c9261' into Refinements_v1**


### 2026-11-21 — Commit 903a04e (Aaron Victoria)
**test: verify full 4-yard closed loop, persona isolation, and kitting exits end-to-end**


### 2026-11-21 — Commit 785b334 (Aaron Victoria)
**fix: use explicit DI factory for UserPersonaService to resolve ServiceProvider constructor ambiguity**


### 2026-11-21 — Commit ab5be1f (Aaron Victoria)
**fix: reset seeded entity IDs in DbInitializer to prevent EF InMemory tracking conflicts**


### 2026-11-21 — Commit e1af554 (Aaron Victoria)
**security: add SQL precision/indexes, UrlSafetyHelper, antiforgery, least-privilege prod persona, and deterministic seeding**


### 2026-11-21 — Commit 45633de (Aaron Victoria)
**Harden ErrorLog yard mutation authorization and Quarantine inventory integrity**


### 2026-11-21 — Commit 3028871 (Aaron Victoria)
**fix(ordering-log): Carbon audit cross-yard auth, partial delta, CSRF/photo/URL safety, and BOL004 UI polish**


### 2026-11-21 — Commit 7c139c4 (Aaron Victoria)
**fix(inventory-log): resolve Carbon Audit findings (#1, #4, #6, #7, #9, #10, #11)**


### 2026-11-21 — Commit 63f656f (Aaron Victoria)
**fix(receiving-log): carbon audit hardening for auth, partial outbound split, shortages, and CSRF/URL safety**


### 2026-11-21 — Commit e9f42ad (Aaron Victoria)
**fix(shipping-log): carbon audit hardening for origin-yard auth, draft staging, stock validation, CSRF, XSS, CSV, and regression tests**


### 2026-11-21 — Commit cf4e1e0 (Aaron Victoria)
**Merge branch 'swarm-receiving-log-2ff25c0c' into Refinements_v1**


### 2026-11-21 — Commit 92afa72 (Aaron Victoria)
**Merge branch 'swarm-error-log-8286e6d6' into Refinements_v1**


### 2026-11-21 — Commit 803f98c (Aaron Victoria)
**Merge branch 'swarm-inventory-log-7d9d0042' into Refinements_v1**


### 2026-11-21 — Commit 19d5edb (Aaron Victoria)
**Merge branch 'swarm-shipping-log-133c9261' into Refinements_v1**


### 2026-11-21 — Commit b88a0b9 (Aaron Victoria)
**test: verify partial inter-yard receipt outbound splitting and remaining delta hydration end-to-end**


### 2026-11-21 — Commit 2155f0b (Aaron Victoria)
**feat(scope): add global Client->Job cascading selector, /scope/switch, and multi-client seed data**


### 2026-11-21 — Commit 79d7db4 (Aaron Victoria)
**Add global Client/Job scope filtering and clickable column-header sorting to ErrorLog**


### 2026-11-21 — Commit 2036524 (Aaron Victoria)
**feat(shipping-log): global Client -> Job cascading scope and clickable column-header sorting**


### 2026-11-21 — Commit 245ca80 (Aaron Victoria)
**feat(receiving-log): global Client-Job scoping and clickable column-header sorting**


### 2026-11-21 — Commit d9bb07c (Aaron Victoria)
**feat(ordering-log): global Client->Job scoping and clickable server-side column sorting**


### 2026-11-21 — Commit d215de8 (Aaron Victoria)
**feat(inventory-log): interactive Pipeline Home graph, per-SKU KPIs, client/job scoping, and clickable column sorting**


### 2026-11-21 — Commit 404fffa (Aaron Victoria)
**Merge branches 'swarm-error-log-8286e6d6', 'swarm-shipping-log-133c9261', 'swarm-receiving-log-2ff25c0c', 'swarm-order-log-7e5a04cc' and 'swarm-inventory-log-7d9d0042' into Refinements_v1**


### 2026-11-21 — Commit eafdb14 (Aaron Victoria)
**feat(redesign-v2): Industrial Precision shell, dual theme, collapsible rail, mobile bottom nav, Ctrl+K search, and Heat # traceability drawer**


### 2026-11-21 — Commit 03f7b1e (Aaron Victoria)
**feat(shipping-log): Redesign_v2 Phase 2 compact dispatch ribbon, mobile field cards, Gatehouse Kiosk signature modal, scan-code print badge, and dual theme polish**


### 2026-11-21 — Commit 7851230 (Aaron Victoria)
**feat(ordering-log): Redesign_v2 compact KPI strip, mobile field cards, and 1-tap staging chips**


### 2026-11-21 — Commit 4fc0049 (Aaron Victoria)
**Redesign_v2 Phase 2: ErrorLog compact stage ribbon, mobile field cards, Heat # traceability, and dual-theme CSS**


### 2026-11-21 — Commit 3a5b3bb (Aaron Victoria)
**feat(receiving-log): Redesign_v2 QA MTR release, metric strip, mobile cards, and dark theme**


### 2026-11-21 — Commit 110706f (Aaron Victoria)
**feat(inventory-log): Redesign_v2 Industrial Precision dual-theme, My Court strip, responsive cards, and Heat # traceability**


### 2026-11-21 — Commit 0ac2493 (Aaron Victoria)
**Merge branches 'swarm-shipping-log-133c9261', 'swarm-order-log-7e5a04cc', 'swarm-error-log-8286e6d6', 'swarm-receiving-log-2ff25c0c' and 'swarm-inventory-log-7d9d0042' into Redesign_v2**


### 2026-11-21 — Commit 33c58c3 (Aaron Victoria)
**fix(redesign-v2): sticky bottom pipeline inspector, responsive wrapping topbar bubbles, and viewport-fit adaptive tables**


### 2026-11-29 — Commit 4762049 (Aaron Victoria)
**feat(catalog): add ActiveJobsCatalog parsing all 25 MTS Active Jobs and wire UserPersonaService across all 7 clients**


### 2026-11-29 — Commit 99b2a9e (Aaron Victoria)
**feat(ordering-log): add OrderingMockDataSeeder for 25 active jobs across 4 yards and 7 clients**


### 2026-11-29 — Commit 50d3619 (Aaron Victoria)
**feat(shipping-log): infer true ClientName on inter-yard ExpectedOrders, add ShippingMockDataSeeder, and expand ShippingLogTests**


### 2026-11-29 — Commit ce0eca7 (Aaron Victoria)
**Add ErrorLogMockDataSeeder across all 25 ActiveJobsCatalog jobs and expand ErrorLogTests**


### 2026-11-29 — Commit 699b2c6 (Aaron Victoria)
**feat(receiving-log): add ReceivingMockDataSeeder for all 25 active jobs and harden JobNumber preservation**


### 2026-11-29 — Commit a9d6b7c (Aaron Victoria)
**feat(inventory-log): fix inter-yard outbound rollup and add 25-job InventoryMockDataSeeder**


### 2026-11-29 — Commit a769001 (Aaron Victoria)
**Merge branches 'swarm-order-log-7e5a04cc', 'swarm-shipping-log-133c9261', 'swarm-error-log-8286e6d6', 'swarm-receiving-log-2ff25c0c' and 'swarm-inventory-log-7d9d0042' into Redesign_v2**


### 2026-11-29 — Commit 8cd1908 (Aaron Victoria)
**feat(seed,e2e): wire all 25 active jobs mock data into DbInitializer and verify 64->54->Shipped 10 lifecycle across all personas**


### 2026-11-29 — Commit e362190 (Aaron Victoria)
**fix(audit): resolve cross-client BOM collisions, harden /api/traceability multi-heat & scope filtering, backfill LinkedErrorId**


### 2026-11-29 — Commit 14973db (Aaron Victoria)
**fix(receiving-log): seed completed AOxx.BOL105 inter-yard receipt bundle in ReceivingMockDataSeeder**


### 2026-11-29 — Commit 681985d (Aaron Victoria)
**fix(shipping-log): seed all 25 active jobs and enforce job-scoped stock validation & BOL stock picker**


### 2026-11-29 — Commit e0080cb (Aaron Victoria)
**fix(inventory-log): job-isolate group keys, align Index KPIs and quarantine showcase jobs**


### 2026-11-29 — Commit a095d4d (Aaron Victoria)
**Remediate Carbon audit: match PoLineNumber=2 from draft JSON, drop unlanded BOL101-104 errors, claim all Quarantine rows, and job-scope ComputeAvailableOnHandAsync**


### 2026-11-29 — Commit 10b9d8c (Aaron Victoria)
**Merge branches 'swarm-receiving-log-2ff25c0c', 'swarm-shipping-log-133c9261', 'swarm-inventory-log-7d9d0042' and 'swarm-error-log-8286e6d6' into Redesign_v2**


### 2026-11-30 — Commit 9ed6635 (Aaron Victoria)
**Phase 1: 17 personas, 23 canonical yard locations, KittingLog models & KittingSyncService**


### 2026-11-30 — Commit 08aec1b (Aaron Victoria)
**Apply Carbon Pass 1 custody & location roundtrip fixes**


### 2026-11-30 — Commit 4733a5d (Aaron Victoria)
**feat(ordering-log): enforce 23 canonical staging locations with conditional detail and 17-persona floor access**


### 2026-11-30 — Commit 5df0f6f (Aaron Victoria)
**feat(receiving-log): enforce 23 canonical yard locations and Floor vs Admin-only custody-exit gates**


### 2026-11-30 — Commit ae16de1 (Aaron Victoria)
**test(receiving-log): update double-approval fixture bin to canonical Warehouse Bin: 1A11**


### 2026-11-30 — Commit 42913ea (Aaron Victoria)
**Enforce 17-persona floor vs admin custody-exit gate and 23 canonical yard locations on ErrorLog quarantine release**


### 2026-11-30 — Commit 32378fe (Aaron Victoria)
**feat(inventory-log): add Amazon Pick List Cart, Admin-only kitting custody gate, and active Kitting Log on Pipeline Home**


### 2026-11-30 — Commit 057b991 (Aaron Victoria)
**Implement KittingLog reverse-receiving workbench, mock seeder, and scoped tests**


### 2026-11-30 — Commit 05e340e (Aaron Victoria)
**Fix EF Core navigation fixup bug on new Admin-added lines in AdminEditPickListAsync**


### 2026-11-30 — Commit ec35406 (Aaron Victoria)
**Shipping: Pick List creator, live Admin editor, 23 canonical staging locations, and custody-exit authorization**


### 2026-11-30 — Commit 089c03a (Aaron Victoria)
**Wire KittingMockDataSeeder and pass 160/160 multi-persona E2E & Pick List tests**


### 2026-11-30 — Commit 3410b7a (Aaron Victoria)
**Apply Carbon Pass 2 remediations and regression tests (163/163 pass)**


### 2026-11-30 — Commit bef8837 (Aaron Victoria)
**fix(locations): canonicalize yard staging/storage locations and add bi-directional column sorting to KittingLog**


### 2026-11-30 — Commit 4f725f6 (Aaron Victoria)
**Exclude origin yard from target yard on inter-yard BOL and Pick List transfers**


### 2026-11-30 — Commit 2bffaa1 (Aaron Victoria)
**Make pick list load type required, leave type and priorities blank initially, add format placeholders**


### 2026-11-30 — Commit 16eb6dd (Aaron Victoria)
**Update active integration branch to Redesign_v2 in AGENTS.md**


### 2026-12-03 — Commit 154097a (Aaron Victoria)
**feat(redesign-v2): Reporting Dashboard landing page, Audit Log & PDFs, Ordering Dashboard, Dev Database Studio, Custom Fields, and Google Sheets Live Sync**
- Promote ReportingDashboard (/) as initial landing page and move PipelineBreakdown (/PipelineBreakdown) into Developer nav
- Add AuditLog (QA/Admin pressure split, PDF upload/viewer, VISTA export), OrderingDashboard, and relational FK wiring
- Enforce 3-tier fixed-colgroup responsive layouts and descriptive Shipping action buttons
- Add Dev-only Database Studio, custom DB fields, skipped Do Not Import columns, Corporate Google OAuth 2.0, and incremental Google Sheets sync with schema-drift auto-pause
- Add 6 test suites covering all modules (222 passing tests)


### 2026-12-03 — Commit 88e4d4f (Aaron Victoria)
**feat(mvc): convert Redesign_v2 to AlstarHUB Modular MVC (HUB.Core + HUB.Modules.Materials) with MySQL support**
- Port all 11 modules from Razor Pages into HUB.Modules.Materials RCL (IHUBModule) using ASP.NET Core MVC Controllers, ViewModels, and Views
- Enforce MySQL (MySql.EntityFrameworkCore) with explicit DECIMAL(18,4) precision and materials_* snake_case tables via ApplyModuleTableNamingConvention('materials'); zero SQLite references
- Preserve ReportingDashboard landing page (/), PipelineBreakdown Dev guide (/PipelineBreakdown), AuditLog (QA/Admin pressure split + PDF upload + VISTA export), OrderingDashboard, 3-tier responsive UI, Dev-only Database Studio, Custom Fields, and Google Sheets Live Sync
- Add/adapt MvcControllerTestAdapters and SharedContractSmokeTests covering all 11 MVC Controllers (226/226 passing tests)


### 2026-12-03 — Commit fb646c9 (Sera Vallee)
**removed sqlite reference in guide**


### 2026-12-04 — Commit 2f810f3 (Aaron Victoria)
**feat(hub-portal): add AlstarHUB Employee Dashboard homepage and two-tier contextual module navigation**
- Add HubHomeController (/), HubPortalViewModel, Views/HubHome/Index.cshtml, and alstar-hub.css with IModuleRegistry discovery, sibling module previews, HRIS ticker, Timeclock telemetry (/api/timeclock-status), and live IHUBModule KPI widgets
- Update _Layout.cshtml with AlstarHUB + Modules flyout and contextual sidebar switching (AlstarHUB Portal <-> Materials & Logistics contextual sidebar)
- Release [HttpGet('/')] on ReportingDashboardController so Materials stays drop-in portable as an RCL and opens at /ReportingDashboard from the HUB card
- Add HUB portal contract & discovery unit tests (227/227 passing)


### 2026-12-04 — Commit e9211ee (Aaron Victoria)
**Fix collapsed sidebar centering, brand/toggle overlap, and HRIS antenna hover flyout**


### 2026-12-04 — Commit 68fd0ee (Aaron Victoria)
**Scope AlstarHUB module dashboard and test personas by user role**


### 2026-12-04 — Commit a6c5d02 (Aaron Victoria)
**Widen expanded sidebar and allow clean wrapping so titles fit within column**


### 2026-12-04 — Commit 2a2998b (Aaron Victoria)
**Add Priority 1 agent skills, MVC scope matrix, and baseline ADRs**


### 2026-12-05 — Commit 5b4c9e6 (Aaron Victoria)
**Add NotebookLM live Google Docs source pack and sync automation**


### 2026-12-05 — Commit 73fb777 (Aaron Victoria)
**Entry #10: Add AlstarHUB Ecosystem Playbook, Live Dev Journal ([05]), and automatic git pre-push NotebookLM sync**


### 2026-12-05 — Commit 27c29d9 (Aaron Victoria)
**Keep NotebookLM Bundles 01-04 hash-stable so pre-push only syncs changed docs**


### 2026-12-06 — Commit e9ad6d9 (Aaron Victoria)
**Entry #11 (ADR-005): Global AlstarHUB Job & User Logs, Promoted Data Studio, 6-Digit Job # Validation & Smart CSV Rejection**


### 2026-12-07 — Commit cea85a2 (Aaron Victoria)
**Protect Live DB dev-admin account & hide mock personas in Live mode (Refines Entry #11 / ADR-005)**


### 2026-12-07 — Commit b7ef5bd (Sera Vallee)
**Merge branch 'Redesign_v2_MVC' of https://github.com/sera-alstar/MaterialsAlstar into Redesign_v2_MVC**


### 2026-12-07 — Commit c7ac45c (Aaron Victoria)
**Restore original topbar & dropdown UI style while driving user list from HubUsers (Refines Entry #11)**


### 2026-12-08 — Commit fc39f18 (Sera Vallee)
**edit to the inspection log to reduce clutter**


### 2026-12-08 — Commit 3ed370e (Sera Vallee)
**removed verbose error messages**


### 2026-12-08 — Commit 9b7a0c1 (Sera Vallee)
**fixed missing refs**


### 2026-12-08 — Commit 94dfc13 (Sera Vallee)
**changed error AffectedLineNumber to int instead of string**


### 2026-12-09 — Commit 369193c (Sera Vallee)
**fix comboboxes in inspection modal**
