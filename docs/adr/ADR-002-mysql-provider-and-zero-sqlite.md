# ADR-002: Strictly MySQL (`MySql.EntityFrameworkCore`) + InMemory Test Fallback — Zero SQLite

## Status
Accepted (Baseline — Active & Mandatory)

## Date
2026-12-04

## Context
Legacy Razor Pages prototypes and several standard `.NET` templates default to `Microsoft.EntityFrameworkCore.Sqlite` for local development. However, the AlstarHUB enterprise ecosystem (`AlstarHUB_Module_Developer_Guide.md` v2.4) standardizes on centralized **MySQL** (`alstarhub_db`) in staging and production, and SQLite's relaxed typing (lack of strict `DECIMAL(18,4)` enforcement and differing DDL locking semantics) previously introduced behavioral drift and SQLite dependency leaks.

## Decision
1. Production/staging persistence uses **`MySql.EntityFrameworkCore`** configured via `MaterialsConnection` or `DefaultConnection` (`Server=...`) with explicit **`DECIMAL(18,4)`** precision on all decimal properties (`ApplyModuleTableNamingConvention` + `OnModelCreating`).
2. Local/automated unit testing without a MySQL server falls back **only** to **EF Core InMemory** (`UseInMemoryDatabase`) backed by `DatabaseModeService` (`TEST` vs `LIVE` persistence snapshots in `App_Data/`).
3. **SQLite is strictly prohibited** (`UseSqlite`, `Microsoft.EntityFrameworkCore.Sqlite`, and `.db` file connection strings must never exist in packages, code, or configuration).

## Alternatives Considered
- **Local SQLite (`Data Source=...`):** Rejected due to explicit engineering standard, deployment parity drift from MySQL, and risk of reintroducing SQLite packages into `HUB.Modules.Materials`.
- **Requiring live MySQL for every unit test:** Rejected because CI/local unit tests must execute deterministically in seconds without external DB setup; live MySQL smoke checks handle schema verification.

## Consequences
- Schema initialization uses `RelationalDatabaseCreator.Exists()` / `CreateTables()` with idempotent fallback so existing MySQL tables are respected without destructive resets.
- Any automated schema/contract test suite asserts `db.Database.ProviderName` selects `MySql` when `Server=` is configured and `Microsoft.EntityFrameworkCore.InMemory` otherwise — never `Sqlite`.
