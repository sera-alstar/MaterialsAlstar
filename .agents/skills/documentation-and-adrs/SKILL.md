---
name: documentation-and-adrs
description: >-
  Maintains Architecture Decision Records (ADRs) in docs/adr/ and keeps AGENTS.md and
  module scope skills synchronized whenever architectural boundaries, schemas, or RBAC
  contracts change. Use when making structural decisions or cross-module contract updates.
---

# Documentation and Architecture Decision Records (ADRs)

## Overview
Code explains *what* the system does; ADRs record *why* a decision was chosen, what alternatives were rejected, and what constraints future engineers and AI agents must preserve across `Redesign_v2_MVC` and `Adam.md`.

## When to Use
- Changing solution/module architecture (`HUB.Core`, `HUB.Modules.Materials`, host boundaries).
- Introducing or changing database providers, table naming rules, auth schemes, or cross-log relational keys.
- Adding new `IHUBModule` plugins, controllers, or `AGENTS.md` operating rules.
- **When NOT to use:** Routine single-controller bug fixes or cosmetic UI tweaks that follow existing ADRs.

## Process

### 1. Check Existing Baseline ADRs First
Before proposing an architectural change (e.g., storage engine, table prefix, RBAC, RCL separation), inspect `docs/adr/ADR-*.md` so settled decisions are not accidentally reversed.

### 2. Authoring a New ADR (`docs/adr/ADR-NNN-<kebab-slug>.md`)
Continue sequential numbering (`ADR-005-...`, `ADR-006-...`) using the repository's existing heading structure:
1. `# ADR-NNN: <Concise Decision Title>`
2. `## Status` (`Proposed` | `Accepted` | `Superseded by ADR-XXX`)
3. `## Date` (`YYYY-MM-DD`)
4. `## Context` (forces, constraints, branch/AlstarHUB context)
5. `## Decision` (clear, testable rule)
6. `## Alternatives Considered` (rejected options and why)
7. `## Consequences` (trade-offs, enforcement tests, migration obligations)

### 3. Immutability & Sync Rule
- **Never delete or silently rewrite history on accepted ADRs.** If a decision changes later, create a new ADR and mark the previous ADR's `Status` as `Superseded by ADR-NNN`.
- Whenever an ADR or module addition changes owned files or rules, update `AGENTS.md` (remember: keep under `24 KB` and without YAML frontmatter) and the affected `.agents/skills/*-scope/SKILL.md` in the same commit.

## Common Rationalizations
| Excuse | Rebuttal |
| :--- | :--- |
| "The code is self-documenting." | Code shows the chosen path; it doesn't stop the next agent from reintroducing SQLite or dropping `materials_` table prefixes. |
| "We'll write docs once `Adam.md` stabilizes." | Undocumented host assumptions are exactly how integration branches drift and break. |

## Red Flags
- Adding new controllers/modules without updating `AGENTS.md` Section 3 or creating a matching `<module>-scope` skill.
- Writing verbose inline code comments that just restate C# syntax instead of explaining non-obvious invariants.

## Verification
Verify every new ADR follows `docs/adr/ADR-NNN-<slug>.md` with all required headings and passes `WorkspaceCustomizations_SkillsAgentsMdAndAdrs_HaveValidFrontmatterAndMvcPaths` in `SharedContractSmokeTests.cs`.
