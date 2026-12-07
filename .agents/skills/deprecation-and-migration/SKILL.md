---
name: deprecation-and-migration
description: >-
  Manages additive-only schema evolution, MySQL zero-downtime transitions, Razor-to-MVC RCL
  parity, and Adam.md integration cleanup without breaking shared model contracts. Use when
  evolving Models/*.cs, AppDbContext, DatabaseSchemaCatalog, or retiring legacy Razor patterns.
---

# Deprecation and Migration (`.NET 10` / MySQL / RCL)

## Overview
Code is a liability, and Hyrum's Law means other modules and imported JSON/CSV datasets depend on every public property on `ExpectedOrder`, `ReceivingLogEntry`, `InspectionLineItem`, `InspectionError`, `MaterialItem`, `BillOfLading`, and `KittingLogEntry`. Every schema, model, or route transition uses expand-and-contract steps cleanly compatible with MySQL and `Adam.md`.

## When to Use
- Adding or retiring fields on `HUB.Modules.Materials/Models/*.cs` or `AppDbContext`.
- Porting features between `Redesign_v2` (Razor), `Redesign_v2_MVC` (`HUB.Modules.Materials`), and `Adam.md`.
- Migrating ad-hoc data structures into `CustomFieldsJson` or `materials_*` snake_case MySQL tables.
- Cleaning up legacy query URLs (`?handler=<Action>`) or superseded artifacts safely.

## Process

### 1. Expand-and-Contract Rule (Additive First, Destructive Last & Alone)
1. **Additive First:** Add new nullable or safely defaulted C# properties (e.g., `public string StageLocation { get; set; } = string.Empty;`) with matching `DECIMAL(18,4)` / length config in `AppDbContext.OnModelCreating`. Never rename, delete, or alter existing public property types while any caller, test, or LiveDB snapshot reads them.
2. **Preserve JSON Snapshots:** When updating `LiveDatabasePersistenceService` snapshots or custom columns, utilize `CustomFieldsJson` (`CustomFieldHelper`) or backward-compatible deserialization defaults so existing `App_Data/*.json` data loads with zero crashes.
3. **Dual-Path / Middleware Shims:** Preserve route shims (such as `?handler=<Action>` middleware in `Program.cs` or `UrlSafetyHelper` normalization) until every link, JS `fetch()`, and test uses MVC controller/action routes.
4. **Destructive Last & Alone:** Only remove dead helpers/views in an isolated cleanup commit after searching the full repo (`Select-String`) to confirm zero references remain.

### 2. MySQL & Zero-SQLite Parity Rules
- Enforce `materials_<snake_case>` via `modelBuilder.ApplyModuleTableNamingConvention("materials")`.
- Confirm idempotent table initialization (`EnsureTablesCreated`) works safely when tables already exist in `alstarhub_db`.
- Explicitly reject any SQLite package reference, `UseSqlite`, or `Data Source=*.db` string during migration reviews.

### 3. Branch Discipline (`Redesign_v2` → `Redesign_v2_MVC` → `Adam.md`)
- Document any new service registration, cookie name, or table prefix required by the AlstarHUB host so merging into `Adam.md` stays self-contained inside `HUB.Modules.Materials`.

## Common Rationalizations
| Excuse | Rebuttal |
| :--- | :--- |
| "Nobody uses that old `MaterialItem` property anymore, I'll rename it." | Other log modules, `DbInitializer`, `InventoryImportService`, or tests bind directly to it (`AGENTS.md` Rule 5 / ADR-001). |
| "I'll test locally with SQLite quickly before switching to MySQL." | SQLite is prohibited (`ADR-002`) and hides MySQL `DECIMAL(18,4)` / DDL behaviors; use `UseInMemoryDatabase` or MySQL. |

## Red Flags
- Deleting or retyping existing public properties on `HUB.Modules.Materials/Models/*.cs`.
- Introducing a new entity without `ApplyModuleTableNamingConvention("materials")` coverage.
- Leaving Razor-only `/Pages` links hardcoded inside MVC views.

## Verification
```powershell
dotnet build MaterialsAlstar.slnx --no-restore
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build --filter FullyQualifiedName~SharedContractSmokeTests
```
