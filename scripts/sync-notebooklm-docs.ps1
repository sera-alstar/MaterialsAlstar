param(
    [string]$OnlyKey = "",
    [switch]$Force,
    [switch]$TempOutput,
    [switch]$Graceful
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$builder = Join-Path $PSScriptRoot "build-notebooklm-sources.ps1"
$manifestPath = Join-Path $repoRoot "docs/notebooklm/notebooklm-sync.json"
$hashesPath = Join-Path $repoRoot "docs/notebooklm/.sync-hashes.json"

if ($Graceful -and -not (Get-Command gdocs -ErrorAction SilentlyContinue)) {
    Write-Output "[notebooklm-sync] 'gdocs' CLI not available on PATH; skipping Google Docs pre-push sync."
    exit 0
}

if (-not (Test-Path $manifestPath)) {
    if ($Graceful) {
        Write-Output "[notebooklm-sync] Manifest not found at $manifestPath; skipping."
        exit 0
    }
    throw "Sync manifest missing: $manifestPath"
}

$tempDir = $null
try {
    $targetDir = if ($TempOutput) {
        $tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("alstar-nlm-" + [guid]::NewGuid().ToString("N"))
        New-Item -ItemType Directory -Force -Path $tempDir | Out-Null
        $tempDir
    } else {
        "docs/notebooklm"
    }

    & $builder -OutputDir $targetDir
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to regenerate NotebookLM markdown sources."
    }

    $manifest = Get-Content -Raw -Path $manifestPath -Encoding UTF8 | ConvertFrom-Json
    $prevHashes = @{}
    if (Test-Path $hashesPath) {
        $parsed = Get-Content -Raw -Path $hashesPath -Encoding UTF8 | ConvertFrom-Json
        foreach ($prop in $parsed.PSObject.Properties) {
            $prevHashes[$prop.Name] = [string]$prop.Value
        }
    }

    $nextHashes = @{}
    foreach ($k in $prevHashes.Keys) { $nextHashes[$k] = $prevHashes[$k] }
    $updatedCount = 0

    foreach ($doc in $manifest.documents) {
        if (-not [string]::IsNullOrWhiteSpace($OnlyKey) -and $doc.key -ne $OnlyKey) {
            continue
        }

        $fileName = [System.IO.Path]::GetFileName($doc.localPath)
        $localFile = if ($TempOutput) {
            Join-Path $tempDir $fileName
        } else {
            Join-Path $repoRoot $doc.localPath
        }

        if (-not (Test-Path $localFile)) {
            throw "Missing generated bundle: $localFile"
        }

        $hash = (Get-FileHash -Path $localFile -Algorithm SHA256).Hash
        $changed = -not $prevHashes.ContainsKey($doc.key) -or $prevHashes[$doc.key] -ne $hash
        if (-not $Force -and -not $changed) {
            Write-Output "[notebooklm-sync] Unchanged: $($doc.title) — skipped."
            continue
        }

        Write-Output "[notebooklm-sync] Syncing '$($doc.title)' ($($doc.documentId))..."
        gdocs mutate import-md $localFile --update $doc.documentId --auto-fit-tables
        if ($LASTEXITCODE -ne 0) {
            if ($Graceful) {
                Write-Warning "[notebooklm-sync] gdocs sync warning for $($doc.key) ($($doc.documentId)); continuing."
                continue
            }
            throw "gdocs sync failed for $($doc.key) ($($doc.documentId))."
        }

        $nextHashes[$doc.key] = $hash
        $updatedCount++
        Start-Sleep -Milliseconds 1200
    }

    ($nextHashes | ConvertTo-Json -Depth 4) | Set-Content -Path $hashesPath -Encoding UTF8
    Write-Output "[notebooklm-sync] Sync complete ($updatedCount Google Doc(s) updated)."
}
finally {
    if ($tempDir -and (Test-Path $tempDir)) {
        Remove-Item -Path $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
