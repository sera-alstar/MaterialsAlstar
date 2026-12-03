using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.ViewModels;

public class AuditLogViewModel
{
    private readonly IUserPersonaService _personaService;

    public AuditLogViewModel(IUserPersonaService? personaService = null)
    {
        _personaService = personaService ?? new UserPersonaService();
    }

    public string ActiveTab { get; set; } = "all"; // "all", "pending", "pending-qa", "pending-admin", "approved-vista", "exported"
    public string? YardFilter { get; set; }
    public string? SearchTerm { get; set; }
    public string SortBy { get; set; } = "date";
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

    public string NextDir(string col) =>
        string.Equals(SortBy, col, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(SortDir, "asc", StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";

    public string SortIcon(string col)
    {
        if (!string.Equals(SortBy, col, StringComparison.OrdinalIgnoreCase)) return string.Empty;
        return string.Equals(SortDir, "asc", StringComparison.OrdinalIgnoreCase) ? "▲" : "▼";
    }

    public static int GetAuditSortRank(ReceivingLogEntry e)
    {
        if (!string.IsNullOrEmpty(e.VistaExportBatch)) return 4;
        if (IsApprovedForVista(e)) return 3;
        if (IsQaHold(e)) return 1;
        return 2;
    }

    public static bool IsQaHold(ReceivingLogEntry e)
    {
        return string.Equals(e.AuditStatus, "QA Hold", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(e.Status, "QA Hold", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsPendingAudit(ReceivingLogEntry e)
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

    public static bool IsApprovedForVista(ReceivingLogEntry e)
    {
        if (IsPendingAudit(e) || IsQaHold(e)) return false;
        return string.Equals(e.AuditStatus, "Approved for VISTA", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(e.Status, "Approved for VISTA", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(e.Status, "Complete", StringComparison.OrdinalIgnoreCase);
    }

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
}
