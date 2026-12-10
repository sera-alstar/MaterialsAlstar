using System.Reflection;
using MaterialsAlstar.Controllers;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;
using MaterialsAlstar.ViewModels;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace MaterialsAlstar.Pages;

public interface IMvcTestPage
{
    PageContext? PageContext { get; set; }
    ITempDataDictionary TempData { get; set; }
    IUrlHelper? Url { get; set; }
}

internal sealed class InMemoryTempDataProvider : ITempDataProvider
{
    public IDictionary<string, object?> LoadTempData(HttpContext context) => new Dictionary<string, object?>();
    public void SaveTempData(HttpContext context, IDictionary<string, object?> values) { }
}

internal sealed class NullTestWebHostEnvironment : IWebHostEnvironment
{
    public string WebRootPath { get; set; } = string.Empty;
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    public string ApplicationName { get; set; } = "MaterialsAlstar";
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public string ContentRootPath { get; set; } = string.Empty;
    public string EnvironmentName { get; set; } = "Development";
}

internal static class MvcTestExecutionHelper
{
    public static void PrepareController(Controller controller, IMvcTestPage adapter)
    {
        var httpContext = adapter.PageContext?.HttpContext ?? new DefaultHttpContext();
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };
        controller.TempData = adapter.TempData ?? new TempDataDictionary(httpContext, new InMemoryTempDataProvider());
        adapter.TempData = controller.TempData;
        if (adapter.Url != null)
        {
            controller.Url = adapter.Url;
        }
    }

    public static IActionResult AdaptResult(IActionResult result, Controller controller, IMvcTestPage adapter)
    {
        adapter.TempData = controller.TempData;
        if (result is RedirectToActionResult redirect)
        {
            if (!string.IsNullOrWhiteSpace(redirect.ControllerName))
            {
                return new RedirectToPageResult("/" + redirect.ControllerName);
            }
            return new RedirectToPageResult(null);
        }
        return result;
    }

    public static void UnwrapAndCopyViewModel<TViewModel>(
        IActionResult result,
        Controller controller,
        IMvcTestPage adapter,
        TViewModel target)
        where TViewModel : class
    {
        adapter.TempData = controller.TempData;
        var viewResult = Assert.IsType<ViewResult>(result);
        var vm = Assert.IsType<TViewModel>(viewResult.Model);

        foreach (var prop in typeof(TViewModel).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (prop.CanRead && prop.CanWrite && prop.GetIndexParameters().Length == 0)
            {
                prop.SetValue(target, prop.GetValue(vm));
            }
        }
    }
}

public class IndexModel : MaterialsIndexViewModel, IMvcTestPage
{
    private readonly MaterialsController _controller;

    public IndexModel(AppDbContext context, IUserPersonaService? personaService = null)
        : base(personaService ?? new UserPersonaService())
    {
        var resolvedPersona = personaService ?? new UserPersonaService();
        _controller = new MaterialsController(context, resolvedPersona);
    }

    public PageContext? PageContext { get; set; }
    public ITempDataDictionary TempData { get; set; } = new TempDataDictionary(new DefaultHttpContext(), new InMemoryTempDataProvider());
    public IUrlHelper? Url { get; set; }

    public async Task OnGetAsync()
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.Index();
        MvcTestExecutionHelper.UnwrapAndCopyViewModel<MaterialsIndexViewModel>(result, _controller, this, this);
    }
}

public class OrderingLogModel : OrderingLogViewModel, IMvcTestPage
{
    private readonly OrderingLogController _controller;

    public OrderingLogModel(AppDbContext context, IWebHostEnvironment? env, IUserPersonaService? personaService = null)
        : base(personaService ?? new UserPersonaService())
    {
        var resolvedPersona = personaService ?? new UserPersonaService();
        _controller = new OrderingLogController(context, env ?? new NullTestWebHostEnvironment(), resolvedPersona);
    }

    public PageContext? PageContext { get; set; }
    public ITempDataDictionary TempData { get; set; } = new TempDataDictionary(new DefaultHttpContext(), new InMemoryTempDataProvider());
    public IUrlHelper? Url { get; set; }

    public async Task OnGetAsync()
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.Index(
            ViewMode,
            ReferenceDateStr,
            YardFilter,
            SearchTerm,
            VendorFilter,
            LoadTypeFilter,
            YardStatusFilter,
            SortBy,
            SortDir);
        MvcTestExecutionHelper.UnwrapAndCopyViewModel<OrderingLogViewModel>(result, _controller, this, this);
    }

    public async Task<IActionResult> OnPostAcceptShipmentAsync(
        int expectedOrderId,
        string packingSlipNumber,
        string bolNumber,
        int palletCount,
        int crateCount,
        int boxCount,
        string selectedLoadType,
        string stagingLocation,
        IFormFile? shipmentPhoto,
        string? checkInNotes,
        string? stagingLocationDetail = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.AcceptShipment(
            expectedOrderId,
            packingSlipNumber,
            bolNumber,
            palletCount,
            crateCount,
            boxCount,
            selectedLoadType,
            stagingLocation,
            shipmentPhoto,
            checkInNotes,
            stagingLocationDetail,
            ViewMode,
            ReferenceDateStr,
            YardFilter,
            VendorFilter,
            LoadTypeFilter,
            YardStatusFilter,
            SearchTerm,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostCreateNewShipmentAsync(
        string vendorName,
        string poNumber,
        string? jobNumber,
        string packingSlipNumber,
        string bolNumber,
        int palletCount,
        int crateCount,
        int boxCount,
        string loadType,
        string stagingLocation,
        IFormFile? shipmentPhoto,
        string? notes,
        string? destinationYard = null,
        string? stagingLocationDetail = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.CreateNewShipment(
            vendorName,
            poNumber,
            jobNumber,
            packingSlipNumber,
            bolNumber,
            palletCount,
            crateCount,
            boxCount,
            loadType,
            stagingLocation,
            shipmentPhoto,
            notes,
            destinationYard,
            stagingLocationDetail,
            ViewMode,
            ReferenceDateStr,
            YardFilter,
            VendorFilter,
            LoadTypeFilter,
            YardStatusFilter,
            SearchTerm,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }
}

public class ReceivingLogModel : ReceivingLogViewModel, IMvcTestPage
{
    private readonly ReceivingLogController _controller;

    public ReceivingLogModel(AppDbContext context, IWebHostEnvironment? env, IUserPersonaService? personaService = null)
        : base(personaService ?? new UserPersonaService())
    {
        var resolvedPersona = personaService ?? new UserPersonaService();
        _controller = new ReceivingLogController(context, env ?? new NullTestWebHostEnvironment(), resolvedPersona);
    }

    public PageContext? PageContext { get; set; }
    public ITempDataDictionary TempData { get; set; } = new TempDataDictionary(new DefaultHttpContext(), new InMemoryTempDataProvider());
    public IUrlHelper? Url { get; set; }

    public async Task OnGetAsync()
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.Index(
            GroupBy,
            SearchTerm,
            StagingFilter,
            LoadTypeFilter,
            EntryStatusFilter,
            StatusFilter,
            YardFilter,
            SortBy,
            SortDir);
        MvcTestExecutionHelper.UnwrapAndCopyViewModel<ReceivingLogViewModel>(result, _controller, this, this);
    }

    public async Task<IActionResult> OnGetInspectionDataAsync(int entryId, string? receiverName)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.InspectionData(entryId, receiverName);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostApproveQaMtrAsync(int id, string? mrrNumber)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.ApproveQaMtr(
            id,
            mrrNumber,
            GroupBy,
            StagingFilter,
            LoadTypeFilter,
            EntryStatusFilter,
            StatusFilter,
            SearchTerm,
            YardFilter,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostApproveShipmentAsync(
        int entryId,
        string? jobNumber,
        string? assignedLoadType,
        string? stagingLocation,
        string? adminNotes,
        string? stagingLocationDetail = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.ApproveShipment(
            entryId,
            jobNumber,
            assignedLoadType,
            stagingLocation,
            adminNotes,
            stagingLocationDetail,
            GroupBy,
            StagingFilter,
            LoadTypeFilter,
            EntryStatusFilter,
            StatusFilter,
            SearchTerm,
            YardFilter,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostStartInspectionAsync(int entryId, string receiverName)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.StartInspection(
            entryId,
            receiverName,
            GroupBy,
            StagingFilter,
            LoadTypeFilter,
            EntryStatusFilter,
            StatusFilter,
            SearchTerm,
            YardFilter,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostUpdateStagingAsync(
        int entryId,
        string newStagingLocation,
        string? stagingLocationDetail = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.UpdateStaging(
            entryId,
            newStagingLocation,
            stagingLocationDetail,
            GroupBy,
            StagingFilter,
            LoadTypeFilter,
            EntryStatusFilter,
            StatusFilter,
            SearchTerm,
            YardFilter,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostSaveInspectionDraftAsync(InspectionDraftRequest request)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.SaveInspectionDraft(request);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostSubmitInspectionAsync(InspectionSubmitRequest request)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.SubmitInspection(request, YardFilter);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostApproveInspectionAsync(int entryId, string? adminNotes)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.ApproveInspection(
            entryId,
            adminNotes,
            GroupBy,
            StagingFilter,
            LoadTypeFilter,
            EntryStatusFilter,
            StatusFilter,
            SearchTerm,
            YardFilter,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostReturnInspectionAsync(int entryId, string returnReason)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.ReturnInspection(
            entryId,
            returnReason,
            GroupBy,
            StagingFilter,
            LoadTypeFilter,
            EntryStatusFilter,
            StatusFilter,
            SearchTerm,
            YardFilter,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }
}

public class ErrorLogModel : ErrorLogViewModel, IMvcTestPage
{
    private readonly ErrorLogController _controller;

    public ErrorLogModel(
        AppDbContext context,
        IErrorLogService? errorLogService = null,
        IUserPersonaService? personaService = null)
        : base(errorLogService ?? new ErrorLogService(context), personaService ?? new UserPersonaService())
    {
        var resolvedErrorSvc = errorLogService ?? new ErrorLogService(context);
        var resolvedPersona = personaService ?? new UserPersonaService();
        _controller = new ErrorLogController(context, resolvedErrorSvc, resolvedPersona);
    }

    public PageContext? PageContext { get; set; }
    public ITempDataDictionary TempData { get; set; } = new TempDataDictionary(new DefaultHttpContext(), new InMemoryTempDataProvider());
    public IUrlHelper? Url { get; set; }

    public async Task OnGetAsync()
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.Index(
            SearchTerm,
            StatusFilter,
            BallInCourtFilter,
            QcFilter,
            ScmFilter,
            ErrorTypeFilter,
            YardFilter,
            SortBy,
            SortDir);
        MvcTestExecutionHelper.UnwrapAndCopyViewModel<ErrorLogViewModel>(result, _controller, this, this);
    }

    public async Task<IActionResult> OnPostRouteErrorAsync(
        int errorId,
        string toStage,
        string? actor,
        string? routingNote)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.RouteError(
            errorId,
            toStage,
            actor,
            routingNote,
            StatusFilter,
            BallInCourtFilter,
            QcFilter,
            ScmFilter,
            ErrorTypeFilter,
            YardFilter,
            SearchTerm,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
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
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.ResolveError(
            errorId,
            resolutionAction,
            resolutionNotes,
            resolvedBy,
            markQcChecked,
            qcNotes,
            markScmSubmitted,
            scmSubmittedAt,
            scmNotes,
            releaseBin,
            releaseBinDetail,
            StatusFilter,
            BallInCourtFilter,
            QcFilter,
            ScmFilter,
            ErrorTypeFilter,
            YardFilter,
            SearchTerm,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostReopenErrorAsync(int errorId, string? reopenReason)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.ReopenError(
            errorId,
            reopenReason,
            StatusFilter,
            BallInCourtFilter,
            QcFilter,
            ScmFilter,
            ErrorTypeFilter,
            YardFilter,
            SearchTerm,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostUpdateScmStatusAsync(
        int errorId,
        bool isSubmitted,
        DateTime? submittedAt,
        string? notes)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.UpdateScmStatus(
            errorId,
            isSubmitted,
            submittedAt,
            notes,
            StatusFilter,
            BallInCourtFilter,
            QcFilter,
            ScmFilter,
            ErrorTypeFilter,
            YardFilter,
            SearchTerm,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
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
        int? affectedLineNumber,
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
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.CreateManualError(
            jpKey,
            poNumber,
            jobNumber,
            vendorName,
            packingSlipNumber,
            inspectorName,
            errorType,
            errorDescription,
            severity,
            affectedLineNumber,
            bomId,
            itemDescription,
            heatNumber,
            ballInCourt,
            quantityOrdered,
            quantityDue,
            quantityReceived,
            isQcChecked,
            isSubmittedToScm,
            yardName,
            originYard,
            YardFilter);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }
}

public class InventoryLogModel : InventoryLogViewModel, IMvcTestPage
{
    private readonly InventoryLogController _controller;

    public InventoryLogModel(
        AppDbContext context,
        IUserPersonaService? personaService = null,
        KittingSyncService? kittingSyncService = null)
        : base(personaService ?? new UserPersonaService())
    {
        var resolvedPersona = personaService ?? new UserPersonaService();
        _controller = new InventoryLogController(context, resolvedPersona, kittingSyncService);
    }

    public PageContext? PageContext { get; set; }
    public ITempDataDictionary TempData { get; set; } = new TempDataDictionary(new DefaultHttpContext(), new InMemoryTempDataProvider());
    public IUrlHelper? Url { get; set; }

    public async Task OnGetAsync()
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.Index(
            YardFilter,
            SearchTerm,
            SelectedTab,
            TypeFilter,
            CategoryFilter,
            PoFilter,
            FormFilter,
            BinFilter,
            HeatFilter,
            OutboundStatusFilter,
            SortBy,
            SortDir);
        MvcTestExecutionHelper.UnwrapAndCopyViewModel<InventoryLogViewModel>(result, _controller, this, this);
    }

    public async Task<IActionResult> OnPostLogKittingAsync(
        int sourceMaterialItemId,
        decimal quantity,
        string kittingType,
        string? controlNumber,
        string? priority,
        string? kitter,
        string? heatNumber,
        string? notes,
        string? yardFilter = null,
        string? selectedTab = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.LogKitting(
            sourceMaterialItemId,
            quantity,
            kittingType,
            controlNumber,
            priority,
            kitter,
            heatNumber,
            notes,
            yardFilter ?? YardFilter,
            selectedTab ?? SelectedTab,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostCreateBolFromSelectionAsync(
        string? selectedItemsJson,
        string? jobNumber,
        string? shipTo,
        string? kitter,
        string? type,
        string? notes,
        List<int>? itemIds,
        List<decimal>? quantities,
        List<string>? locations,
        string? destinationYard = null,
        string? stagingLocation = "Walkway",
        string? yardFilter = null,
        string? selectedTab = null,
        string? customLinesJson = null,
        string? destinationDepartment = null,
        string? priorities = null,
        string? controlNumber = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.CreateBolFromSelection(
            selectedItemsJson,
            jobNumber,
            shipTo,
            kitter,
            type,
            notes,
            itemIds,
            quantities,
            locations,
            destinationYard,
            stagingLocation,
            yardFilter ?? YardFilter,
            selectedTab ?? SelectedTab,
            customLinesJson,
            destinationDepartment,
            priorities,
            controlNumber,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostTogglePressureOverrideAsync(
        int materialId,
        bool isPressurized,
        string? reason,
        string? yardFilter = null,
        string? selectedTab = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.TogglePressureOverride(
            materialId,
            isPressurized,
            reason,
            yardFilter ?? YardFilter,
            selectedTab ?? SelectedTab,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }
}

public class KittingLogModel : KittingLogViewModel, IMvcTestPage
{
    private readonly KittingLogController _controller;

    public KittingLogModel(
        AppDbContext context,
        KittingSyncService kittingSyncService,
        ShippingService shippingService,
        IUserPersonaService? personaService = null)
        : base(personaService ?? new UserPersonaService())
    {
        var resolvedPersona = personaService ?? new UserPersonaService();
        _controller = new KittingLogController(context, kittingSyncService, shippingService, resolvedPersona);
    }

    public PageContext? PageContext { get; set; }
    public ITempDataDictionary TempData { get; set; } = new TempDataDictionary(new DefaultHttpContext(), new InMemoryTempDataProvider());
    public IUrlHelper? Url { get; set; }

    public async Task OnGetAsync()
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.Index(
            SearchTerm,
            StatusFilter,
            SortBy,
            SortDir,
            OpenId,
            YardFilter);
        MvcTestExecutionHelper.UnwrapAndCopyViewModel<KittingLogViewModel>(result, _controller, this, this);
    }

    public async Task<IActionResult> OnGetWorkbenchAsync(int id)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.Workbench(id);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnGetCheckRevisionAsync(int id, int rev)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.CheckRevision(id, rev);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostStartKittingAsync(int id)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.StartKitting(id, SearchTerm, StatusFilter, SortBy, SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostSavePickProgressAsync(int id, List<KittingPickLineUpdate>? lines = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.SavePickProgress(id, lines, SearchTerm, StatusFilter, SortBy, SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostSubmitStagedAsync(int id)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.SubmitStaged(id, SearchTerm, StatusFilter, SortBy, SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostApproveExitAsync(
        int id,
        string? destinationDepartment = null,
        string? custodyRecipient = null,
        string? approvalNotes = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.ApproveExit(
            id,
            destinationDepartment,
            custodyRecipient,
            approvalNotes,
            SearchTerm,
            StatusFilter,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostReturnToKitterAsync(int id, string? returnReason = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.ReturnToKitter(id, returnReason, SearchTerm, StatusFilter, SortBy, SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }
}

public class ShippingModel : ShippingViewModel, IMvcTestPage
{
    private readonly ShippingController _controller;

    public ShippingModel(
        AppDbContext context,
        IUserPersonaService? personaService = null,
        KittingSyncService? kittingSyncService = null)
        : base(personaService ?? new UserPersonaService())
    {
        var resolvedPersona = personaService ?? new UserPersonaService();
        _controller = new ShippingController(context, resolvedPersona, kittingSyncService);
    }

    public PageContext? PageContext { get; set; }
    public ITempDataDictionary TempData { get; set; } = new TempDataDictionary(new DefaultHttpContext(), new InMemoryTempDataProvider());
    public IUrlHelper? Url { get; set; }

    public async Task OnGetAsync()
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.Index(
            SearchTerm,
            TypeFilter,
            JobFilter,
            StatusFilter,
            YardFilter,
            SortBy,
            SortDir);
        MvcTestExecutionHelper.UnwrapAndCopyViewModel<ShippingViewModel>(result, _controller, this, this);
    }

    public async Task<IActionResult> OnPostCreateBolAsync(
        string jobNumber,
        string? shipFrom,
        string? shipTo,
        int batchId,
        string priorities,
        string type,
        string kitter,
        int palletCount,
        int crateCount,
        string? notes,
        string? status = null,
        string? lineItemsJson = null,
        string? originYard = null,
        string? destinationYard = null,
        string? controlNumber = null,
        string? stagingLocation = "Walkway",
        string? stagingLocationDetail = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.CreateBol(
            jobNumber,
            shipFrom,
            shipTo,
            batchId,
            priorities,
            type,
            kitter,
            palletCount,
            crateCount,
            notes,
            status,
            lineItemsJson,
            originYard,
            destinationYard,
            controlNumber,
            stagingLocation,
            stagingLocationDetail,
            StatusFilter,
            TypeFilter,
            JobFilter,
            YardFilter,
            SearchTerm,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostEditBolAsync(
        int id,
        string? bolNumber,
        string jobNumber,
        string? shipFrom,
        string? shipTo,
        int batchId,
        string priorities,
        string type,
        string kitter,
        int palletCount,
        int crateCount,
        string? notes,
        string? status = null,
        string? lineItemsJson = null,
        string? originYard = null,
        string? destinationYard = null,
        string? controlNumber = null,
        string? stagingLocation = "Walkway",
        string? stagingLocationDetail = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.EditBol(
            id,
            bolNumber,
            jobNumber,
            shipFrom,
            shipTo,
            batchId,
            priorities,
            type,
            kitter,
            palletCount,
            crateCount,
            notes,
            status,
            lineItemsJson,
            originYard,
            destinationYard,
            controlNumber,
            stagingLocation,
            stagingLocationDetail,
            StatusFilter,
            TypeFilter,
            JobFilter,
            YardFilter,
            SearchTerm,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostSignAndDispatchAsync(
        int id,
        string? bolNumber,
        string? driverName,
        string? carrierName,
        string? truckNumber,
        string? shipperSignedBy,
        string? signatureDataUrl,
        string? receiverName = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.SignAndDispatch(
            id,
            bolNumber,
            driverName,
            carrierName,
            truckNumber,
            shipperSignedBy,
            signatureDataUrl,
            receiverName,
            StatusFilter,
            TypeFilter,
            JobFilter,
            YardFilter,
            SearchTerm,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostDeductInventoryAsync(int id)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.DeductInventory(
            id,
            StatusFilter,
            TypeFilter,
            JobFilter,
            YardFilter,
            SearchTerm,
            SortBy,
            SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnGetAvailableStockAsync(string? search, string? yard = null, string? jobNumber = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.AvailableStock(search, yard, jobNumber);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnGetAssemblyItemsAsync(string? priority, string? kittingOrder, string? search)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.AssemblyItems(priority, kittingOrder, search);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostSaveLineItemsAsync(int id, string lineItemsJson)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.SaveLineItems(id, lineItemsJson);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostCreatePickListAsync(
        string jobNumber,
        string? originYard,
        string? destinationDepartment,
        string? destinationYard,
        string? shipTo,
        string? type,
        string? priorities,
        string? controlNumber,
        string? notes,
        string linesJson)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.CreatePickList(
            jobNumber,
            originYard,
            destinationDepartment,
            destinationYard,
            shipTo,
            type,
            priorities,
            controlNumber,
            notes,
            linesJson);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnGetPickListDetailsAsync(int bolId)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.PickListDetails(bolId);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostEditPickListAsync(
        int bolId,
        string? jobNumber,
        string? destinationDepartment,
        string? destinationYard,
        string? shipTo,
        string? type,
        string? priorities,
        string? controlNumber,
        string? notes,
        string linesJson)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.EditPickList(
            bolId,
            jobNumber,
            destinationDepartment,
            destinationYard,
            shipTo,
            type,
            priorities,
            controlNumber,
            notes,
            linesJson);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }
}

public class ReportingDashboardModel : ReportingDashboardViewModel, IMvcTestPage
{
    private readonly ReportingDashboardController _controller;

    public ReportingDashboardModel(AppDbContext context, IUserPersonaService? personaService = null)
        : base(personaService ?? new UserPersonaService())
    {
        _controller = new ReportingDashboardController(context, personaService ?? new UserPersonaService());
    }

    public PageContext? PageContext { get; set; }
    public ITempDataDictionary TempData { get; set; } = new TempDataDictionary(new DefaultHttpContext(), new InMemoryTempDataProvider());
    public IUrlHelper? Url { get; set; }

    public async Task OnGetAsync()
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.Index(YardFilter);
        MvcTestExecutionHelper.UnwrapAndCopyViewModel<ReportingDashboardViewModel>(result, _controller, this, this);
    }
}

public class OrderingDashboardModel : OrderingDashboardViewModel, IMvcTestPage
{
    private readonly OrderingDashboardController _controller;

    public OrderingDashboardModel(
        AppDbContext context,
        IUserPersonaService? personaService = null,
        IDatabaseModeService? dbModeService = null)
        : base(personaService ?? new UserPersonaService(), dbModeService)
    {
        _controller = new OrderingDashboardController(context, personaService ?? new UserPersonaService(), dbModeService);
    }

    public PageContext? PageContext { get; set; }
    public ITempDataDictionary TempData { get; set; } = new TempDataDictionary(new DefaultHttpContext(), new InMemoryTempDataProvider());
    public IUrlHelper? Url { get; set; }

    public async Task OnGetAsync()
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.Index(Tab, SearchTerm, PurchaserFilter, YardCodeFilter, SortBy, SortDir, LoadTypeFilter);
        MvcTestExecutionHelper.UnwrapAndCopyViewModel<OrderingDashboardViewModel>(result, _controller, this, this);
    }

    public async Task<IActionResult> OnGetOrderDetailsAsync(int id)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.OrderDetails(id);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostCreateOrderAsync(
        string jobNumber,
        string? clientName,
        string purchaserType,
        string orderingYard,
        string? loadType = null,
        string? requestedBy = null,
        string? projectManager = null,
        string? orderStage = null,
        string? quoteNumber = null,
        string? vendorName = null,
        string? poNumber = null,
        DateTime? nextExpectedReceivingDate = null,
        DateTime? expectedFulfillmentDate = null,
        string? driveLink = null,
        bool isLongLead = false,
        string? notes = null,
        string? lineItemsJson = null,
        string[]? loadTypes = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.CreateOrder(
            jobNumber, clientName, purchaserType, orderingYard, loadType,
            requestedBy, projectManager, orderStage, quoteNumber, vendorName, poNumber,
            nextExpectedReceivingDate, expectedFulfillmentDate, driveLink, isLongLead, notes, lineItemsJson,
            Tab, SearchTerm, PurchaserFilter, YardCodeFilter, SortBy, SortDir, loadTypes, LoadTypeFilter);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostUpdateOrderAsync(
        int id,
        string? clientName,
        string? projectManager,
        string? orderingYard,
        string? orderStage,
        string? quoteNumber,
        string? vendorName,
        string? poNumber,
        string? packingSlipNumber,
        string? loadType,
        DateTime? nextExpectedReceivingDate,
        DateTime? expectedFulfillmentDate,
        string? driveLink,
        bool isLongLead = false,
        string? notes = null,
        string? lineItemsJson = null,
        bool releaseToExpectedReceiving = false,
        string[]? loadTypes = null,
        string? requestedBy = null)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.UpdateOrder(
            id, clientName, projectManager, orderingYard, orderStage, quoteNumber,
            vendorName, poNumber, packingSlipNumber, loadType,
            nextExpectedReceivingDate, expectedFulfillmentDate, driveLink, isLongLead, notes, lineItemsJson,
            releaseToExpectedReceiving, Tab, SearchTerm, PurchaserFilter, YardCodeFilter, SortBy, SortDir, loadTypes, requestedBy, LoadTypeFilter);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostCancelOrderAsync(int id)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.CancelOrder(id, Tab, SearchTerm, PurchaserFilter, YardCodeFilter, SortBy, SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }
}

public class AuditLogModel : AuditLogViewModel, IMvcTestPage
{
    private readonly AuditLogController _controller;

    public AuditLogModel(
        AppDbContext context,
        IUserPersonaService? personaService = null,
        IWebHostEnvironment? env = null)
        : base(personaService ?? new UserPersonaService())
    {
        _controller = new AuditLogController(context, personaService ?? new UserPersonaService(), env);
    }

    public PageContext? PageContext { get; set; }
    public ITempDataDictionary TempData { get; set; } = new TempDataDictionary(new DefaultHttpContext(), new InMemoryTempDataProvider());
    public IUrlHelper? Url { get; set; }

    public async Task OnGetAsync()
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.Index(ActiveTab, YardFilter, SearchTerm, SortBy, SortDir);
        MvcTestExecutionHelper.UnwrapAndCopyViewModel<AuditLogViewModel>(result, _controller, this, this);
    }

    public async Task<IActionResult> OnPostApproveSubmissionAsync(int entryId, string? auditNotes)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.ApproveSubmission(entryId, auditNotes, ActiveTab, YardFilter, SearchTerm, SortBy, SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostRaiseQaErrorAsync(
        int entryId,
        int? affectedLineNumber,
        string errorType,
        string description,
        string severity,
        string? rootCause)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.RaiseQaError(
            entryId, affectedLineNumber, errorType, description, severity, rootCause,
            ActiveTab, YardFilter, SearchTerm, SortBy, SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostExportToVistaAsync(List<int>? selectedEntryIds)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.ExportToVista(selectedEntryIds, YardFilter, SearchTerm, SortBy, SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public async Task<IActionResult> OnPostUploadAuditPdfAsync(int entryId, IFormFile? auditPdf)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.UploadAuditPdf(entryId, auditPdf, ActiveTab, YardFilter, SearchTerm, SortBy, SortDir);
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }
}

public class DeveloperDatabaseModel : DeveloperDatabaseViewModel, IMvcTestPage
{
    private readonly DeveloperDatabaseController _controller;

    public DeveloperDatabaseModel(
        AppDbContext context,
        IDatabaseModeService modeService,
        LiveDatabasePersistenceService persistence,
        DatabaseSchemaCatalog schemaCatalog,
        SpreadsheetImportEngine importEngine,
        IUserPersonaService? personaService = null,
        IWebHostEnvironment? env = null,
        GoogleOAuthManager? googleOAuth = null,
        IGoogleSheetsApiAdapter? googleSheetsApi = null,
        GoogleSheetsSyncService? googleSyncService = null)
        : base(modeService, persistence, schemaCatalog, personaService ?? new UserPersonaService())
    {
        _controller = new DeveloperDatabaseController(
            context, modeService, persistence, schemaCatalog, importEngine,
            personaService ?? new UserPersonaService(), env, googleOAuth, googleSheetsApi, googleSyncService);
    }

    public PageContext? PageContext { get; set; }
    public ITempDataDictionary TempData { get; set; } = new TempDataDictionary(new DefaultHttpContext(), new InMemoryTempDataProvider());
    public IUrlHelper? Url { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var result = await _controller.Index(ActiveTableKey, TableSearch, ActiveTab);
        if (result is ViewResult)
        {
            MvcTestExecutionHelper.UnwrapAndCopyViewModel<DeveloperDatabaseViewModel>(result, _controller, this, this);
            return new PageResult();
        }
        return MvcTestExecutionHelper.AdaptResult(result, _controller, this);
    }

    public IActionResult OnPostSwitchMode(string mode)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        return MvcTestExecutionHelper.AdaptResult(_controller.SwitchMode(mode, ActiveTableKey), _controller, this);
    }

    public async Task<IActionResult> OnPostUpdateCellAsync(UpdateCellRequest? req)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var mapped = req == null ? null : new DeveloperDatabaseController.UpdateCellRequest
        {
            TableKey = req.TableKey,
            Id = req.Id,
            FieldName = req.FieldName,
            Value = req.Value
        };
        return MvcTestExecutionHelper.AdaptResult(await _controller.UpdateCell(mapped), _controller, this);
    }

    public IActionResult OnPostCreateCustomField(CreateCustomFieldRequest? req)
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        var mapped = req == null ? null : new DeveloperDatabaseController.CreateCustomFieldRequest
        {
            TableKey = req.TableKey,
            FieldName = req.FieldName,
            DisplayName = req.DisplayName,
            DataType = req.DataType,
            Description = req.Description
        };
        return MvcTestExecutionHelper.AdaptResult(_controller.CreateCustomField(mapped), _controller, this);
    }

    public IActionResult OnGetStartGoogleOAuth()
    {
        MvcTestExecutionHelper.PrepareController(_controller, this);
        return MvcTestExecutionHelper.AdaptResult(_controller.StartGoogleOAuth(ActiveTableKey), _controller, this);
    }

    public sealed class UpdateCellRequest
    {
        public string TableKey { get; set; } = string.Empty;
        public int Id { get; set; }
        public string FieldName { get; set; } = string.Empty;
        public string? Value { get; set; }
    }

    public sealed class CreateCustomFieldRequest
    {
        public string TableKey { get; set; } = "ExpectedOrders";
        public string FieldName { get; set; } = string.Empty;
        public string? DisplayName { get; set; }
        public string DataType { get; set; } = "String";
        public string? Description { get; set; }
    }
}
