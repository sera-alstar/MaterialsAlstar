using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;
using MaterialsAlstar.ViewModels;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MaterialsAlstar.Controllers;

[Route("AuditLog")]
[Route("Materials/AuditLog")]
public class AuditLogController : Controller
{
    private readonly AppDbContext _context;
    private readonly IUserPersonaService _personaService;
    private readonly IWebHostEnvironment? _env;

    public AuditLogController(
        AppDbContext context,
        IUserPersonaService? personaService = null,
        IWebHostEnvironment? env = null)
    {
        _context = context;
        _personaService = personaService ?? new UserPersonaService();
        _env = env;
    }

    [HttpGet("")]
    [HttpGet("Index")]
    public async Task<IActionResult> Index(
        string ActiveTab = "all",
        string? YardFilter = null,
        string? SearchTerm = null,
        string SortBy = "date",
        string SortDir = "desc")
    {
        var vm = new AuditLogViewModel(_personaService)
        {
            ActiveTab = string.IsNullOrWhiteSpace(ActiveTab) ? "all" : ActiveTab,
            YardFilter = YardFilter,
            SearchTerm = SearchTerm,
            SortBy = string.IsNullOrWhiteSpace(SortBy) ? "date" : SortBy,
            SortDir = string.Equals(SortDir, "asc", StringComparison.OrdinalIgnoreCase) ? "asc" : "desc"
        };

        var query = _context.ReceivingLogs.AsQueryable();

        // Yard scoping
        if (!_personaService.CanAccessYard(vm.YardFilter))
        {
            query = query.Where(r => r.YardName == _personaService.CurrentPersona.AssignedYard);
        }
        else if (!string.IsNullOrWhiteSpace(vm.YardFilter) && !vm.YardFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            var yf = vm.YardFilter.Trim();
            query = query.Where(r => r.YardName == yf);
        }

        var allEntries = await query
            .OrderByDescending(r => r.ArrivalDateTime)
            .ToListAsync();

        // Scope by Global Client -> Job selector
        allEntries = allEntries
            .Where(r => _personaService.MatchesClientJobScope(r.ClientName, r.JobNumber))
            .ToList();

        // Search filter
        if (!string.IsNullOrWhiteSpace(vm.SearchTerm))
        {
            var term = vm.SearchTerm.Trim();
            allEntries = allEntries.Where(r =>
                (!string.IsNullOrWhiteSpace(r.PoNumber) && r.PoNumber.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(r.PackingSlipNumber) && r.PackingSlipNumber.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(r.VendorName) && r.VendorName.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(r.JobNumber) && r.JobNumber.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(r.InspectionId) && r.InspectionId.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(r.OrderId) && r.OrderId.Contains(term, StringComparison.OrdinalIgnoreCase))
            ).ToList();
        }

        var entryIds = allEntries.Select(e => e.Id).ToList();
        var allLines = await _context.InspectionLines
            .Where(l => entryIds.Contains(l.ReceivingLogEntryId))
            .ToListAsync();

        var allErrors = await _context.InspectionErrors
            .Where(e => entryIds.Contains(e.ReceivingLogEntryId))
            .ToListAsync();

        var linesByEntry = allLines.GroupBy(l => l.ReceivingLogEntryId).ToDictionary(g => g.Key, g => g.ToList());
        var errorsByEntry = allErrors.GroupBy(e => e.ReceivingLogEntryId).ToDictionary(g => g.Key, g => g.ToList());

        var viewModels = allEntries.Select(e =>
        {
            linesByEntry.TryGetValue(e.Id, out var lines);
            lines ??= new List<InspectionLineItem>();

            errorsByEntry.TryGetValue(e.Id, out var errors);
            errors ??= new List<InspectionError>();

            // Determine if shipment actually contains pressurized material
            bool hasPressurized = e.HasPressurizedMaterial ||
                lines.Any(l => l.QuantityReceivedThisShipment > 0 &&
                    (l.IsPressurized || PressureClassificationService.IsPressurized(l.Category, l.ItemDescription, e.LoadType)));

            int pressurizedCount = lines.Count(l => l.QuantityReceivedThisShipment > 0 &&
                (l.IsPressurized || PressureClassificationService.IsPressurized(l.Category, l.ItemDescription, e.LoadType)));

            bool canApprove = hasPressurized
                ? _personaService.CanApproveQaAudit(e.YardName)
                : _personaService.CanApproveMaterialsAdminAudit(e.YardName);

            string roleReq = hasPressurized ? "QA Lead (MTR Audit)" : "Materials Admin";

            return new AuditLogViewModel.AuditEntryViewModel
            {
                Entry = e,
                Lines = lines,
                Errors = errors,
                TotalPiecesReceived = (int)lines.Sum(l => l.QuantityReceivedThisShipment),
                PressurizedLinesCount = pressurizedCount,
                HasPressurizedItems = hasPressurized,
                CanCurrentPersonaApprove = canApprove,
                ApprovalRoleRequired = roleReq
            };
        }).ToList();

        // KPI Counts
        vm.QaHoldCount = viewModels.Count(v => AuditLogViewModel.IsQaHold(v.Entry));
        vm.TotalPendingAuditCount = viewModels.Count(v => AuditLogViewModel.IsPendingAudit(v.Entry) || AuditLogViewModel.IsQaHold(v.Entry));
        vm.PendingQaCount = viewModels.Count(v => (AuditLogViewModel.IsPendingAudit(v.Entry) || AuditLogViewModel.IsQaHold(v.Entry)) && v.HasPressurizedItems);
        vm.PendingAdminCount = viewModels.Count(v => (AuditLogViewModel.IsPendingAudit(v.Entry) || AuditLogViewModel.IsQaHold(v.Entry)) && !v.HasPressurizedItems);
        vm.ApprovedForVistaCount = viewModels.Count(v => AuditLogViewModel.IsApprovedForVista(v.Entry) && string.IsNullOrEmpty(v.Entry.VistaExportBatch));
        vm.ExportedToVistaCount = viewModels.Count(v => !string.IsNullOrEmpty(v.Entry.VistaExportBatch));

        // Tab Filtering
        var filtered = vm.ActiveTab.ToLowerInvariant() switch
        {
            "pending" => viewModels.Where(v => AuditLogViewModel.IsPendingAudit(v.Entry) || AuditLogViewModel.IsQaHold(v.Entry)),
            "pending-qa" => viewModels.Where(v => (AuditLogViewModel.IsPendingAudit(v.Entry) || AuditLogViewModel.IsQaHold(v.Entry)) && v.HasPressurizedItems),
            "pending-admin" => viewModels.Where(v => (AuditLogViewModel.IsPendingAudit(v.Entry) || AuditLogViewModel.IsQaHold(v.Entry)) && !v.HasPressurizedItems),
            "approved-vista" => viewModels.Where(v => AuditLogViewModel.IsApprovedForVista(v.Entry) && string.IsNullOrEmpty(v.Entry.VistaExportBatch)),
            "exported" => viewModels.Where(v => !string.IsNullOrEmpty(v.Entry.VistaExportBatch)),
            _ => viewModels.Where(v => AuditLogViewModel.IsPendingAudit(v.Entry) || AuditLogViewModel.IsQaHold(v.Entry) || AuditLogViewModel.IsApprovedForVista(v.Entry) || !string.IsNullOrEmpty(v.Entry.VistaExportBatch))
        };

        bool desc = string.Equals(vm.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        vm.Entries = vm.SortBy.ToLowerInvariant() switch
        {
            "shipment" => (desc
                ? filtered.OrderByDescending(v => v.Entry.JpKey ?? string.Empty).ThenByDescending(v => v.Entry.Id)
                : filtered.OrderBy(v => v.Entry.JpKey ?? string.Empty).ThenBy(v => v.Entry.Id)).ToList(),
            "po" => (desc
                ? filtered.OrderByDescending(v => v.Entry.PoNumber ?? string.Empty).ThenByDescending(v => v.Entry.PackingSlipNumber ?? string.Empty)
                : filtered.OrderBy(v => v.Entry.PoNumber ?? string.Empty).ThenBy(v => v.Entry.PackingSlipNumber ?? string.Empty)).ToList(),
            "vendor" => (desc
                ? filtered.OrderByDescending(v => v.Entry.VendorName ?? string.Empty)
                : filtered.OrderBy(v => v.Entry.VendorName ?? string.Empty)).ToList(),
            "yard" => (desc
                ? filtered.OrderByDescending(v => v.Entry.YardName ?? string.Empty)
                : filtered.OrderBy(v => v.Entry.YardName ?? string.Empty)).ToList(),
            "pressure" => (desc
                ? filtered.OrderByDescending(v => v.HasPressurizedItems).ThenByDescending(v => v.PressurizedLinesCount)
                : filtered.OrderBy(v => v.HasPressurizedItems).ThenBy(v => v.PressurizedLinesCount)).ToList(),
            "lines" => (desc
                ? filtered.OrderByDescending(v => v.TotalPiecesReceived).ThenByDescending(v => v.Lines.Count)
                : filtered.OrderBy(v => v.TotalPiecesReceived).ThenBy(v => v.Lines.Count)).ToList(),
            "status" => (desc
                ? filtered.OrderByDescending(v => AuditLogViewModel.GetAuditSortRank(v.Entry)).ThenByDescending(v => v.Entry.ArrivalDateTime)
                : filtered.OrderBy(v => AuditLogViewModel.GetAuditSortRank(v.Entry)).ThenBy(v => v.Entry.ArrivalDateTime)).ToList(),
            _ => (desc
                ? filtered.OrderByDescending(v => v.Entry.ArrivalDateTime).ThenByDescending(v => v.Entry.Id)
                : filtered.OrderBy(v => v.Entry.ArrivalDateTime).ThenBy(v => v.Entry.Id)).ToList()
        };

        return View(vm);
    }

    [HttpPost("ApproveSubmission")]
    public async Task<IActionResult> ApproveSubmission(
        int entryId,
        string? auditNotes,
        string ActiveTab = "all",
        string? YardFilter = null,
        string? SearchTerm = null,
        string SortBy = "date",
        string SortDir = "desc")
    {
        var entry = await _context.ReceivingLogs.FindAsync(entryId);
        if (entry == null) return NotFound();

        var lines = await _context.InspectionLines.Where(l => l.ReceivingLogEntryId == entryId).ToListAsync();
        bool hasPressurized = entry.HasPressurizedMaterial ||
            lines.Any(l => l.QuantityReceivedThisShipment > 0 &&
                (l.IsPressurized || PressureClassificationService.IsPressurized(l.Category, l.ItemDescription, entry.LoadType)));

        // Authorization check: Pressurized -> QA Lead or Dev Admin; Non-pressurized -> Materials Admin or Dev Admin
        if (hasPressurized)
        {
            if (!_personaService.CanApproveQaAudit(entry.YardName))
            {
                SafeSetTempData("WarningMessage", "This shipment contains pressurized material and strictly requires QA Lead approval.");
                return RedirectToAction(nameof(Index), new { ActiveTab, YardFilter, SearchTerm, SortBy, SortDir });
            }
        }
        else
        {
            if (!_personaService.CanApproveMaterialsAdminAudit(entry.YardName))
            {
                SafeSetTempData("WarningMessage", "Materials Admin or Dev Admin authorization is required to approve non-pressurized material.");
                return RedirectToAction(nameof(Index), new { ActiveTab, YardFilter, SearchTerm, SortBy, SortDir });
            }
        }

        entry.AuditStatus = "Approved for VISTA";
        entry.Status = "Approved for VISTA";
        entry.AuditReviewedBy = _personaService.CurrentPersona.DisplayName;
        entry.AuditReviewedAt = DateTime.Now;

        if (!string.IsNullOrWhiteSpace(auditNotes))
        {
            entry.Notes = string.IsNullOrWhiteSpace(entry.Notes)
                ? $"[VISTA Audit Approved by {_personaService.CurrentPersona.DisplayName}]: {auditNotes.Trim()}"
                : $"{entry.Notes} | [VISTA Audit Approved]: {auditNotes.Trim()}";
        }

        // Upgrade pressurized material inventory items from "Received - Pending QA" to "Received"
        var receiverId = !string.IsNullOrWhiteSpace(entry.RecId) ? entry.RecId : $"REC-{entry.Id:D4}";
        var inventoryItems = await _context.Materials
            .Where(m => m.ReceivingLogEntryId == entry.Id ||
                        (m.ReceiverId == receiverId && m.YardName == entry.YardName) ||
                        (!string.IsNullOrWhiteSpace(entry.PackingSlipNumber) && m.FormNumber == entry.PackingSlipNumber && m.PoNumber == entry.PoNumber))
            .ToListAsync();

        int upgradedCount = 0;
        foreach (var mat in inventoryItems)
        {
            if (!mat.IsQaApproved || mat.Status == "Received - Pending QA")
            {
                mat.IsQaApproved = true;
                mat.Status = "Received";
                upgradedCount++;
            }
        }

        await _context.SaveChangesAsync();

        SafeSetTempData("SuccessMessage", $"Shipment {entry.JpKey} successfully approved for VISTA by {_personaService.CurrentPersona.DisplayName} ({upgradedCount} pressurized item(s) released for kitting).");
        return RedirectToAction(nameof(Index), new { ActiveTab, YardFilter, SearchTerm, SortBy, SortDir });
    }

    [HttpPost("RaiseQaError")]
    public async Task<IActionResult> RaiseQaError(
        int entryId,
        string? affectedLineNumber,
        string errorType,
        string description,
        string severity,
        string? rootCause,
        string ActiveTab = "all",
        string? YardFilter = null,
        string? SearchTerm = null,
        string SortBy = "date",
        string SortDir = "desc")
    {
        var entry = await _context.ReceivingLogs.FindAsync(entryId);
        if (entry == null) return NotFound();

        // QA Lead, Materials Admin, or Dev Admin can raise errors during audit
        if (!_personaService.CanApproveQaAudit(entry.YardName) && !_personaService.CanApproveMaterialsAdminAudit(entry.YardName))
        {
            return Forbid();
        }

        var existingErrIds = await _context.InspectionErrors
            .Where(e => !string.IsNullOrEmpty(e.ErrorId))
            .Select(e => e.ErrorId)
            .ToListAsync();

        var yardName = string.IsNullOrWhiteSpace(entry.YardName) ? "Shep North" : entry.YardName;
        bool isIy = entry.SourceBolId.HasValue || !string.IsNullOrWhiteSpace(entry.OriginYard);
        string errPurch = UniqueIdService.ToPurchaserCode(entry.PurchaserType, isIy);
        string newErrId = UniqueIdService.GenerateErrorId(existingErrIds, entry.JobNumber, errPurch, yardName, isIy);

        var error = new InspectionError
        {
            ReceivingLogEntryId = entry.Id,
            ExpectedOrderId = entry.ExpectedOrderId,
            ErrorId = newErrId,
            InspectionId = entry.InspectionId ?? string.Empty,
            OrderId = entry.OrderId ?? string.Empty,
            PurchaserType = errPurch,
            JpKey = entry.JpKey,
            JobNumber = entry.JobNumber,
            PoNumber = entry.PoNumber,
            VendorName = entry.VendorName,
            PackingSlipNumber = entry.PackingSlipNumber,
            InspectorName = _personaService.CurrentPersona.DisplayName,
            ArrivalDate = entry.ArrivalDateTime,
            DateInspected = DateTime.Now,
            YardName = yardName,
            AffectedLineNumber = affectedLineNumber?.Trim(),
            ErrorType = !string.IsNullOrWhiteSpace(errorType) ? errorType.Trim() : "QA / MTR Audit Discrepancy",
            ErrorDescription = description.Trim(),
            Severity = !string.IsNullOrWhiteSpace(severity) ? severity.Trim() : "High",
            Status = "Open",
            BallInCourt = "Materials / QA Admin",
            ResolutionNotes = !string.IsNullOrWhiteSpace(rootCause) ? $"Potential Root Cause: {rootCause.Trim()}" : null,
            CreatedAt = DateTime.Now
        };

        _context.InspectionErrors.Add(error);

        // Put shipment on QA Hold
        entry.AuditStatus = "QA Hold";
        entry.Status = "QA Hold";

        await _context.SaveChangesAsync();

        SafeSetTempData("SuccessMessage", $"Discrepancy {newErrId} logged against {entry.JpKey} in Error Log. Shipment placed on QA Hold.");
        return RedirectToAction(nameof(Index), new { ActiveTab, YardFilter, SearchTerm, SortBy, SortDir });
    }

    [HttpPost("ExportToVista")]
    public async Task<IActionResult> ExportToVista(
        List<int>? selectedEntryIds,
        string? YardFilter = null,
        string? SearchTerm = null,
        string SortBy = "date",
        string SortDir = "desc")
    {
        if (!_personaService.CanApproveMaterialsAdminAudit(null) && !_personaService.CurrentPersona.IsDevAdmin && !_personaService.CurrentPersona.IsQaRole)
        {
            return Forbid();
        }

        var query = _context.ReceivingLogs.Where(r => r.AuditStatus == "Approved for VISTA" && string.IsNullOrEmpty(r.VistaExportBatch));
        if (selectedEntryIds != null && selectedEntryIds.Count > 0)
        {
            query = query.Where(r => selectedEntryIds.Contains(r.Id));
        }

        var approvedEntries = await query.ToListAsync();
        if (approvedEntries.Count == 0)
        {
            SafeSetTempData("WarningMessage", "No approved shipments available to export to VISTA ERP.");
            return RedirectToAction(nameof(Index), new { ActiveTab = "approved-vista", YardFilter, SearchTerm, SortBy, SortDir });
        }

        string batchId = $"VISTA-EXP-{DateTime.Now:yyyyMMdd}-{DateTime.Now:HHmmss}";
        DateTime exportedAt = DateTime.Now;

        foreach (var entry in approvedEntries)
        {
            entry.VistaExportBatch = batchId;
            entry.VistaExportedAt = exportedAt;
            entry.VistaExportedBy = _personaService.CurrentPersona.DisplayName;
            entry.AuditStatus = "Exported to VISTA";
        }

        await _context.SaveChangesAsync();

        SafeSetTempData("SuccessMessage", $"Successfully exported {approvedEntries.Count} shipment(s) to VISTA ERP under Batch ID: {batchId}.");
        return RedirectToAction(nameof(Index), new { ActiveTab = "exported", YardFilter, SearchTerm, SortBy, SortDir });
    }

    [HttpPost("UploadAuditPdf")]
    public async Task<IActionResult> UploadAuditPdf(
        int entryId,
        IFormFile? auditPdf,
        string ActiveTab = "all",
        string? YardFilter = null,
        string? SearchTerm = null,
        string SortBy = "date",
        string SortDir = "desc")
    {
        var entry = await _context.ReceivingLogs.FindAsync(entryId);
        if (entry == null) return NotFound();

        if (!_personaService.CanApproveQaAudit(entry.YardName) &&
            !_personaService.CanApproveMaterialsAdminAudit(entry.YardName) &&
            !_personaService.CanPerformFloorOps(entry.YardName))
        {
            return Forbid();
        }

        if (auditPdf == null || auditPdf.Length <= 0)
        {
            SafeSetTempData("WarningMessage", "Please select a PDF file to attach to this inspection record.");
            return RedirectToAction(nameof(Index), new { ActiveTab, YardFilter, SearchTerm, SortBy, SortDir });
        }

        const long maxPdfBytes = 25 * 1024 * 1024;
        if (auditPdf.Length > maxPdfBytes || !UrlSafetyHelper.IsAllowedPdfExtension(auditPdf.FileName))
        {
            SafeSetTempData("WarningMessage", "Upload rejected: please upload a valid PDF document (.pdf, max 25 MB).");
            return RedirectToAction(nameof(Index), new { ActiveTab, YardFilter, SearchTerm, SortBy, SortDir });
        }

        byte[] header = new byte[5];
        using (var probeStream = auditPdf.OpenReadStream())
        {
            int read = await probeStream.ReadAsync(header.AsMemory(0, 5));
            if (read < 5 || !UrlSafetyHelper.HasPdfMagicHeader(header))
            {
                SafeSetTempData("WarningMessage", "Upload rejected: file content is not a valid PDF document (%PDF- header missing).");
                return RedirectToAction(nameof(Index), new { ActiveTab, YardFilter, SearchTerm, SortBy, SortDir });
            }
        }

        var webRoot = _env?.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
        var uploadsDir = Path.Combine(webRoot, "uploads", "audit-pdfs");
        Directory.CreateDirectory(uploadsDir);

        var rawKey = !string.IsNullOrWhiteSpace(entry.InspectionId) ? entry.InspectionId : entry.JpKey;
        var safeKey = string.Join("_", (rawKey ?? $"entry_{entry.Id}").Split(Path.GetInvalidFileNameChars()));
        var storedFileName = $"audit_{safeKey}_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}.pdf";
        var fullPath = Path.Combine(uploadsDir, storedFileName);

        using (var outStream = new FileStream(fullPath, FileMode.Create))
        {
            await auditPdf.CopyToAsync(outStream);
        }

        var displayName = Path.GetFileName(auditPdf.FileName);
        if (string.IsNullOrWhiteSpace(displayName)) displayName = storedFileName;

        entry.AuditPdfPath = $"/uploads/audit-pdfs/{storedFileName}";
        entry.AuditPdfFileName = displayName;
        entry.AuditPdfUploadedAt = DateTime.Now;
        entry.AuditPdfUploadedBy = _personaService.CurrentPersona.DisplayName;

        await _context.SaveChangesAsync();

        var trackingLabel = !string.IsNullOrWhiteSpace(entry.InspectionId) ? entry.InspectionId : entry.JpKey;
        SafeSetTempData("SuccessMessage", $"Attached PDF '{displayName}' to Inspection {trackingLabel}.");
        return RedirectToAction(nameof(Index), new { ActiveTab, YardFilter, SearchTerm, SortBy, SortDir });
    }

    private void SafeSetTempData(string key, string value)
    {
        if (TempData != null) TempData[key] = value;
    }
}
