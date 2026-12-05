param(
    [string]$OnlyKey = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$builder = Join-Path $PSScriptRoot "build-notebooklm-sources.ps1"
$manifestPath = Join-Path $repoRoot "docs/notebooklm/notebooklm-sync.json"

& $builder
if ($LASTEXITCODE -ne 0) {
    throw "Failed to regenerate NotebookLM markdown sources."
}

if (-not (Test-Path $manifestPath)) {
    throw "Sync manifest missing: $manifestPath"
}

$manifest = Get-Content -Raw -Path $manifestPath -Encoding UTF8 | ConvertFrom-Json
foreach ($doc in $manifest.documents) {
    if (-not [string]::IsNullOrWhiteSpace($OnlyKey) -and $doc.key -ne $OnlyKey) {
        continue
    }
    $localFile = Join-Path $repoRoot $doc.localPath
    if (-not (Test-Path $localFile)) {
        throw "Missing generated bundle: $localFile"
    }

    Write-Output "Syncing '$($doc.title)' ($($doc.documentId))..."
    gdocs mutate import-md $localFile --update $doc.documentId --auto-fit-tables
    if ($LASTEXITCODE -ne 0) {
        throw "gdocs sync failed for $($doc.key) ($($doc.documentId))."
    }
}

Write-Output "NotebookLM Google Docs sync complete. Click 'Sync with Google Drive' in NotebookLM if not auto-refreshed."
