---
name: security-and-hardening
description: >-
  Enforces threat-modeling, RBAC custody & module gates, URL/SSRF/upload/CSV sanitization,
  antiforgery CSRF protection, and idempotent yard POST mutations across MaterialsAlstar
  and AlstarHUB. Use when adding endpoints, auth checks, file imports, exports, or cookies.
---

# Security and Hardening (AlstarHUB & Materials `.NET 10`)

## Overview
MaterialsAlstar handles CNRL/client job records, MTR/QA release approvals, BOL driver signatures, photo uploads, and external Google Sheets URLs. Every external input is untrusted at the system boundary, and every privileged mutation requires explicit server-side enforcement.

## When to Use
- Adding or changing controller endpoints (`[HttpPost]`, `[HttpGet]`), file uploads, CSV/XML imports, or CSV exports.
- Modifying `UserPersonaService`, authentication handlers (`PersonaForbidAuthenticationHandler`), middleware, cookies, or `UrlSafetyHelper`.
- Handling Google OAuth tokens, external spreadsheet links, or `CustomFieldsJson` inputs.

## Process

### 1. Three-Tier Security Boundary System
- **Always Do (No Exceptions):**
  - Validate user/department permissions **on the server** (`CanAccessHubModule`, `CanPerformFloorOps`, `CanApproveDepartmentExit`, `CanApproveQaAudit`, `CanApproveMaterialsAdminAudit`, `CanManageScmOrders`, `IsDevAdmin`). Return `Forbid()` (`403` via `AlstarPersona` scheme) on unauthorized actions.
  - Validate antiforgery tokens (`[ValidateAntiForgeryToken]` / `UseAntiforgery()`) on form and `fetch` mutations.
  - Sanitize return URLs (`UrlSafetyHelper.IsSafeLocalReturnUrl`), audit PDFs (`IsSafeAuditPdfPath`), photo extensions (`IsAllowedPhotoExtension`), Google Sheets URLs (`IsSafeExternalSpreadsheetUrl` — HTTPS, allowlisted host, SSRF private/loopback IP block), and exported CSV cells (`SanitizeCsvCell` formula-injection guard).
  - Issue cookies with `HttpOnly = true`, `Secure = http.Request.IsHttps`, and `SameSite = SameSiteMode.Lax`.
- **Ask First (Requires User Confirmation):** Adding new NuGet security/auth packages, altering Google OAuth scopes, relaxing upload size/type limits, or exposing new API routes outside `AlstarPersona` / auth checks.
- **Never Do:**
  - Never allow non-Development environments to enable `/persona/switch`, query-string `?persona=` escalation, or default to `dev-admin` (Production fallback must stay least-privilege `*-unloader`).
  - Never execute raw SQL string concatenation, commit secrets/OAuth JSON credentials, log tokens/passwords, or bypass `UrlSafetyHelper`.

### 2. Idempotent Yard Mutations (API & Concurrency Defense)
- Spotty yard Wi-Fi leads to double-tapped **Accept Shipment**, **Create BOL**, **Approve Inspection**, and **Stage Kit** requests.
- Check current server status transitions atomically against persisted state (`if (entry.Status == "Signed & Dispatched") return ...` or unique key lookup on `JpKey` / `BolNumber`) before inserting duplicate `MaterialItem`, `ReceivingLogEntry`, `InspectionError`, or `BillOfLading` records.

## Common Rationalizations
| Excuse | Rebuttal |
| :--- | :--- |
| "The UI hides the Approve button for floor kitters, so the POST doesn't need `CanApproveDepartmentExit`." | Attackers and stale tabs can POST directly to the endpoint; UI hiding is never a security boundary. |
| "It's just an internal intranet CSV export, no need for formula escaping." | Malicious or malformed supplier descriptions (`=CMD|...`) trigger Excel/Sheets formula execution on admin machines. |

## Red Flags
- Using `Redirect(returnUrl)` without `UrlSafetyHelper.IsSafeLocalReturnUrl` / `LocalRedirect`.
- Allowing `?persona=` overrides on `POST` requests even in Development.
- Calling `Forbid()` without `PersonaForbidAuthenticationHandler` (`AlstarPersona`) registered as the default forbid scheme.

## Verification
```powershell
dotnet test MaterialsAlstar.Tests/MaterialsAlstar.Tests.csproj --no-build --filter "FullyQualifiedName~SharedContractSmokeTests|FullyQualifiedName~DeveloperDatabaseAndUniqueIdTests"
```
