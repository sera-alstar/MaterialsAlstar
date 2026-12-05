---
name: notebooklm-sync
description: >-
  Rebuilds docs/notebooklm/*.md from the live codebase and synchronizes them to the
  linked Google Docs so NotebookLM can refresh sources in one click. Use when shipping
  features, architecture changes, or skill updates that should reflect in NotebookLM.
---

# NotebookLM Live Google Docs Sync

## Overview
NotebookLM does not crawl private or subfolder C# code from a root GitHub URL, but it natively syncs with linked Google Docs. This skill keeps four comprehensive Google Docs up to date in place (`--update DOC_ID`) using `scripts/build-notebooklm-sources.ps1`, `docs/notebooklm/notebooklm-sync.json`, and `scripts/sync-notebooklm-docs.ps1`.

## When to Use
- After adding or modifying Controllers, Models, Services, ADRs, `AGENTS.md`, or `.agents/skills/*`.
- Whenever the user asks to refresh or update NotebookLM documentation.

## Process

### 1. Check Remote Collaborator Comments Before Overwriting
Because `gdocs mutate import-md --update` replaces the full document body cleanly and discards unresolved comment anchors, inspect comments first when collaborating:
```powershell
gdocs readonly list-comments <DOC_ID>
```
If open collaborator comments exist, confirm with the user before overwriting in place.

### 2. Rebuild & Push Updated Markdown Bundles
Run the sync script from the repository root:
```powershell
pwsh -NoProfile -File .\scripts\sync-notebooklm-docs.ps1
```
*(In Windows PowerShell 5.1, use `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\sync-notebooklm-docs.ps1`.)*

### 3. Verify & Link in NotebookLM
- Report all updated clickable Google Docs URLs (`https://docs.google.com/document/d/<DOC_ID>/edit`).
- Remind the user to open each linked source in NotebookLM and click **"Click to sync with Google Drive"** (or let Drive background sync pick up changes).

## Red Flags
- Using `file:///` links inside `docs/notebooklm/*.md` (blocked in Google Docs browsers; use GitHub `Redesign_v2_MVC` links instead).
- Creating duplicate Google Docs with `--title` instead of passing `--update <DOC_ID>` from `docs/notebooklm/notebooklm-sync.json`.

## Verification
Verify `docs/notebooklm/*.md` exist cleanly with zero `file:///` references, `docs/notebooklm/notebooklm-sync.json` maps all 4 `documentId`s, and each `gdocs mutate import-md --update` reports success.
