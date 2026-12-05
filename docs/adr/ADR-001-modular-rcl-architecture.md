# ADR-001: Modular Monolith & Standalone Materials RCL (`IHUBModule`)

## Status
Accepted (Baseline — Active on `Redesign_v2_MVC`)

## Date
2026-12-04

## Context
MaterialsAlstar originated as a standalone ASP.NET Core Razor Pages application on `Redesign_v2`. To embed cleanly inside the enterprise **AlstarHUB** host portal (`Adam.md`) alongside sibling department modules (IT Helpdesk, Administration & HRIS, Estimating, Shop Fabrication) without merge conflicts or host tight-coupling, the Materials domain needed clear module boundaries, MVC routing compatibility, and dynamic portal discovery.

## Decision
Structure the solution into three decoupled projects:
1. **`HUB.Core`** — Pure contracts (`IHUBModule`, `NavigationMenuItem`, `DashboardWidgetDefinition`), `ModelBuilderExtensions`, and `DynamicModuleDiscovery`.
2. **`HUB.Modules.Materials`** — Self-contained ASP.NET Core **Razor Class Library (RCL)** implementing `IHUBModule` (`MaterialsModule`), owning all 11 MVC Controllers, ViewModels, Views, Models, `AppDbContext`, and domain Services.
3. **`MaterialsAlstar` (AlstarHUB Host Shell)** — Minimal host (`Program.cs`, `HubHomeController`, `_Layout.cshtml`, shared static CSS/JS) that discovers modules dynamically via `DiscoverAndRegisterModules` and `MapDiscoveredModules`.

## Alternatives Considered
- **Monolithic merge directly into host folders (`Controllers/`, `Pages/`):** Rejected because direct file mixing causes high-conflict upgrades with `Adam.md` and prevents plug-and-play module enable/disable governance.
- **Separate microservices per department:** Rejected because AlstarHUB shares one enterprise MySQL database and synchronous cross-log transactions (`ExpectedOrder` → `ReceivingLog` → `MaterialItem` → `BillOfLading`) are simpler and safer in a modular monolith.

## Consequences
- `HUB.Modules.Materials` can be dropped into `Adam.md` or another AlstarHUB host with minimal host wiring.
- Business logic, EF models, and controllers must live in `HUB.Modules.Materials`, never in host-root `Controllers/` (which only owns `HubHomeController`).
- Model and contract changes in `HUB.Core` or shared `Models/*.cs` must remain additive and backward compatible.
