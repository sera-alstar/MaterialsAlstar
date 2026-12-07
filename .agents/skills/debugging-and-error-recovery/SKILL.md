---
name: debugging-and-error-recovery
description: >-
  Enforces the Stop-the-Line Rule and systematic 6-step root-cause debugging for ASP.NET Core 10
  MVC, EF Core MySQL/InMemory, PowerShell, and browser UI issues in MaterialsAlstar. Use when
  builds break, tests fail, endpoints return 403/500, or UI behavior diverges from expected state.
---

# Debugging and Error Recovery

## Overview
Fix root causes with evidence, never guesswork. When a build breaks, a test fails, or an endpoint returns an unexpected status code, stop adding new features immediately until the failure is reproduced, localized, fixed, and guarded by a regression test.

## When to Use
- Any `dotnet build` or `dotnet test` failure.
- HTTP `403`, `404`, `500`, antiforgery failures, or unexpected redirects in the live app.
- Cross-branch discrepancies (such as comparing `Redesign_v2_MVC` vs `Adam.md` or `Redesign_v2`).

## Process

### The Stop-the-Line Rule
Never push past a broken build or failing test to work on the next feature. Failures compound across layers.

### 6-Step Root-Cause Triage
1. **Reproduce:** Capture the exact failing command (`dotnet test --no-build --filter ...`), HTTP route + persona (`/?persona=...` + method), or stack trace. Do not paraphrase error messages.
2. **Localize:** Narrow the failure boundary — isolate Controller vs Service vs EF Core vs Razor View vs CSS/JS (use `git bisect` or `git diff` for regressions).
3. **Reduce:** Inspect only the relevant function, test, and model contract (`read_file` with targeted `StartLine`/`EndLine`).
4. **Fix the Root Cause:** Patch the underlying invariant rather than masking symptoms with `try/catch { }` or relaxed assertions.
5. **Guard Against Recurrence:** Add a targeted unit/integration test asserting the fixed condition (see `test-driven-development`).
6. **Verify End-to-End:** Rebuild cleanly and run both the focused test and full test suite + live endpoint check if web-facing.

### Workspace Known Gotchas Checklist
- **File-locked `dotnet build` (`MSB3027` / access denied):** Check `manage_task` (`list`) and kill any running `dotnet run` daemon before rebuilding, then restart it afterward.
- **HTTP `500 No authenticationScheme specified` on `Forbid()`:** Confirm `AlstarPersona` (`PersonaForbidAuthenticationHandler`) and `UseAuthentication()` are wired in `Program.cs`.
- **RCL `IWebHostEnvironment.IsDevelopment()` compile error:** Ensure `using Microsoft.Extensions.Hosting;` is imported inside `HUB.Modules.Materials`.
- **PowerShell 5.1 command errors:** Never use `&&` / `||` or `rg`; use `;` + `$LASTEXITCODE` checks and `Select-String`.
- **Clipped sidebar flyouts or wrong collapsed selector:** Verify CSS targets `.alstar-shell.sidebar-collapsed` (not `.alstar-sidebar-collapsed`) and floating flyouts use `position: fixed` outside `overflow: hidden` ancestors.

## Common Rationalizations
| Excuse | Rebuttal |
| :--- | :--- |
| "I know what caused it, let me quickly rewrite these three files." | Guessing without reproducing first hits the wrong layer ~30% of the time and creates secondary bugs. |
| "That test is probably stale; I'll relax its assertion." | Only change a test assertion when requirements intentionally changed; otherwise the test is catching a real regression. |

## Red Flags
- Swallowing exceptions silently (`catch { return RedirectToAction(...); }`) without logging or surfacing the error.
- Leaving `Remove-Item` running interactively without `-Recurse -Force -Confirm:$false`.
- Retrying two failed edits in a row without inspecting the underlying assumption (`enter_plan_mode` / re-read state).

## Verification
```powershell
dotnet build MaterialsAlstar.slnx --no-restore
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build
```
