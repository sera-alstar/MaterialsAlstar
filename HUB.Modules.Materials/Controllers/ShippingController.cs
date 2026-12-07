using System.Text.Json;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;
using MaterialsAlstar.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MaterialsAlstar.Controllers;

[Route("Shipping")]
[Route("Materials/Shipping")]
public class ShippingController : Controller
{
    private readonly AppDbContext _context;
    private readonly ShippingService _shippingService;
    private readonly KittingSyncService _kittingSyncService;
    private readonly IUserPersonaService _personaService;

    public ShippingController(
        AppDbContext context,
        IUserPersonaService? personaService = null,
        KittingSyncService? kittingSyncService = null)
    {
        _context = context;
        _shippingService = new ShippingService(context);
        _personaService = personaService ?? new UserPersonaService();
        _kittingSyncService = kittingSyncService ?? new KittingSyncService(context, _shippingService);
    }

    private bool IsInMemoryProvider =>
        string.Equals(_context.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.OrdinalIgnoreCase);

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => CurrentPersona.IsDevAdmin;

    private bool CanEditPickList(BillOfLading bol) =>
        string.Equals(bol.Status, "Pick List", StringComparison.OrdinalIgnoreCase) &&
        !KittingSyncService.IsPickListLockedForAdminEdit(bol.PickListStatus) &&
        _personaService.CanEditActivePickList(bol.OriginYard);

    private void SafeSetTempData(string key, string value)
    {
        if (TempData != null)
        {
            TempData[key] = value;
        }
    }

    private IActionResult RedirectWithFilters(
        string StatusFilter = "all",
        string TypeFilter = "all",
        string JobFilter = "all",
        string YardFilter = "all",
        string? SearchTerm = null,
        string? SortBy = null,
        string SortDir = "asc") =>
        RedirectToAction(nameof(Index), new { StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir });

    [HttpGet("")]
    [HttpGet("Index")]
    public async Task<IActionResult> Index(
        string? SearchTerm = null,
        string TypeFilter = "all",
        string JobFilter = "all",
        string StatusFilter = "all",
        string YardFilter = "all",
        string? SortBy = null,
        string SortDir = "asc")
    {
        var vm = new ShippingViewModel(_personaService)
        {
            SearchTerm = SearchTerm,
            TypeFilter = string.IsNullOrWhiteSpace(TypeFilter) ? "all" : TypeFilter,
            JobFilter = string.IsNullOrWhiteSpace(JobFilter) ? "all" : JobFilter,
            StatusFilter = string.IsNullOrWhiteSpace(StatusFilter) ? "all" : StatusFilter,
            YardFilter = string.IsNullOrWhiteSpace(YardFilter) ? "all" : YardFilter,
            SortBy = SortBy,
            SortDir = string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "desc" : "asc",
            YardOptions = _personaService.Yards.ToList(),
            ActiveJobsForPickList = ActiveJobsCatalog.Jobs
                .Where(j => _personaService.MatchesClientJobScope(j.ClientName, j.JobNumber))
                .OrderBy(j => j.JobNumber)
                .ToList()
        };

        if (!IsInMemoryProvider)
        {
            var persistedBols = BillOfLading.LoadPersistedBols();
            if (persistedBols != null && persistedBols.Count > 0)
            {
                var existingNumbers = new HashSet<string>(
                    await _context.BillsOfLading.Select(b => b.BolNumber).ToListAsync(),
                    StringComparer.OrdinalIgnoreCase);

                bool addedMissing = false;
                foreach (var pb in persistedBols)
                {
                    if (!string.IsNullOrWhiteSpace(pb.BolNumber) && !existingNumbers.Contains(pb.BolNumber))
                    {
                        pb.Id = 0;
                        if (pb.LineItems != null)
                        {
                            foreach (var li in pb.LineItems)
                            {
                                li.Id = 0;
                                li.BillOfLadingId = 0;
                                li.BolNumber = pb.BolNumber;
                            }
                        }
                        _context.BillsOfLading.Add(pb);
                        existingNumbers.Add(pb.BolNumber);
                        addedMissing = true;
                    }
                }

                if (addedMissing)
                {
                    await _context.SaveChangesAsync();
                }
            }
        }

        var allBols = await _context.BillsOfLading
            .Include(b => b.LineItems)
            .OrderByDescending(b => b.DateCreated)
            .ThenByDescending(b => b.Id)
            .ToListAsync();

        var allLineItems = await _context.BolLineItems.ToListAsync();
        var lineItemsByBolId = allLineItems.Where(l => l.BillOfLadingId > 0).ToLookup(l => l.BillOfLadingId);
        var lineItemsByBolNum = allLineItems.Where(l => !string.IsNullOrEmpty(l.BolNumber)).ToLookup(l => l.BolNumber, StringComparer.OrdinalIgnoreCase);

        foreach (var b in allBols)
        {
            if (b.LineItems == null || b.LineItems.Count == 0)
            {
                var items = lineItemsByBolId[b.Id].ToList();
                if (items.Count == 0 && !string.IsNullOrEmpty(b.BolNumber))
                {
                    items = lineItemsByBolNum[b.BolNumber].ToList();
                }
                b.LineItems = items;
            }
        }

        var previewJob = !string.IsNullOrWhiteSpace(_personaService.ActiveJob) ? HUB.Core.Services.JobNumberNormalizer.NormalizeSixDigitJob(_personaService.ActiveJob) : "251078";
        var previewYard = IsDevAdmin ? "Shep North" : CurrentPersona.AssignedYard;
        vm.NextBolNumber = BillOfLading.GenerateNextBolNumber(
            allBols.Select(b => b.BolNumber),
            previewJob,
            previewYard,
            "Driver / External Client",
            null);

        var scopedBols = allBols.Where(b =>
            (_personaService.CanAccessYard(b.OriginYard) ||
             (b.IsInterYardTransfer && _personaService.CanAccessYard(b.DestinationYard))) &&
            _personaService.MatchesClientJobScope(null, b.JobNumber)).ToList();

        if (IsDevAdmin && !string.IsNullOrWhiteSpace(vm.YardFilter) && vm.YardFilter != "all")
        {
            scopedBols = scopedBols.Where(b =>
                string.Equals(b.OriginYard, vm.YardFilter, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(b.DestinationYard, vm.YardFilter, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        vm.TotalBolsCount = scopedBols.Count;
        vm.PickListCount = scopedBols.Count(b => string.Equals(b.Status, "Pick List", StringComparison.OrdinalIgnoreCase));
        vm.ShiplooseCount = scopedBols.Count(b => string.Equals(b.Type, "Shiploose", StringComparison.OrdinalIgnoreCase));
        vm.AssemblyCount = scopedBols.Count(b => string.Equals(b.Type, "Assembly", StringComparison.OrdinalIgnoreCase));
        vm.TotalPalletsCount = scopedBols.Sum(b => b.PalletCount);
        vm.TotalCratesCount = scopedBols.Sum(b => b.CrateCount);

        vm.DraftCount = scopedBols.Count(b => string.Equals(b.Status, "Draft", StringComparison.OrdinalIgnoreCase));
        vm.ReadyForDriverCount = scopedBols.Count(b => string.Equals(b.Status, "Ready for Driver", StringComparison.OrdinalIgnoreCase));
        vm.DispatchedCount = scopedBols.Count(b => string.Equals(b.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase));
        vm.IncomingTransferCount = scopedBols.Count(b =>
            b.IsInterYardTransfer &&
            !IsDevAdmin &&
            string.Equals(b.DestinationYard, CurrentPersona.AssignedYard, StringComparison.OrdinalIgnoreCase));

        var materialJobs = await _context.Materials.Where(m => !string.IsNullOrWhiteSpace(m.JobNumber)).Select(m => m.JobNumber!.Trim()).Distinct().ToListAsync();
        var expectedJobs = await _context.ExpectedOrders.Where(o => !string.IsNullOrWhiteSpace(o.JobNumber)).Select(o => o.JobNumber!.Trim()).Distinct().ToListAsync();
        var receivingJobs = await _context.ReceivingLogs.Where(r => !string.IsNullOrWhiteSpace(r.JobNumber)).Select(r => r.JobNumber!.Trim()).Distinct().ToListAsync();
        var bolJobs = scopedBols.Where(b => !string.IsNullOrWhiteSpace(b.JobNumber)).Select(b => b.JobNumber.Trim()).Distinct().ToList();

        vm.JobOptions = materialJobs
            .Concat(expectedJobs)
            .Concat(receivingJobs)
            .Concat(bolJobs)
            .Where(j => !string.IsNullOrWhiteSpace(j))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(j => j)
            .ToList();

        if (vm.JobOptions.Count == 0)
        {
            vm.JobOptions.Add("251078");
            vm.JobOptions.Add("251078");
        }

        var receivers = await _context.ReceivingLogs
            .Where(r => !string.IsNullOrWhiteSpace(r.ReceiverName))
            .Select(r => r.ReceiverName!.Trim())
            .Distinct()
            .ToListAsync();

        vm.KitterOptions = scopedBols
            .Select(b => b.Kitter)
            .Concat(receivers)
            .Concat(new[] { "Brandon", "Kris", "Aaron Victoria" })
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k)
            .ToList();

        IEnumerable<BillOfLading> query = scopedBols;

        if (!string.IsNullOrWhiteSpace(vm.StatusFilter) && vm.StatusFilter != "all")
            query = query.Where(b => string.Equals(b.Status, vm.StatusFilter, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(vm.TypeFilter) && vm.TypeFilter != "all")
            query = query.Where(b => string.Equals(b.Type, vm.TypeFilter, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(vm.JobFilter) && vm.JobFilter != "all")
            query = query.Where(b => string.Equals(b.JobNumber, vm.JobFilter, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(vm.SearchTerm))
        {
            var term = vm.SearchTerm.Trim();
            query = query.Where(b =>
                b.BolNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                b.JobNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                b.OriginYard.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (b.DestinationYard != null && b.DestinationYard.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (b.DestinationDepartment != null && b.DestinationDepartment.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (b.PickListStatus != null && b.PickListStatus.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (b.CustodyTransferredTo != null && b.CustodyTransferredTo.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (b.ControlNumber != null && b.ControlNumber.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                b.ShipFrom.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                b.ShipTo.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                b.BatchId.ToString().Contains(term, StringComparison.OrdinalIgnoreCase) ||
                b.Priorities.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                b.Type.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                b.Kitter.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (b.CarrierName != null && b.CarrierName.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (b.DriverName != null && b.DriverName.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (b.Notes != null && b.Notes.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(vm.SortBy))
        {
            bool desc = vm.SortDir == "desc";
            query = vm.SortBy.Trim().ToLowerInvariant() switch
            {
                "status" => desc ? query.OrderByDescending(b => b.Status).ThenByDescending(b => b.Id) : query.OrderBy(b => b.Status).ThenBy(b => b.Id),
                "bol" or "bolnumber" => desc ? query.OrderByDescending(b => b.BolNumber, StringComparer.OrdinalIgnoreCase) : query.OrderBy(b => b.BolNumber, StringComparer.OrdinalIgnoreCase),
                "route" or "destination" => desc
                    ? query.OrderByDescending(b => b.IsInterYardTransfer ? $"{b.OriginYard}->{b.DestinationYard}" : $"{b.OriginYard}->{b.ShipTo}", StringComparer.OrdinalIgnoreCase)
                    : query.OrderBy(b => b.IsInterYardTransfer ? $"{b.OriginYard}->{b.DestinationYard}" : $"{b.OriginYard}->{b.ShipTo}", StringComparer.OrdinalIgnoreCase),
                "job" or "jobnumber" => desc ? query.OrderByDescending(b => b.JobNumber, StringComparer.OrdinalIgnoreCase) : query.OrderBy(b => b.JobNumber, StringComparer.OrdinalIgnoreCase),
                "priorities" => desc ? query.OrderByDescending(b => b.Priorities, StringComparer.OrdinalIgnoreCase) : query.OrderBy(b => b.Priorities, StringComparer.OrdinalIgnoreCase),
                "type" => desc ? query.OrderByDescending(b => b.Type, StringComparer.OrdinalIgnoreCase) : query.OrderBy(b => b.Type, StringComparer.OrdinalIgnoreCase),
                "kitter" => desc ? query.OrderByDescending(b => b.Kitter, StringComparer.OrdinalIgnoreCase) : query.OrderBy(b => b.Kitter, StringComparer.OrdinalIgnoreCase),
                "pallets" or "palletcount" => desc ? query.OrderByDescending(b => b.PalletCount).ThenByDescending(b => b.Id) : query.OrderBy(b => b.PalletCount).ThenBy(b => b.Id),
                "crates" or "cratecount" => desc ? query.OrderByDescending(b => b.CrateCount).ThenByDescending(b => b.Id) : query.OrderBy(b => b.CrateCount).ThenBy(b => b.Id),
                "items" or "itemcount" => desc ? query.OrderByDescending(b => b.LineItems?.Count ?? 0).ThenByDescending(b => b.Id) : query.OrderBy(b => b.LineItems?.Count ?? 0).ThenBy(b => b.Id),
                "carrier" or "driver" => desc ? query.OrderByDescending(b => b.CarrierName ?? b.DriverName ?? "", StringComparer.OrdinalIgnoreCase) : query.OrderBy(b => b.CarrierName ?? b.DriverName ?? "", StringComparer.OrdinalIgnoreCase),
                "date" or "datecreated" => desc ? query.OrderByDescending(b => b.DateCreated).ThenByDescending(b => b.Id) : query.OrderBy(b => b.DateCreated).ThenBy(b => b.Id),
                _ => query
            };
        }

        vm.BillsOfLading = query.ToList();
        return View(vm);
    }

    private async Task PersistBolsIfFileDbAsync()
    {
        if (!IsInMemoryProvider)
        {
            var allSaved = await _context.BillsOfLading.Include(b => b.LineItems).ToListAsync();
            BillOfLading.SavePersistedBols(allSaved);
        }
    }

    [HttpPost("CreateBol")]
    public async Task<IActionResult> CreateBol(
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
        string? stagingLocationDetail = null,
        string StatusFilter = "all",
        string TypeFilter = "all",
        string JobFilter = "all",
        string YardFilter = "all",
        string? SearchTerm = null,
        string? SortBy = null,
        string SortDir = "asc")
    {
        if (!string.IsNullOrWhiteSpace(originYard) && !_personaService.CanAccessYard(originYard))
        {
            return Forbid();
        }

        if (string.IsNullOrWhiteSpace(jobNumber))
        {
            SafeSetTempData("WarningMessage", "Job # is required when creating a Bill of Lading.");
            return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
        }

        var persona = _personaService.CurrentPersona;
        string effectiveOriginYard = persona.IsDevAdmin
            ? (UserPersonaService.NormalizeYardName(originYard) ?? "Shep North")
            : (persona.AssignedYard ?? "Shep North");

        if (!_personaService.CanAccessYard(effectiveOriginYard))
        {
            return Forbid();
        }

        string bolStatus = string.IsNullOrWhiteSpace(status) ? "Ready for Driver" : status.Trim();
        if (string.Equals(bolStatus, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase))
        {
            bolStatus = "Ready for Driver";
        }

        bool isDraftOrPickList = string.Equals(bolStatus, "Draft", StringComparison.OrdinalIgnoreCase)
            || string.Equals(bolStatus, "Pick List", StringComparison.OrdinalIgnoreCase);
        if (isDraftOrPickList)
        {
            if (!_personaService.CanPerformFloorOps(effectiveOriginYard))
            {
                return Forbid();
            }
        }
        else if (!_personaService.CanApproveDepartmentExit(effectiveOriginYard))
        {
            return Forbid();
        }

        string effectiveStageBase = string.IsNullOrWhiteSpace(stagingLocation) ? "Walkway" : stagingLocation.Trim();
        string formattedStagingLocation = "Walkway";
        if (string.Equals(bolStatus, "Ready for Driver", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(stagingLocationDetail))
        {
            if (!YardLocationsCatalog.TryFormatLocation(effectiveStageBase, stagingLocationDetail, out formattedStagingLocation, out var locErr))
            {
                SafeSetTempData("WarningMessage", locErr ?? "Invalid staging location.");
                return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
            }
        }

        var parsedLineItems = new List<BolLineItem>();
        if (!string.IsNullOrWhiteSpace(lineItemsJson))
        {
            try
            {
                parsedLineItems = JsonSerializer.Deserialize<List<BolLineItem>>(lineItemsJson, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                }) ?? new List<BolLineItem>();
            }
            catch { }
        }

        if (string.Equals(bolStatus, "Ready for Driver", StringComparison.OrdinalIgnoreCase) && parsedLineItems.Count > 0)
        {
            var (isValid, stockErr) = await _shippingService.ValidateStockForLineItemsAsync(effectiveOriginYard, parsedLineItems, bolJobNumber: jobNumber.Trim());
            if (!isValid)
            {
                SafeSetTempData("WarningMessage", stockErr ?? "Insufficient available stock to stage BOL.");
                return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
            }
        }

        var existingBolNumbers = await _context.BillsOfLading
            .Select(b => b.BolNumber)
            .ToListAsync();

        var now = DateTime.Now;
        string normalizedType = string.Equals(type?.Trim(), "Assembly", StringComparison.OrdinalIgnoreCase)
            ? "Assembly"
            : "Shiploose";

        string normalizedPriorities = ShippingService.NormalizePriorities(priorities);

        string? normalizedDestYard = UserPersonaService.NormalizeYardName(destinationYard);
        if (!string.IsNullOrWhiteSpace(normalizedDestYard) &&
            string.Equals(normalizedDestYard, effectiveOriginYard, StringComparison.OrdinalIgnoreCase))
        {
            SafeSetTempData("WarningMessage", "Origin Yard and Target Yard cannot be the same for an Inter-Yard transfer.");
            return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
        }

        string destDept = string.IsNullOrWhiteSpace(normalizedDestYard)
            ? "Driver / External Client"
            : "Driver / Inter-Yard";
        var autoBolNumber = BillOfLading.GenerateNextBolNumber(
            existingBolNumbers,
            jobNumber,
            effectiveOriginYard,
            destDept,
            normalizedDestYard);

        string resolvedShipTo = string.IsNullOrWhiteSpace(shipTo) ? "Cenovus" : shipTo.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedDestYard) &&
            (string.IsNullOrWhiteSpace(shipTo) || resolvedShipTo.Equals("Cenovus", StringComparison.OrdinalIgnoreCase)))
        {
            resolvedShipTo = $"Alstar Group - {normalizedDestYard} Yard";
        }

        string resolvedShipFrom = string.IsNullOrWhiteSpace(shipFrom)
            ? $"Alstar Group - {effectiveOriginYard} Yard\n8700 Venture Ave\nCalgary, AB T3S 0A2"
            : shipFrom.Trim();

        int calculatedPallets = Math.Max(0, palletCount);
        int calculatedCrates = Math.Max(0, crateCount);
        if (parsedLineItems.Count > 0)
        {
            var (pCount, cCount) = ShippingService.ComputePalletAndCrateCounts(parsedLineItems.Select(l => l.KittedLocation));
            calculatedPallets = pCount;
            calculatedCrates = cCount;
        }

        var newBol = new BillOfLading
        {
            BolNumber = autoBolNumber,
            JobNumber = jobNumber.Trim(),
            OriginYard = effectiveOriginYard,
            DestinationYard = normalizedDestYard,
            ControlNumber = string.IsNullOrWhiteSpace(controlNumber) ? null : controlNumber.Trim(),
            ShipFrom = resolvedShipFrom,
            ShipTo = resolvedShipTo,
            BatchId = Math.Max(0, batchId),
            Priorities = string.IsNullOrWhiteSpace(normalizedPriorities) ? "1" : normalizedPriorities,
            Type = normalizedType,
            Kitter = string.IsNullOrWhiteSpace(kitter) ? persona.DisplayName : kitter.Trim(),
            PalletCount = calculatedPallets,
            CrateCount = calculatedCrates,
            DateCreated = now,
            Status = bolStatus,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim()
        };

        if (parsedLineItems.Count > 0)
        {
            foreach (var li in parsedLineItems)
            {
                li.Id = 0;
                li.BillOfLadingId = 0;
                li.BolNumber = newBol.BolNumber;
                newBol.LineItems.Add(li);
            }
        }

        _context.BillsOfLading.Add(newBol);
        await _context.SaveChangesAsync();

        if (string.Equals(bolStatus, "Ready for Driver", StringComparison.OrdinalIgnoreCase) && newBol.LineItems.Count > 0)
        {
            var (stagedOk, stageErr) = await _shippingService.TryStageBolInventoryAsync(newBol, formattedStagingLocation);
            if (!stagedOk && !string.IsNullOrWhiteSpace(stageErr))
            {
                SafeSetTempData("WarningMessage", stageErr);
                return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
            }
        }

        await PersistBolsIfFileDbAsync();

        SafeSetTempData("SuccessMessage", $"Bill of Lading {newBol.BolNumber} created for Job {newBol.JobNumber} ({newBol.OriginYard}" +
            (newBol.IsInterYardTransfer ? $" -> {newBol.DestinationYard}" : "") + ").");
        return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
    }

    [HttpPost("EditBol")]
    public async Task<IActionResult> EditBol(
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
        string? stagingLocationDetail = null,
        string StatusFilter = "all",
        string TypeFilter = "all",
        string JobFilter = "all",
        string YardFilter = "all",
        string? SearchTerm = null,
        string? SortBy = null,
        string SortDir = "asc")
    {
        var bol = await _context.BillsOfLading
            .Include(b => b.LineItems)
            .FirstOrDefaultAsync(b => b.Id == id);

        if (bol == null && !string.IsNullOrWhiteSpace(bolNumber))
        {
            bol = await _context.BillsOfLading
                .Include(b => b.LineItems)
                .FirstOrDefaultAsync(b => b.BolNumber == bolNumber.Trim());
        }

        if (bol == null)
        {
            SafeSetTempData("WarningMessage", "Could not find the requested Bill of Lading to update.");
            return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
        }

        if (!_personaService.CanAccessYard(bol.OriginYard) || !_personaService.CanApproveDepartmentExit(bol.OriginYard))
        {
            return Forbid();
        }

        if (!string.IsNullOrWhiteSpace(originYard) &&
            (!_personaService.CanAccessYard(originYard) || !_personaService.CanApproveDepartmentExit(originYard)))
        {
            return Forbid();
        }

        if (string.IsNullOrWhiteSpace(jobNumber))
        {
            SafeSetTempData("WarningMessage", "Job # is required when updating a Bill of Lading.");
            return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
        }

        bool isAlreadyDispatched = bol.InventoryDeducted || string.Equals(bol.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase);
        if (isAlreadyDispatched)
        {
            string? dispatchedOrigin = string.IsNullOrWhiteSpace(originYard) ? bol.OriginYard : (UserPersonaService.NormalizeYardName(originYard) ?? originYard.Trim());
            string? dispatchedDest = destinationYard == null ? bol.DestinationYard : UserPersonaService.NormalizeYardName(destinationYard);
            bool originChanged = !string.Equals(dispatchedOrigin, bol.OriginYard, StringComparison.OrdinalIgnoreCase);
            bool destChanged = !string.Equals(dispatchedDest ?? "", bol.DestinationYard ?? "", StringComparison.OrdinalIgnoreCase);
            bool statusChanged = !string.IsNullOrWhiteSpace(status) && !string.Equals(status.Trim(), bol.Status, StringComparison.OrdinalIgnoreCase);
            bool linesProvided = !string.IsNullOrWhiteSpace(lineItemsJson);

            if (originChanged || destChanged || statusChanged || linesProvided)
            {
                SafeSetTempData("WarningMessage", $"BOL {bol.BolNumber} is already Signed & Dispatched and locked against yard, status, or line-item modifications.");
                return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
            }

            bol.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            await _context.SaveChangesAsync();
            SafeSetTempData("SuccessMessage", $"Notes updated on dispatched BOL {bol.BolNumber}.");
            return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
        }

        string? requestedOrigin = (!string.IsNullOrWhiteSpace(originYard) && _personaService.CurrentPersona.IsDevAdmin)
            ? (UserPersonaService.NormalizeYardName(originYard) ?? originYard.Trim())
            : bol.OriginYard;
        string? requestedDest = destinationYard != null
            ? UserPersonaService.NormalizeYardName(destinationYard)
            : bol.DestinationYard;

        if (!string.IsNullOrWhiteSpace(requestedDest) &&
            string.Equals(requestedDest, requestedOrigin, StringComparison.OrdinalIgnoreCase))
        {
            SafeSetTempData("WarningMessage", "Origin Yard and Target Yard cannot be the same for an Inter-Yard transfer.");
            return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
        }

        if (bol.KittingLogEntryId.HasValue && string.Equals(bol.Status, "Pick List", StringComparison.OrdinalIgnoreCase))
        {
            if (KittingSyncService.IsPickListLockedForAdminEdit(bol.PickListStatus))
            {
                SafeSetTempData("WarningMessage", $"Pick List {bol.BolNumber} is '{bol.PickListStatus}' and locked. Open /KittingLog?openId={bol.KittingLogEntryId} to return it to kitter before editing.");
                return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
            }

            var editLines = new List<PickListLineInput>();
            if (!string.IsNullOrWhiteSpace(lineItemsJson))
            {
                try
                {
                    var parsed = JsonSerializer.Deserialize<List<BolLineItem>>(lineItemsJson, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    }) ?? new List<BolLineItem>();

                    var kLinesByBolLineId = await _context.KittingLines
                        .AsNoTracking()
                        .Where(kl => kl.KittingLogEntryId == bol.KittingLogEntryId)
                        .ToDictionaryAsync(kl => kl.BolLineItemId, kl => kl.Id);

                    editLines = parsed.Select(li => new PickListLineInput
                    {
                        ExistingKittingLineId = li.Id > 0 && kLinesByBolLineId.TryGetValue(li.Id, out var kId) ? kId : null,
                        SourceMaterialItemId = li.SourceMaterialItemId,
                        BomId = li.BomId,
                        Description = li.Description,
                        Category = li.Category,
                        Quantity = li.Quantity,
                        Unit = li.Unit,
                        HeatNumber = li.HeatNumber,
                        SourceLocation = li.SourceLocation,
                        JobNumber = bol.JobNumber,
                        IsCustomLine = li.IsCustomLine,
                        Notes = li.Notes
                    }).ToList();
                }
                catch { }
            }
            else
            {
                var kittingEntry = await _context.KittingLogs
                    .Include(k => k.LineItems)
                    .FirstOrDefaultAsync(k => k.BillOfLadingId == bol.Id);

                if (kittingEntry != null)
                {
                    editLines = kittingEntry.LineItems
                        .Where(kl => !kl.WasRemovedByAdmin)
                        .Select(kl => new PickListLineInput
                        {
                            ExistingKittingLineId = kl.Id,
                            SourceMaterialItemId = kl.SourceMaterialItemId,
                            BomId = kl.BomId,
                            Description = kl.Description,
                            Category = kl.Category,
                            Quantity = kl.QuantityOrdered,
                            Unit = kl.Unit,
                            HeatNumber = kl.SelectedHeatNumber,
                            SourceLocation = kl.SourceBinLocation,
                            JobNumber = bol.JobNumber,
                            IsCustomLine = kl.IsCustomLine,
                            Notes = kl.Notes
                        }).ToList();
                }
            }

            var editReq = new PickListCreateRequest
            {
                JobNumber = bol.JobNumber,
                OriginYard = bol.OriginYard,
                DestinationDepartment = bol.DestinationDepartment ?? "Driver / External Client",
                DestinationYard = destinationYard ?? bol.DestinationYard,
                ShipTo = shipTo ?? bol.ShipTo,
                Type = type,
                Priorities = priorities,
                ControlNumber = controlNumber ?? bol.ControlNumber,
                Notes = notes ?? bol.Notes,
                Lines = editLines
            };

            var (pickOk, pickErr) = await _kittingSyncService.AdminEditPickListAsync(bol.Id, editReq, _personaService);
            if (!pickOk)
            {
                SafeSetTempData("WarningMessage", pickErr ?? $"Could not update Pick List {bol.BolNumber}.");
                return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
            }

            await PersistBolsIfFileDbAsync();
            SafeSetTempData("SuccessMessage", $"Pick List {bol.BolNumber} updated (Revision v{bol.RevisionVersion}).");
            return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
        }

        string effectiveStageBase = string.IsNullOrWhiteSpace(stagingLocation) ? "Walkway" : stagingLocation.Trim();
        string formattedStagingLocation = "Walkway";
        string targetStatusForStageCheck = string.IsNullOrWhiteSpace(status) ? bol.Status : status.Trim();
        if (string.Equals(targetStatusForStageCheck, "Ready for Driver", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(targetStatusForStageCheck, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrWhiteSpace(stagingLocationDetail))
        {
            if (!YardLocationsCatalog.TryFormatLocation(effectiveStageBase, stagingLocationDetail, out formattedStagingLocation, out var locErr))
            {
                SafeSetTempData("WarningMessage", locErr ?? "Invalid staging location.");
                return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
            }
        }

        string previousStatus = bol.Status;
        string normalizedType = string.Equals(type?.Trim(), "Assembly", StringComparison.OrdinalIgnoreCase)
            ? "Assembly"
            : "Shiploose";

        string normalizedPriorities = ShippingService.NormalizePriorities(priorities);

        if (!string.IsNullOrWhiteSpace(originYard) && _personaService.CurrentPersona.IsDevAdmin)
        {
            bol.OriginYard = UserPersonaService.NormalizeYardName(originYard) ?? bol.OriginYard;
        }

        if (destinationYard != null)
        {
            bol.DestinationYard = UserPersonaService.NormalizeYardName(destinationYard);
        }

        if (controlNumber != null)
        {
            bol.ControlNumber = string.IsNullOrWhiteSpace(controlNumber) ? null : controlNumber.Trim();
        }

        string resolvedShipTo = string.IsNullOrWhiteSpace(shipTo) ? "Cenovus" : shipTo.Trim();
        if (!string.IsNullOrWhiteSpace(bol.DestinationYard) &&
            (string.IsNullOrWhiteSpace(shipTo) || resolvedShipTo.Equals("Cenovus", StringComparison.OrdinalIgnoreCase)))
        {
            resolvedShipTo = $"Alstar Group - {bol.DestinationYard} Yard";
        }

        bol.JobNumber = jobNumber.Trim();
        bol.ShipFrom = string.IsNullOrWhiteSpace(shipFrom)
            ? $"Alstar Group - {bol.OriginYard} Yard\n8700 Venture Ave\nCalgary, AB T3S 0A2"
            : shipFrom.Trim();
        bol.ShipTo = resolvedShipTo;
        bol.BatchId = Math.Max(0, batchId);
        bol.Priorities = string.IsNullOrWhiteSpace(normalizedPriorities) ? "1" : normalizedPriorities;
        bol.Type = normalizedType;
        bol.Kitter = string.IsNullOrWhiteSpace(kitter) ? "Unassigned" : kitter.Trim();
        bol.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();

        if (!string.IsNullOrWhiteSpace(status))
        {
            var requestedStatus = status.Trim();
            bol.Status = string.Equals(requestedStatus, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase)
                ? "Ready for Driver"
                : requestedStatus;
        }

        if (!string.IsNullOrWhiteSpace(lineItemsJson))
        {
            try
            {
                var parsedItems = JsonSerializer.Deserialize<List<BolLineItem>>(lineItemsJson, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (parsedItems != null)
                {
                    var (updatedOk, updateErr) = await _shippingService.TryUpdateBolLineItemsAsync(bol, parsedItems, formattedStagingLocation);
                    if (!updatedOk)
                    {
                        SafeSetTempData("WarningMessage", updateErr ?? "Could not update BOL line items.");
                        return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
                    }
                }
            }
            catch { }
        }
        else
        {
            if (bol.LineItems == null || bol.LineItems.Count == 0)
            {
                bol.PalletCount = Math.Max(0, palletCount);
                bol.CrateCount = Math.Max(0, crateCount);
            }
            else
            {
                var (pCount, cCount) = ShippingService.ComputePalletAndCrateCounts(bol.LineItems.Select(l => l.KittedLocation));
                bol.PalletCount = pCount;
                bol.CrateCount = cCount;
            }

            if (string.Equals(bol.Status, "Draft", StringComparison.OrdinalIgnoreCase))
            {
                var oldStaged = await _context.Materials
                    .Where(m => m.LinkedBolId == bol.Id && m.TransactionType == "Staged")
                    .ToListAsync();
                if (oldStaged.Count > 0)
                {
                    _context.Materials.RemoveRange(oldStaged);
                }
                bol.InventoryStaged = false;
            }
            else if (string.Equals(bol.Status, "Ready for Driver", StringComparison.OrdinalIgnoreCase) &&
                     !bol.InventoryStaged &&
                     bol.LineItems != null && bol.LineItems.Count > 0)
            {
                var (stagedOk, stageErr) = await _shippingService.TryStageBolInventoryAsync(bol, formattedStagingLocation);
                if (!stagedOk && !string.IsNullOrWhiteSpace(stageErr))
                {
                    bol.Status = previousStatus;
                    await _context.SaveChangesAsync();
                    SafeSetTempData("WarningMessage", stageErr);
                    return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
                }
            }
            else if (bol.InventoryStaged)
            {
                var stagedRows = await _context.Materials
                    .Where(m => m.LinkedBolId == bol.Id && m.TransactionType == "Staged")
                    .ToListAsync();
                foreach (var row in stagedRows)
                {
                    row.YardName = bol.OriginYard;
                    row.OriginYard = bol.OriginYard;
                    row.DestinationYard = bol.DestinationYard;
                    row.JobNumber = bol.JobNumber;
                    row.ControlNumber = bol.ControlNumber;
                    row.Priority = bol.Priorities;
                    row.KittingType = bol.Type;
                    if (!string.IsNullOrWhiteSpace(formattedStagingLocation))
                    {
                        row.BinLocation = formattedStagingLocation;
                    }
                }
            }
        }

        await _context.SaveChangesAsync();
        await PersistBolsIfFileDbAsync();

        SafeSetTempData("SuccessMessage", $"Bill of Lading {bol.BolNumber} updated.");
        return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
    }

    [HttpPost("SignAndDispatch")]
    public async Task<IActionResult> SignAndDispatch(
        int id,
        string? bolNumber,
        string? driverName,
        string? carrierName,
        string? truckNumber,
        string? shipperSignedBy,
        string? signatureDataUrl,
        string? receiverName = null,
        string StatusFilter = "all",
        string TypeFilter = "all",
        string JobFilter = "all",
        string YardFilter = "all",
        string? SearchTerm = null,
        string? SortBy = null,
        string SortDir = "asc")
    {
        var bol = await _context.BillsOfLading.FirstOrDefaultAsync(b => b.Id == id);
        if (bol == null && !string.IsNullOrWhiteSpace(bolNumber))
        {
            bol = await _context.BillsOfLading.FirstOrDefaultAsync(b => b.BolNumber == bolNumber.Trim());
        }

        if (bol == null)
        {
            SafeSetTempData("WarningMessage", "Could not find the Bill of Lading to sign & dispatch.");
            return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
        }

        if (!_personaService.CanAccessYard(bol.OriginYard) || !_personaService.CanApproveDepartmentExit(bol.OriginYard))
        {
            return Forbid();
        }

        if (!string.Equals(bol.Status, "Ready for Driver", StringComparison.OrdinalIgnoreCase))
        {
            SafeSetTempData("WarningMessage", $"BOL {bol.BolNumber} has status '{bol.Status}' and cannot be dispatched until Admin approves exit ('Ready for Driver').");
            return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
        }

        if (bol.KittingLogEntryId.HasValue &&
            !string.Equals(bol.PickListStatus, "Approved - Ready for Driver", StringComparison.OrdinalIgnoreCase))
        {
            SafeSetTempData("WarningMessage", $"Pick List {bol.BolNumber} is '{bol.PickListStatus ?? "Pending"}' and requires Admin Review approval in Kitting Log (/KittingLog?openId={bol.KittingLogEntryId}) before driver dispatch.");
            return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
        }

        if (!ShippingService.IsValidPngDataUrl(signatureDataUrl))
        {
            SafeSetTempData("WarningMessage", "Invalid driver signature payload. Only valid base64 PNG data URLs are accepted.");
            return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
        }

        string resolvedShipper = string.IsNullOrWhiteSpace(shipperSignedBy)
            ? CurrentPersona.DisplayName
            : shipperSignedBy.Trim();

        await _shippingService.SignAndDispatchAsync(
            bol.Id,
            driverName,
            carrierName,
            truckNumber,
            resolvedShipper,
            signatureDataUrl,
            receiverName);

        await PersistBolsIfFileDbAsync();

        SafeSetTempData("SuccessMessage", bol.IsInterYardTransfer
            ? $"BOL {bol.BolNumber} signed & dispatched. Outbound stock logged for {bol.OriginYard} and Expected Order signaled to {bol.DestinationYard}."
            : $"BOL {bol.BolNumber} signed by driver and dispatched. Inventory permanently shipped.");
        return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
    }

    [HttpPost("DeductInventory")]
    public async Task<IActionResult> DeductInventory(
        int id,
        string StatusFilter = "all",
        string TypeFilter = "all",
        string JobFilter = "all",
        string YardFilter = "all",
        string? SearchTerm = null,
        string? SortBy = null,
        string SortDir = "asc")
    {
        var bol = await _context.BillsOfLading
            .Include(b => b.LineItems)
            .FirstOrDefaultAsync(b => b.Id == id);

        if (bol == null)
        {
            SafeSetTempData("WarningMessage", "BOL not found.");
            return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
        }

        if (!_personaService.CanAccessYard(bol.OriginYard) || !_personaService.CanApproveDepartmentExit(bol.OriginYard))
        {
            return Forbid();
        }

        if (!string.Equals(bol.Status, "Ready for Driver", StringComparison.OrdinalIgnoreCase))
        {
            SafeSetTempData("WarningMessage", $"BOL {bol.BolNumber} has status '{bol.Status}' and cannot deduct inventory until 'Ready for Driver'.");
            return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
        }

        if (bol.KittingLogEntryId.HasValue &&
            !string.Equals(bol.PickListStatus, "Approved - Ready for Driver", StringComparison.OrdinalIgnoreCase))
        {
            SafeSetTempData("WarningMessage", $"Pick List {bol.BolNumber} requires Admin Review approval in Kitting Log (/KittingLog?openId={bol.KittingLogEntryId}) before inventory deduction.");
            return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
        }

        bool deducted = await _shippingService.DeductShopInventoryAsync(bol);
        if (deducted)
        {
            SafeSetTempData("SuccessMessage", $"Shop inventory deducted for BOL {bol.BolNumber}.");
        }
        else
        {
            SafeSetTempData("WarningMessage", $"Inventory for BOL {bol.BolNumber} was already deducted.");
        }

        return RedirectWithFilters(StatusFilter, TypeFilter, JobFilter, YardFilter, SearchTerm, SortBy, SortDir);
    }

    [HttpGet("AvailableStock")]
    public async Task<IActionResult> AvailableStock(string? search, string? yard = null, string? jobNumber = null)
    {
        var persona = _personaService.CurrentPersona;
        if (!string.IsNullOrWhiteSpace(yard) &&
            !string.Equals(yard, "all", StringComparison.OrdinalIgnoreCase) &&
            !_personaService.CanAccessYard(yard))
        {
            return Forbid();
        }

        string? effectiveYard = persona.IsDevAdmin ? yard : persona.AssignedYard;
        string? trimmedJob = string.IsNullOrWhiteSpace(jobNumber) || string.Equals(jobNumber, "all", StringComparison.OrdinalIgnoreCase)
            ? null
            : UserPersonaService.NormalizeJobBase(jobNumber);

        var items = await _shippingService.GetAvailableShiplooseStockAsync(
            search,
            effectiveYard,
            jobNum => _personaService.MatchesClientJobScope(null, jobNum) &&
                      (trimmedJob == null || string.Equals(UserPersonaService.NormalizeJobBase(jobNum), trimmedJob, StringComparison.OrdinalIgnoreCase)));
        return new JsonResult(items);
    }

    [HttpGet("AssemblyItems")]
    public async Task<IActionResult> AssemblyItems(string? priority, string? kittingOrder, string? search)
    {
        var items = await ShippingService.LoadAssemblyItemsAsync(priority, kittingOrder, search);
        return new JsonResult(items);
    }

    [HttpPost("SaveLineItems")]
    public async Task<IActionResult> SaveLineItems(int id, string lineItemsJson)
    {
        var bol = await _context.BillsOfLading
            .Include(b => b.LineItems)
            .FirstOrDefaultAsync(b => b.Id == id);

        if (bol == null)
        {
            return NotFound(new { success = false, message = "BOL not found" });
        }

        if (!_personaService.CanAccessYard(bol.OriginYard) || !_personaService.CanApproveDepartmentExit(bol.OriginYard))
        {
            return Forbid();
        }

        if (bol.InventoryDeducted || string.Equals(bol.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { success = false, message = $"BOL {bol.BolNumber} is Signed & Dispatched and line items are locked." });
        }

        if (bol.KittingLogEntryId.HasValue || string.Equals(bol.Status, "Pick List", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new
            {
                success = false,
                message = $"BOL {bol.BolNumber} is linked to Kitting Pick List #{bol.KittingLogEntryId} and cannot be overwritten directly. Use the Pick List Editor or Kitting Log."
            });
        }

        try
        {
            var items = JsonSerializer.Deserialize<List<BolLineItem>>(lineItemsJson, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? new List<BolLineItem>();

            var (ok, errorMsg) = await _shippingService.TryUpdateBolLineItemsAsync(bol, items);
            if (!ok)
            {
                return BadRequest(new { success = false, message = errorMsg ?? "Validation failed." });
            }

            await PersistBolsIfFileDbAsync();

            return new JsonResult(new
            {
                success = true,
                palletCount = bol.PalletCount,
                crateCount = bol.CrateCount,
                inventoryStaged = bol.InventoryStaged
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new { success = false, message = ex.Message });
        }
    }

    [HttpPost("CreatePickList")]
    public async Task<IActionResult> CreatePickList(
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
        if (!string.IsNullOrWhiteSpace(originYard) && !_personaService.CanAccessYard(originYard))
        {
            return Forbid();
        }

        var persona = _personaService.CurrentPersona;
        string effectiveYard = persona.IsDevAdmin
            ? (UserPersonaService.NormalizeYardName(originYard) ?? "Shep North")
            : (persona.AssignedYard ?? "Shep North");

        if (!_personaService.CanPerformFloorOps(effectiveYard))
        {
            return Forbid();
        }

        List<PickListLineInput> lines;
        try
        {
            lines = string.IsNullOrWhiteSpace(linesJson)
                ? new List<PickListLineInput>()
                : (JsonSerializer.Deserialize<List<PickListLineInput>>(linesJson, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                }) ?? new List<PickListLineInput>());
        }
        catch
        {
            return BadRequest(new { success = false, message = "Invalid Pick List lines payload." });
        }

        string? normalizedDestYard = UserPersonaService.NormalizeYardName(destinationYard);
        if (!string.IsNullOrWhiteSpace(normalizedDestYard) &&
            string.Equals(normalizedDestYard, effectiveYard, StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { success = false, message = "Origin Yard and Target Yard cannot be the same for an Inter-Yard transfer." });
        }

        if (string.IsNullOrWhiteSpace(type))
        {
            return BadRequest(new { success = false, message = "Load Type is required." });
        }

        var req = new PickListCreateRequest
        {
            JobNumber = jobNumber?.Trim() ?? string.Empty,
            OriginYard = effectiveYard,
            DestinationDepartment = string.IsNullOrWhiteSpace(destinationDepartment) ? "Driver / External Client" : destinationDepartment,
            DestinationYard = destinationYard,
            ShipTo = shipTo ?? string.Empty,
            Type = type.Trim(),
            Priorities = priorities,
            ControlNumber = controlNumber,
            Notes = notes,
            Lines = lines
        };

        var (ok, errorMsg, bol, kittingEntry) = await _kittingSyncService.CreatePickListAsync(req, _personaService);
        if (!ok || bol == null)
        {
            return BadRequest(new { success = false, message = errorMsg ?? "Could not create Pick List." });
        }

        await PersistBolsIfFileDbAsync();

        return new JsonResult(new
        {
            success = true,
            bolId = bol.Id,
            bolNumber = bol.BolNumber,
            kittingEntryId = kittingEntry?.Id,
            status = bol.Status,
            pickListStatus = bol.PickListStatus,
            message = $"Pick List {bol.BolNumber} created for Job {bol.JobNumber} ({bol.OriginYard})."
        });
    }

    [HttpGet("PickListDetails")]
    public async Task<IActionResult> PickListDetails(int bolId)
    {
        var bol = await _context.BillsOfLading
            .Include(b => b.LineItems)
            .FirstOrDefaultAsync(b => b.Id == bolId);

        if (bol == null)
        {
            return NotFound(new { success = false, message = "Pick List BOL not found." });
        }

        bool canRead = _personaService.CanAccessYard(bol.OriginYard) ||
                       (bol.IsInterYardTransfer && _personaService.CanAccessYard(bol.DestinationYard));
        if (!canRead)
        {
            return Forbid();
        }

        var entry = await _context.KittingLogs
            .Include(k => k.LineItems)
            .FirstOrDefaultAsync(k => k.BillOfLadingId == bol.Id);

        string effectivePickStatus = entry?.Status ?? bol.PickListStatus ?? bol.Status;
        bool isLocked = KittingSyncService.IsPickListLockedForAdminEdit(effectivePickStatus) || bol.InventoryDeducted;

        var lines = entry != null
            ? entry.LineItems
                .Where(k => !k.WasRemovedByAdmin)
                .OrderBy(k => k.Id)
                .Select(k => new
                {
                    existingKittingLineId = (int?)k.Id,
                    sourceMaterialItemId = k.SourceMaterialItemId,
                    bomId = k.BomId,
                    description = k.Description,
                    category = k.Category,
                    quantity = k.QuantityOrdered,
                    quantityPicked = k.QuantityPicked,
                    unit = k.Unit,
                    heatNumber = k.SelectedHeatNumber,
                    sourceLocation = k.SourceBinLocation,
                    jobNumber = bol.JobNumber,
                    isCustomLine = k.IsCustomLine,
                    notes = k.Notes,
                    wasModifiedByAdmin = k.WasModifiedByAdmin,
                    wasAddedByAdmin = k.WasAddedByAdmin,
                    hasPickedConflict = k.HasPickedConflict,
                    adminEditNote = k.AdminEditNote
                })
                .ToList<object>()
            : bol.LineItems
                .Where(l => !l.WasRemovedByAdmin)
                .OrderBy(l => l.Id)
                .Select(l => new
                {
                    existingKittingLineId = (int?)null,
                    sourceMaterialItemId = l.SourceMaterialItemId,
                    bomId = l.BomId,
                    description = l.Description,
                    category = l.Category,
                    quantity = l.Quantity,
                    quantityPicked = l.QuantityPicked,
                    unit = l.Unit,
                    heatNumber = l.HeatNumber,
                    sourceLocation = l.SourceLocation,
                    jobNumber = bol.JobNumber,
                    isCustomLine = l.IsCustomLine,
                    notes = l.Notes,
                    wasModifiedByAdmin = l.WasModifiedByAdmin,
                    wasAddedByAdmin = l.WasAddedByAdmin,
                    hasPickedConflict = l.HasPickedConflict,
                    adminEditNote = l.AdminEditNote
                })
                .ToList<object>();

        return new JsonResult(new
        {
            success = true,
            bolId = bol.Id,
            bolNumber = bol.BolNumber,
            jobNumber = bol.JobNumber,
            originYard = bol.OriginYard,
            destinationDepartment = bol.DestinationDepartment ?? "Driver / External Client",
            destinationYard = bol.DestinationYard ?? string.Empty,
            shipTo = bol.ShipTo,
            type = bol.Type,
            priorities = bol.Priorities,
            controlNumber = bol.ControlNumber ?? string.Empty,
            notes = bol.Notes ?? string.Empty,
            status = bol.Status,
            pickListStatus = effectivePickStatus,
            revisionVersion = entry?.RevisionVersion ?? bol.RevisionVersion,
            kittingLogEntryId = entry?.Id ?? bol.KittingLogEntryId,
            isLockedForAdminEdit = isLocked,
            canEdit = CanEditPickList(bol),
            lines,
            paperTrail = KittingSyncService.ParsePaperTrail(entry?.CustodyPaperTrailJson ?? bol.CustodyPaperTrailJson)
        });
    }

    [HttpPost("EditPickList")]
    public async Task<IActionResult> EditPickList(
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
        var bol = await _context.BillsOfLading.FirstOrDefaultAsync(b => b.Id == bolId);
        if (bol == null)
        {
            return NotFound(new { success = false, message = "Pick List BOL not found." });
        }

        if (!_personaService.CanApproveDepartmentExit(bol.OriginYard) || !_personaService.CanEditActivePickList(bol.OriginYard))
        {
            return Forbid();
        }

        List<PickListLineInput> lines;
        try
        {
            lines = string.IsNullOrWhiteSpace(linesJson)
                ? new List<PickListLineInput>()
                : (JsonSerializer.Deserialize<List<PickListLineInput>>(linesJson, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                }) ?? new List<PickListLineInput>());
        }
        catch
        {
            return BadRequest(new { success = false, message = "Invalid Pick List lines payload." });
        }

        if (string.IsNullOrWhiteSpace(type) && string.IsNullOrWhiteSpace(bol.Type))
        {
            return BadRequest(new { success = false, message = "Load Type is required." });
        }

        var editReq = new PickListCreateRequest
        {
            JobNumber = string.IsNullOrWhiteSpace(jobNumber) ? bol.JobNumber : jobNumber.Trim(),
            OriginYard = bol.OriginYard,
            DestinationDepartment = string.IsNullOrWhiteSpace(destinationDepartment)
                ? (bol.DestinationDepartment ?? "Driver / External Client")
                : destinationDepartment,
            DestinationYard = destinationYard,
            ShipTo = shipTo ?? bol.ShipTo,
            Type = !string.IsNullOrWhiteSpace(type) ? type.Trim() : bol.Type,
            Priorities = priorities,
            ControlNumber = controlNumber,
            Notes = notes,
            Lines = lines
        };

        var (ok, errorMsg) = await _kittingSyncService.AdminEditPickListAsync(bolId, editReq, _personaService);
        if (!ok)
        {
            bool locked = KittingSyncService.IsPickListLockedForAdminEdit(bol.PickListStatus);
            return BadRequest(new
            {
                success = false,
                locked,
                kittingLogEntryId = bol.KittingLogEntryId,
                message = errorMsg ?? "Could not update Pick List."
            });
        }

        await PersistBolsIfFileDbAsync();

        var refreshed = await _context.BillsOfLading.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bolId);
        return new JsonResult(new
        {
            success = true,
            bolId,
            bolNumber = bol.BolNumber,
            revisionVersion = refreshed?.RevisionVersion ?? bol.RevisionVersion,
            pickListStatus = refreshed?.PickListStatus ?? bol.PickListStatus,
            message = $"Pick List {bol.BolNumber} updated (Revision v{refreshed?.RevisionVersion ?? bol.RevisionVersion})."
        });
    }
}
