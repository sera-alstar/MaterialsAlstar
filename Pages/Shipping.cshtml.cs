using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Pages;

[IgnoreAntiforgeryToken]
public class ShippingModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly ShippingService _shippingService;
    private readonly IUserPersonaService _personaService;

    public ShippingModel(AppDbContext context, IUserPersonaService? personaService = null)
    {
        _context = context;
        _shippingService = new ShippingService(context);
        _personaService = personaService ?? new UserPersonaService();
    }

    private bool IsInMemoryProvider =>
        string.Equals(_context.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.OrdinalIgnoreCase);

    public UserPersona CurrentPersona { get; private set; } = new();
    public bool IsDevAdmin { get; private set; }
    public List<string> YardOptions { get; private set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? SearchTerm { get; set; }

    [BindProperty(SupportsGet = true)]
    public string TypeFilter { get; set; } = "all"; // "all", "Shiploose", "Assembly"

    [BindProperty(SupportsGet = true)]
    public string JobFilter { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public string StatusFilter { get; set; } = "all"; // "all", "Draft", "Ready for Driver", "Signed & Dispatched"

    [BindProperty(SupportsGet = true)]
    public string YardFilter { get; set; } = "all";

    public List<BillOfLading> BillsOfLading { get; set; } = new();
    public List<string> JobOptions { get; set; } = new();
    public List<string> KitterOptions { get; set; } = new();

    public string NextBolNumber { get; set; } = string.Empty;

    // KPI Metrics
    public int TotalBolsCount { get; set; }
    public int ShiplooseCount { get; set; }
    public int AssemblyCount { get; set; }
    public int TotalPalletsCount { get; set; }
    public int TotalCratesCount { get; set; }
    public int DraftCount { get; set; }
    public int ReadyForDriverCount { get; set; }
    public int DispatchedCount { get; set; }
    public int IncomingTransferCount { get; set; }

    public async Task OnGetAsync()
    {
        CurrentPersona = _personaService.CurrentPersona;
        IsDevAdmin = CurrentPersona.IsDevAdmin;
        YardOptions = _personaService.Yards.ToList();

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
                        _context.BillsOfLading.Add(pb);
                        existingNumbers.Add(pb.BolNumber);
                        addedMissing = true;

                        if (pb.LineItems != null && pb.LineItems.Count > 0)
                        {
                            foreach (var li in pb.LineItems)
                            {
                                li.Id = 0;
                                li.BolNumber = pb.BolNumber;
                                _context.BolLineItems.Add(li);
                            }
                        }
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

        // Ensure line items are matched even if foreign key was missing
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

        // Sequence NextBolNumber across ALL yards so BOL numbers never collide
        NextBolNumber = BillOfLading.GenerateNextBolNumber(allBols.Select(b => b.BolNumber), DateTime.Now);

        // Yard Persona Scoping: outgoing BOLs from accessible yard OR incoming inter-yard BOLs to accessible yard
        var scopedBols = allBols.Where(b =>
            _personaService.CanAccessYard(b.OriginYard) ||
            (b.IsInterYardTransfer && _personaService.CanAccessYard(b.DestinationYard))).ToList();

        if (IsDevAdmin && !string.IsNullOrWhiteSpace(YardFilter) && YardFilter != "all")
        {
            scopedBols = scopedBols.Where(b =>
                string.Equals(b.OriginYard, YardFilter, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(b.DestinationYard, YardFilter, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        TotalBolsCount = scopedBols.Count;
        ShiplooseCount = scopedBols.Count(b => string.Equals(b.Type, "Shiploose", StringComparison.OrdinalIgnoreCase));
        AssemblyCount = scopedBols.Count(b => string.Equals(b.Type, "Assembly", StringComparison.OrdinalIgnoreCase));
        TotalPalletsCount = scopedBols.Sum(b => b.PalletCount);
        TotalCratesCount = scopedBols.Sum(b => b.CrateCount);

        DraftCount = scopedBols.Count(b => string.Equals(b.Status, "Draft", StringComparison.OrdinalIgnoreCase));
        ReadyForDriverCount = scopedBols.Count(b => string.Equals(b.Status, "Ready for Driver", StringComparison.OrdinalIgnoreCase));
        DispatchedCount = scopedBols.Count(b => string.Equals(b.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase));
        IncomingTransferCount = scopedBols.Count(b =>
            b.IsInterYardTransfer &&
            !IsDevAdmin &&
            string.Equals(b.DestinationYard, CurrentPersona.AssignedYard, StringComparison.OrdinalIgnoreCase));

        // Gather linked Job #s from across the application
        var materialJobs = await _context.Materials
            .Where(m => !string.IsNullOrWhiteSpace(m.JobNumber))
            .Select(m => m.JobNumber!.Trim())
            .Distinct()
            .ToListAsync();

        var expectedJobs = await _context.ExpectedOrders
            .Where(o => !string.IsNullOrWhiteSpace(o.JobNumber))
            .Select(o => o.JobNumber!.Trim())
            .Distinct()
            .ToListAsync();

        var receivingJobs = await _context.ReceivingLogs
            .Where(r => !string.IsNullOrWhiteSpace(r.JobNumber))
            .Select(r => r.JobNumber!.Trim())
            .Distinct()
            .ToListAsync();

        var bolJobs = scopedBols
            .Where(b => !string.IsNullOrWhiteSpace(b.JobNumber))
            .Select(b => b.JobNumber.Trim())
            .Distinct()
            .ToList();

        JobOptions = materialJobs
            .Concat(expectedJobs)
            .Concat(receivingJobs)
            .Concat(bolJobs)
            .Where(j => !string.IsNullOrWhiteSpace(j))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(j => j)
            .ToList();

        if (JobOptions.Count == 0)
        {
            JobOptions.Add("251078C");
            JobOptions.Add("251078");
        }

        // Gather known kitters/receivers for suggestions
        var receivers = await _context.ReceivingLogs
            .Where(r => !string.IsNullOrWhiteSpace(r.ReceiverName))
            .Select(r => r.ReceiverName!.Trim())
            .Distinct()
            .ToListAsync();

        KitterOptions = scopedBols
            .Select(b => b.Kitter)
            .Concat(receivers)
            .Concat(new[] { "Brandon", "Kris", "Aaron Victoria" })
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k)
            .ToList();

        // Filter query
        IEnumerable<BillOfLading> query = scopedBols;

        if (!string.IsNullOrWhiteSpace(StatusFilter) && StatusFilter != "all")
        {
            query = query.Where(b => string.Equals(b.Status, StatusFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(TypeFilter) && TypeFilter != "all")
        {
            query = query.Where(b => string.Equals(b.Type, TypeFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(JobFilter) && JobFilter != "all")
        {
            query = query.Where(b => string.Equals(b.JobNumber, JobFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            var term = SearchTerm.Trim();
            query = query.Where(b =>
                b.BolNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                b.JobNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                b.OriginYard.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (b.DestinationYard != null && b.DestinationYard.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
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

        BillsOfLading = query.ToList();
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
        string? stagingLocation = "Walkway")
    {
        if (string.IsNullOrWhiteSpace(jobNumber))
        {
            TempData["WarningMessage"] = "Job # is required when creating a Bill of Lading.";
            return RedirectToPage();
        }

        var existingBolNumbers = await _context.BillsOfLading
            .Select(b => b.BolNumber)
            .ToListAsync();

        var now = DateTime.Now;
        var autoBolNumber = BillOfLading.GenerateNextBolNumber(existingBolNumbers, now);

        string normalizedType = string.Equals(type?.Trim(), "Assembly", StringComparison.OrdinalIgnoreCase)
            ? "Assembly"
            : "Shiploose";

        string normalizedPriorities = ShippingService.NormalizePriorities(priorities);
        string bolStatus = string.IsNullOrWhiteSpace(status) ? "Ready for Driver" : status.Trim();

        var persona = _personaService.CurrentPersona;
        string effectiveOriginYard = persona.IsDevAdmin
            ? (UserPersonaService.NormalizeYardName(originYard) ?? "Shep North")
            : (persona.AssignedYard ?? "Shep North");

        string? normalizedDestYard = UserPersonaService.NormalizeYardName(destinationYard);
        string resolvedShipTo = string.IsNullOrWhiteSpace(shipTo) ? "Cenovus" : shipTo.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedDestYard) &&
            (string.IsNullOrWhiteSpace(shipTo) || resolvedShipTo.Equals("Cenovus", StringComparison.OrdinalIgnoreCase)))
        {
            resolvedShipTo = $"Alstar Group - {normalizedDestYard} Yard";
        }

        string resolvedShipFrom = string.IsNullOrWhiteSpace(shipFrom)
            ? $"Alstar Group - {effectiveOriginYard} Yard\n8700 Venture Ave\nCalgary, AB T3S 0A2"
            : shipFrom.Trim();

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
            catch
            {
            }
        }

        int calculatedPallets = palletCount;
        int calculatedCrates = crateCount;
        if (parsedLineItems.Count > 0)
        {
            var (pCount, cCount) = ShippingService.ComputePalletAndCrateCounts(parsedLineItems.Select(l => l.KittedLocation));
            calculatedPallets = Math.Max(palletCount, pCount);
            calculatedCrates = Math.Max(crateCount, cCount);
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
            PalletCount = Math.Max(0, calculatedPallets),
            CrateCount = Math.Max(0, calculatedCrates),
            DateCreated = now,
            Status = bolStatus,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim()
        };

        _context.BillsOfLading.Add(newBol);
        await _context.SaveChangesAsync();

        if (parsedLineItems.Count > 0)
        {
            foreach (var li in parsedLineItems)
            {
                li.Id = 0;
                li.BillOfLadingId = newBol.Id;
                li.BolNumber = newBol.BolNumber;
                _context.BolLineItems.Add(li);
            }
            newBol.LineItems = parsedLineItems;
            await _context.SaveChangesAsync();
        }

        if (string.Equals(bolStatus, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase))
        {
            await _shippingService.DeductShopInventoryAsync(newBol);
        }
        else if (parsedLineItems.Count > 0)
        {
            await _shippingService.StageBolInventoryAsync(newBol, stagingLocation ?? "Walkway");
        }

        if (!IsInMemoryProvider)
        {
            var allSaved = await _context.BillsOfLading.Include(b => b.LineItems).ToListAsync();
            BillOfLading.SavePersistedBols(allSaved);
        }

        TempData["SuccessMessage"] = $"Bill of Lading {newBol.BolNumber} created for Job {newBol.JobNumber} ({newBol.OriginYard}" +
            (newBol.IsInterYardTransfer ? $" -> {newBol.DestinationYard}" : "") + ").";
        return RedirectToPage();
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
        string? stagingLocation = "Walkway")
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
            TempData["WarningMessage"] = "Could not find the requested Bill of Lading to update.";
            return RedirectToPage();
        }

        if (string.IsNullOrWhiteSpace(jobNumber))
        {
            TempData["WarningMessage"] = "Job # is required when updating a Bill of Lading.";
            return RedirectToPage();
        }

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
            bol.Status = status.Trim();
        }

        int calculatedPallets = palletCount;
        int calculatedCrates = crateCount;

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
                    await _shippingService.UpdateBolLineItemsAsync(bol, parsedItems, stagingLocation ?? "Walkway");
                    var (pCount, cCount) = ShippingService.ComputePalletAndCrateCounts(parsedItems.Select(l => l.KittedLocation));
                    calculatedPallets = Math.Max(palletCount, pCount);
                    calculatedCrates = Math.Max(crateCount, cCount);
                }
            }
            catch
            {
            }
        }

        bol.PalletCount = Math.Max(0, calculatedPallets);
        bol.CrateCount = Math.Max(0, calculatedCrates);

        if (string.Equals(bol.Status, "Signed & Dispatched", StringComparison.OrdinalIgnoreCase))
        {
            await _shippingService.DeductShopInventoryAsync(bol);
        }

        await _context.SaveChangesAsync();

        if (!IsInMemoryProvider)
        {
            var allSaved = await _context.BillsOfLading.Include(b => b.LineItems).ToListAsync();
            BillOfLading.SavePersistedBols(allSaved);
        }

        TempData["SuccessMessage"] = $"Bill of Lading {bol.BolNumber} updated.";
        return RedirectToPage();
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
        var bol = await _context.BillsOfLading.FirstOrDefaultAsync(b => b.Id == id);
        if (bol == null && !string.IsNullOrWhiteSpace(bolNumber))
        {
            bol = await _context.BillsOfLading.FirstOrDefaultAsync(b => b.BolNumber == bolNumber.Trim());
        }

        if (bol == null)
        {
            TempData["WarningMessage"] = "Could not find the Bill of Lading to sign & dispatch.";
            return RedirectToPage();
        }

        await _shippingService.SignAndDispatchAsync(
            bol.Id,
            driverName,
            carrierName,
            truckNumber,
            shipperSignedBy,
            signatureDataUrl,
            receiverName);

        TempData["SuccessMessage"] = bol.IsInterYardTransfer
            ? $"BOL {bol.BolNumber} signed & dispatched. Outbound stock logged for {bol.OriginYard} and Expected Order signaled to {bol.DestinationYard}."
            : $"BOL {bol.BolNumber} signed by driver and dispatched. Inventory permanently shipped.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeductInventoryAsync(int id)
    {
        var bol = await _context.BillsOfLading
            .Include(b => b.LineItems)
            .FirstOrDefaultAsync(b => b.Id == id);

        if (bol == null)
        {
            TempData["WarningMessage"] = "BOL not found.";
            return RedirectToPage();
        }

        bool deducted = await _shippingService.DeductShopInventoryAsync(bol);
        if (deducted)
        {
            TempData["SuccessMessage"] = $"Shop inventory deducted for BOL {bol.BolNumber}.";
        }
        else
        {
            TempData["WarningMessage"] = $"Inventory for BOL {bol.BolNumber} was already deducted.";
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnGetAvailableStockAsync(string? search, string? yard = null)
    {
        var persona = _personaService.CurrentPersona;
        string? effectiveYard = persona.IsDevAdmin ? yard : persona.AssignedYard;
        var items = await _shippingService.GetAvailableShiplooseStockAsync(search, effectiveYard);
        return new JsonResult(items);
    }

    public async Task<IActionResult> OnGetAssemblyItemsAsync(string? priority, string? kittingOrder, string? search)
    {
        var items = await ShippingService.LoadAssemblyItemsAsync(priority, kittingOrder, search);
        return new JsonResult(items);
    }

    public async Task<IActionResult> OnPostSaveLineItemsAsync(int id, string lineItemsJson)
    {
        var bol = await _context.BillsOfLading
            .Include(b => b.LineItems)
            .FirstOrDefaultAsync(b => b.Id == id);

        if (bol == null)
        {
            return NotFound(new { success = false, message = "BOL not found" });
        }

        try
        {
            var items = JsonSerializer.Deserialize<List<BolLineItem>>(lineItemsJson, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? new List<BolLineItem>();

            await _shippingService.UpdateBolLineItemsAsync(bol, items);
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
}
