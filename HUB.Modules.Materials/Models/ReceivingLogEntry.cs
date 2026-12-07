namespace MaterialsAlstar.Models;

public class ReceivingLogEntry
{
    public int Id { get; set; }
    public string InspectionId { get; set; } = string.Empty; // Canonical ID e.g. INS-251078-AS-SN-0001
    public string OrderId { get; set; } = string.Empty; // Upstream ORD-... link (many-to-1)
    public string PurchaserType { get; set; } = "AS"; // AS, CS, IY
    public string JpKey { get; set; } = string.Empty; // e.g. 251078C0123
    public string? JobNumber { get; set; } // Optional: client-supplied shipments may not have job identified yet
    public string PoNumber { get; set; } = string.Empty; // Required
    public string VendorName { get; set; } = string.Empty; // Required
    public string PackingSlipNumber { get; set; } = string.Empty; // Required
    public string BolNumber { get; set; } = string.Empty; // Required
    public int PalletCount { get; set; }
    public int CrateCount { get; set; }
    public int BoxCount { get; set; }
    public string PackageSummary => $"{PalletCount} Pallet{(PalletCount == 1 ? "" : "s")}, {CrateCount} Crate{(CrateCount == 1 ? "" : "s")}, {BoxCount} Box{(BoxCount == 1 ? "" : "es")}";
    public string LoadType { get; set; } = string.Empty; // e.g. SNG, Pipe, Valves, Flanges & Fittings
    public string StagingLocation { get; set; } = "Walkway"; // e.g. Walkway, 1W Pad, 2W Pad, Warehouse Floor, Warehouse Bin, etc.
    public DateTime ArrivalDateTime { get; set; } = DateTime.Now;
    public string? PhotoPath { get; set; } // Relative URL to uploaded photo / camera image
    public string Status { get; set; } = "Landed - Pending Inspection"; // "Pending Admin Verification", "Landed - Pending Inspection", "In Inspection", "Complete"
    public bool IsAdminVerified { get; set; } = true; // false for ad-hoc entries until admin reviews
    public string? AdminVerifiedBy { get; set; }
    public DateTime? AdminVerifiedAt { get; set; }
    public int? ExpectedOrderId { get; set; } // Link to source ExpectedOrder if accepted from ordering log
    public string? ClientName { get; set; }
    public string? ProjectManager { get; set; }
    public string? Notes { get; set; }
    public string? ReceiverName { get; set; }
    public string? Unloader { get; set; }
    public string? MrrNumber { get; set; } // Material Receiving Report #
    public string? ClientPo { get; set; }
    public string? FreeIssue { get; set; } // Y / N
    public string? MaterialsMtrCheck { get; set; } // Complete, N/A, Pending
    public string? MaterialsMtrComments { get; set; }
    public string? QcMtrCheck { get; set; } // Complete, N/A, Pending
    public string? QcMtrComments { get; set; }
    public string? DocumentLink { get; set; } // Link to Drive folder / documents
    public DateTime? ReceivingCompletedAt { get; set; }
    public string? RecId { get; set; } // e.g. REC-0001

    // SCM Submission Tracking
    public bool IsSubmittedToScm { get; set; } = false;
    public DateTime? ScmSubmittedAt { get; set; }
    public string? ScmNotes { get; set; }

    // Inspection Metadata & Progress
    public DateTime? ReceiveStartTime { get; set; } // Set when physical inspection starts
    public DateTime? ReceiveEndTime { get; set; } // Set when inspection is submitted
    public string? InspectionDraftJson { get; set; } // Auto-saved draft data for in-progress inspection
    public string? InspectionNotes { get; set; } // Inspector notes on completion

    // Multi-yard & inter-yard transfer fields
    public string OrderSuffix { get; set; } = "C";
    public string YardName { get; set; } = "Shep North";
    public string? OriginYard { get; set; }
    public int? SourceBolId { get; set; }

    // QA Audit Log & VISTA Handshake
    public bool HasPressurizedMaterial { get; set; }
    public string AuditStatus { get; set; } = "Pending Audit"; // "Pending Audit", "Approved for VISTA", "QA Hold"
    public string? AuditReviewedBy { get; set; }
    public DateTime? AuditReviewedAt { get; set; }
    public string? VistaExportBatch { get; set; }
    public DateTime? VistaExportedAt { get; set; }
    public string? VistaExportedBy { get; set; }

    // Audit PDF Attachment (uploaded in Audit Log, linked directly to this Inspection Log entry)
    public string? AuditPdfPath { get; set; }
    public string? AuditPdfFileName { get; set; }
    public DateTime? AuditPdfUploadedAt { get; set; }
    public string? AuditPdfUploadedBy { get; set; }
    public string CustomFieldsJson { get; set; } = string.Empty;
}
