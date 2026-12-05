param(
    [string]$OutputDir = "docs/notebooklm"
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$outPath = if ([System.IO.Path]::IsPathRooted($OutputDir)) {
    $OutputDir
} else {
    Join-Path $repoRoot $OutputDir
}
New-Item -ItemType Directory -Force -Path $outPath | Out-Null

$repoBaseUrl = "https://github.com/sera-alstar/MaterialsAlstar/blob/Redesign_v2_MVC"
$gitBranch = (git -C $repoRoot branch --show-current).Trim()
$gitCommit = (git -C $repoRoot rev-parse --short HEAD).Trim()
$gitCommitDate = (git -C $repoRoot log -1 --format="%cs").Trim()

function Clean-ForGdocs {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return "" }

    # Replace LaTeX display block in AlstarHUB guide with clean code formatting
    $t = $Text -replace '\$\$\s*\\text\{`([^`]+)`\}\s*\$\$', '`$1`'
    $t = $t -replace '\$\$([\s\S]*?)\$\$', '`$1`'

    # Replace GitHub alert syntax with clean bold prefixes
    $t = [regex]::Replace($t, '^>\s*\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]\s*', '**$1:** ', 'Multiline')

    # Convert file:/// links to GitHub links if any exist
    $t = $t -replace 'file:///[^)\s]+', ($repoBaseUrl)
    return $t.Trim()
}

function Convert-SkillMarkdown {
    param([string]$RawText)
    if ([string]::IsNullOrWhiteSpace($RawText)) { return "" }
    $normalized = $RawText -replace "`r`n", "`n"
    if ($normalized.StartsWith("---`n")) {
        $endIdx = $normalized.IndexOf("`n---`n", 4)
        if ($endIdx -gt 0) {
            $fm = $normalized.Substring(4, $endIdx - 4)
            $body = $normalized.Substring($endIdx + 5).TrimStart()
            $nameLine = ($fm -split "`n" | Where-Object { $_ -match '^name:\s*' } | Select-Object -First 1) -replace '^name:\s*', ''
            $desc = ($fm -replace '(?s)^.*?description:\s*(>-)?\s*', '') -replace '\s+', ' '
            $body = Clean-ForGdocs $body
            return "**Skill ID:** ``$($nameLine.Trim())```n`n**Trigger Description:** $($desc.Trim())`n`n$body"
        }
    }
    return (Clean-ForGdocs $RawText)
}

function Get-RepoFileText {
    param([string]$RelPath)
    $full = Join-Path $repoRoot $RelPath
    if (-not (Test-Path $full)) { throw "Missing repo file: $RelPath" }
    return (Get-Content -Raw -Path $full -Encoding UTF8)
}

function Get-ClassAndMemberSummary {
    param([string]$RelPath)
    $code = Get-RepoFileText $RelPath
    $lines = $code -split "`r?`n"
    $results = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i].Trim()
        if ($line -match '^\[(HttpGet|HttpPost|HttpPut|HttpDelete)(\(([^)]*)\))?\]') {
            $attr = $line
            $nextSig = ""
            for ($j = $i + 1; $j -lt [Math]::Min($i + 5, $lines.Count); $j++) {
                $cand = $lines[$j].Trim()
                if ($cand -match '^public\s+') {
                    $nextSig = $cand -replace '\s*\{.*$', ''
                    break
                }
            }
            if ($nextSig) {
                $results.Add("  - ``$attr`` -> ``$nextSig``")
            }
        }
        elseif ($line -match '^public\s+(class|sealed class|interface|record|enum)\s+([A-Za-z0-9_<>: ,]+)') {
            $results.Add("- Type: ``$($line -replace '\s*\{.*$', '')``")
        }
    }
    return $results
}

# ==============================================================================
# BUNDLE 01: Architecture, AlstarHUB Integration Spec & ADRs
# ==============================================================================
$sb1 = New-Object System.Text.StringBuilder
[void]$sb1.AppendLine("# MaterialsAlstar [01] — Architecture, AlstarHUB Spec & ADRs")
[void]$sb1.AppendLine("")
[void]$sb1.AppendLine("- **Repository:** $repoBaseUrl")
[void]$sb1.AppendLine("- **Active Branch:** ``$gitBranch``")
[void]$sb1.AppendLine("- **HEAD Commit:** ``$gitCommit`` ($gitCommitDate)")
[void]$sb1.AppendLine("")
[void]$sb1.AppendLine("## 1. Solution Structure & Project Responsibilities")
[void]$sb1.AppendLine("")
[void]$sb1.AppendLine("| Project | Role | Key Contents |")
[void]$sb1.AppendLine("| :--- | :--- | :--- |")
[void]$sb1.AppendLine("| **HUB.Core** | Shared Module Contracts | ``IHUBModule``, ``NavigationMenuItem``, ``DashboardWidgetDefinition``, ``DynamicModuleDiscovery``, ``ModelBuilderExtensions`` |")
[void]$sb1.AppendLine("| **HUB.Modules.Materials** | Standalone Materials RCL | ``MaterialsModule``, 11 MVC Controllers, 11 ViewModels, 13 Views, 9 Models, ``AppDbContext``, Services |")
[void]$sb1.AppendLine("| **MaterialsAlstar** (Host) | AlstarHUB Enterprise Host | ``Program.cs``, ``HubHomeController``, ``HubPortalViewModel``, ``Views/HubHome/Index.cshtml``, ``_Layout.cshtml``, CSS/JS |")
[void]$sb1.AppendLine("| **MaterialsAlstar.Tests** | xUnit Verification Suite | 14 test files covering cross-log custody, RBAC, MySQL/InMemory parity, responsive UI, and workspace skills |")
[void]$sb1.AppendLine("")
[void]$sb1.AppendLine("## 2. Host Wiring & Module Startup (``Program.cs`` & ``MaterialsModule.cs``)")
[void]$sb1.AppendLine("")
[void]$sb1.AppendLine("### ``Program.cs``")
[void]$sb1.AppendLine('```csharp')
[void]$sb1.AppendLine((Get-RepoFileText "Program.cs").Trim())
[void]$sb1.AppendLine('```')
[void]$sb1.AppendLine("")
[void]$sb1.AppendLine("### ``AlstarHUB_Module_Developer_Guide.md``")
[void]$sb1.AppendLine("")
[void]$sb1.AppendLine((Clean-ForGdocs (Get-RepoFileText "AlstarHUB_Module_Developer_Guide.md")))
[void]$sb1.AppendLine("")
[void]$sb1.AppendLine("## 3. Architecture Decision Records (``docs/adr/``)")
[void]$sb1.AppendLine("")
$adrs = Get-ChildItem -Path (Join-Path $repoRoot "docs/adr") -Filter "ADR-*.md" -File | Sort-Object Name
foreach ($adr in $adrs) {
    [void]$sb1.AppendLine((Clean-ForGdocs (Get-Content -Raw -Path $adr.FullName -Encoding UTF8)))
    [void]$sb1.AppendLine("")
}
[System.IO.File]::WriteAllText((Join-Path $outPath "01-Architecture-and-ADRs.md"), $sb1.ToString(), [System.Text.UTF8Encoding]::new($false))

# ==============================================================================
# BUNDLE 02: MVC Controllers, Services, Portal Roles & Cross-Log Workflows
# ==============================================================================
$sb2 = New-Object System.Text.StringBuilder
[void]$sb2.AppendLine("# MaterialsAlstar [02] — MVC Controllers, Services & Workflows")
[void]$sb2.AppendLine("")
[void]$sb2.AppendLine("- **Repository:** $repoBaseUrl")
[void]$sb2.AppendLine("- **Active Branch:** ``$gitBranch``")
[void]$sb2.AppendLine("- **HEAD Commit:** ``$gitCommit`` ($gitCommitDate)")
[void]$sb2.AppendLine("")
[void]$sb2.AppendLine("## 1. End-to-End Materials & Logistics Lifecycle")
[void]$sb2.AppendLine("")
[void]$sb2.AppendLine("| Stage | MVC Controller | Primary Responsibility | Key Gate / Key |")
[void]$sb2.AppendLine("| :--- | :--- | :--- | :--- |")
[void]$sb2.AppendLine("| Portal Home | ``HubHomeController`` | Role-scoped AlstarHUB Employee Dashboard, HRIS Feed, KPI widgets | ``CanAccessHubModule`` |")
[void]$sb2.AppendLine("| 1. Analytics | ``ReportingDashboardController`` | Default Materials landing page, KPI charts, 4-yard workload | ``CanAccessYard``, ``MatchesClientJobScope`` |")
[void]$sb2.AppendLine("| 2. Procurement | ``OrderingDashboardController`` | RFQs, quotes, vendor PO staging, duplicate PO protection | ``CanManageScmOrders`` |")
[void]$sb2.AppendLine("| 3. Receiving | ``OrderingLogController`` | Expected vendor/transfer arrivals (3-day business window) | ``JpKey`` (Job + PO), ``CanPerformFloorOps`` |")
[void]$sb2.AppendLine("| 4. Inspection | ``ReceivingLogController`` | Physical inspection modal, draft auto-save, discrepancy flagging, Admin post | ``INS-yyyy-####``, ``CanApproveDepartmentExit`` |")
[void]$sb2.AppendLine("| 5. QA / Audit | ``AuditLogController`` | Pressurized vs non-pressurized routing, MTR PDF audit, VISTA release | ``CanApproveQaAudit``, ``CanApproveMaterialsAdminAudit`` |")
[void]$sb2.AppendLine("| 6. OS&D / Error | ``ErrorLogController`` | Shortages, overages, damages, quarantine, Ball-in-Court resolution | ``ERR-yyyy-####``, ``CanAccessError`` |")
[void]$sb2.AppendLine("| 7. Inventory | ``InventoryLogController`` | Ledger + stock rollups, surplus/quarantine, Pick List builder | ``MaterialItem``, ``CanOverridePressure`` |")
[void]$sb2.AppendLine("| 8. Kitting | ``KittingLogController`` | Container staging, live ledger ``Staged`` sync, admin revision polling | ``CanApproveDepartmentExit`` |")
[void]$sb2.AppendLine("| 9. Shipping | ``ShippingController`` | BOL CRUD (``AOyy.BOL###``), pick-list edits, driver signature dispatch | ``CanEditActivePickList``, ``CanApproveDepartmentExit`` |")
[void]$sb2.AppendLine("| Dev Tools | ``MaterialsController``, ``DeveloperDatabaseController`` | Pipeline Breakdown reference & Dev-only Live/Test DB Studio + Sheets Sync | ``IsDevAdmin`` (``403`` via ``AlstarPersona``) |")
[void]$sb2.AppendLine("")
[void]$sb2.AppendLine("## 2. User Personas & Role-Based Module Visibility (``UserPersonaService.cs``)")
[void]$sb2.AppendLine("")
[void]$sb2.AppendLine("| Persona Group | ``RoleCategory`` Values | Visible AlstarHUB Modules | Materials Yard Permissions |")
[void]$sb2.AppendLine("| :--- | :--- | :--- | :--- |")
[void]$sb2.AppendLine("| Dev & IT Admin | ``DevAdmin``, ``IT`` | All 5 Modules (``materials``, ``ithelpdesk``, ``administration``, ``estimating``, ``fabrication``) | Global + Dev Admin + Custody Exit + QA Audit |")
[void]$sb2.AppendLine("| Yard Admin (4 Yards) | ``Admin`` | ``materials`` only | Yard Floor Ops + ``CanApproveDepartmentExit`` + Non-Pressurized Audit |")
[void]$sb2.AppendLine("| Yard Floor Team (4 Yards) | ``Unloader``, ``Receiver``, ``Kitter`` | ``materials`` only | Assigned-Yard Floor Ops (no custody exit / no QA override) |")
[void]$sb2.AppendLine("| Upstream Ordering | ``SCM``, ``PM``, ``Drafting`` | ``materials`` only | Global read; ``SCM`` can manage procurement scheduling |")
[void]$sb2.AppendLine("| Quality Assurance | ``QA`` | ``materials`` only | Global read; ``CanApproveQaAudit`` (Pressurized MTR / VISTA) |")
[void]$sb2.AppendLine("| HR & Payroll | ``HR``, ``Payroll`` | ``administration`` only (0 Materials widgets) | No Materials floor/route access (redirects to ``/``) |")
[void]$sb2.AppendLine("| Estimating & AP | ``Estimating``, ``AccountsPayable`` | ``estimating`` only (0 Materials widgets) | No Materials floor/route access (redirects to ``/``) |")
[void]$sb2.AppendLine("| Shop Fabrication | ``Fabrication`` | ``fabrication`` only (0 Materials widgets) | No Materials floor/route access (redirects to ``/``) |")
[void]$sb2.AppendLine("")
[void]$sb2.AppendLine("## 3. Controller & Endpoint Surface Summary")
[void]$sb2.AppendLine("")
$controllers = @("Controllers/HubHomeController.cs") + (
    Get-ChildItem -Path (Join-Path $repoRoot "HUB.Modules.Materials/Controllers") -Filter "*.cs" -File |
    Sort-Object Name |
    ForEach-Object { "HUB.Modules.Materials/Controllers/$($_.Name)" }
)
foreach ($ctrl in $controllers) {
    [void]$sb2.AppendLine("### ``$ctrl``")
    $members = Get-ClassAndMemberSummary $ctrl
    foreach ($m in $members) { [void]$sb2.AppendLine($m) }
    [void]$sb2.AppendLine("")
}
[void]$sb2.AppendLine("## 4. Module Services & Helpers Inventory")
[void]$sb2.AppendLine("")
$services = Get-ChildItem -Path (Join-Path $repoRoot "HUB.Modules.Materials/Services") -Filter "*.cs" -File | Sort-Object Name
foreach ($svc in $services) {
    $rel = "HUB.Modules.Materials/Services/$($svc.Name)"
    [void]$sb2.AppendLine("### ``$rel``")
    $members = Get-ClassAndMemberSummary $rel
    foreach ($m in $members) { [void]$sb2.AppendLine($m) }
    [void]$sb2.AppendLine("")
}
[void]$sb2.AppendLine("## 5. Key Registration & Module Discovery (``MaterialsModule.cs``)")
[void]$sb2.AppendLine('```csharp')
[void]$sb2.AppendLine((Get-RepoFileText "HUB.Modules.Materials/MaterialsModule.cs").Trim())
[void]$sb2.AppendLine('```')
[System.IO.File]::WriteAllText((Join-Path $outPath "02-MVC-Controllers-and-Workflows.md"), $sb2.ToString(), [System.Text.UTF8Encoding]::new($false))

# ==============================================================================
# BUNDLE 03: Domain Data Models, HUB.Core Contracts & MySQL Schema
# ==============================================================================
$sb3 = New-Object System.Text.StringBuilder
[void]$sb3.AppendLine("# MaterialsAlstar [03] — Domain Data Models, HUB.Core & MySQL Schema")
[void]$sb3.AppendLine("")
[void]$sb3.AppendLine("- **Repository:** $repoBaseUrl")
[void]$sb3.AppendLine("- **Active Branch:** ``$gitBranch``")
[void]$sb3.AppendLine("- **HEAD Commit:** ``$gitCommit`` ($gitCommitDate)")
[void]$sb3.AppendLine("- **Database Rule:** Strictly **MySQL (``MySql.EntityFrameworkCore``)** + InMemory test fallback — Zero SQLite.")
[void]$sb3.AppendLine("")
[void]$sb3.AppendLine("## 1. ``HUB.Core`` Contracts & Extensions")
[void]$sb3.AppendLine("")
$coreFiles = Get-ChildItem -Path (Join-Path $repoRoot "HUB.Core") -Filter "*.cs" -Recurse -File |
    Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } |
    Sort-Object FullName
foreach ($cf in $coreFiles) {
    $rel = $cf.FullName.Substring($repoRoot.Length + 1).Replace('\', '/')
    [void]$sb3.AppendLine("### ``$rel``")
    [void]$sb3.AppendLine('```csharp')
    [void]$sb3.AppendLine((Get-Content -Raw -Path $cf.FullName -Encoding UTF8).Trim())
    [void]$sb3.AppendLine('```')
    [void]$sb3.AppendLine("")
}
[void]$sb3.AppendLine("## 2. Entity Framework Core Context (``AppDbContext.cs``)")
[void]$sb3.AppendLine('```csharp')
[void]$sb3.AppendLine((Get-RepoFileText "HUB.Modules.Materials/Data/AppDbContext.cs").Trim())
[void]$sb3.AppendLine('```')
[void]$sb3.AppendLine("")
[void]$sb3.AppendLine("## 3. Materials Domain Models (``HUB.Modules.Materials/Models/*.cs``)")
[void]$sb3.AppendLine("")
$modelFiles = Get-ChildItem -Path (Join-Path $repoRoot "HUB.Modules.Materials/Models") -Filter "*.cs" -File | Sort-Object Name
foreach ($mf in $modelFiles) {
    $rel = "HUB.Modules.Materials/Models/$($mf.Name)"
    [void]$sb3.AppendLine("### ``$rel``")
    [void]$sb3.AppendLine('```csharp')
    [void]$sb3.AppendLine((Get-Content -Raw -Path $mf.FullName -Encoding UTF8).Trim())
    [void]$sb3.AppendLine('```')
    [void]$sb3.AppendLine("")
}
[System.IO.File]::WriteAllText((Join-Path $outPath "03-Data-Models-and-Schema.md"), $sb3.ToString(), [System.Text.UTF8Encoding]::new($false))

# ==============================================================================
# BUNDLE 04: Workspace Operating Rules (AGENTS.md) & All Custom Skills
# ==============================================================================
$sb4 = New-Object System.Text.StringBuilder
[void]$sb4.AppendLine("# MaterialsAlstar [04] — Agent Rules & Engineering Skills")
[void]$sb4.AppendLine("")
[void]$sb4.AppendLine("- **Repository:** $repoBaseUrl")
[void]$sb4.AppendLine("- **Active Branch:** ``$gitBranch``")
[void]$sb4.AppendLine("- **HEAD Commit:** ``$gitCommit`` ($gitCommitDate)")
[void]$sb4.AppendLine("")
[void]$sb4.AppendLine("## 1. Global Agent & Swarm Rules (``AGENTS.md``)")
[void]$sb4.AppendLine("")
[void]$sb4.AppendLine((Clean-ForGdocs (Get-RepoFileText "AGENTS.md")))
[void]$sb4.AppendLine("")
[void]$sb4.AppendLine("## 2. Workspace Skills (``.agents/skills/*/SKILL.md``)")
[void]$sb4.AppendLine("")
$skillDirs = Get-ChildItem -Path (Join-Path $repoRoot ".agents/skills") -Directory | Sort-Object Name
foreach ($sd in $skillDirs) {
    $skillFile = Join-Path $sd.FullName "SKILL.md"
    if (Test-Path $skillFile) {
        [void]$sb4.AppendLine("---")
        [void]$sb4.AppendLine("")
        [void]$sb4.AppendLine((Convert-SkillMarkdown (Get-Content -Raw -Path $skillFile -Encoding UTF8)))
        [void]$sb4.AppendLine("")
    }
}
[System.IO.File]::WriteAllText((Join-Path $outPath "04-Agent-Rules-and-Skills.md"), $sb4.ToString(), [System.Text.UTF8Encoding]::new($false))

# ==============================================================================
# BUNDLE 05: Ecosystem Playbook, Shortcomings, Startup Guide & Live Git Journal
# ==============================================================================
$sb5 = New-Object System.Text.StringBuilder
[void]$sb5.AppendLine("# MaterialsAlstar [05] — AlstarHUB Ecosystem, Startup Playbook & Live Dev Journal")
[void]$sb5.AppendLine("")
[void]$sb5.AppendLine("- **Repository:** $repoBaseUrl")
[void]$sb5.AppendLine("- **Active Branch:** ``$gitBranch``")
[void]$sb5.AppendLine("- **HEAD Commit:** ``$gitCommit`` ($gitCommitDate)")
[void]$sb5.AppendLine("")
[void]$sb5.AppendLine((Clean-ForGdocs (Get-RepoFileText "docs/ENGINEERING_JOURNAL_AND_PLAYBOOK.md")))
[void]$sb5.AppendLine("")
[void]$sb5.AppendLine("## 5. Complete Chronological Git Push & Commit Ledger (Auto-Updated on Push)")
[void]$sb5.AppendLine("")
[void]$sb5.AppendLine("Below is every commit pushed onto the active integration lineage (``$gitBranch``), compiled automatically from repository commit messages so architectural decisions, fixes, and feature rollouts remain permanently traceable.")
[void]$sb5.AppendLine("")
$gitLedger = git -C $repoRoot log --reverse --date=short --pretty=format:"### %ad — Commit %h (%an)%n**%s**%n%b%n" | Out-String
[void]$sb5.AppendLine((Clean-ForGdocs $gitLedger))
[System.IO.File]::WriteAllText((Join-Path $outPath "05-Development-Journey-Playbook-and-Ecosystem.md"), $sb5.ToString(), [System.Text.UTF8Encoding]::new($false))

Get-ChildItem -Path $outPath -Filter "*.md" | Sort-Object Name | Select-Object Name, Length
