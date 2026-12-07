# ADR-004: Role-Based AlstarHUB Module Visibility & Intra-Module Custody Gates

## Status
Accepted (Baseline — Active on `Redesign_v2_MVC`)

## Date
2026-12-04

## Context
AlstarHUB serves distinct corporate groups — Developers/IT, HR & Payroll, Estimating & Accounts Payable, Shop Fabrication, Upstream SCM/PM/Drafting, QA Lead, Yard Admins, and Yard Floor personnel (Unloaders, Receivers, Kitters). Exposing all departmental modules or unguarded Materials custody transitions creates both UX clutter and operational/compliance risk (e.g., releasing un-audited pressurized materials or bypassing Yard Admin dispatch sign-off).

## Decision
Enforce two complementary authorization layers in `UserPersonaService` and `Program.cs`:
1. **Portal-Level Module Visibility (`CanAccessHubModule`):**
   - `DevAdmin` / `IT` see all AlstarHUB modules; Materials roles (`Admin`, `Unloader`, `Receiver`, `Kitter`, `SCM`, `PM`, `Drafting`, `QA`) see **Materials & Logistics** only; `HR` / `Payroll` see **Administration & Governance** only; `Estimating` / `AccountsPayable` see **Estimating & Proposals** only; `Fabrication` sees **Shop Fabrication** only.
   - Direct requests to `/ReportingDashboard` or operational Materials routes by non-Materials roles redirect to `/` (`403` for non-GET/HEAD requests).
2. **Intra-Module Materials Custody & Quality Gates:**
   - **Floor Ops (`CanPerformFloorOps`):** Shared across Unloader, Receiver, Kitter, and Admin within their assigned yard; denied to Upstream/QA/Non-Materials roles.
   - **Custody Exit Gate (`CanApproveDepartmentExit`):** Only `Admin` (within yard) or `DevAdmin` can finalize custody exits (Driver BOL dispatch, Assembly, Fab, Hydro, Subcontractor).
   - **Pressurized QA/MTR Gate (`CanApproveQaAudit`):** Only `QA Lead` or `DevAdmin` can release pressurized items (`Approved - Pending QA` -> VISTA).
   - **Dev-Only Guard (`PersonaForbidAuthenticationHandler`):** `IsDevAdmin` failure returns clean `HTTP 403 Forbidden` via the registered `AlstarPersona` auth scheme without throwing missing-scheme `500` errors.
3. **Production Least-Privilege Fallback:** In non-Development environments, the persona switcher is disabled and unauthenticated/yard-only claims resolve strictly to `shep-north-unloader` (or `<yard>-unloader`), never `dev-admin`.

## Alternatives Considered
- **UI-only hiding of module cards/buttons:** Rejected because direct URL navigation or raw POST requests could bypass hidden controls.
- **Single flat Admin/User boolean:** Rejected because Materials Admins cannot sign off pressurized QA MTRs, and QA Lead / Upstream SCM cannot execute yard floor picks.

## Consequences
- Every new hub module or Materials mutation endpoint must declare both its `CanAccessHubModule` category and specific operational gate (`CanPerformFloorOps`, `CanApproveDepartmentExit`, `CanApproveQaAudit`, or `IsDevAdmin`).
- Development-mode test personas (`hr-specialist`, `payroll-specialist`, `estimating-lead`, `accounts-payable`, `shop-fab`) allow live testing across all department roles while staying locked down in non-Development builds.
