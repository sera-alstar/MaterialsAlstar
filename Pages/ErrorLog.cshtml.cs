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
    private readonly IUserPersonaService _personaService;

    public ErrorLogModel(
        AppDbContext context,
        IErrorLogService? errorLogService = null,
        IUserPersonaService? personaService = null)
    {
        _context = context;
        _errorLogService = errorLogService ?? new ErrorLogService(context);
        _personaService = personaService ?? new UserPersonaService();
    }

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => _personaService.CurrentPersona.IsDevAdmin;
    public bool IsYardOrDevAdmin => _personaService.CurrentPersona.IsYardOrDevAdmin;
    public IReadOnlyList<string> YardOptions => _personaService.Yards;
    public bool CanAccessYard(string? yardName) => _personaService.CanAccessYard(yardName);
    public bool CanApproveDepartmentExit(string? yardName) => _personaService.CanApproveDepartmentExit(yardName) || _personaService.CurrentPersona.IsQaRole;
    public bool CanManageError(InspectionError error) => _personaService.CanApproveDepartmentExit(error.YardName) || _personaService.CurrentPersona.IsQaRole;
    public string? ActiveClient => _personaService.ActiveClient;
    public string? ActiveJob => _personaService.ActiveJob;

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

    [BindProperty(SupportsGet = true)]
    public string YardFilter { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public string? SortBy { get; set; }

    [BindProperty(SupportsGet = true)]
    public string SortDir { get; set; } = "asc";

    public string NextSortDir(string column)
    {
        if (string.Equals(SortBy, column, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(SortDir, "asc", StringComparison.OrdinalIgnoreCase))
        {
            return "desc";
        }
        return "asc";
    }

    public string SortIndicator(string column)
    {
        if (!string.Equals(SortBy, column, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }
        return string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "▼" : "▲";
    }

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

        // Bi-directional multi-yard visibility + Global Client -> Job cascading scope:
        // Inter-yard errors (OriginYard -> YardName) are visible to BOTH sending and receiving yards
        var accessibleErrors = allErrors
            .Where(e => _personaService.CanAccessError(e.YardName, e.OriginYard) &&
                        _personaService.MatchesClientJobScope(null, e.JobNumber))
            .ToList();

        TotalErrorsCount = accessibleErrors.Count;
        OpenErrorsCount = accessibleErrors.Count(e => !e.IsResolved);
        OpenStatusCount = accessibleErrors.Count(e => !e.IsResolved && e.Status != "In Review");
        InReviewCount = accessibleErrors.Count(e => !e.IsResolved && e.Status == "In Review");
        PendingQcCount = accessibleErrors.Count(e => !e.IsQcChecked);
        AwaitingScmCount = accessibleErrors.Count(e => !e.IsSubmittedToScm);
        ResolvedErrorsCount = accessibleErrors.Count(e => e.IsResolved);

        // Ball In Court counts for active/open accessible errors
        BicQaCount = accessibleErrors.Count(e => !e.IsResolved && (string.IsNullOrWhiteSpace(e.BallInCourt) || e.BallInCourt == "Materials / QA Admin"));
        BicPmCount = accessibleErrors.Count(e => !e.IsResolved && e.BallInCourt == "Project Manager");
        BicVendorCount = accessibleErrors.Count(e => !e.IsResolved && e.BallInCourt == "Vendor");
        BicClientCount = accessibleErrors.Count(e => !e.IsResolved && e.BallInCourt == "Client");
        BicRecognizedCount = accessibleErrors.Count(e => !e.IsResolved && e.BallInCourt == "Recognized");
        QuarantinedCount = accessibleErrors.Count(e => e.IsQuarantinedInInventory && !e.IsResolved);

        ErrorTypeOptions = accessibleErrors
            .Select(e => e.ErrorType)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct()
            .OrderBy(t => t)
            .ToList();

        IEnumerable<InspectionError> query = accessibleErrors;

        // 0. Dev Admin Yard Filter (matches receiving YardName or sending OriginYard)
        if (IsDevAdmin && !string.IsNullOrWhiteSpace(YardFilter) && !string.Equals(YardFilter, "all", StringComparison.OrdinalIgnoreCase))
        {
            var targetYard = YardFilter.Trim();
            query = query.Where(e =>
                string.Equals(e.YardName, targetYard, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.OriginYard, targetYard, StringComparison.OrdinalIgnoreCase));
        }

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
        if (!string.IsNullOrWhiteSpace(BallInCourtFilter) && !string.Equals(BallInCourtFilter, "all", StringComparison.OrdinalIgnoreCase))
        {
            query = BallInCourtFilter.ToLowerInvariant() switch
            {
                "materials / qa admin" or "qa" => query.Where(e => !e.IsResolved && (string.IsNullOrWhiteSpace(e.BallInCourt) || e.BallInCourt == "Materials / QA Admin")),
                "project manager" or "pm" => query.Where(e => !e.IsResolved && e.BallInCourt == "Project Manager"),
                "vendor" => query.Where(e => !e.IsResolved && e.BallInCourt == "Vendor"),
                "client" => query.Where(e => !e.IsResolved && e.BallInCourt == "Client"),
                "recognized" => query.Where(e => !e.IsResolved && e.BallInCourt == "Recognized"),
                "resolved" => query.Where(e => e.IsResolved || e.BallInCourt == "Resolved"),
                _ => query.Where(e => string.Equals(e.BallInCourt, BallInCourtFilter, StringComparison.OrdinalIgnoreCase))
            };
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
        if (!string.IsNullOrWhiteSpace(ErrorTypeFilter) && !string.Equals(ErrorTypeFilter, "all", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(e => e.ErrorType.Equals(ErrorTypeFilter, StringComparison.OrdinalIgnoreCase));
        }

        // 6. Search Term Filter
        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            var term = SearchTerm.Trim().ToLowerInvariant();
            query = query.Where(e =>
                (e.ErrorId ?? "").ToLowerInvariant().Contains(term) ||
                (e.InspectionId ?? "").ToLowerInvariant().Contains(term) ||
                (e.OrderId ?? "").ToLowerInvariant().Contains(term) ||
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
                (e.YardName ?? "").ToLowerInvariant().Contains(term) ||
                (e.OriginYard ?? "").ToLowerInvariant().Contains(term) ||
                e.ErrorDescription.ToLowerInvariant().Contains(term) ||
                e.ErrorType.ToLowerInvariant().Contains(term) ||
                (e.ResolutionAction ?? "").ToLowerInvariant().Contains(term) ||
                (e.ResolutionNotes ?? "").ToLowerInvariant().Contains(term)
            );
        }

        // 7. Column-Header Sorting
        SortDir = string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "desc" : "asc";
        if (!string.IsNullOrWhiteSpace(SortBy))
        {
            bool desc = string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase);
            query = SortBy.Trim().ToLowerInvariant() switch
            {
                "jpkey" => desc
                    ? query.OrderByDescending(e => e.JpKey, StringComparer.OrdinalIgnoreCase).ThenByDescending(e => e.CreatedAt)
                    : query.OrderBy(e => e.JpKey, StringComparer.OrdinalIgnoreCase).ThenByDescending(e => e.CreatedAt),
                "vendor" => desc
                    ? query.OrderByDescending(e => e.VendorName, StringComparer.OrdinalIgnoreCase).ThenByDescending(e => e.PoNumber, StringComparer.OrdinalIgnoreCase)
                    : query.OrderBy(e => e.VendorName, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.PoNumber, StringComparer.OrdinalIgnoreCase),
                "packingslip" => desc
                    ? query.OrderByDescending(e => e.PackingSlipNumber, StringComparer.OrdinalIgnoreCase)
                    : query.OrderBy(e => e.PackingSlipNumber, StringComparer.OrdinalIgnoreCase),
                "item" => desc
                    ? query.OrderByDescending(e => e.ItemDescription ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenByDescending(e => e.HeatNumber ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                    : query.OrderBy(e => e.ItemDescription ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.HeatNumber ?? string.Empty, StringComparer.OrdinalIgnoreCase),
                "ballincourt" => desc
                    ? query.OrderByDescending(e => e.IsResolved ? "Resolved" : (e.BallInCourt ?? string.Empty), StringComparer.OrdinalIgnoreCase)
                    : query.OrderBy(e => e.IsResolved ? "Resolved" : (e.BallInCourt ?? string.Empty), StringComparer.OrdinalIgnoreCase),
                "qc" => desc
                    ? query.OrderByDescending(e => e.IsQcChecked).ThenByDescending(e => e.CreatedAt)
                    : query.OrderBy(e => e.IsQcChecked).ThenByDescending(e => e.CreatedAt),
                "scm" => desc
                    ? query.OrderByDescending(e => e.IsSubmittedToScm).ThenByDescending(e => e.ScmSubmittedAt)
                    : query.OrderBy(e => e.IsSubmittedToScm).ThenBy(e => e.ScmSubmittedAt),
                "errortype" => desc
                    ? query.OrderByDescending(e => e.ErrorType, StringComparer.OrdinalIgnoreCase).ThenByDescending(e => e.CreatedAt)
                    : query.OrderBy(e => e.ErrorType, StringComparer.OrdinalIgnoreCase).ThenByDescending(e => e.CreatedAt),
                "status" => desc
                    ? query.OrderByDescending(e => e.IsResolved ? 2 : (e.Status == "In Review" ? 1 : 0)).ThenByDescending(e => e.CreatedAt)
                    : query.OrderBy(e => e.IsResolved ? 2 : (e.Status == "In Review" ? 1 : 0)).ThenByDescending(e => e.CreatedAt),
                _ => query
            };
        }

        Errors = query.ToList();
    }

    private IActionResult RedirectWithFilters()
    {
        return RedirectToPage(new { StatusFilter, BallInCourtFilter, QcFilter, ScmFilter, ErrorTypeFilter, YardFilter, SearchTerm, SortBy, SortDir });
    }

    public async Task<IActionResult> OnPostRouteErrorAsync(
        int errorId,
        string toStage,
        string? actor,
        string? routingNote)
    {
        var error = await _context.InspectionErrors.FindAsync(errorId);
        if (error == null) return NotFound();
        if (!CanManageError(error)) return Forbid();

        if (string.IsNullOrWhiteSpace(toStage))
        {
            if (TempData != null) TempData["WarningMessage"] = "Please select a valid stage to route the error to.";
            return RedirectWithFilters();
        }

        var effectiveActor = string.IsNullOrWhiteSpace(actor) ? _personaService.CurrentPersona.DisplayName : actor.Trim();
        await _errorLogService.RouteErrorAsync(error, toStage, effectiveActor, routingNote);

        if (TempData != null) TempData["SuccessMessage"] = $"Error for shipment {error.JpKey} (Line {error.AffectedLineNumber ?? "1"}) routed to {error.BallInCourt} by {effectiveActor}!";

        return RedirectWithFilters();
    }

    public async Task<IActionResult> OnPostResolveErrorAsync(
        int errorId,
        string resolutionAction,
        string resolutionNotes,
        string? resolvedBy,
        bool markQcChecked,
        string? qcNotes,
        bool markScmSubmitted,
        DateTime? scmSubmittedAt,
        string? scmNotes,
        string? releaseBin = null,
        string? releaseBinDetail = null)
    {
        var error = await _context.InspectionErrors.FindAsync(errorId);
        if (error == null) return NotFound();
        if (!CanManageError(error)) return Forbid();

        var effectiveResolvedBy = string.IsNullOrWhiteSpace(resolvedBy) ? _personaService.CurrentPersona.DisplayName : resolvedBy.Trim();
        var (success, errorMessage) = await _errorLogService.ResolveErrorAsync(
            error,
            resolutionAction,
            resolutionNotes,
            effectiveResolvedBy,
            markQcChecked,
            qcNotes,
            markScmSubmitted,
            scmSubmittedAt,
            scmNotes,
            releaseBin,
            releaseBinDetail);

        if (!success)
        {
            if (TempData != null) TempData["WarningMessage"] = errorMessage;
            return RedirectWithFilters();
        }

        if (TempData != null) TempData["SuccessMessage"] = $"Error for shipment {error.JpKey} (PO {error.PoNumber}) successfully resolved ({error.ResolutionAction}) by {error.ResolvedBy}!";

        return RedirectWithFilters();
    }

    public async Task<IActionResult> OnPostReopenErrorAsync(int errorId, string? reopenReason)
    {
        var error = await _context.InspectionErrors.FindAsync(errorId);
        if (error == null) return NotFound();
        if (!CanManageError(error)) return Forbid();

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
            _personaService.CurrentPersona.DisplayName,
            $"Reopened: {note}");

        await _errorLogService.SyncQuarantineInventoryAsync(error);
        await _context.SaveChangesAsync();

        if (TempData != null) TempData["SuccessMessage"] = $"Inspection error for shipment {error.JpKey} has been reopened and returned to Materials / QA Admin.";

        return RedirectWithFilters();
    }

    public async Task<IActionResult> OnPostUpdateScmStatusAsync(int errorId, bool isSubmitted, DateTime? submittedAt, string? notes)
    {
        var error = await _context.InspectionErrors.FindAsync(errorId);
        if (error == null) return NotFound();
        if (!CanManageError(error)) return Forbid();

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

        return RedirectWithFilters();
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
        bool isSubmittedToScm,
        string? yardName = null,
        string? originYard = null)
    {
        if (string.IsNullOrWhiteSpace(jpKey) || string.IsNullOrWhiteSpace(poNumber) || string.IsNullOrWhiteSpace(vendorName))
        {
            if (TempData != null) TempData["WarningMessage"] = "Please fill in all required shipment fields (JP Key, PO#, Vendor).";
            return RedirectWithFilters();
        }

        var entry = await _context.ReceivingLogs
            .FirstOrDefaultAsync(r => r.JpKey == jpKey.Trim() || r.PoNumber == poNumber.Trim());

        var effectiveYard = !string.IsNullOrWhiteSpace(yardName)
            ? yardName.Trim()
            : (!string.IsNullOrWhiteSpace(entry?.YardName)
                ? entry.YardName.Trim()
                : (_personaService.CurrentPersona.AssignedYard ?? "Shep North"));

        var effectiveOriginYard = !string.IsNullOrWhiteSpace(originYard)
            ? originYard.Trim()
            : (string.IsNullOrWhiteSpace(entry?.OriginYard) ? null : entry.OriginYard.Trim());

        if (!_personaService.CanPerformFloorOps(effectiveYard))
        {
            return Forbid();
        }

        // Floor roles (Unloader / Receiver / Kitter) can recognize/log discrepancies internally,
        // but CANNOT push custody outside Materials or mark QC/SCM complete on creation.
        bool canApproveExit = _personaService.CanApproveDepartmentExit(effectiveYard) || _personaService.CurrentPersona.IsQaRole;
        var assignedBic = canApproveExit && !string.IsNullOrWhiteSpace(ballInCourt)
            ? ballInCourt.Trim()
            : "Materials / QA Admin";
        bool effectiveQcChecked = canApproveExit && (isQcChecked || (entry?.QcMtrCheck == "Complete"));
        bool effectiveScmSubmitted = canApproveExit && isSubmittedToScm;

        var existingErrIds = await _context.InspectionErrors
            .Select(e => e.ErrorId)
            .Where(id => !string.IsNullOrEmpty(id))
            .ToListAsync();
        bool isIy = entry?.SourceBolId.HasValue == true || !string.IsNullOrWhiteSpace(effectiveOriginYard);
        string resolvedJob = string.IsNullOrWhiteSpace(jobNumber) ? (entry?.JobNumber ?? "251078") : jobNumber.Trim();
        string errPurch = UniqueIdService.ToPurchaserCode(entry?.PurchaserType, isIy);
        string newErrId = UniqueIdService.GenerateErrorId(existingErrIds, resolvedJob, errPurch, effectiveYard, isIy);

        var newErr = new InspectionError
        {
            ReceivingLogEntryId = entry?.Id ?? 0,
            ErrorId = newErrId,
            InspectionId = entry?.InspectionId ?? string.Empty,
            OrderId = entry?.OrderId ?? string.Empty,
            PurchaserType = errPurch,
            JpKey = jpKey.Trim(),
            JobNumber = resolvedJob,
            PoNumber = poNumber.Trim(),
            VendorName = vendorName.Trim(),
            PackingSlipNumber = string.IsNullOrWhiteSpace(packingSlipNumber) ? (entry?.PackingSlipNumber ?? "TBD") : packingSlipNumber.Trim(),
            InspectorName = string.IsNullOrWhiteSpace(inspectorName) ? (entry?.ReceiverName ?? _personaService.CurrentPersona.DisplayName) : inspectorName.Trim(),
            ArrivalDate = entry?.ArrivalDateTime ?? DateTime.Now,
            DateInspected = entry?.ReceiveEndTime ?? DateTime.Now,
            IsQcChecked = effectiveQcChecked,
            QcCheckedAt = effectiveQcChecked ? DateTime.Now : null,
            IsSubmittedToScm = effectiveScmSubmitted,
            ScmSubmittedAt = effectiveScmSubmitted ? DateTime.Now : null,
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
            YardName = effectiveYard,
            OriginYard = effectiveOriginYard,
            SourceBolId = entry?.SourceBolId,
            Status = "Open",
            IsResolved = false,
            CreatedAt = DateTime.Now
        };

        _errorLogService.AppendRoutingHistory(
            newErr,
            "Recognized",
            newErr.BallInCourt,
            newErr.InspectorName ?? _personaService.CurrentPersona.DisplayName,
            newErr.ErrorDescription);

        _context.InspectionErrors.Add(newErr);
        await _context.SaveChangesAsync();

        await _errorLogService.SyncQuarantineInventoryAsync(newErr);

        if (TempData != null) TempData["SuccessMessage"] = $"New inspection error logged for {newErr.JpKey} ({newErr.ErrorType}) at {newErr.YardName} assigned to {newErr.BallInCourt}.";

        return RedirectToPage(new { StatusFilter = "open", YardFilter });
    }
}
