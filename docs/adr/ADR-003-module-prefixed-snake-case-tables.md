# ADR-003: Module-Prefixed Snake-Case Table Naming (`materials_*`)

## Status
Accepted (Baseline — Active on `Redesign_v2_MVC`)

## Date
2026-12-04

## Context
Multiple AlstarHUB modules (`ITHelpdesk`, `Administration`, `Estimating`, `Fabrication`, `Materials`) share a single enterprise MySQL schema (`alstarhub_db`). Unprefixed EF Core table names (such as `AuditLogs`, `Items`, `Errors`, or `Users`) risk table-name collisions across modules and break cross-platform MySQL case-sensitivity conventions between Windows development and Linux database servers.

## Decision
Enforce `<modulename>_<tablename>` lowercase `snake_case` table naming globally in `HUB.Core.Extensions.ModelBuilderExtensions.ApplyModuleTableNamingConvention("materials")`:
- All `HUB.Modules.Materials` entities map cleanly to `materials_items`, `materials_expected_orders`, `materials_receiving_logs`, `materials_inspection_lines`, `materials_inspection_errors`, `materials_bills_of_lading`, `materials_bol_line_items`, `materials_kitting_logs`, and `materials_kitting_lines`.
- All decimal quantities and currency/metric columns specify `HasPrecision(18, 4)` inside `AppDbContext.OnModelCreating`.

## Alternatives Considered
- **Separate MySQL databases/schemas per module:** Rejected because cross-module reporting (`core_projects` joins and unified backups in AlstarHUB) runs cleaner inside one `alstarhub_db` catalog with strict prefix namespacing.
- **EF Core default PascalCase table names:** Rejected due to MySQL Linux `lower_case_table_names` friction and name collision risk with sibling modules.

## Consequences
- Every new `DbSet<T>` added to `AppDbContext` automatically receives the `materials_` prefix when `ApplyModuleTableNamingConvention("materials")` runs at the end of `OnModelCreating`.
- `SharedContractSmokeTests.AlstarHub_AppDbContext_EnforcesMaterialsSnakeCaseTableNamingConvention` fails immediately if any entity bypasses the lowercase `materials_` convention or omits `(18, 4)` decimal precision.
