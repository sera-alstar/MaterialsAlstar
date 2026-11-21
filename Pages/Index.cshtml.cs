using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;
using MaterialsAlstar.Models;
using MaterialsAlstar.Services;

namespace MaterialsAlstar.Pages;

public class IndexModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly IUserPersonaService _personaService;

    public IndexModel(AppDbContext context, IUserPersonaService? personaService = null)
    {
        _context = context;
        _personaService = personaService ?? new UserPersonaService();
    }

    public UserPersona CurrentPersona => _personaService.CurrentPersona;
    public bool IsDevAdmin => CurrentPersona.IsDevAdmin;

    public IList<MaterialItem> Materials { get; set; } = new List<MaterialItem>();
    public int TotalItems => Materials.Count;
    public decimal TotalQuantityReceived => Materials.Sum(m => m.QuantityReceived);
    public int UniqueJobsCount => Materials.Select(m => m.JobNumber).Distinct().Count();
    public int UniqueHeatNumbersCount => Materials.Select(m => m.HeatNumber).Where(h => !string.IsNullOrEmpty(h)).Distinct().Count();
    public int UniqueBinsCount => Materials.Select(m => m.BinLocation).Where(b => !string.IsNullOrEmpty(b)).Distinct().Count();
    public List<string> JobOptions => Materials.Select(m => m.JobNumber).Distinct().OrderBy(j => j).ToList();
    public List<string> BinOptions => Materials.Select(m => m.BinLocation).Where(b => !string.IsNullOrEmpty(b)).Distinct().OrderBy(b => b).ToList();
    public List<string> VendorOptions => Materials.Select(m => m.VendorName).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).ToList();
    public List<string> HeatOptions => Materials.Select(m => m.HeatNumber).Where(h => !string.IsNullOrEmpty(h)).Distinct().OrderBy(h => h).ToList();

    public async Task OnGetAsync()
    {
        var allMaterials = await _context.Materials
            .AsNoTracking()
            .OrderBy(m => m.JobNumber)
            .ThenBy(m => m.PoNumber)
            .ThenBy(m => m.Id)
            .ToListAsync();

        Materials = allMaterials
            .Where(m => _personaService.CanAccessYard(m.YardName))
            .ToList();
    }
}
