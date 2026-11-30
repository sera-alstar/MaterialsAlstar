# MaterialsAlstar — Swarm & Agent Operating Rules

## 1. Branch & Repository Safety
- **NEVER** checkout, modify, merge into, or push to `main` or `origin/main`.
- The active integration branch is `Refinements_v1`.
- Swarm workers operate exclusively inside their assigned isolated worktree (`workspace: "share"`). Commit only to your local worktree branch when your task is complete; **never** run `git push`.

## 2. Strict Module Scope Matrix
Before reading or editing project files, load **only** your assigned scope skill in `.agents/skills/`:

| Worker Name | Scope Skill to Load | Owned Files (Read & Write) |
| :--- | :--- | :--- |
| `order-log` | `.agents/skills/order-log-scope/SKILL.md` | `Pages/OrderingLog.cshtml*`, `Models/ExpectedOrder.cs`, `Services/Ordering*.cs`, `wwwroot/css/ordering-log.css`, `MaterialsAlstar.Tests/OrderingLogTests.cs` |
| `receiving-log` | `.agents/skills/receiving-log-scope/SKILL.md` | `Pages/ReceivingLog.cshtml*`, `Models/ReceivingLogEntry.cs`, `Models/InspectionLineItem.cs`, `Services/Receiving*.cs`, `wwwroot/css/receiving-log.css`, `MaterialsAlstar.Tests/ReceivingLogTests.cs` |
| `error-log` | `.agents/skills/error-log-scope/SKILL.md` | `Pages/ErrorLog.cshtml*`, `Models/InspectionError.cs`, `Services/ErrorLog*.cs`, `wwwroot/css/error-log.css`, `MaterialsAlstar.Tests/ErrorLogTests.cs` |
| `inventory-log` | `.agents/skills/inventory-log-scope/SKILL.md` | `Pages/Index.cshtml*`, `Pages/InventoryLog.cshtml*`, `Models/MaterialItem.cs`, `Models/Inventory*.cs`, `Services/Inventory*.cs`, `wwwroot/css/inventory-log.css`, `MaterialsAlstar.Tests/InventoryLogTests.cs` |
| `kitting-log` | `.agents/skills/kitting-log-scope/SKILL.md` | `Pages/KittingLog.cshtml*`, `Models/KittingLogEntry.cs`, `Models/KittingLineItem.cs`, `Services/KittingMockDataSeeder.cs`, `wwwroot/css/kitting-log.css`, `MaterialsAlstar.Tests/KittingLogTests.cs` |
| `shipping-log` | `.agents/skills/shipping-log-scope/SKILL.md` | `Pages/Shipping.cshtml*`, `Models/BillOfLading.cs`, `Models/Bol*.cs`, `Services/Shipping*.cs`, `wwwroot/css/shipping-log.css`, `MaterialsAlstar.Tests/ShippingLogTests.cs` |

## 3. Coordinator-Owned Shared Files (Read-Only for Workers)
To prevent 5-way merge conflicts, workers **MUST NOT** edit these shared files unless explicitly instructed in a Coordinator brief:
- `Program.cs`
- `Data/AppDbContext.cs`
- `Data/DbInitializer.cs`
- `Services/ShipmentImportService.cs`
- `Pages/Shared/_Layout.cshtml`
- `wwwroot/css/site.css` and `wwwroot/js/site.js`

If your feature introduces a new entity (`DbSet<T>`), service registration, seed hook, CSS link, or nav item, keep the implementation in your module-owned files and post the exact 2–5 line integration snippet to `@coordinator` on the swarm board for merge-time wiring.

## 4. Backward-Compatible Model Contracts
- Other modules reference shared model properties (`ExpectedOrder`, `ReceivingLogEntry`, `InspectionLineItem`, `InspectionError`, `MaterialItem`, `BillOfLading`).
- **Never** rename, delete, or change the type of existing public properties on `Models/*.cs`. Only add new properties with safe default values.

## 5. Token Conservation & CSV Guardrails
- **NEVER** read another worker's `Pages/*.cshtml*` files (`ReceivingLog.cshtml` alone is 2,400+ lines).
- **NEVER** call `read_file` without `EndLine: 30` on any `.csv` in `Data/Imports/` (files reach 36,000+ lines). Inspect headers only (`StartLine: 1, EndLine: 25`) or query via targeted C#/Python one-liners.
- Batch independent file reads and edits in parallel within a single turn. Do not re-read unchanged files.

## 6. Scoped Build & Testing Rules
- Ignore untouched modules completely during testing.
- Run `dotnet build MaterialsAlstar.csproj --no-restore` **once** after finishing code edits to verify 0 errors.
- Each worker owns its dedicated test file `MaterialsAlstar.Tests/<Module>Tests.cs` (`OrderingLogTests.cs`, `ReceivingLogTests.cs`, `ErrorLogTests.cs`, `InventoryLogTests.cs`, `ShippingLogTests.cs`). Run scoped tests via `dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-restore --filter FullyQualifiedName~<Module>Tests`. Never run repeated full-repo test sweeps.

## 7. Domain Invariants
- Test/seed data is strictly scoped to **CNRL Job `251078` / `251078C`**.
- **Exclude structural steel** (handled by a separate receiving team).
- Common cross-log relational key: **`JpKey`** (`JobNumber + PoNumber`, e.g., `251078C0435`).
