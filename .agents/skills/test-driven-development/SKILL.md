---
name: test-driven-development
description: >-
  Enforces .NET 10 / xUnit Red-Green-Refactor and "Prove-It" bug-fix testing across
  HUB.Modules.Materials controllers, services, and EF Core state. Use when implementing
  new business logic, fixing cross-log bugs, or modifying custody, audit, or quantity math.
---

# Test-Driven Development (`.NET 10` / xUnit)

## Overview
Tests prove behavior under real EF Core and MVC controller execution rather than optimism. Every bug fix starts by reproducing the failure in an xUnit test, and every feature drives clean separation between controllers, services, and `AppDbContext`.

## When to Use
- Implementing new controller actions, workflow transitions, or service rules in `HUB.Modules.Materials`.
- Fixing bugs across `OrderingLog`, `ReceivingLog`, `AuditLog`, `ErrorLog`, `InventoryLog`, `KittingLog`, or `Shipping`.
- Modifying `UserPersonaService`, `PressureClassificationService`, `KittingSyncService`, or `UrlSafetyHelper`.
- **When NOT to use:** Pure CSS tweaks or copy-only markdown updates with zero behavioral impact.

## Process

### 1. Discover & Unlock First
1. Check `manage_task` (`list`) and kill any running `dotnet run` web daemon before building so output DLLs are never file-locked.
2. Identify the owning test file (`OrderingLogTests.cs`, `ReceivingLogTests.cs`, `ErrorLogTests.cs`, `InventoryLogTests.cs`, `KittingLogTests.cs`, `ShippingLogTests.cs`, `AuditLogAndPressureTests.cs`, `CrossLogPipelineIntegrationTests.cs`, or `SharedContractSmokeTests.cs`).

### 2. Follow the TDD & "Prove-It" Cycle
- **Bug fixes ("Prove-It" Pattern):** Write a failing test first that reproduces the exact bug against a fresh `UseInMemoryDatabase($"Test_{Guid.NewGuid()}")` instance, confirm it fails for the expected reason, then fix production code.
- **New features (Red → Green → Refactor):**
  1. **RED:** Write the minimal failing xUnit `[Fact]` or `[Theory]` covering expected behavior and permission gates (`dev-admin`, yard `Admin`, `Unloader`, `Receiver`, `Kitter`, `qa-lead`, or HUB department roles).
  2. **GREEN:** Write the simplest clean implementation to pass the test (`DECIMAL(18,4)` safe math, additive model updates).
  3. **REFACTOR:** Remove duplicate logic while keeping tests **DAMP** (Descriptive And Meaningful Phrases — self-contained setup inside each test beats brittle shared fixtures).

### 3. AlstarHUB Testing Standards
- **Test real state over mocks:** Prefer real `AppDbContext` (`UseInMemoryDatabase`), real `UserPersonaService(personaId)`, `KittingSyncService`, and `ErrorLogService`. Mock only external HTTP/OAuth boundaries (e.g., `IGoogleSheetsApiAdapter`).
- **The Beyoncé Rule:** If an invariant matters (custody-exit gate, structural steel exclusion, `materials_*` snake_case tables, zero SQLite, UI table `<colgroup>` structure), put an automated test on it.
- **Assert both happy path and failure path:** Check that unauthorized roles receive `ForbidResult` / `403` / safe redirects rather than silent mutation.

## Common Rationalizations
| Excuse | Rebuttal |
| :--- | :--- |
| "I'll add the xUnit test after I get the UI working." | Post-hoc tests verify your assumptions instead of requirements and skip failure modes. |
| "This permission check is too small to test." | Role/custody bypasses (`Admin` vs `Unloader` vs `QA`) are our highest-risk bugs. Test them. |
| "The running `dotnet test` output got locked by Kestrel; I'll skip running it." | Kill the background daemon first via `manage_task`, build with `--no-restore`, and run tests for real. |

## Red Flags
- Editing shared test fixtures across unrelated test files.
- Reporting tests as passing after editing code without re-running `dotnet test`.
- Relaxing or deleting an existing assertion to make a modified feature pass without user confirmation.

## Verification
```powershell
dotnet build MaterialsAlstar.slnx --no-restore
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build --filter FullyQualifiedName~<ModuleTests>
# Before committing cross-cutting changes:
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build
```
