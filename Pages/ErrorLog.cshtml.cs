using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Pages;

public class ErrorLogModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly IErrorLogService _errorLogService;

    public ErrorLogModel(AppDbContext context, IErrorLogService? errorLogService = null)
    {
        _context = context;
        _errorLogService = errorLogService ?? new ErrorLogService(context);
    }

    [BindProperty(SupportsGet = true)]
    public string? SearchTerm { get; set; }

    [BindProperty(SupportsGet = true)]
    public string StatusFilter { get; set; } = "all"; // "all", "open", "in_review", "resolved"

    [BindProperty(SupportsGet = true)]
    public string BallInCourtFilter { get; set; } = "all"; // "all", "Materials / QA Admin", "Project Manager", "Vendor", "Client", "Recognized", "Resolved"

    [BindProperty(SupportsGet = true)]
    public string QcFilter { get; set; } = "all"; // "all", "checked", "pending"

    [BindProperty(SupportsGet = true)]
    public string ScmFilter { get; set; } = "all"; // "all", "submitted", "pending"

    [BindProperty(SupportsGet = true)]
    public string ErrorTypeFilter { get; set; } = "all";

    // KPI Metrics
    public int TotalErrorsCount { get; set; }
    public int OpenErrorsCount { get; set; }
    public int OpenStatusCount { get; set; }
    public int InReviewCount { get; set; }
    public int PendingQcCount { get; set; }
    public int AwaitingScmCount { get; set; }
    public int ResolvedErrorsCount { get; set; }

    // Ball-In-Court Metrics
    public int BicQaCount { get; set; }
    public int BicPmCount { get; set; }
    public int BicVendorCount { get; set; }
    public int BicClientCount { get; set; }
    public int BicRecognizedCount { get; set; }
    public int QuarantinedCount { get; set; }

    // List of Errors
    public List<InspectionError> Errors { get; set; } = new();
    public List<string> ErrorTypeOptions { get; set; } = new();

    public List<RoutingHistoryEntry> GetRoutingHistory(InspectionError error)
    {
        return _errorLogService.GetRoutingHistory(error);
    }

    public async Task OnGetAsync()
    {
        await _errorLogService.ReconcileErrorsWithInspectionLinesAsync();

        var allErrors = await _context.InspectionErrors
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync();

        TotalErrorsCount = allErrors.Count;
        OpenErrorsCount = allErrors.Count(e => !e.IsResolved);
        OpenStatusCount = allErrors.Count(e => !e.IsResolved && e.Status != "In Review");
        InReviewCount = allErrors.Count(e => !e.IsResolved && e.Status == "In Review");
        PendingQcCount = allErrors.Count(e => !e.IsQcChecked);
        AwaitingScmCount = allErrors.Count(e => !e.IsSubmittedToScm);
        ResolvedErrorsCount = allErrors.Count(e => e.IsResolved);

        // Ball In Court counts for active/open errors
        BicQaCount = allErrors.Count(e => !e.IsResolved && (string.IsNullOrWhiteSpace(e.BallInCourt) || e.BallInCourt == "Materials / QA Admin"));
        BicPmCount = allErrors.Count(e => !e.IsResolved && e.BallInCourt == "Project Manager");
        BicVendorCount = allErrors.Count(e => !e.IsResolved && e.BallInCourt == "Vendor");
        BicClientCount = allErrors.Count(e => !e.IsResolved && e.BallInCourt == "Client");
        BicRecognizedCount = allErrors.Count(e => !e.IsResolved && e.BallInCourt == "Recognized");
        QuarantinedCount = allErrors.Count(e => e.IsQuarantinedInInventory && !e.IsResolved);

        ErrorTypeOptions = allErrors
            .Select(e => e.ErrorType)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct()
            .OrderBy(t => t)
            .ToList();

        var query = allErrors.AsQueryable();

        // 1. Status Filter
        if (StatusFilter == "open")
        {
            query = query.Where(e => !e.IsResolved && e.Status != "In Review");
        }
        else if (StatusFilter == "in_review")
        {
            query = query.Where(e => e.Status == "In Review");
        }
        else if (StatusFilter == "resolved")
        {
            query = query.Where(e => e.IsResolved);
        }

        // 2. Ball In Court Filter
        if (!string.IsNullOrWhiteSpace(BallInCourtFilter) && BallInCourtFilter != "all")
        {
            if (BallInCourtFilter.Equals("Materials / QA Admin", StringComparison.OrdinalIgnoreCase) ||
                BallInCourtFilter.Equals("qa", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(e => !e.IsResolved && (string.IsNullOrWhiteSpace(e.BallInCourt) || e.BallInCourt == "Materials / QA Admin"));
            }
            else if (BallInCourtFilter.Equals("Project Manager", StringComparison.OrdinalIgnoreCase) ||
                     BallInCourtFilter.Equals("pm", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(e => !e.IsResolved && e.BallInCourt == "Project Manager");
            }
            else if (BallInCourtFilter.Equals("Vendor", StringComparison.OrdinalIgnoreCase) ||
                     BallInCourtFilter.Equals("vendor", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(e => !e.IsResolved && e.BallInCourt == "Vendor");
            }
            else if (BallInCourtFilter.Equals("Client", StringComparison.OrdinalIgnoreCase) ||
                     BallInCourtFilter.Equals("client", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(e => !e.IsResolved && e.BallInCourt == "Client");
            }
            else if (BallInCourtFilter.Equals("Recognized", StringComparison.OrdinalIgnoreCase) ||
                     BallInCourtFilter.Equals("recognized", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(e => !e.IsResolved && e.BallInCourt == "Recognized");
            }
            else if (BallInCourtFilter.Equals("Resolved", StringComparison.OrdinalIgnoreCase) ||
                     BallInCourtFilter.Equals("resolved", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(e => e.IsResolved || e.BallInCourt == "Resolved");
            }
            else
            {
                query = query.Where(e => string.Equals(e.BallInCourt, BallInCourtFilter, StringComparison.OrdinalIgnoreCase));
            }
        }

        // 3. QC Filter
        if (QcFilter == "checked")
        {
            query = query.Where(e => e.IsQcChecked);
        }
        else if (QcFilter == "pending")
        {
            query = query.Where(e => !e.IsQcChecked);
        }

        // 4. SCM Filter
        if (ScmFilter == "submitted")
        {
            query = query.Where(e => e.IsSubmittedToScm);
        }
        else if (ScmFilter == "pending")
        {
            query = query.Where(e => !e.IsSubmittedToScm);
        }

        // 5. Error Type Filter
        if (!string.IsNullOrWhiteSpace(ErrorTypeFilter) && ErrorTypeFilter != "all")
        {
            query = query.Where(e => e.ErrorType.Equals(ErrorTypeFilter, StringComparison.OrdinalIgnoreCase));
        }

        // 6. Search Term Filter
        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            var term = SearchTerm.Trim().ToLowerInvariant();
            query = query.Where(e =>
                e.JpKey.ToLowerInvariant().Contains(term) ||
                e.VendorName.ToLowerInvariant().Contains(term) ||
                e.PackingSlipNumber.ToLowerInvariant().Contains(term) ||
                e.PoNumber.ToLowerInvariant().Contains(term) ||
                (e.JobNumber ?? "").ToLowerInvariant().Contains(term) ||
                (e.InspectorName ?? "").ToLowerInvariant().Contains(term) ||
                (e.BomId ?? "").ToLowerInvariant().Contains(term) ||
                (e.ItemDescription ?? "").ToLowerInvariant().Contains(term) ||
                (e.HeatNumber ?? "").ToLowerInvariant().Contains(term) ||
                (e.BallInCourt ?? "").ToLowerInvariant().Contains(term) ||
                e.ErrorDescription.ToLowerInvariant().Contains(term) ||
                e.ErrorType.ToLowerInvariant().Contains(term) ||
                (e.ResolutionAction ?? "").ToLowerInvariant().Contains(term) ||
                (e.ResolutionNotes ?? "").ToLowerInvariant().Contains(term)
            );
        }

        Errors = query.ToList();
    }

    public async Task<IActionResult> OnPostRouteErrorAsync(
        int errorId,
        string toStage,
        string actor,
        string? routingNote)
    {
        var error = await _context.InspectionErrors.FindAsync(errorId);
        if (error == null) return NotFound();

        if (string.IsNullOrWhiteSpace(toStage))
        {
            if (TempData != null) TempData["WarningMessage"] = "Please select a valid stage to route the error to.";
            return RedirectToPage(new { StatusFilter, BallInCourtFilter, QcFilter, ScmFilter, ErrorTypeFilter, SearchTerm });
        }

        await _errorLogService.RouteErrorAsync(error, toStage, actor, routingNote);

        if (TempData != null) TempData["SuccessMessage"] = $"Error for shipment {error.JpKey} (Line {error.AffectedLineNumber ?? "1"}) routed to {error.BallInCourt} by {actor}!";

        return RedirectToPage(new { StatusFilter, BallInCourtFilter, QcFilter, ScmFilter, ErrorTypeFilter, SearchTerm });
    }

    public async Task<IActionResult> OnPostResolveErrorAsync(
        int errorId,
        string resolutionAction,
        string resolutionNotes,
        string resolvedBy,
        bool markQcChecked,
        string? qcNotes,
        bool markScmSubmitted,
        DateTime? scmSubmittedAt,
        string? scmNotes,
        string? releaseBin = null)
    {
        var error = await _context.InspectionErrors.FindAsync(errorId);
        if (error == null) return NotFound();

        var prevStage = string.IsNullOrWhiteSpace(error.BallInCourt) ? "Materials / QA Admin" : error.BallInCourt;

        error.IsResolved = true;
        error.Status = "Resolved";
        error.BallInCourt = "Resolved";
        error.ResolvedAt = DateTime.Now;
        error.ResolvedBy = string.IsNullOrWhiteSpace(resolvedBy) ? "Aaron Victoria" : resolvedBy.Trim();
        error.ResolutionAction = string.IsNullOrWhiteSpace(resolutionAction) ? "Approved for Use" : resolutionAction.Trim();
        error.ResolutionNotes = resolutionNotes?.Trim();

        _errorLogService.AppendRoutingHistory(
            error,
            prevStage,
            "Resolved",
            error.ResolvedBy,
            $"{error.ResolutionAction}: {error.ResolutionNotes}");

        if (markQcChecked)
        {
            error.IsQcChecked = true;
            error.QcCheckedAt ??= DateTime.Now;
            if (!string.IsNullOrWhiteSpace(qcNotes))
            {
                error.QcNotes = qcNotes.Trim();
            }
        }

        if (markScmSubmitted)
        {
            error.IsSubmittedToScm = true;
            error.ScmSubmittedAt = scmSubmittedAt ?? DateTime.Now;
            if (!string.IsNullOrWhiteSpace(scmNotes))
            {
                error.ScmNotes = scmNotes.Trim();
            }
        }

        // Automatic Quarantine Release / Sync
        await _errorLogService.SyncQuarantineInventoryAsync(error, releaseBin);

        // Sync with linked ReceivingLogEntry if present
        if (error.ReceivingLogEntryId > 0)
        {
            var entry = await _context.ReceivingLogs.FindAsync(error.ReceivingLogEntryId);
            if (entry != null)
            {
                if (markQcChecked)
                {
                    entry.QcMtrCheck = "Complete";
                    if (!string.IsNullOrWhiteSpace(qcNotes))
                    {
                        entry.QcMtrComments = qcNotes.Trim();
                    }
                }

                if (markScmSubmitted)
                {
                    entry.IsSubmittedToScm = true;
                    entry.ScmSubmittedAt = error.ScmSubmittedAt;
                    if (!string.IsNullOrWhiteSpace(scmNotes))
                    {
                        entry.ScmNotes = scmNotes.Trim();
                    }
                }

                entry.Notes = string.IsNullOrWhiteSpace(entry.Notes)
                    ? $"[Inspection Error Resolved]: {error.ResolutionAction} - {error.ResolutionNotes}"
                    : $"{entry.Notes} | [Inspection Error Resolved]: {error.ResolutionAction}";
            }
        }

        await _context.SaveChangesAsync();

        if (TempData != null) TempData["SuccessMessage"] = $"Error for shipment {error.JpKey} (PO {error.PoNumber}) successfully resolved ({error.ResolutionAction}) by {error.ResolvedBy}!";

        return RedirectToPage(new { StatusFilter, BallInCourtFilter, QcFilter, ScmFilter, ErrorTypeFilter, SearchTerm });
    }

    public async Task<IActionResult> OnPostReopenErrorAsync(int errorId, string? reopenReason)
    {
        var error = await _context.InspectionErrors.FindAsync(errorId);
        if (error == null) return NotFound();

        error.IsResolved = false;
        error.Status = "Open";
        error.BallInCourt = "Materials / QA Admin";
        error.ResolvedAt = null;
        error.ResolvedBy = null;

        var note = !string.IsNullOrWhiteSpace(reopenReason) ? reopenReason.Trim() : "Reopened for re-inspection";
        error.ResolutionNotes = string.IsNullOrWhiteSpace(error.ResolutionNotes)
            ? $"[Reopened]: {note}"
            : $"{error.ResolutionNotes} | [Reopened]: {note}";

        _errorLogService.AppendRoutingHistory(
            error,
            "Resolved",
            "Materials / QA Admin",
            "Aaron Victoria",
            $"Reopened: {note}");

        // Restore quarantine inventory if material discrepancy exists
        await _errorLogService.SyncQuarantineInventoryAsync(error);

        await _context.SaveChangesAsync();

        if (TempData != null) TempData["SuccessMessage"] = $"Inspection error for shipment {error.JpKey} has been reopened and returned to Materials / QA Admin.";

        return RedirectToPage(new { StatusFilter, BallInCourtFilter, QcFilter, ScmFilter, ErrorTypeFilter, SearchTerm });
    }

    public async Task<IActionResult> OnPostUpdateScmStatusAsync(int errorId, bool isSubmitted, DateTime? submittedAt, string? notes)
    {
        var error = await _context.InspectionErrors.FindAsync(errorId);
        if (error == null) return NotFound();

        error.IsSubmittedToScm = isSubmitted;
        error.ScmSubmittedAt = isSubmitted ? (submittedAt ?? DateTime.Now) : null;
        error.ScmNotes = notes?.Trim();

        if (error.ReceivingLogEntryId > 0)
        {
            var entry = await _context.ReceivingLogs.FindAsync(error.ReceivingLogEntryId);
            if (entry != null)
            {
                entry.IsSubmittedToScm = isSubmitted;
                entry.ScmSubmittedAt = error.ScmSubmittedAt;
                entry.ScmNotes = error.ScmNotes;
            }
        }

        await _context.SaveChangesAsync();

        if (TempData != null)
        {
            TempData["SuccessMessage"] = isSubmitted
                ? $"SCM submission logged for {error.JpKey} on {error.ScmSubmittedAt:MMM d, yyyy h:mm tt}."
                : $"SCM submission status reset for {error.JpKey}.";
        }

        return RedirectToPage(new { StatusFilter, BallInCourtFilter, QcFilter, ScmFilter, ErrorTypeFilter, SearchTerm });
    }

    public async Task<IActionResult> OnPostCreateManualErrorAsync(
        string jpKey,
        string poNumber,
        string? jobNumber,
        string vendorName,
        string packingSlipNumber,
        string? inspectorName,
        string errorType,
        string errorDescription,
        string severity,
        string? affectedLineNumber,
        string? bomId,
        string? itemDescription,
        string? heatNumber,
        string? ballInCourt,
        decimal? quantityOrdered,
        decimal? quantityDue,
        decimal? quantityReceived,
        bool isQcChecked,
        bool isSubmittedToScm)
    {
        if (string.IsNullOrWhiteSpace(jpKey) || string.IsNullOrWhiteSpace(poNumber) || string.IsNullOrWhiteSpace(vendorName))
        {
            if (TempData != null) TempData["WarningMessage"] = "Please fill in all required shipment fields (JP Key, PO#, Vendor).";
            return RedirectToPage();
        }

        var entry = await _context.ReceivingLogs
            .FirstOrDefaultAsync(r => r.JpKey == jpKey.Trim() || r.PoNumber == poNumber.Trim());

        var assignedBic = !string.IsNullOrWhiteSpace(ballInCourt) ? ballInCourt.Trim() : "Materials / QA Admin";

        var newErr = new InspectionError
        {
            ReceivingLogEntryId = entry?.Id ?? 0,
            JpKey = jpKey.Trim(),
            JobNumber = string.IsNullOrWhiteSpace(jobNumber) ? (entry?.JobNumber ?? "251078") : jobNumber.Trim(),
            PoNumber = poNumber.Trim(),
            VendorName = vendorName.Trim(),
            PackingSlipNumber = string.IsNullOrWhiteSpace(packingSlipNumber) ? (entry?.PackingSlipNumber ?? "TBD") : packingSlipNumber.Trim(),
            InspectorName = string.IsNullOrWhiteSpace(inspectorName) ? (entry?.ReceiverName ?? "Receiver") : inspectorName.Trim(),
            ArrivalDate = entry?.ArrivalDateTime ?? DateTime.Now,
            DateInspected = entry?.ReceiveEndTime ?? DateTime.Now,
            IsQcChecked = isQcChecked || (entry?.QcMtrCheck == "Complete"),
            QcCheckedAt = isQcChecked ? DateTime.Now : null,
            IsSubmittedToScm = isSubmittedToScm,
            ScmSubmittedAt = isSubmittedToScm ? DateTime.Now : null,
            ErrorType = string.IsNullOrWhiteSpace(errorType) ? "Discrepancy" : errorType.Trim(),
            ErrorDescription = string.IsNullOrWhiteSpace(errorDescription) ? "Inspection discrepancy flagged" : errorDescription.Trim(),
            Severity = string.IsNullOrWhiteSpace(severity) ? "Medium" : severity.Trim(),
            AffectedLineNumber = affectedLineNumber?.Trim(),
            BomId = bomId?.Trim(),
            ItemDescription = itemDescription?.Trim(),
            HeatNumber = heatNumber?.Trim(),
            BallInCourt = assignedBic,
            QuantityOrdered = quantityOrdered,
            QuantityDue = quantityDue,
            QuantityReceived = quantityReceived,
            Status = "Open",
            IsResolved = false,
            CreatedAt = DateTime.Now
        };

        _errorLogService.AppendRoutingHistory(
            newErr,
            "Recognized",
            newErr.BallInCourt,
            newErr.InspectorName ?? "Receiver",
            newErr.ErrorDescription);

        _context.InspectionErrors.Add(newErr);
        await _context.SaveChangesAsync();

        // Automatic Quarantine Inventory creation
        await _errorLogService.SyncQuarantineInventoryAsync(newErr);

        if (TempData != null) TempData["SuccessMessage"] = $"New inspection error logged for {newErr.JpKey} ({newErr.ErrorType}) assigned to {newErr.BallInCourt}.";

        return RedirectToPage(new { StatusFilter = "open" });
    }
}
