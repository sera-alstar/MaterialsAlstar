using System.Diagnostics;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;
using MaterialsAlstar.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MaterialsAlstar.Controllers;

public class MaterialsController : Controller
{
    private readonly AppDbContext _context;
    private readonly IUserPersonaService _personaService;
    private readonly DatabaseSchemaCatalog _schemaCatalog;

    public MaterialsController(
        AppDbContext context,
        IUserPersonaService? personaService = null,
        DatabaseSchemaCatalog? schemaCatalog = null)
    {
        _context = context;
        _personaService = personaService ?? new UserPersonaService();
        _schemaCatalog = schemaCatalog ?? new DatabaseSchemaCatalog();
    }

    [HttpGet("/PipelineBreakdown")]
    [HttpGet("/Materials")]
    [HttpGet("/Materials/Index")]
    [HttpGet("/Materials/PipelineBreakdown")]
    public async Task<IActionResult> Index()
    {
        var vm = new MaterialsIndexViewModel(_personaService, _schemaCatalog);

        // 0. Ordering Dashboard & 1. Ordering Log scoped counts
        var expectedOrders = await _context.ExpectedOrders.AsNoTracking().ToListAsync();
        var scopedOrders = expectedOrders
            .Where(o => !o.IsStructural &&
                        _personaService.CanAccessYard(o.DestinationYard) &&
                        _personaService.MatchesClientJobScope(o.ClientName, o.JobNumber))
            .ToList();

        vm.OrderingDashboardRequestCount = scopedOrders.Count(o =>
            !o.IsInterYardTransfer &&
            (string.Equals(o.OrderStage, "Requested", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(o.OrderStage, "Quoting", StringComparison.OrdinalIgnoreCase)));

        vm.OrderingDashboardOrderedCount = scopedOrders.Count(o =>
            !o.HasLandedInYard &&
            (string.IsNullOrWhiteSpace(o.OrderStage) ||
             string.Equals(o.OrderStage, "Ordered", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(o.OrderStage, "PartiallyReceived", StringComparison.OrdinalIgnoreCase)));

        var unlandedOrders = scopedOrders.Where(o =>
            !o.HasLandedInYard &&
            !string.Equals(o.OrderStage, "Requested", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(o.OrderStage, "Quoting", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(o.OrderStage, "Cancelled", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(o.OrderingYard, "S", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(o.DestinationYard, "Site", StringComparison.OrdinalIgnoreCase)).ToList();
        vm.OrderingActiveCount = unlandedOrders.Count;
        vm.OrderingPastDueCount = unlandedOrders.Count(o =>
            string.Equals(o.YardStatus, "Past Due", StringComparison.OrdinalIgnoreCase) ||
            (o.ExpectedDate.HasValue && o.ExpectedDate.Value.Date < new DateTime(2026, 10, 5) && !o.IsInterYardTransfer));
        vm.OrderingInterYardCount = unlandedOrders.Count(o => o.IsInterYardTransfer);

        // 2. Receiving Log scoped counts
        var recLogs = await _context.ReceivingLogs.AsNoTracking().ToListAsync();
        var scopedRecLogs = recLogs
            .Where(r => _personaService.CanAccessYard(r.YardName) &&
                        _personaService.MatchesClientJobScope(r.ClientName, r.JobNumber))
            .ToList();

        var activeRecQueue = scopedRecLogs
            .Where(r => !string.Equals(r.Status, "Approved", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(r.Status, "Approved - Pending QA", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(r.Status, "Complete", StringComparison.OrdinalIgnoreCase))
            .ToList();
        vm.ReceivingQueueCount = activeRecQueue.Count;
        vm.ReceivingInspectingCount = activeRecQueue.Count(r =>
            string.Equals(r.Status, "In Inspection", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(r.Status, "Inspecting", StringComparison.OrdinalIgnoreCase));
        vm.ReceivingPendingApprovalCount = activeRecQueue.Count(r => string.Equals(r.Status, "Pending Admin Approval", StringComparison.OrdinalIgnoreCase));

        // 2b. Audit Log scoped counts
        var auditSubmissions = scopedRecLogs
            .Where(r => string.Equals(r.Status, "Pending Audit", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(r.AuditStatus, "Pending Audit", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(r.AuditStatus, "Approved for VISTA", StringComparison.OrdinalIgnoreCase))
            .ToList();
        vm.AuditPendingCount = auditSubmissions.Count(r => string.Equals(r.AuditStatus, "Pending Audit", StringComparison.OrdinalIgnoreCase));
        vm.AuditPendingQaCount = auditSubmissions.Count(r => string.Equals(r.AuditStatus, "Pending Audit", StringComparison.OrdinalIgnoreCase) && r.HasPressurizedMaterial);
        vm.AuditPendingAdminCount = auditSubmissions.Count(r => string.Equals(r.AuditStatus, "Pending Audit", StringComparison.OrdinalIgnoreCase) && !r.HasPressurizedMaterial);
        vm.AuditApprovedCount = auditSubmissions.Count(r => string.Equals(r.AuditStatus, "Approved for VISTA", StringComparison.OrdinalIgnoreCase));

        // 3. Error Log scoped counts
        var errors = await _context.InspectionErrors.AsNoTracking().ToListAsync();
        var scopedErrors = errors
            .Where(e => _personaService.CanAccessError(e.YardName, e.OriginYard) &&
                        _personaService.MatchesClientJobScope(null, ExtractErrorJobNumber(e)))
            .ToList();

        vm.ErrorOpenCount = scopedErrors.Count(e => !e.IsResolved);
        vm.ErrorQuarantinedCount = scopedErrors.Count(e => !e.IsResolved && e.IsQuarantinedInInventory);

        // 4. Inventory Log scoped counts
        var allMaterials = await _context.Materials
            .AsNoTracking()
            .OrderBy(m => m.JobNumber)
            .ThenBy(m => m.PoNumber)
            .ThenBy(m => m.Id)
            .ToListAsync();

        vm.Materials = allMaterials
            .Where(m => _personaService.CanAccessYard(m.YardName) &&
                        _personaService.MatchesClientJobScope(null, m.JobNumber))
            .ToList();

        vm.InventoryUniqueBomCount = vm.Materials
            .Select(m => (!string.IsNullOrWhiteSpace(m.BomId) && !m.BomId.Equals("N/A", StringComparison.OrdinalIgnoreCase))
                ? m.BomId.Trim()
                : (m.Description ?? string.Empty).Trim())
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        vm.InventoryShipmentCount = vm.Materials
            .Select(m => !string.IsNullOrWhiteSpace(m.FormNumber) ? m.FormNumber.Trim() : m.ReceiverId.Trim())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        vm.InventoryStagedCount = vm.Materials.Count(m => string.Equals(m.TransactionType, "Staged", StringComparison.OrdinalIgnoreCase));
        vm.InventoryQuarantinedCount = vm.Materials.Count(m => string.Equals(m.TransactionType, "Quarantine", StringComparison.OrdinalIgnoreCase));

        vm.InventoryOutboundCount = allMaterials
            .Where(m => string.Equals(m.TransactionType, "Outbound", StringComparison.OrdinalIgnoreCase) && !m.IsOutboundCleared)
            .Where(m => (_personaService.CanAccessYard(m.OriginYard ?? m.YardName) ||
                         (!string.IsNullOrWhiteSpace(m.DestinationYard) && _personaService.CanAccessYard(m.DestinationYard))) &&
                        _personaService.MatchesClientJobScope(null, m.JobNumber))
            .Count();

        // 4b. Kitting Log scoped counts
        var kittingLogs = await _context.KittingLogs.AsNoTracking().ToListAsync();
        var scopedKitting = kittingLogs
            .Where(k => _personaService.CanAccessYard(k.OriginYard) &&
                        _personaService.MatchesClientJobScope(k.ClientName, k.JobNumber))
            .ToList();

        vm.KittingOpenCount = scopedKitting.Count(k => string.Equals(k.Status, "Open - Pending Kitting", StringComparison.OrdinalIgnoreCase));
        vm.KittingInProgressCount = scopedKitting.Count(k => string.Equals(k.Status, "In Progress - Kitting", StringComparison.OrdinalIgnoreCase));
        vm.KittingPendingApprovalCount = scopedKitting.Count(k => string.Equals(k.Status, "Staged - Pending Admin Review", StringComparison.OrdinalIgnoreCase));
        vm.KittingQueueCount = vm.KittingOpenCount + vm.KittingInProgressCount + vm.KittingPendingApprovalCount;

        // 5. Shipping Log scoped counts
        var bols = await _context.BillsOfLading.AsNoTracking().ToListAsync();
        var scopedBols = bols
            .Where(b => (_personaService.CanAccessYard(b.OriginYard) ||
                         (b.IsInterYardTransfer && _personaService.CanAccessYard(b.DestinationYard))) &&
                        _personaService.MatchesClientJobScope(null, b.JobNumber))
            .ToList();

        vm.ShippingReadyCount = scopedBols.Count(b => !string.Equals(b.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase));
        vm.ShippingDispatchedCount = scopedBols.Count(b => string.Equals(b.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase));
        vm.ShippingInterYardCount = scopedBols.Count(b => b.IsInterYardTransfer);

        return View(vm);
    }

    [HttpGet("/Privacy")]
    [HttpGet("/Materials/Privacy")]
    public IActionResult Privacy() => View();

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    [IgnoreAntiforgeryToken]
    [HttpGet("/Error")]
    [HttpGet("/Materials/Error")]
    public IActionResult Error()
    {
        return View(new ErrorViewModel
        {
            RequestId = Activity.Current?.Id ?? HttpContext?.TraceIdentifier
        });
    }

    private static string ExtractErrorJobNumber(InspectionError error)
    {
        if (!string.IsNullOrWhiteSpace(error.JobNumber)) return error.JobNumber;
        if (!string.IsNullOrWhiteSpace(error.JpKey) && error.JpKey.Length >= 7) return error.JpKey.Substring(0, 7);
        return error.JpKey;
    }
}
