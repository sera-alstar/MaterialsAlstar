using System.Text;
using HUB.Core.Data;
using HUB.Core.Models;
using HUB.Core.Services;
using MaterialsAlstar.Services;
using MaterialsAlstar.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MaterialsAlstar.Controllers;

[Route("HubJobs")]
public class HubJobsController : Controller
{
    private readonly HubDbContext _hubContext;
    private readonly IUserPersonaService _personaService;
    private readonly IDatabaseModeService _modeService;

    public HubJobsController(
        HubDbContext hubContext,
        IUserPersonaService personaService,
        IDatabaseModeService modeService)
    {
        _hubContext = hubContext;
        _personaService = personaService;
        _modeService = modeService;
    }

    [HttpGet("")]
    [HttpGet("/Jobs")]
    public async Task<IActionResult> Index(
        string? search = null,
        string? province = null,
        string? status = null,
        string? yard = null)
    {
        var allJobs = await _hubContext.HubJobs
            .AsNoTracking()
            .OrderByDescending(j => j.JobNumber)
            .ToListAsync();

        var filtered = FilterJobs(allJobs, search, province, status, yard).ToList();

        var vm = new HubJobsViewModel
        {
            Jobs = filtered,
            SearchQuery = search,
            ProvinceFilter = province,
            StatusFilter = status,
            YardFilter = yard,
            TotalJobs = allJobs.Count,
            ActiveJobsCount = allJobs.Count(j =>
                string.Equals(j.Status, "Active", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(j.Status, "New", StringComparison.OrdinalIgnoreCase)),
            AlbertaCount = allJobs.Count(j => string.Equals(j.RegionSuffix, "A", StringComparison.OrdinalIgnoreCase)),
            BcCount = allJobs.Count(j => string.Equals(j.RegionSuffix, "B", StringComparison.OrdinalIgnoreCase)),
            SaskCount = allJobs.Count(j => string.Equals(j.RegionSuffix, "S", StringComparison.OrdinalIgnoreCase)),
            UsCount = allJobs.Count(j => string.Equals(j.RegionSuffix, "U", StringComparison.OrdinalIgnoreCase)),
            CalgaryShopCount = allJobs.Count(j => ContainsSuffixToken(j.ActiveSuffixes, "C")),
            LeducShopCount = allJobs.Count(j => ContainsSuffixToken(j.ActiveSuffixes, "L") ||
                string.Equals(j.PrimaryYard, "Leduc", StringComparison.OrdinalIgnoreCase)),
            CanEditJobs = _personaService.CanEditHubJobs,
            ActiveDatabaseMode = _modeService.IsLiveMode ? "Live" : "Test",
            Yards = _personaService.Yards
        };

        return View(vm);
    }

    [HttpPost("Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(HubJobFormInput input)
    {
        if (!_personaService.CanEditHubJobs)
        {
            return Forbid();
        }

        if (!JobNumberNormalizer.TryParseJobAndSuffix(input.JobNumber, out var sixDigitJob, out var parsedSuf) ||
            !JobNumberNormalizer.IsValidSixDigitJob(sixDigitJob))
        {
            TempData["HubJobsError"] = "Job # must be strictly 6 digits (e.g. 251078) without suffix letters.";
            return RedirectToAction(nameof(Index));
        }

        var clientName = JobNumberNormalizer.CleanOptionalText(input.ClientName);
        if (string.IsNullOrWhiteSpace(clientName))
        {
            TempData["HubJobsError"] = "Client Name is required when creating a Global Job record.";
            return RedirectToAction(nameof(Index));
        }

        bool duplicate = await _hubContext.HubJobs.AnyAsync(j => j.JobNumber == sixDigitJob);
        if (duplicate)
        {
            TempData["HubJobsError"] = $"Job #{sixDigitJob} already exists in the Global Job Log.";
            return RedirectToAction(nameof(Index));
        }

        var (provinceOrCountry, regionSuffix) = JobNumberNormalizer.NormalizeRegion(input.ProvinceOrCountry);
        string primaryYard = UserPersonaService.NormalizeYardName(input.PrimaryYard) ?? "Shep North";
        string activeSuffixes = BuildNormalizedSuffixCsv(input.ActiveSuffixes, parsedSuf, primaryYard, regionSuffix);

        var contractRaw = JobNumberNormalizer.NormalizeSixDigitJob(input.ContractNumber);
        string contractNumber = JobNumberNormalizer.IsValidSixDigitJob(contractRaw) ? contractRaw : sixDigitJob;

        var record = new HubJobRecord
        {
            JobNumber = sixDigitJob,
            ActiveSuffixes = activeSuffixes,
            ClientName = clientName,
            ClientLegalName = string.IsNullOrWhiteSpace(input.ClientLegalName)
                ? clientName
                : JobNumberNormalizer.CleanOptionalText(input.ClientLegalName),
            ProjectName = JobNumberNormalizer.CleanOptionalText(input.ProjectName),
            ProjectManager = JobNumberNormalizer.CleanOptionalText(input.ProjectManager),
            ProjectController = JobNumberNormalizer.CleanOptionalText(input.ProjectController),
            ProvinceOrCountry = provinceOrCountry,
            RegionSuffix = regionSuffix,
            PrimaryYard = primaryYard,
            ProjectLocation = string.IsNullOrWhiteSpace(input.ProjectLocation)
                ? $"Shop {(primaryYard == "Leduc" ? "Leduc" : "Calgary")}"
                : JobNumberNormalizer.CleanOptionalText(input.ProjectLocation),
            ProjectWorkType = JobNumberNormalizer.CleanOptionalText(input.ProjectWorkType),
            JobBoardType = JobNumberNormalizer.CleanOptionalText(input.JobBoardType),
            LsdLocation = JobNumberNormalizer.CleanOptionalText(input.LsdLocation),
            SiteSupervisor = JobNumberNormalizer.CleanOptionalText(input.SiteSupervisor),
            EstimateNumber = JobNumberNormalizer.CleanOptionalText(input.EstimateNumber),
            ContractNumber = contractNumber,
            ShopChargeType = JobNumberNormalizer.CleanOptionalText(input.ShopChargeType),
            FieldChargeType = JobNumberNormalizer.CleanOptionalText(input.FieldChargeType),
            SiteName = !string.IsNullOrWhiteSpace(input.ProjectName)
                ? JobNumberNormalizer.CleanOptionalText(input.ProjectName)
                : $"{clientName} — {provinceOrCountry}",
            Status = NormalizeStatus(input.Status),
            ProjectGroupEmail = JobNumberNormalizer.CleanOptionalText(input.ProjectGroupEmail),
            ClientContactName = JobNumberNormalizer.CleanOptionalText(input.ClientContactName),
            Notes = JobNumberNormalizer.CleanOptionalText(input.Notes),
            ActiveDate = DateTime.UtcNow,
            CreatedAtUtc = DateTime.UtcNow
        };

        _hubContext.HubJobs.Add(record);
        await _hubContext.SaveChangesAsync();

        TempData["HubJobsSuccess"] = $"Added Global Job #{record.JobNumber} ({record.ClientName} — {record.ProvinceOrCountry} [{record.RegionSuffix}]).";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Update")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(HubJobFormInput input)
    {
        if (!_personaService.CanEditHubJobs)
        {
            return Forbid();
        }

        var existing = await _hubContext.HubJobs.FirstOrDefaultAsync(j => j.Id == input.Id);
        if (existing == null)
        {
            TempData["HubJobsError"] = "Global Job record not found.";
            return RedirectToAction(nameof(Index));
        }

        if (!JobNumberNormalizer.TryParseJobAndSuffix(input.JobNumber, out var sixDigitJob, out var parsedSuf) ||
            !JobNumberNormalizer.IsValidSixDigitJob(sixDigitJob))
        {
            TempData["HubJobsError"] = "Job # must be strictly 6 digits (e.g. 251078) without suffix letters.";
            return RedirectToAction(nameof(Index));
        }

        var clientName = JobNumberNormalizer.CleanOptionalText(input.ClientName);
        if (string.IsNullOrWhiteSpace(clientName))
        {
            TempData["HubJobsError"] = "Client Name cannot be blank.";
            return RedirectToAction(nameof(Index));
        }

        bool duplicateOther = await _hubContext.HubJobs.AnyAsync(j => j.Id != existing.Id && j.JobNumber == sixDigitJob);
        if (duplicateOther)
        {
            TempData["HubJobsError"] = $"Another Global Job record already uses Job #{sixDigitJob}.";
            return RedirectToAction(nameof(Index));
        }

        var (provinceOrCountry, regionSuffix) = JobNumberNormalizer.NormalizeRegion(input.ProvinceOrCountry);
        string primaryYard = UserPersonaService.NormalizeYardName(input.PrimaryYard) ?? existing.PrimaryYard;
        string activeSuffixes = BuildNormalizedSuffixCsv(input.ActiveSuffixes, parsedSuf, primaryYard, regionSuffix);

        var contractRaw = JobNumberNormalizer.NormalizeSixDigitJob(input.ContractNumber);
        existing.JobNumber = sixDigitJob;
        existing.ActiveSuffixes = activeSuffixes;
        existing.ClientName = clientName;
        existing.ClientLegalName = string.IsNullOrWhiteSpace(input.ClientLegalName)
            ? clientName
            : JobNumberNormalizer.CleanOptionalText(input.ClientLegalName);
        existing.ProjectName = JobNumberNormalizer.CleanOptionalText(input.ProjectName);
        existing.ProjectManager = JobNumberNormalizer.CleanOptionalText(input.ProjectManager);
        existing.ProjectController = JobNumberNormalizer.CleanOptionalText(input.ProjectController);
        existing.ProvinceOrCountry = provinceOrCountry;
        existing.RegionSuffix = regionSuffix;
        existing.PrimaryYard = primaryYard;
        existing.ProjectLocation = JobNumberNormalizer.CleanOptionalText(input.ProjectLocation);
        existing.ProjectWorkType = JobNumberNormalizer.CleanOptionalText(input.ProjectWorkType);
        existing.JobBoardType = JobNumberNormalizer.CleanOptionalText(input.JobBoardType);
        existing.LsdLocation = JobNumberNormalizer.CleanOptionalText(input.LsdLocation);
        existing.SiteSupervisor = JobNumberNormalizer.CleanOptionalText(input.SiteSupervisor);
        existing.EstimateNumber = JobNumberNormalizer.CleanOptionalText(input.EstimateNumber);
        existing.ContractNumber = JobNumberNormalizer.IsValidSixDigitJob(contractRaw) ? contractRaw : sixDigitJob;
        existing.ShopChargeType = JobNumberNormalizer.CleanOptionalText(input.ShopChargeType);
        existing.FieldChargeType = JobNumberNormalizer.CleanOptionalText(input.FieldChargeType);
        existing.SiteName = !string.IsNullOrWhiteSpace(existing.ProjectName)
            ? existing.ProjectName
            : $"{clientName} — {provinceOrCountry}";
        existing.Status = NormalizeStatus(input.Status);
        existing.ProjectGroupEmail = JobNumberNormalizer.CleanOptionalText(input.ProjectGroupEmail);
        existing.ClientContactName = JobNumberNormalizer.CleanOptionalText(input.ClientContactName);
        existing.Notes = JobNumberNormalizer.CleanOptionalText(input.Notes);

        await _hubContext.SaveChangesAsync();

        TempData["HubJobsSuccess"] = $"Updated Global Job #{existing.JobNumber} ({existing.ClientName}).";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("ToggleStatus")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id, string? targetStatus = null)
    {
        if (!_personaService.CanEditHubJobs)
        {
            return Forbid();
        }

        var job = await _hubContext.HubJobs.FirstOrDefaultAsync(j => j.Id == id);
        if (job == null)
        {
            TempData["HubJobsError"] = "Global Job record not found.";
            return RedirectToAction(nameof(Index));
        }

        if (!string.IsNullOrWhiteSpace(targetStatus))
        {
            job.Status = NormalizeStatus(targetStatus);
        }
        else
        {
            job.Status = string.Equals(job.Status, "Active", StringComparison.OrdinalIgnoreCase)
                ? "Soft Closed"
                : "Active";
        }

        await _hubContext.SaveChangesAsync();
        TempData["HubJobsSuccess"] = $"Updated status for Job #{job.JobNumber} to {job.Status}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("ExportCsv")]
    public async Task<IActionResult> ExportCsv(
        string? search = null,
        string? province = null,
        string? status = null,
        string? yard = null)
    {
        var allJobs = await _hubContext.HubJobs
            .AsNoTracking()
            .OrderByDescending(j => j.JobNumber)
            .ToListAsync();

        var filtered = FilterJobs(allJobs, search, province, status, yard);

        var sb = new StringBuilder();
        sb.AppendLine("JobNumber,ActiveSuffixes,ClientName,ClientLegalName,ProjectName,ProjectManager,ProjectController,ProvinceOrCountry,RegionSuffix,PrimaryYard,ProjectLocation,ProjectWorkType,JobBoardType,LsdLocation,SiteSupervisor,EstimateNumber,ContractNumber,ShopChargeType,FieldChargeType,Status,ProjectGroupEmail,ClientContactName");

        foreach (var j in filtered)
        {
            sb.AppendLine(string.Join(",",
                UrlSafetyHelper.SanitizeCsvCell(j.JobNumber),
                UrlSafetyHelper.SanitizeCsvCell(j.ActiveSuffixes),
                UrlSafetyHelper.SanitizeCsvCell(j.ClientName),
                UrlSafetyHelper.SanitizeCsvCell(j.ClientLegalName),
                UrlSafetyHelper.SanitizeCsvCell(j.ProjectName),
                UrlSafetyHelper.SanitizeCsvCell(j.ProjectManager),
                UrlSafetyHelper.SanitizeCsvCell(j.ProjectController),
                UrlSafetyHelper.SanitizeCsvCell(j.ProvinceOrCountry),
                UrlSafetyHelper.SanitizeCsvCell(j.RegionSuffix),
                UrlSafetyHelper.SanitizeCsvCell(j.PrimaryYard),
                UrlSafetyHelper.SanitizeCsvCell(j.ProjectLocation),
                UrlSafetyHelper.SanitizeCsvCell(j.ProjectWorkType),
                UrlSafetyHelper.SanitizeCsvCell(j.JobBoardType),
                UrlSafetyHelper.SanitizeCsvCell(j.LsdLocation),
                UrlSafetyHelper.SanitizeCsvCell(j.SiteSupervisor),
                UrlSafetyHelper.SanitizeCsvCell(j.EstimateNumber),
                UrlSafetyHelper.SanitizeCsvCell(j.ContractNumber),
                UrlSafetyHelper.SanitizeCsvCell(j.ShopChargeType),
                UrlSafetyHelper.SanitizeCsvCell(j.FieldChargeType),
                UrlSafetyHelper.SanitizeCsvCell(j.Status),
                UrlSafetyHelper.SanitizeCsvCell(j.ProjectGroupEmail),
                UrlSafetyHelper.SanitizeCsvCell(j.ClientContactName)));
        }

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return File(bytes, "text/csv", $"alstar_global_job_log_{DateTime.UtcNow:yyyyMMdd_HHmm}.csv");
    }

    private static IEnumerable<HubJobRecord> FilterJobs(
        IEnumerable<HubJobRecord> jobs,
        string? search,
        string? province,
        string? status,
        string? yard)
    {
        var query = jobs;

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(j =>
                j.JobNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                j.ClientName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                j.ProjectName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                j.ProjectManager.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                j.ProjectController.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                j.LsdLocation.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                j.ContractNumber.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(province))
        {
            var (normProv, _) = JobNumberNormalizer.NormalizeRegion(province);
            query = query.Where(j => string.Equals(j.ProvinceOrCountry, normProv, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(j => string.Equals(j.Status, status.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(yard))
        {
            var normYard = UserPersonaService.NormalizeYardName(yard) ?? yard.Trim();
            query = query.Where(j => string.Equals(j.PrimaryYard, normYard, StringComparison.OrdinalIgnoreCase));
        }

        return query;
    }

    private static bool ContainsSuffixToken(string? csv, string token)
    {
        if (string.IsNullOrWhiteSpace(csv)) return false;
        return csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(s => string.Equals(s, token, StringComparison.OrdinalIgnoreCase));
    }

    private static string BuildNormalizedSuffixCsv(
        string? rawCsv,
        string? parsedJobSuffix,
        string primaryYard,
        string regionSuffix)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(rawCsv))
        {
            foreach (var part in rawCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var up = part.ToUpperInvariant();
                if (JobNumberNormalizer.IsValidOrderSuffix(up))
                {
                    tokens.Add(up);
                }
            }
        }

        if (JobNumberNormalizer.IsValidOrderSuffix(parsedJobSuffix))
        {
            tokens.Add(parsedJobSuffix!.ToUpperInvariant());
        }

        if (tokens.Count == 0)
        {
            tokens.Add(JobNumberNormalizer.ResolveYardOrderSuffix(primaryYard));
            if (JobNumberNormalizer.IsSiteSuffix(regionSuffix))
            {
                tokens.Add(regionSuffix.ToUpperInvariant());
            }
        }

        return string.Join(", ", tokens.OrderBy(t => t, StringComparer.OrdinalIgnoreCase));
    }

    private static string NormalizeStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return "Active";
        var s = status.Trim();
        return s.ToLowerInvariant() switch
        {
            "new" => "New",
            "active" => "Active",
            "on hold" or "hold" => "On Hold",
            "soft closed" or "soft-closed" => "Soft Closed",
            "hard closed" or "hard-closed" or "closed" => "Hard Closed",
            _ => s
        };
    }
}
