---
name: code-review-and-quality
description: >-
  Structured 5-axis code review (Correctness, Readability, RCL Architecture, Security,
  EF Core/MySQL Backend Performance) plus unbiased CLAIM-EXTRACT-DOUBT verification before
  committing or merging into Redesign_v2_MVC or Adam.md. Use before final PRs or risky diffs.
---

# Code Review and Quality (AlstarHUB 5-Axis Gate)

## Overview
Reviews catch subtle cross-log regressions, host coupling leaks into `HUB.Modules.Materials`, permission gaps, and EF Core query bottlenecks before code is committed or integrated into `Adam.md`.

## When to Use
- Reviewing multi-file changes before committing to `Redesign_v2_MVC` or preparing a merge into `Adam.md`.
- Auditing refactored controllers, new services, or `HUB.Core` contract changes.
- Running an adversarial verification pass (`CLAIM -> EXTRACT -> DOUBT -> RECONCILE`) on high-stakes logic via a fresh subagent.

## Process

### 1. Review Tests & Specs First
Read the diff's test changes and `AGENTS.md` / `docs/adr/*.md` rules before reading implementation files, checking whether tests assert real state transitions rather than tautologies.

### 2. Evaluate the Five Axes
1. **Correctness & Edge Cases:** Nullable safety, zero-quantity/partial-pick math (`DECIMAL(18,4)`), deleted/missing linked BOLs/receipts, structural steel exclusion, CNRL/client job scoping.
2. **Readability & Simplicity:** Small single-purpose methods, early returns, no duplicated business logic across controllers/seeders, preserved unrelated comments/docstrings.
3. **Architecture & RCL Decoupling (`Adam.md` Readiness):**
   - Domain controllers/models/services stay in `HUB.Modules.Materials`, never host `Controllers/` (except `HubHomeController`).
   - No SQLite references (`ADR-002`); lowercase `materials_*` table naming (`ADR-003`); additive-only `Models/*.cs` changes.
4. **Security & RBAC:** Server-side checks (`CanPerformFloorOps`, `CanApproveDepartmentExit`, `CanApproveQaAudit`, `CanAccessHubModule`, `IsDevAdmin`) + `UrlSafetyHelper` + antiforgery.
5. **EF Core & MySQL Backend Performance:**
   - **No N+1 queries:** Eager-load (`Include`) or batch-lookup linked `LineItems`, `ReceivingLogs`, and `InspectionErrors` instead of querying inside loops.
   - **Read-only tracking hygiene:** Use `.AsNoTracking()` on dashboard, reporting, and search projections.
   - **Bounded queries:** Filter/project before materializing large result sets; stream large CSVs rather than buffering strings.

### 3. Severity Labels & Unbiased Adversarial Review
Label every finding strictly: **`[Critical]`** (security/data loss/contract break — must fix), **`[Required]`** (bug/RCL leak/missing test), **`[Optional]`** (clarity/perf win), **`[Nit]`** (minor polish).

When invoking a fresh `research` / `self` subagent for high-stakes review (`CLAIM -> EXTRACT -> DOUBT -> RECONCILE`), send **only the diff + relevant contract/ADR** without your own "looks good" framing, then fix or verify every legitimate objection before finishing.

## Common Rationalizations
| Excuse | Rebuttal |
| :--- | :--- |
| "It builds cleanly, so the code review is redundant." | Compilers don't catch N+1 queries, missing `CanApproveDepartmentExit` guards, SQLite regressions, or host coupling. |
| "Adding one small query inside the `foreach` over BOLs won't hurt." | Across hundreds of POs or BOLs, N+1 loops stall page loads against remote MySQL. |

## Red Flags
- Feature-specific Materials logic leaking into `HUB.Core` or host `Controllers/`.
- Missing `.AsNoTracking()` or unindexed full-table loops inside high-traffic dashboard GET endpoints.
- Approving a PR with failing, skipped, or outdated tests.

## Verification
```powershell
dotnet build MaterialsAlstar.slnx --no-restore
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build
```
