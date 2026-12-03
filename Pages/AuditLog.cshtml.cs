using System.Text.Json;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace MaterialsAlstar.Pages;

public class AuditLogModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly IUserPersonaService _personaService;
    private readonly IWebHostEnvironment? _env;

    public AuditLogModel(AppDbContext context, IUserPersonaService? personaService = null, IWebHostEnvironment? env = null)
    {
        _context = context;
        _personaService = personaService ?? new UserPersonaService();
        _env = env;
    }

    [BindProperty(SupportsGet = true)]
    public string ActiveTab { get; set; } = "all"; // "all", "pending", "pending-qa", "pending-admin", "approved-vista", "exported"

    [BindProperty(SupportsGet = true)]
    public string? YardFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SearchTerm { get; set; }

    [BindProperty(SupportsGet = true)]
    public string SortBy { get; set; } = "date";

    [BindProperty(SupportsGet = true)]
    public string SortDir { get; set; } = "desc";

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => CurrentPersona.IsDevAdmin;
    public bool IsQaRole => CurrentPersona.IsQaRole;
    public bool CanApproveQaAudit(string? yard) => _personaService.CanApproveQaAudit(yard);
    public bool CanApproveMaterialsAdmin(string? yard) => _personaService.CanApproveMaterialsAdminAudit(yard);

    public int TotalPendingAuditCount { get; set; }
    public int PendingQaCount { get; set; }
    public int PendingAdminCount { get; set; }
    public int QaHoldCount { get; set; }
    public int ApprovedForVistaCount { get; set; }
    public int ExportedToVistaCount { get; set; }

    public List<AuditEntryViewModel> Entries { get; set; } = new();

    public class AuditEntryViewModel
    {
        public ReceivingLogEntry Entry { get; set; } = null!;
        public List<InspectionLineItem> Lines { get; set; } = new();
        public List<InspectionError> Errors { get; set; } = new();
        public int TotalPiecesReceived { get; set; }
        public int PressurizedLinesCount { get; set; }
        public bool HasPressurizedItems { get; set; }
        public bool CanCurrentPersonaApprove { get; set; }
        public string ApprovalRoleRequired { get; set; } = "Materials Admin";
    }

    public async Task<IActionResult> OnGetAsync()
    {
        var query = _context.ReceivingLogs.AsQueryable();

        // Yard scoping
        if (!_personaService.CanAccessYard(YardFilter))
        {
            query = query.Where(r => r.YardName == CurrentPersona.AssignedYard);
        }
        else if (!string.IsNullOrWhiteSpace(YardFilter) && !YardFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            var yf = YardFilter.Trim();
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
        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            var term = SearchTerm.Trim();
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

            return new AuditEntryViewModel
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
        QaHoldCount = viewModels.Count(v => IsQaHold(v.Entry));
        TotalPendingAuditCount = viewModels.Count(v => IsPendingAudit(v.Entry) || IsQaHold(v.Entry));
        PendingQaCount = viewModels.Count(v => (IsPendingAudit(v.Entry) || IsQaHold(v.Entry)) && v.HasPressurizedItems);
        PendingAdminCount = viewModels.Count(v => (IsPendingAudit(v.Entry) || IsQaHold(v.Entry)) && !v.HasPressurizedItems);
        ApprovedForVistaCount = viewModels.Count(v => IsApprovedForVista(v.Entry) && string.IsNullOrEmpty(v.Entry.VistaExportBatch));
        ExportedToVistaCount = viewModels.Count(v => !string.IsNullOrEmpty(v.Entry.VistaExportBatch));

        // Tab Filtering
        var filtered = (ActiveTab ?? "all").ToLowerInvariant() switch
        {
            "pending" => viewModels.Where(v => IsPendingAudit(v.Entry) || IsQaHold(v.Entry)),
            "pending-qa" => viewModels.Where(v => (IsPendingAudit(v.Entry) || IsQaHold(v.Entry)) && v.HasPressurizedItems),
            "pending-admin" => viewModels.Where(v => (IsPendingAudit(v.Entry) || IsQaHold(v.Entry)) && !v.HasPressurizedItems),
            "approved-vista" => viewModels.Where(v => IsApprovedForVista(v.Entry) && string.IsNullOrEmpty(v.Entry.VistaExportBatch)),
            "exported" => viewModels.Where(v => !string.IsNullOrEmpty(v.Entry.VistaExportBatch)),
            _ => viewModels.Where(v => IsPendingAudit(v.Entry) || IsQaHold(v.Entry) || IsApprovedForVista(v.Entry) || !string.IsNullOrEmpty(v.Entry.VistaExportBatch))
        };

        bool desc = string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        Entries = (SortBy ?? "date").ToLowerInvariant() switch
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
                ? filtered.OrderByDescending(v => GetAuditSortRank(v.Entry)).ThenByDescending(v => v.Entry.ArrivalDateTime)
                : filtered.OrderBy(v => GetAuditSortRank(v.Entry)).ThenBy(v => v.Entry.ArrivalDateTime)).ToList(),
            _ => (desc
                ? filtered.OrderByDescending(v => v.Entry.ArrivalDateTime).ThenByDescending(v => v.Entry.Id)
                : filtered.OrderBy(v => v.Entry.ArrivalDateTime).ThenBy(v => v.Entry.Id)).ToList()
        };

        return Page();
    }

    private static int GetAuditSortRank(ReceivingLogEntry e)
    {
        if (!string.IsNullOrEmpty(e.VistaExportBatch)) return 4;
        if (IsApprovedForVista(e)) return 3;
        if (IsQaHold(e)) return 1;
        return 2;
    }

    private static bool IsQaHold(ReceivingLogEntry e)
    {
        return string.Equals(e.AuditStatus, "QA Hold", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(e.Status, "QA Hold", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPendingAudit(ReceivingLogEntry e)
    {
        if (!string.IsNullOrEmpty(e.VistaExportBatch) || IsQaHold(e)) return false;
        if (string.Equals(e.AuditStatus, "Approved for VISTA", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(e.Status, "Approved for VISTA", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return string.Equals(e.AuditStatus, "Pending Audit", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(e.Status, "Pending Audit", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(e.Status, "Pending Admin Approval", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(e.Status, "Approved - Pending QA", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsApprovedForVista(ReceivingLogEntry e)
    {
        if (IsPendingAudit(e) || IsQaHold(e)) return false;
        return string.Equals(e.AuditStatus, "Approved for VISTA", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(e.Status, "Approved for VISTA", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(e.Status, "Complete", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<IActionResult> OnPostApproveSubmissionAsync(int entryId, string? auditNotes)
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
                TempData["WarningMessage"] = "This shipment contains pressurized material and strictly requires QA Lead approval.";
                return RedirectToPage(new { ActiveTab, YardFilter, SearchTerm });
            }
        }
        else
        {
            if (!_personaService.CanApproveMaterialsAdminAudit(entry.YardName))
            {
                TempData["WarningMessage"] = "Materials Admin or Dev Admin authorization is required to approve non-pressurized material.";
                return RedirectToPage(new { ActiveTab, YardFilter, SearchTerm });
            }
        }

        entry.AuditStatus = "Approved for VISTA";
        entry.Status = "Approved for VISTA";
        entry.AuditReviewedBy = CurrentPersona.DisplayName;
        entry.AuditReviewedAt = DateTime.Now;

        if (!string.IsNullOrWhiteSpace(auditNotes))
        {
            entry.Notes = string.IsNullOrWhiteSpace(entry.Notes)
                ? $"[VISTA Audit Approved by {CurrentPersona.DisplayName}]: {auditNotes.Trim()}"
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

        TempData["SuccessMessage"] = $"Shipment {entry.JpKey} successfully approved for VISTA by {CurrentPersona.DisplayName} ({upgradedCount} pressurized item(s) released for kitting).";
        return RedirectToPage(new { ActiveTab, YardFilter, SearchTerm });
    }

    public async Task<IActionResult> OnPostRaiseQaErrorAsync(
        int entryId,
        string? affectedLineNumber,
        string errorType,
        string description,
        string severity,
        string? rootCause)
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
            InspectorName = CurrentPersona.DisplayName,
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

        TempData["SuccessMessage"] = $"Discrepancy {newErrId} logged against {entry.JpKey} in Error Log. Shipment placed on QA Hold.";
        return RedirectToPage(new { ActiveTab, YardFilter, SearchTerm });
    }

    public async Task<IActionResult> OnPostExportToVistaAsync(List<int>? selectedEntryIds)
    {
        if (!_personaService.CanApproveMaterialsAdminAudit(null) && !CurrentPersona.IsDevAdmin && !CurrentPersona.IsQaRole)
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
            TempData["WarningMessage"] = "No approved shipments available to export to VISTA ERP.";
            return RedirectToPage(new { ActiveTab = "approved-vista", YardFilter, SearchTerm });
        }

        string batchId = $"VISTA-EXP-{DateTime.Now:yyyyMMdd}-{DateTime.Now:HHmmss}";
        DateTime exportedAt = DateTime.Now;

        foreach (var entry in approvedEntries)
        {
            entry.VistaExportBatch = batchId;
            entry.VistaExportedAt = exportedAt;
            entry.VistaExportedBy = CurrentPersona.DisplayName;
            entry.AuditStatus = "Exported to VISTA";
        }

        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Successfully exported {approvedEntries.Count} shipment(s) to VISTA ERP under Batch ID: {batchId}.";
        return RedirectToPage(new { ActiveTab = "exported", YardFilter, SearchTerm });
    }

    public async Task<IActionResult> OnPostUploadAuditPdfAsync(int entryId, IFormFile? auditPdf)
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
            TempData["WarningMessage"] = "Please select a PDF file to attach to this inspection record.";
            return RedirectToPage(new { ActiveTab, YardFilter, SearchTerm, SortBy, SortDir });
        }

        const long maxPdfBytes = 25 * 1024 * 1024;
        if (auditPdf.Length > maxPdfBytes || !UrlSafetyHelper.IsAllowedPdfExtension(auditPdf.FileName))
        {
            TempData["WarningMessage"] = "Upload rejected: please upload a valid PDF document (.pdf, max 25 MB).";
            return RedirectToPage(new { ActiveTab, YardFilter, SearchTerm, SortBy, SortDir });
        }

        byte[] header = new byte[5];
        using (var probeStream = auditPdf.OpenReadStream())
        {
            int read = await probeStream.ReadAsync(header.AsMemory(0, 5));
            if (read < 5 || !UrlSafetyHelper.HasPdfMagicHeader(header))
            {
                TempData["WarningMessage"] = "Upload rejected: file content is not a valid PDF document (%PDF- header missing).";
                return RedirectToPage(new { ActiveTab, YardFilter, SearchTerm, SortBy, SortDir });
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
        entry.AuditPdfUploadedBy = CurrentPersona.DisplayName;

        await _context.SaveChangesAsync();

        var trackingLabel = !string.IsNullOrWhiteSpace(entry.InspectionId) ? entry.InspectionId : entry.JpKey;
        TempData["SuccessMessage"] = $"Attached PDF '{displayName}' to Inspection {trackingLabel}.";
        return RedirectToPage(new { ActiveTab, YardFilter, SearchTerm, SortBy, SortDir });
    }
}
