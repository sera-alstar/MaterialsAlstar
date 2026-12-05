---
name: notebooklm-sync
description: >-
  Rebuilds docs/notebooklm/*.md from the live codebase and git ledger and synchronizes them
  to the 5 linked Google Docs (including [05] Ecosystem, Startup Playbook & Live Dev Journal)
  automatically on git push or manual invocation. Use when shipping milestones or refreshing NotebookLM.
---

# NotebookLM Live Google Docs Sync

## Overview
NotebookLM natively syncs with linked Google Docs but cannot crawl deep repository C# subfolders or live commit histories from a GitHub landing page. This skill keeps five consolidated master Google Docs (`[01]` Architecture & ADRs, `[02]` MVC Controllers & Workflows, `[03]` Data Models & MySQL Schema, `[04]` Agent Rules & Skills, and `[05]` AlstarHUB Ecosystem, Startup Playbook & Live Dev Journal) automatically updated in place via `--update DOC_ID`.

## When to Use
- Automatically via `.githooks/pre-push` whenever `git push` runs (`scripts/sync-notebooklm-docs.ps1 -TempOutput -Graceful`).
- Manually when shipping major features, updating `docs/ENGINEERING_JOURNAL_AND_PLAYBOOK.md`, adding ADRs/skills, or refreshing `docs/notebooklm/*.md`.

## Process

### 1. Update Cross-Referenced Journal Entry (Major Milestones)
Before committing significant architectural changes, new modules, or non-trivial post-mortems, append a cross-referenced `Entry #NN` section in `docs/ENGINEERING_JOURNAL_AND_PLAYBOOK.md` referencing prior entries (`Builds on Entry #...` / `Refines Entry #...`).

### 2. Check Remote Collaborator Comments Before Manual Overwrites
Because `gdocs mutate import-md --update` replaces the full document body cleanly, inspect comments if humans are annotating the docs:
```powershell
gdocs readonly list-comments <DOC_ID>
```

### 3. Rebuild & Sync Changed Bundles
Run manually to refresh tracked `docs/notebooklm/*.md` and push changed docs via SHA-256 diffing (`-Force` pushes all 5 unconditionally):
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\sync-notebooklm-docs.ps1
```
During `git push`, `.githooks/pre-push` invokes `-TempOutput -Graceful` so bundles rebuild in a temporary directory without dirtying Git status and only changed documents upload.

### 4. Verify & Refresh in NotebookLM
- Report updated clickable Google Docs URLs (`https://docs.google.com/document/d/<DOC_ID>/edit`) when manually syncing.
- Remind users to click **"Click to sync with Google Drive"** inside NotebookLM if Drive background polling has not already pulled the latest revision.

## Red Flags
- Using `file:///` links, raw `$$...$$` LaTeX, or CRLF line endings inside `.githooks/pre-push`.
- Creating duplicate Google Docs with `--title` instead of updating the persistent `documentId`s in `docs/notebooklm/notebooklm-sync.json`.

## Verification
Verify `docs/notebooklm/*.md` and `docs/notebooklm/notebooklm-sync.json` list all 5 valid Google Docs links, `.githooks/pre-push` has LF line endings only, and `SharedContractSmokeTests` passes.
