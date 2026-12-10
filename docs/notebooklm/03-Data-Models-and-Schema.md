# MaterialsAlstar [03] — Domain Data Models, HUB.Core & MySQL Schema

- **Repository:** https://github.com/sera-alstar/MaterialsAlstar/blob/Redesign_v2_MVC
- **Active Branch:** `Redesign_v2_MVC`
- **Database Rule:** Strictly **MySQL (`MySql.EntityFrameworkCore`)** + InMemory test fallback — Zero SQLite.

## 1. `HUB.Core` Contracts & Extensions

### `HUB.Core/Data/HubDbContext.cs`
```csharp
using HUB.Core.Extensions;
using HUB.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace HUB.Core.Data;

/// <summary>
/// Shared AlstarHUB Core DbContext owning enterprise-wide governance tables (hub_jobs, hub_users)
/// consumed across all departmental RCL modules without coupling to Materials-specific tables.
/// </summary>
public class HubDbContext : DbContext
{
    private bool _inSaveHook;

    public HubDbContext(DbContextOptions<HubDbContext> options) : base(options)
    {
    }

    public Func<HubDbContext, Task>? OnSavedAsync { get; set; }
    public Action<HubDbContext>? OnSaved { get; set; }

    public DbSet<HubJobRecord> HubJobs => Set<HubJobRecord>();
    public DbSet<HubUserRecord> HubUsers => Set<HubUserRecord>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        int written = base.SaveChanges(acceptAllChangesOnSuccess);
        if (!_inSaveHook && OnSaved != null)
        {
            _inSaveHook = true;
            try
            {
                OnSaved(this);
            }
            finally
            {
                _inSaveHook = false;
            }
        }
        return written;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        int written = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (!_inSaveHook)
        {
            if (OnSavedAsync != null)
            {
                _inSaveHook = true;
                try
                {
                    await OnSavedAsync(this);
                }
                finally
                {
                    _inSaveHook = false;
                }
            }
            else if (OnSaved != null)
            {
                _inSaveHook = true;
                try
                {
                    OnSaved(this);
                }
                finally
                {
                    _inSaveHook = false;
                }
            }
        }
        return written;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<HubJobRecord>(entity =>
        {
            entity.ToTable("jobs");
            entity.HasIndex(e => e.JobNumber).IsUnique();
            entity.HasIndex(e => new { e.ClientName, e.Status });
            entity.HasIndex(e => e.RegionSuffix);
        });

        modelBuilder.Entity<HubUserRecord>(entity =>
        {
            entity.ToTable("users");
            entity.HasIndex(e => e.UserKey).IsUnique();
            entity.HasIndex(e => e.Email);
            entity.HasIndex(e => new { e.RoleCategory, e.AssignedYard, e.IsActive });
        });

        modelBuilder.ApplyModuleTableNamingConvention("hub");
    }
}
```

### `HUB.Core/Extensions/ModelBuilderExtensions.cs`
```csharp
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace HUB.Core.Extensions;

public static class ModelBuilderExtensions
{
    /// <summary>
    /// Globally enforces the AlstarHUB &lt;modulename&gt;_&lt;tablename&gt; snake_case table naming convention
    /// across all entities registered in the <see cref="ModelBuilder"/>.
    /// </summary>
    public static void ApplyModuleTableNamingConvention(this ModelBuilder modelBuilder, string modulePrefix)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        if (string.IsNullOrWhiteSpace(modulePrefix))
        {
            throw new ArgumentException("Module prefix cannot be null or whitespace.", nameof(modulePrefix));
        }

        string normalizedPrefix = ToSnakeCase(modulePrefix.Trim()).Trim('_');

        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            if (entity.BaseType != null || entity.IsOwned())
            {
                continue;
            }

            string currentTableName = entity.GetTableName() ?? entity.ClrType.Name;
            string snakeTable = ToSnakeCase(currentTableName).Trim('_');

            string expectedPrefix = normalizedPrefix + "_";
            string finalTableName = snakeTable.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase)
                ? snakeTable.ToLowerInvariant()
                : $"{normalizedPrefix}_{snakeTable}";

            entity.SetTableName(finalTableName);
        }
    }

    public static string ToSnakeCase(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(input.Length + 8);
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == ' ' || c == '-' || c == '.')
            {
                if (sb.Length > 0 && sb[^1] != '_')
                {
                    sb.Append('_');
                }
                continue;
            }

            if (char.IsUpper(c))
            {
                if (i > 0 && sb.Length > 0 && sb[^1] != '_')
                {
                    bool prevIsLowerOrDigit = char.IsLower(input[i - 1]) || char.IsDigit(input[i - 1]);
                    bool nextIsLower = (i + 1 < input.Length) && char.IsLower(input[i + 1]);
                    if (prevIsLowerOrDigit || nextIsLower)
                    {
                        sb.Append('_');
                    }
                }
                sb.Append(char.ToLowerInvariant(c));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }
}
```

### `HUB.Core/Interfaces/IHubDirectoryServices.cs`
```csharp
using HUB.Core.Models;

namespace HUB.Core.Interfaces;

/// <summary>
/// Cross-module read contract for AlstarHUB Global Active Jobs (hub_jobs).
/// </summary>
public interface IHubJobService
{
    Task<IReadOnlyList<HubJobRecord>> GetAllJobsAsync(bool activeOnly = false, CancellationToken cancellationToken = default);
    Task<HubJobRecord?> FindByJobNumberAsync(string? jobNumber, CancellationToken cancellationToken = default);
}

/// <summary>
/// Cross-module read contract for AlstarHUB Global Employee / User Directory (hub_users).
/// </summary>
public interface IHubUserService
{
    Task<IReadOnlyList<HubUserRecord>> GetAllUsersAsync(bool activeOnly = false, CancellationToken cancellationToken = default);
    Task<HubUserRecord?> FindByUserKeyOrEmailAsync(string? keyOrEmail, CancellationToken cancellationToken = default);
}
```

### `HUB.Core/Interfaces/IHUBModule.cs`
```csharp
using HUB.Core.Models;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HUB.Core.Interfaces;

public interface IHUBModule
{
    string ModuleId { get; }
    string DisplayName { get; }
    string IconClass { get; }
    string? RequiredRole { get; }

    IEnumerable<NavigationMenuItem> GetMenuItems();
    IEnumerable<DashboardWidgetDefinition> GetDashboardWidgets();
    void ConfigureServices(IServiceCollection services, IConfiguration configuration);
    void ConfigureRouting(IEndpointRouteBuilder endpoints);
}

public interface IModuleRegistry
{
    IReadOnlyList<IHUBModule> Modules { get; }
    void RegisterModule(IHUBModule module);
    IHUBModule? GetModule(string moduleId);
    bool IsModuleEnabled(string moduleId);
}

public interface IEmailService
{
    Task SendEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default);
}

public interface ITimeclockStatusService
{
    Task<TimeclockUserStatus?> GetUserStatusAsync(string userEmail, CancellationToken cancellationToken = default);
}

public sealed class TimeclockUserStatus
{
    public string UserEmail { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Status { get; set; } = "Clocked Out";
    public DateTime? ClockInTime { get; set; }
    public DateTime? ClockOutTime { get; set; }
    public string? ClockId { get; set; }
    public string? ClockLocation { get; set; }
    public DateTime? LastSyncTime { get; set; }
}
```

### `HUB.Core/Models/HubJobRecord.cs`
```csharp
using System.ComponentModel.DataAnnotations;

namespace HUB.Core.Models;

/// <summary>
/// Global AlstarHUB Active Job directory record shared across all modules (hub_jobs).
/// Enforces strictly 6-digit JobNumber ("251078") decoupled from billing/region/internal suffix codes.
/// </summary>
public class HubJobRecord
{
    public int Id { get; set; }

    [Required]
    [MaxLength(16)]
    public string JobNumber { get; set; } = string.Empty;

    /// <summary>
    /// Comma-separated billing/order suffix letters observed on the Job Board for this 6-digit contract
    /// (e.g. "C", "L", "C, A", "B", "S", "U", "Z").
    /// </summary>
    [MaxLength(32)]
    public string ActiveSuffixes { get; set; } = "C";

    [Required]
    [MaxLength(120)]
    public string ClientName { get; set; } = string.Empty;

    [MaxLength(200)]
    public string ClientLegalName { get; set; } = string.Empty;

    [MaxLength(240)]
    public string ProjectName { get; set; } = string.Empty;

    [MaxLength(120)]
    public string ProjectManager { get; set; } = string.Empty;

    [MaxLength(160)]
    public string ProjectController { get; set; } = string.Empty;

    /// <summary>
    /// Project build province/country: "Alberta", "BC", "Saskatchewan", or "United States".
    /// </summary>
    [MaxLength(80)]
    public string ProvinceOrCountry { get; set; } = "Alberta";

    /// <summary>
    /// Site ordering/billing suffix letter tied to ProvinceOrCountry:
    /// A = Alberta, B = BC, S = Saskatchewan, U = United States.
    /// (Alstar shop/yard orders use C for Shep North/Shep South/Fulton, L for Leduc, Z for Alstar internal.)
    /// </summary>
    [MaxLength(4)]
    public string RegionSuffix { get; set; } = "A";

    [MaxLength(120)]
    public string PrimaryYard { get; set; } = "Shep North";

    [MaxLength(80)]
    public string ProjectLocation { get; set; } = "Shop Calgary";

    [MaxLength(120)]
    public string ProjectWorkType { get; set; } = string.Empty;

    [MaxLength(60)]
    public string JobBoardType { get; set; } = string.Empty;

    [MaxLength(120)]
    public string LsdLocation { get; set; } = string.Empty;

    [MaxLength(120)]
    public string SiteSupervisor { get; set; } = string.Empty;

    [MaxLength(60)]
    public string EstimateNumber { get; set; } = string.Empty;

    [MaxLength(40)]
    public string ContractNumber { get; set; } = string.Empty;

    [MaxLength(80)]
    public string ShopChargeType { get; set; } = string.Empty;

    [MaxLength(80)]
    public string FieldChargeType { get; set; } = string.Empty;

    [MaxLength(160)]
    public string SiteName { get; set; } = string.Empty;

    [MaxLength(40)]
    public string Status { get; set; } = "Active"; // "New", "Active", "Soft Closed", "Hard Closed", "On Hold"

    [MaxLength(160)]
    public string ProjectGroupEmail { get; set; } = string.Empty;

    [MaxLength(120)]
    public string ClientContactName { get; set; } = string.Empty;

    public DateTime? ActiveDate { get; set; }

    [MaxLength(120)]
    public string GsidMmtId { get; set; } = string.Empty;

    [MaxLength(120)]
    public string GsidQcprId { get; set; } = string.Empty;

    [MaxLength(120)]
    public string GsidQcpr2Id { get; set; } = string.Empty;

    [MaxLength(120)]
    public string GsidInvId { get; set; } = string.Empty;

    [MaxLength(500)]
    public string Notes { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public string CustomFieldsJson { get; set; } = string.Empty;
}
```

### `HUB.Core/Models/HubNavigationModels.cs`
```csharp
namespace HUB.Core.Models;

public class NavigationMenuItem
{
    public string Title { get; set; } = string.Empty;
    public string Controller { get; set; } = string.Empty;
    public string Action { get; set; } = "Index";
    public string Icon { get; set; } = "bi-app";
    public string? BadgeText { get; set; }
    public string? BadgeClass { get; set; } = "bg-primary";
    public string? RequiredRole { get; set; }
    public List<SubNavigationMenuItem> SubMenuItems { get; set; } = new List<SubNavigationMenuItem>();
}

public class SubNavigationMenuItem
{
    public string Title { get; set; } = string.Empty;
    public string Controller { get; set; } = string.Empty;
    public string Action { get; set; } = "Index";
    public string Icon { get; set; } = "bi-circle";
    public string? BadgeText { get; set; }
    public string? BadgeClass { get; set; }
    public string? RequiredRole { get; set; }
}

public class DashboardWidgetDefinition
{
    public string WidgetId { get; set; } = string.Empty;
    public string ModuleId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string IconClass { get; set; } = "bi-speedometer2";
    public string? Controller { get; set; }
    public string? Action { get; set; }
    public string? RequiredRole { get; set; }
    public int DefaultOrder { get; set; }
    public bool EnabledByDefault { get; set; } = true;
}
```

### `HUB.Core/Models/HubUserRecord.cs`
```csharp
using System.ComponentModel.DataAnnotations;

namespace HUB.Core.Models;

/// <summary>
/// Global AlstarHUB Employee / User directory & RBAC record shared across all modules (hub_users).
/// Managed in the Global User Log by HR, IT, and DevAdmin.
/// </summary>
public class HubUserRecord
{
    public int Id { get; set; }

    [Required]
    [MaxLength(64)]
    public string UserKey { get; set; } = string.Empty;

    [MaxLength(32)]
    public string EmployeeCode { get; set; } = string.Empty;

    [Required]
    [MaxLength(120)]
    public string DisplayName { get; set; } = string.Empty;

    [Required]
    [MaxLength(180)]
    public string Email { get; set; } = string.Empty;

    [MaxLength(8)]
    public string Initials { get; set; } = string.Empty;

    [MaxLength(120)]
    public string RoleTitle { get; set; } = string.Empty;

    [Required]
    [MaxLength(40)]
    public string RoleCategory { get; set; } = "Unloader"; // DevAdmin, IT, HR, Payroll, Estimating, AccountsPayable, Fabrication, SCM, PM, Drafting, QA, Admin, Unloader, Receiver, Kitter

    [MaxLength(80)]
    public string Department { get; set; } = "Materials & Logistics";

    [MaxLength(64)]
    public string? AssignedYard { get; set; }

    /// <summary>
    /// Comma-separated module IDs granted to this employee (e.g. "materials" or "materials,ithelpdesk,administration,estimating,fabrication").
    /// </summary>
    [MaxLength(240)]
    public string AllowedModulesCsv { get; set; } = "materials";

    public bool CanManageScmOrders { get; set; }
    public bool CanApproveDepartmentExit { get; set; }
    public bool CanApproveQaAudit { get; set; }
    public bool CanApproveMaterialsAdminAudit { get; set; }
    public bool IsActive { get; set; } = true;

    [MaxLength(16)]
    public string AvatarBg { get; set; } = "#0d6efd";

    [MaxLength(500)]
    public string Notes { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public string CustomFieldsJson { get; set; } = string.Empty;
}
```

### `HUB.Core/Services/DynamicModuleDiscovery.cs`
```csharp
using System.Reflection;
using HUB.Core.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HUB.Core.Services;

public class ModuleRegistry : IModuleRegistry
{
    private readonly List<IHUBModule> _modules = new();
    private readonly Dictionary<string, bool> _enabledStates = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<IHUBModule> Modules => _modules;

    public void RegisterModule(IHUBModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (_modules.Any(m => string.Equals(m.ModuleId, module.ModuleId, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        _modules.Add(module);
        _enabledStates.TryAdd(module.ModuleId, true);
    }

    public IHUBModule? GetModule(string moduleId)
        => _modules.FirstOrDefault(m => string.Equals(m.ModuleId, moduleId, StringComparison.OrdinalIgnoreCase));

    public bool IsModuleEnabled(string moduleId)
        => !_enabledStates.TryGetValue(moduleId, out var enabled) || enabled;

    public void SetModuleEnabled(string moduleId, bool isEnabled)
        => _enabledStates[moduleId] = isEnabled;
}

public static class DynamicModuleDiscovery
{
    /// <summary>
    /// Scans loaded assemblies and HUB.Modules.*.dll files in <see cref="AppContext.BaseDirectory"/>,
    /// instantiates all <see cref="IHUBModule"/> implementations, registers MVC Application Parts,
    /// and invokes <see cref="IHUBModule.ConfigureServices"/>.
    /// </summary>
    public static IModuleRegistry DiscoverAndRegisterModules(
        this IMvcBuilder mvcBuilder,
        IServiceCollection services,
        IConfiguration configuration)
    {
        var registry = new ModuleRegistry();
        var candidateAssemblies = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);

        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!asm.IsDynamic && !string.IsNullOrWhiteSpace(asm.FullName))
            {
                var simpleName = asm.GetName().Name ?? asm.FullName;
                if (simpleName.StartsWith("HUB.Modules.", StringComparison.OrdinalIgnoreCase))
                {
                    candidateAssemblies.TryAdd(simpleName, asm);
                }
            }
        }

        var baseDir = AppContext.BaseDirectory;
        if (Directory.Exists(baseDir))
        {
            foreach (var dllPath in Directory.EnumerateFiles(baseDir, "HUB.Modules.*.dll", SearchOption.TopDirectoryOnly))
            {
                var asmName = Path.GetFileNameWithoutExtension(dllPath);
                if (!candidateAssemblies.ContainsKey(asmName))
                {
                    try
                    {
                        var loaded = Assembly.LoadFrom(dllPath);
                        candidateAssemblies.TryAdd(asmName, loaded);
                    }
                    catch
                    {
                        // Skip non-loadable binaries
                    }
                }
            }
        }

        foreach (var assembly in candidateAssemblies.Values)
        {
            mvcBuilder.AddApplicationPart(assembly);

            Type[] exportedTypes;
            try
            {
                exportedTypes = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                exportedTypes = ex.Types.Where(t => t != null).Cast<Type>().ToArray();
            }

            foreach (var type in exportedTypes)
            {
                if (type is { IsClass: true, IsAbstract: false } &&
                    typeof(IHUBModule).IsAssignableFrom(type) &&
                    type.GetConstructor(Type.EmptyTypes) != null)
                {
                    if (Activator.CreateInstance(type) is IHUBModule moduleInstance)
                    {
                        registry.RegisterModule(moduleInstance);
                        moduleInstance.ConfigureServices(services, configuration);
                    }
                }
            }
        }

        services.AddSingleton<IModuleRegistry>(registry);
        return registry;
    }

    public static void MapDiscoveredModules(this IEndpointRouteBuilder endpoints)
    {
        var registry = endpoints.ServiceProvider.GetService<IModuleRegistry>();
        if (registry == null) return;

        foreach (var module in registry.Modules)
        {
            if (registry.IsModuleEnabled(module.ModuleId))
            {
                module.ConfigureRouting(endpoints);
            }
        }
    }
}
```

### `HUB.Core/Services/JobNumberNormalizer.cs`
```csharp
using System.Text.RegularExpressions;

namespace HUB.Core.Services;

/// <summary>
/// Authoritative AlstarHUB domain validator & normalizer for 6-digit Job #s,
/// yard/region/internal billing suffixes (C, L, A, B, S, U, Z), PO numbers, JP Keys, and Load Types.
/// </summary>
public static class JobNumberNormalizer
{
    private static readonly Regex SixDigitExactRegex = new(@"^\d{6}$", RegexOptions.Compiled);
    private static readonly Regex JobAndSuffixRegex = new(@"^(\d{6})([A-Za-z]{1,2})?$", RegexOptions.Compiled);
    private static readonly Regex PoWithJobPrefixRegex = new(@"^(\d{6})([A-Za-z])?[- ]?(.+)$", RegexOptions.Compiled);
    private static readonly Regex PoWithLeadingSuffixRegex = new(@"^([CLABSUZclabsuz])[- ]?(\d{2,}[A-Za-z0-9-]*)$", RegexOptions.Compiled);
    private static readonly Regex DurationTypoRegex = new(@"^\d{1,4}:\d{2}(:\d{2})?$", RegexOptions.Compiled);

    private static readonly HashSet<string> PlaceholderTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "", "-", "--", "---", "N/A", "NA", "TBD", "NONE", "NULL", "?", "UNKNOWN",
        "#REF!", "#N/A", "#VALUE!", "#DIV/0!", "#NAME?", "#NUM!", "#ERROR!", "ERR"
    };

    private static readonly HashSet<string> SiteSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "A", "B", "S", "U"
    };

    private static readonly HashSet<string> ValidOrderSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "C", "L", "A", "B", "S", "U", "Z", "H", "FA"
    };

    public static bool IsPlaceholderText(string? raw)
        => string.IsNullOrWhiteSpace(raw) || PlaceholderTokens.Contains(raw.Trim());

    public static string CleanOptionalText(string? raw)
        => IsPlaceholderText(raw) ? string.Empty : raw!.Trim();

    public static bool IsValidSixDigitJob(string? value)
        => !string.IsNullOrWhiteSpace(value) && SixDigitExactRegex.IsMatch(value.Trim());

    public static bool IsSiteSuffix(string? suffix)
        => !string.IsNullOrWhiteSpace(suffix) && SiteSuffixes.Contains(suffix.Trim());

    public static bool IsValidOrderSuffix(string? suffix)
        => !string.IsNullOrWhiteSpace(suffix) && ValidOrderSuffixes.Contains(suffix.Trim());

    /// <summary>
    /// Parses inputs such as "251078", "251078C", "251078-L", "Job #251078A", "100132Z" into
    /// strictly 6 digits ("251078") plus an optional uppercase suffix ("C", "L", "A", "B", "S", "U", "Z", etc.).
    /// </summary>
    public static bool TryParseJobAndSuffix(string? raw, out string sixDigitJob, out string? suffix)
    {
        sixDigitJob = string.Empty;
        suffix = null;

        if (IsPlaceholderText(raw)) return false;

        var cleaned = raw!.Trim().ToUpperInvariant();
        if (cleaned.StartsWith("JOB", StringComparison.Ordinal))
        {
            cleaned = cleaned[3..].Trim();
        }
        cleaned = cleaned.TrimStart('#', ':', '-', ' ').Replace(" ", "").Replace("-", "");

        var match = JobAndSuffixRegex.Match(cleaned);
        if (!match.Success) return false;

        sixDigitJob = match.Groups[1].Value;
        if (match.Groups[2].Success && !string.IsNullOrWhiteSpace(match.Groups[2].Value))
        {
            var rawSuf = match.Groups[2].Value.ToUpperInvariant();
            if (IsValidOrderSuffix(rawSuf))
            {
                suffix = rawSuf;
            }
        }
        return true;
    }

    public static string NormalizeSixDigitJob(string? raw)
    {
        if (TryParseJobAndSuffix(raw, out var sixDigitJob, out _))
        {
            return sixDigitJob;
        }

        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var trimmed = raw.Trim().ToUpperInvariant().Replace(" ", "");
        if (string.Equals(trimmed, "UNKN", StringComparison.OrdinalIgnoreCase))
        {
            return "UNKN";
        }

        int end = trimmed.Length;
        while (end > 0 && char.IsLetter(trimmed[end - 1]))
        {
            end--;
        }

        var stripped = end > 0 ? trimmed[..end] : trimmed;
        return string.IsNullOrWhiteSpace(stripped) ? trimmed : stripped;
    }

    /// <summary>
    /// Resolves canonical yard billing suffix:
    /// Shep North / Shep South / Fulton -> C, Leduc -> L.
    /// </summary>
    public static string ResolveYardOrderSuffix(string? yardOrCode)
    {
        if (string.IsNullOrWhiteSpace(yardOrCode)) return "C";
        var norm = yardOrCode.Trim().ToUpperInvariant();
        if (norm is "L" or "LD" || norm.Contains("LEDUC"))
        {
            return "L";
        }
        return "C";
    }

    public static string ResolveOrderSuffix(
        string? explicitSuffix,
        string? destinationYardOrCode,
        string? siteRegionSuffix = "A")
    {
        var dest = (destinationYardOrCode ?? string.Empty).Trim().ToUpperInvariant();
        if (dest is "S" or "SITE" or "DIRECT TO SITE" or "FIELD" || dest.Contains("SITE"))
        {
            if (IsSiteSuffix(explicitSuffix)) return explicitSuffix!.Trim().ToUpperInvariant();
            return IsSiteSuffix(siteRegionSuffix) ? siteRegionSuffix!.Trim().ToUpperInvariant() : "A";
        }

        if (dest is "L" or "LD" || dest.Contains("LEDUC"))
        {
            return "L";
        }

        if (dest is "SN" or "SS" or "F" ||
            dest.Contains("SHEP") ||
            dest.Contains("FULTON"))
        {
            return "C";
        }

        if (IsValidOrderSuffix(explicitSuffix))
        {
            return explicitSuffix!.Trim().ToUpperInvariant();
        }

        return "C";
    }

    public static (string ProvinceOrCountry, string RegionSuffix) NormalizeRegion(string? provinceOrCountryOrCode)
    {
        if (string.IsNullOrWhiteSpace(provinceOrCountryOrCode))
        {
            return ("Alberta", "A");
        }

        var norm = provinceOrCountryOrCode.Trim().ToUpperInvariant();
        return norm switch
        {
            "A" or "AB" or "ALBERTA" or "FIELD AB" => ("Alberta", "A"),
            "B" or "BC" or "BRITISH COLUMBIA" or "FIELD BC" => ("BC", "B"),
            "S" or "SK" or "SASKATCHEWAN" or "FIELD SK" => ("Saskatchewan", "S"),
            "U" or "US" or "USA" or "UNITED STATES" or "AMERICA" => ("United States", "U"),
            _ when norm.Contains("COLUMBIA") || norm == "B.C." || norm.Contains("FIELD BC") => ("BC", "B"),
            _ when norm.Contains("SASK") || norm.Contains("FIELD SK") => ("Saskatchewan", "S"),
            _ when norm.Contains("UNITED STATES") || norm.Contains("U.S") || norm.Contains("US MATERIALS") => ("United States", "U"),
            _ => ("Alberta", "A")
        };
    }

    public static (string ProvinceOrCountry, string RegionSuffix) InferRegionFromJobBoardLocation(string? projectLocation, string? suffix)
    {
        var loc = (projectLocation ?? string.Empty).Trim().ToUpperInvariant();
        var suf = (suffix ?? string.Empty).Trim().ToUpperInvariant();

        if (loc.Contains("FIELD BC") || suf == "B") return ("BC", "B");
        if (loc.Contains("FIELD SK") || suf == "S") return ("Saskatchewan", "S");
        if (suf == "U" || loc.Contains("UNITED STATES") || loc.Contains(" US")) return ("United States", "U");
        return ("Alberta", "A");
    }

    /// <summary>
    /// Strips leading Job # or suffix letters (e.g. "251078C0435" -> "0435", "C0015" -> "0015")
    /// while preserving XFER/BOL tokens intact.
    /// </summary>
    public static string NormalizePoNumber(string? rawPo, string? sixDigitJob, out string? extractedSuffix)
    {
        extractedSuffix = null;
        if (IsPlaceholderText(rawPo)) return string.Empty;

        var clean = rawPo!.Trim();
        if (clean.StartsWith("XFER", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("BOL-", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("IY-", StringComparison.OrdinalIgnoreCase))
        {
            return clean;
        }

        if (clean.StartsWith("PO#", StringComparison.OrdinalIgnoreCase))
        {
            var after = clean[3..].Trim();
            if (after.Length > 0 && char.IsDigit(after[0])) clean = after;
        }
        else if (clean.StartsWith("PO ", StringComparison.OrdinalIgnoreCase) ||
                 clean.StartsWith("PO-", StringComparison.OrdinalIgnoreCase))
        {
            var after = clean[3..].Trim();
            if (after.Length > 0 && char.IsDigit(after[0])) clean = after;
        }

        var jobMatch = PoWithJobPrefixRegex.Match(clean);
        if (jobMatch.Success &&
            (string.IsNullOrWhiteSpace(sixDigitJob) ||
             string.Equals(jobMatch.Groups[1].Value, sixDigitJob.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            if (jobMatch.Groups[2].Success)
            {
                var suf = jobMatch.Groups[2].Value.ToUpperInvariant();
                if (IsValidOrderSuffix(suf)) extractedSuffix = suf;
            }
            var tail = jobMatch.Groups[3].Value.Trim();
            return IsPlaceholderText(tail) ? string.Empty : tail;
        }

        var prefixMatch = PoWithLeadingSuffixRegex.Match(clean);
        if (prefixMatch.Success)
        {
            extractedSuffix = prefixMatch.Groups[1].Value.ToUpperInvariant();
            return prefixMatch.Groups[2].Value.Trim();
        }

        return IsPlaceholderText(clean) ? string.Empty : clean;
    }

    public static string BuildJpKey(string? jobNumber, string? orderSuffix, string? poNumber)
    {
        if (IsPlaceholderText(poNumber)) return string.Empty;
        var cleanPo = poNumber!.Trim();

        bool parsedJob = TryParseJobAndSuffix(jobNumber, out var job6, out var embeddedSuffix);
        if (!parsedJob)
        {
            job6 = NormalizeSixDigitJob(jobNumber);
        }

        if (string.IsNullOrWhiteSpace(job6) || string.Equals(job6, "UNKN", StringComparison.OrdinalIgnoreCase))
        {
            return cleanPo;
        }

        if (cleanPo.StartsWith(job6, StringComparison.OrdinalIgnoreCase))
        {
            return cleanPo;
        }

        var effectiveSuffix = IsValidOrderSuffix(orderSuffix)
            ? orderSuffix!.Trim().ToUpperInvariant()
            : (IsValidOrderSuffix(embeddedSuffix) ? embeddedSuffix! : "C");

        if (cleanPo.StartsWith("XFER", StringComparison.OrdinalIgnoreCase))
        {
            return $"{job6}{effectiveSuffix}-{cleanPo}";
        }

        if (cleanPo.StartsWith("-", StringComparison.Ordinal))
        {
            return $"{job6}{effectiveSuffix}{cleanPo}";
        }

        return $"{job6}{effectiveSuffix}{cleanPo}";
    }

    public static string StandardizeLoadType(string? rawLoadType, string? fallbackPoHeaderOrNotes = null)
    {
        var candidate = CleanOptionalText(rawLoadType);
        if (DurationTypoRegex.IsMatch(candidate))
        {
            candidate = string.Empty;
        }

        static string? MapKeywords(string text)
        {
            var norm = text.ToLowerInvariant();
            if (norm.Contains("structural")) return "Structural Steel";
            if (norm.Contains("valve") || norm.Contains("psv")) return "Valves";
            if (norm.Contains("sng") || norm.Contains("stud") || norm.Contains("nut") || norm.Contains("gasket") || norm.Contains("bolt")) return "SNG";
            if (norm.Contains("p&f") || norm.Contains("flange") || norm.Contains("fitting") || norm.Contains("elbow") || norm.Contains("tee") || norm.Contains("reducer"))
            {
                return norm.Contains("flange cover") ? "Other" : "Flanges & Fittings";
            }
            if (norm.Contains("instrument") || norm.Contains("electrical") || norm.Contains("transmitter") || norm.Contains("gauge")) return "Instrumentation";
            if (norm.Contains("support") || norm.Contains("shoe") || norm.Contains("hanger")) return "Supports";
            if (norm.Contains("assembly") || norm.Contains("spool") || norm.Contains("skid")) return "Assembly";
            if (norm.Contains("pipe") || norm.Contains("tubing")) return "Pipe";
            if (norm.Contains("paint") || norm.Contains("misc") || norm.Contains("other")) return "Other";
            return null;
        }

        var hint = CleanOptionalText(fallbackPoHeaderOrNotes);
        if (string.IsNullOrWhiteSpace(candidate))
        {
            if (string.IsNullOrWhiteSpace(hint) || DurationTypoRegex.IsMatch(hint))
            {
                return string.Empty;
            }
            return MapKeywords(hint) ?? string.Empty;
        }

        var direct = MapKeywords(candidate);
        if (direct != null) return direct;

        var cNorm = candidate.Trim().ToLowerInvariant();
        if (cNorm is "client" or "csm" or "top up" or "client, top up")
        {
            if (!string.IsNullOrWhiteSpace(hint))
            {
                var fromHint = MapKeywords(hint);
                if (fromHint != null) return fromHint;
            }
            return cNorm.StartsWith("client", StringComparison.Ordinal) || cNorm == "csm" ? "Other" : string.Empty;
        }

        return candidate;
    }

    public static bool IsStructuralLoadOrCategory(string? loadType, string? category = null, string? shipmentNature = null)
    {
        return (loadType?.Contains("Structural", StringComparison.OrdinalIgnoreCase) ?? false) ||
               (category?.Contains("Structural", StringComparison.OrdinalIgnoreCase) ?? false) ||
               (shipmentNature?.Contains("Structural", StringComparison.OrdinalIgnoreCase) ?? false);
    }
}
```

## 2. Entity Framework Core Context (`AppDbContext.cs`)
```csharp
using HUB.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Models;

namespace MaterialsAlstar.Data;

public class AppDbContext : DbContext
{
    private bool _inSaveHook;

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public Func<AppDbContext, Task>? OnSavedAsync { get; set; }
    public Action<AppDbContext>? OnSaved { get; set; }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        int written = base.SaveChanges(acceptAllChangesOnSuccess);
        if (!_inSaveHook && OnSaved != null)
        {
            _inSaveHook = true;
            try
            {
                OnSaved(this);
            }
            finally
            {
                _inSaveHook = false;
            }
        }
        return written;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        int written = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (!_inSaveHook)
        {
            if (OnSavedAsync != null)
            {
                _inSaveHook = true;
                try
                {
                    await OnSavedAsync(this);
                }
                finally
                {
                    _inSaveHook = false;
                }
            }
            else if (OnSaved != null)
            {
                _inSaveHook = true;
                try
                {
                    OnSaved(this);
                }
                finally
                {
                    _inSaveHook = false;
                }
            }
        }
        return written;
    }

    public DbSet<MaterialItem> Materials => Set<MaterialItem>();
    public DbSet<ExpectedOrder> ExpectedOrders => Set<ExpectedOrder>();
    public DbSet<ReceivingLogEntry> ReceivingLogs => Set<ReceivingLogEntry>();
    public DbSet<InspectionLineItem> InspectionLines => Set<InspectionLineItem>();
    public DbSet<InspectionError> InspectionErrors => Set<InspectionError>();
    public DbSet<BillOfLading> BillsOfLading => Set<BillOfLading>();
    public DbSet<BolLineItem> BolLineItems => Set<BolLineItem>();
    public DbSet<KittingLogEntry> KittingLogs => Set<KittingLogEntry>();
    public DbSet<KittingLineItem> KittingLines => Set<KittingLineItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // SQL Database Precision & Indexing Configuration
        modelBuilder.Entity<MaterialItem>(entity =>
        {
            entity.ToTable("items");
            entity.Property(e => e.QuantityShipped).HasPrecision(18, 4);
            entity.Property(e => e.QuantityReceived).HasPrecision(18, 4);
            entity.HasIndex(e => new { e.YardName, e.BomId });
            entity.HasIndex(e => e.InventoryId);
            entity.HasIndex(e => e.OrderId);
            entity.HasIndex(e => e.TransactionType);
            entity.HasIndex(e => e.LinkedBolId);
            entity.HasIndex(e => e.LinkedErrorId);
            entity.HasIndex(e => e.SourceBolLineItemId);
            entity.HasIndex(e => e.ExpectedOrderId);
            entity.HasIndex(e => e.ReceivingLogEntryId);
            entity.HasIndex(e => e.SourceMaterialItemId);
        });

        modelBuilder.Entity<ExpectedOrder>(entity =>
        {
            entity.ToTable("expected_orders");
            entity.HasIndex(e => e.OrderId);
            entity.HasIndex(e => new { e.DestinationYard, e.YardStatus });
            entity.HasIndex(e => e.SourceBolId);
            entity.HasIndex(e => new { e.JobNumber, e.PoNumber });
        });

        modelBuilder.Entity<ReceivingLogEntry>(entity =>
        {
            entity.ToTable("receiving_logs");
            entity.HasIndex(e => e.InspectionId);
            entity.HasIndex(e => e.OrderId);
            entity.HasIndex(e => new { e.YardName, e.Status });
            entity.HasIndex(e => e.SourceBolId);
            entity.HasIndex(e => e.ExpectedOrderId);
            entity.HasIndex(e => e.JpKey);
        });

        modelBuilder.Entity<InspectionLineItem>(entity =>
        {
            entity.ToTable("inspection_lines");
            entity.Property(e => e.QuantityOrdered).HasPrecision(18, 4);
            entity.Property(e => e.QuantityPreviouslyReceived).HasPrecision(18, 4);
            entity.Property(e => e.QuantityDue).HasPrecision(18, 4);
            entity.Property(e => e.QuantityReceivedThisShipment).HasPrecision(18, 4);
            entity.HasIndex(e => e.ReceivingLogEntryId);
            entity.HasIndex(e => e.SourceBolLineItemId);
        });

        modelBuilder.Entity<InspectionError>(entity =>
        {
            entity.ToTable("inspection_errors");
            entity.Property(e => e.QuantityOrdered).HasPrecision(18, 4);
            entity.Property(e => e.QuantityDue).HasPrecision(18, 4);
            entity.Property(e => e.QuantityReceived).HasPrecision(18, 4);
            entity.HasIndex(e => e.ErrorId);
            entity.HasIndex(e => new { e.YardName, e.OriginYard, e.IsResolved });
            entity.HasIndex(e => e.ReceivingLogEntryId);
            entity.HasIndex(e => e.SourceBolId);
            entity.HasIndex(e => e.ExpectedOrderId);
        });

        modelBuilder.Entity<BillOfLading>(entity =>
        {
            entity.ToTable("bills_of_lading");
            entity.HasIndex(e => e.BolNumber).IsUnique();
            entity.HasIndex(e => new { e.OriginYard, e.Status });
            entity.HasIndex(e => e.DestinationYard);
            entity.HasMany(e => e.LineItems)
                  .WithOne()
                  .HasForeignKey(li => li.BillOfLadingId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BolLineItem>(entity =>
        {
            entity.ToTable("bol_line_items");
            entity.Property(e => e.Quantity).HasPrecision(18, 4);
            entity.Property(e => e.QuantityPicked).HasPrecision(18, 4);
            entity.Property(e => e.PreviousOrderedQuantity).HasPrecision(18, 4);
            entity.HasIndex(e => e.BillOfLadingId);
        });

        modelBuilder.Entity<KittingLogEntry>(entity =>
        {
            entity.ToTable("kitting_logs");
            entity.HasIndex(e => e.BolNumber);
            entity.HasIndex(e => e.BillOfLadingId);
            entity.HasIndex(e => new { e.OriginYard, e.Status });
            entity.HasIndex(e => e.JobNumber);
            entity.HasMany(e => e.LineItems)
                  .WithOne()
                  .HasForeignKey(li => li.KittingLogEntryId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<KittingLineItem>(entity =>
        {
            entity.ToTable("kitting_lines");
            entity.Property(e => e.QuantityOrdered).HasPrecision(18, 4);
            entity.Property(e => e.QuantityPicked).HasPrecision(18, 4);
            entity.Property(e => e.PreviousOrderedQuantity).HasPrecision(18, 4);
            entity.HasIndex(e => e.KittingLogEntryId);
            entity.HasIndex(e => e.BolLineItemId);
        });

        // Enforce AlstarHUB <modulename>_<tablename> snake_case MySQL naming convention globally
        modelBuilder.ApplyModuleTableNamingConvention("materials");
    }
}
```

## 3. Materials Domain Models (`HUB.Modules.Materials/Models/*.cs`)

### `HUB.Modules.Materials/Models/BillOfLading.cs`
```csharp
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MaterialsAlstar.Models;

public class BillOfLading
{
    public int Id { get; set; }

    [Required]
    [Display(Name = "BOL Number")]
    public string BolNumber { get; set; } = string.Empty;

    [Required]
    [Display(Name = "Job #")]
    public string JobNumber { get; set; } = string.Empty;

    [Required]
    [Display(Name = "Ship From")]
    public string ShipFrom { get; set; } = "Alstar Group - Calgary Fab Shop\n8700 Venture Ave\nCalgary, AB T3S 0A2";

    [Required]
    [Display(Name = "Ship To")]
    public string ShipTo { get; set; } = "Cenovus";

    [Display(Name = "Batch ID")]
    public int BatchId { get; set; }

    /// <summary>
    /// Stores a list of integers and ranges of integers (e.g. "1, 3, 5-8, 12").
    /// </summary>
    [Required]
    [Display(Name = "Priorities")]
    public string Priorities { get; set; } = string.Empty;

    /// <summary>
    /// "Shiploose" or "Assembly"
    /// </summary>
    [Required]
    [Display(Name = "Type")]
    public string Type { get; set; } = "Shiploose";

    [Required]
    [Display(Name = "Kitter")]
    public string Kitter { get; set; } = string.Empty;

    [Display(Name = "Pallet Count")]
    public int PalletCount { get; set; }

    [Display(Name = "Crate Count")]
    public int CrateCount { get; set; }

    [Display(Name = "Date Created")]
    public DateTime DateCreated { get; set; } = DateTime.Now;

    [Display(Name = "Notes")]
    public string? Notes { get; set; }

    public string Status { get; set; } = "Ready for Driver"; // "Draft", "Ready for Driver", "Signed & Dispatched"
    public string? CarrierName { get; set; }
    public string? DriverName { get; set; }
    public string? TruckNumber { get; set; }
    public string? DriverSignatureDataUrl { get; set; }
    public DateTime? DriverSignedAt { get; set; }
    public string? ShipperSignedBy { get; set; }
    public string? ReceiverName { get; set; }
    public bool InventoryDeducted { get; set; } = false;
    public List<BolLineItem> LineItems { get; set; } = new();

    // Multi-yard origin/destination & staging tracking
    public string OrderSuffix { get; set; } = "C";
    public string OriginYard { get; set; } = "Shep North";
    public string? DestinationYard { get; set; } // Null for external client/site, or "Shep North"|"Shep South"|"Fulton"|"Leduc"
    public bool IsInterYardTransfer => !string.IsNullOrWhiteSpace(DestinationYard);
    public bool InventoryStaged { get; set; } = false;
    public string? ControlNumber { get; set; }

    // Additive Pick List, Kitting Log, Live Edit Revisioning & Custody Paper Trail
    public int? KittingLogEntryId { get; set; } = null;
    public string PickListStatus { get; set; } = "Ready for Driver";
    public string DestinationDepartment { get; set; } = "Driver / External Client";
    public int AssemblyCartCount { get; set; } = 0;
    public int BoxCount { get; set; } = 0;
    public int RevisionVersion { get; set; } = 1;
    public DateTime? LastAdminEditedAt { get; set; } = null;
    public string? LastAdminEditedBy { get; set; } = null;
    public string? AdminApprovedBy { get; set; } = null;
    public DateTime? AdminApprovedAt { get; set; } = null;
    public string? CustodyTransferredTo { get; set; } = null;
    public string? CustodyPaperTrailJson { get; set; } = null;
    public string CustomFieldsJson { get; set; } = string.Empty;

    public static string GenerateNextBolNumber(
        IEnumerable<string> existingBolNumbers,
        string? jobNumber,
        string? originYard,
        string? destinationDepartment = null,
        string? destinationYard = null)
    {
        return MaterialsAlstar.Services.UniqueIdService.GenerateBolId(
            existingBolNumbers,
            jobNumber,
            originYard,
            destinationDepartment,
            destinationYard);
    }

    public static string GenerateNextBolNumber(IEnumerable<string> existingBolNumbers, DateTime now)
    {
        return MaterialsAlstar.Services.UniqueIdService.GenerateBolId(
            existingBolNumbers,
            "UNKN",
            "Shep North",
            "Driver / External Client",
            null);
    }

    private static string GetPersistenceFilePath()
    {
        var baseDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MaterialsAlstar");
        Directory.CreateDirectory(baseDir);
        return Path.Combine(baseDir, "bills_of_lading.json");
    }

    public static List<BillOfLading>? LoadPersistedBols()
    {
        try
        {
            var path = GetPersistenceFilePath();
            if (!File.Exists(path)) return null;
            var json = File.ReadAllText(path);
            var items = JsonSerializer.Deserialize<List<BillOfLading>>(json);
            return (items != null && items.Count > 0) ? items : null;
        }
        catch
        {
            return null;
        }
    }

    public static void SavePersistedBols(IEnumerable<BillOfLading> bols)
    {
        try
        {
            var path = GetPersistenceFilePath();
            var json = JsonSerializer.Serialize(bols.ToList(), new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }
        catch
        {
        }
    }
}
```

### `HUB.Modules.Materials/Models/BolLineItem.cs`
```csharp
namespace MaterialsAlstar.Models;

public class BolLineItem
{
    public int Id { get; set; }
    public int BillOfLadingId { get; set; }
    public string BolNumber { get; set; } = string.Empty;
    public string BomId { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public string Unit { get; set; } = "EA";
    public string HeatNumber { get; set; } = string.Empty;
    public string SerialOrTagNumber { get; set; } = string.Empty;
    public string SourceLocation { get; set; } = string.Empty;
    public string KittedLocation { get; set; } = string.Empty; // e.g., "Assembly Cart 1", "Pallet 1", "Crate 1", "Box 1"
    public string SpoolBreakdown { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public int? SourceMaterialItemId { get; set; }

    // Additive Pick List & Live Kitting Sync Contracts
    public bool IsCustomLine { get; set; } = false;
    public decimal QuantityPicked { get; set; } = 0m;
    public string KitContainerType { get; set; } = string.Empty; // "Assembly Cart", "Pallet", "Crate", "Box"
    public string StageLocation { get; set; } = string.Empty;
    public decimal? PreviousOrderedQuantity { get; set; } = null;
    public bool WasModifiedByAdmin { get; set; } = false;
    public bool WasRemovedByAdmin { get; set; } = false;
    public bool WasAddedByAdmin { get; set; } = false;
    public bool HasPickedConflict { get; set; } = false;
    public string? AdminEditNote { get; set; } = null;
    public string InventoryId { get; set; } = string.Empty;
    public string OrderId { get; set; } = string.Empty;
    public string CustomFieldsJson { get; set; } = string.Empty;
}
```

### `HUB.Modules.Materials/Models/ExpectedOrder.cs`
```csharp
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using HUB.Core.Services;

namespace MaterialsAlstar.Models;

public sealed class OrderRequestedLineDto
{
    public string LineNumber { get; set; } = string.Empty;
    public string BomId { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public decimal QuantityOrdered { get; set; }
    public string Unit { get; set; } = "EA";
    public string Notes { get; set; } = string.Empty;
}

public class ExpectedOrder
{
    public int Id { get; set; }
    public string OrderId { get; set; } = string.Empty; // Canonical ID e.g. ORD-251078-AS-SN-0001
    public string PurchaserType { get; set; } = "AS"; // "AS" (Alstar Supplied) or "CS" (Client Supplied)
    public string OrderingYard { get; set; } = "SN"; // SN, SS, L, F, S
    public string OrderStage { get; set; } = "Ordered"; // "Requested", "Quoting", "Ordered", "Direct to Site", "Cancelled"
    public string OrderLineItemsJson { get; set; } = string.Empty; // JSON array of OrderRequestedLineDto
    public string RequestedBy { get; set; } = string.Empty; // PC/PM, Drafting requester
    public string QuoteNumber { get; set; } = string.Empty; // SCM Quote reference
    public DateTime? NextExpectedReceivingDate { get; set; }
    public DateTime? ExpectedFulfillmentDate { get; set; }
    public string JobNumber { get; set; } = string.Empty;
    public string PoNumber { get; set; } = string.Empty;
    public string VendorName { get; set; } = string.Empty;
    public string PackingSlipNumber { get; set; } = string.Empty;
    public string LoadType { get; set; } = string.Empty;
    public DateTime? OrderDate { get; set; }
    public DateTime? ExpectedDate { get; set; }
    public bool HasLandedInYard { get; set; }
    public DateTime? ActualArrivalDate { get; set; }
    public string YardStatus { get; set; } = "In Transit"; // "In Transit", "Landed in Yard", "Past Due"
    public string ReceivingStatus { get; set; } = "Not Received"; // "Not Received", "Partially Received", "OS&D / Backorder", "Received"
    public string ClientName { get; set; } = string.Empty;
    public string ProjectManager { get; set; } = string.Empty;
    public string ShipmentNature { get; set; } = string.Empty;
    public bool IsLongLead { get; set; }
    public string Notes { get; set; } = string.Empty;
    public string Unloader { get; set; } = string.Empty;
    public string Receiver { get; set; } = string.Empty;
    public string RecId { get; set; } = string.Empty;
    public string DriveLink { get; set; } = string.Empty;
    public bool IsStructural { get; set; }
    public string OrderSuffix { get; set; } = "C"; // Yard billing/region suffix: C (SN/SS/F), L (Leduc), A/B/S/U (Site)
    public string JpKey => JobNumberNormalizer.BuildJpKey(JobNumber, OrderSuffix, PoNumber);
    public string? BolNumber { get; set; }
    public string? StagingLocation { get; set; }
    public int? PalletCount { get; set; }
    public int? CrateCount { get; set; }
    public int? BoxCount { get; set; }
    public string? PhotoPath { get; set; }

    // Multi-yard & inter-yard transfer fields
    public string DestinationYard { get; set; } = "Shep North";
    public string? OriginYard { get; set; }
    public int? SourceBolId { get; set; }
    public bool IsInterYardTransfer => !string.IsNullOrWhiteSpace(OriginYard) || SourceBolId.HasValue;
    public string CustomFieldsJson { get; set; } = string.Empty;

    [NotMapped]
    public DateTime? EffectiveExpectedDate => NextExpectedReceivingDate ?? ExpectedFulfillmentDate ?? ExpectedDate;

    [NotMapped]
    public string DisplayTrackingId => IsInterYardTransfer && !string.IsNullOrWhiteSpace(BolNumber)
        ? BolNumber!
        : (!string.IsNullOrWhiteSpace(OrderId) ? OrderId : JpKey);

    public static List<OrderRequestedLineDto> ParseLineItems(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new List<OrderRequestedLineDto>();
        try
        {
            return JsonSerializer.Deserialize<List<OrderRequestedLineDto>>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? new List<OrderRequestedLineDto>();
        }
        catch
        {
            return new List<OrderRequestedLineDto>();
        }
    }

    public static string SerializeLineItems(IEnumerable<OrderRequestedLineDto>? lines)
    {
        var list = (lines ?? Array.Empty<OrderRequestedLineDto>())
            .Where(l => !string.IsNullOrWhiteSpace(l.Description) || !string.IsNullOrWhiteSpace(l.BomId))
            .ToList();
        return list.Count == 0 ? string.Empty : JsonSerializer.Serialize(list);
    }
}
```

### `HUB.Modules.Materials/Models/InspectionError.cs`
```csharp
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaterialsAlstar.Models;

public class InspectionError
{
    public int Id { get; set; }
    public int ReceivingLogEntryId { get; set; }
    public string ErrorId { get; set; } = string.Empty; // Canonical ID e.g. ERR-251078-AS-SN-0001
    public string InspectionId { get; set; } = string.Empty;
    public string OrderId { get; set; } = string.Empty;
    public string PurchaserType { get; set; } = "AS"; // AS, CS, IY

    // Core Shipment Information
    public string JpKey { get; set; } = string.Empty;
    public string? JobNumber { get; set; }
    public string PoNumber { get; set; } = string.Empty;
    public string VendorName { get; set; } = string.Empty;
    public string PackingSlipNumber { get; set; } = string.Empty;
    public string? InspectorName { get; set; }
    public DateTime ArrivalDate { get; set; } = DateTime.Now;
    public DateTime? DateInspected { get; set; }

    // QC Check Status: If QC has checked the shipment
    public bool IsQcChecked { get; set; } = false;
    public DateTime? QcCheckedAt { get; set; }
    public string? QcNotes { get; set; }

    // SCM Submission Status: If/when the shipment has been submitted to SCM
    public bool IsSubmittedToScm { get; set; } = false;
    public DateTime? ScmSubmittedAt { get; set; }
    public string? ScmNotes { get; set; }

    // Error & Discrepancy Details
    public string ErrorType { get; set; } = "Discrepancy"; // e.g. "Quantity Shortage", "Quantity Overage", "Damaged Goods", "Description Mismatch", "Missing MTR / Paperwork", "Spec / Quality Issue"
    public string ErrorDescription { get; set; } = string.Empty;
    public string Severity { get; set; } = "Medium"; // "High", "Medium", "Low"
    [JsonConverter(typeof(FlexibleNullableIntJsonConverter))]
    public int? AffectedLineNumber { get; set; }
    public string? BomId { get; set; }
    public decimal? QuantityOrdered { get; set; }
    public decimal? QuantityDue { get; set; }
    public decimal? QuantityReceived { get; set; }

    // Resolution Details
    public string Status { get; set; } = "Open"; // "Open", "In Review", "Resolved"
    public bool IsResolved { get; set; } = false;
    public DateTime? ResolvedAt { get; set; }
    public string? ResolvedBy { get; set; }
    public string? ResolutionAction { get; set; } // e.g. "Vendor Credit Requested", "Replacement PO Issued", "Accepted on Deviation Waiver", "Quarantined", "SCM Adjusted"
    public string? ResolutionNotes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    // Multi-stage horizontal routing & Quarantine tracking
    public string BallInCourt { get; set; } = "Materials / QA Admin"; // "Recognized", "Materials / QA Admin", "Project Manager", "Vendor", "Client", "Resolved"
    public string? ItemDescription { get; set; }
    public string? HeatNumber { get; set; }
    public string? RoutingHistoryJson { get; set; }
    public bool IsQuarantinedInInventory { get; set; } = false;
    public int? QuarantineMaterialItemId { get; set; }

    // Multi-yard & inter-yard transfer error visibility
    public string OrderSuffix { get; set; } = "C";
    public string YardName { get; set; } = "Shep North";
    public string? OriginYard { get; set; }
    public int? SourceBolId { get; set; }
    public int? ExpectedOrderId { get; set; }
    public string CustomFieldsJson { get; set; } = string.Empty;

    /// <summary>
    /// Parses a PO line number string (e.g. "1", "1.00", "2.00") into a positive integer line number,
    /// returning null when blank, non-numeric, or non-positive (representing a whole-shipment discrepancy).
    /// </summary>
    public static int? ParseLineNumber(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intVal))
        {
            return intVal > 0 ? intVal : null;
        }

        if (decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out var decVal))
        {
            var truncated = (int)Math.Truncate(decVal);
            return truncated > 0 ? truncated : null;
        }

        return null;
    }
}

/// <summary>
/// Deserializes nullable integer line numbers from JSON numbers, null, or legacy string values (e.g. "1.00")
/// while always serializing standard JSON integers or null.
/// </summary>
public sealed class FlexibleNullableIntJsonConverter : JsonConverter<int?>
{
    public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => null,
            JsonTokenType.Number => reader.TryGetInt32(out var intVal)
                ? intVal
                : (reader.TryGetDecimal(out var decVal) ? (int)Math.Truncate(decVal) : null),
            JsonTokenType.String => InspectionError.ParseLineNumber(reader.GetString()),
            _ => throw new JsonException($"Unexpected token {reader.TokenType} when parsing nullable integer.")
        };
    }

    public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
    {
        if (value.HasValue)
        {
            writer.WriteNumberValue(value.Value);
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}
```

### `HUB.Modules.Materials/Models/InspectionLineItem.cs`
```csharp
namespace MaterialsAlstar.Models;

public class InspectionLineItem
{
    public int Id { get; set; }
    public int ReceivingLogEntryId { get; set; }
    public string InspectionId { get; set; } = string.Empty;
    public string OrderId { get; set; } = string.Empty;
    public string JpKey { get; set; } = string.Empty;
    public string PoNumber { get; set; } = string.Empty;
    public string PoLineNumber { get; set; } = string.Empty;
    public string ItemDescription { get; set; } = string.Empty;
    public string BomId { get; set; } = string.Empty;
    public decimal QuantityOrdered { get; set; }
    public decimal QuantityPreviouslyReceived { get; set; }
    public decimal QuantityDue { get; set; }
    public string UnitOfMeasure { get; set; } = "EA";

    // True if fully received previously (Qty Ordered <= Qty Previously Received)
    public bool IsFullyReceived => QuantityPreviouslyReceived >= QuantityOrdered && QuantityOrdered > 0;

    // Inspection fields
    public bool IsDescriptionMatched { get; set; }
    public decimal QuantityReceivedThisShipment { get; set; }
    public string HeatNumber { get; set; } = string.Empty;
    public string SerialNumber { get; set; } = string.Empty;
    public string StorageLocation { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public bool HasError { get; set; }
    public int? SourceBolLineItemId { get; set; }

    // Pressure classification fields
    public string Category { get; set; } = string.Empty;
    public bool IsPressurized { get; set; }
    public bool IsPressureOverridden { get; set; }
    public string CustomFieldsJson { get; set; } = string.Empty;
}
```

### `HUB.Modules.Materials/Models/KittingLineItem.cs`
```csharp
namespace MaterialsAlstar.Models;

/// <summary>
/// Individual pick line on a KittingLogEntry, tracking requested qty, live kitted qty,
/// kit container location (Assembly Cart / Pallet / Crate / Box), canonical staging location,
/// custom lines, and live Admin edit conflict highlighting.
/// </summary>
public class KittingLineItem
{
    public int Id { get; set; }
    public int KittingLogEntryId { get; set; }
    public int BolLineItemId { get; set; }
    public int? SourceMaterialItemId { get; set; }

    public string BomId { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;

    public decimal QuantityOrdered { get; set; }
    public decimal QuantityPicked { get; set; } = 0m;
    public string Unit { get; set; } = "EA";

    public string SourceBinLocation { get; set; } = string.Empty;
    public string AvailableHeatNumbers { get; set; } = string.Empty;
    public string SelectedHeatNumber { get; set; } = string.Empty;

    public string KitContainerType { get; set; } = "Pallet"; // "Assembly Cart", "Pallet", "Crate", "Box"
    public string KitLocation { get; set; } = string.Empty; // e.g., "Assembly Cart 1", "Pallet 2", "Crate 1", "Box 3"
    public string StageLocation { get; set; } = string.Empty; // Canonical 23 locations + conditional detail

    public bool IsCustomLine { get; set; } = false;

    // Live Admin Edit Diff & Conflict Highlighting
    public decimal? PreviousOrderedQuantity { get; set; }
    public bool WasModifiedByAdmin { get; set; } = false;
    public bool WasRemovedByAdmin { get; set; } = false;
    public bool WasAddedByAdmin { get; set; } = false;
    public bool HasPickedConflict { get; set; } = false;
    public string? AdminEditNote { get; set; }

    public string? LastPickedBy { get; set; }
    public DateTime? LastPickedAt { get; set; }
    public string? Notes { get; set; }
    public string InventoryId { get; set; } = string.Empty;
    public string OrderId { get; set; } = string.Empty;
    public string CustomFieldsJson { get; set; } = string.Empty;
}
```

### `HUB.Modules.Materials/Models/KittingLogEntry.cs`
```csharp
using System.ComponentModel.DataAnnotations;

namespace MaterialsAlstar.Models;

/// <summary>
/// Outgoing Kitting Log entry mirroring ReceivingLogEntry in reverse.
/// Keyed by BOL Number (AOxx.BOLxxx) like a Packing Slip # and strictly scoped to a single Job #.
/// </summary>
public class KittingLogEntry
{
    public int Id { get; set; }

    public int BillOfLadingId { get; set; }

    [Required]
    public string BolNumber { get; set; } = string.Empty; // Packing Slip # equivalent (AO26.BOLxxx)

    public string ClientName { get; set; } = "CNRL";

    [Required]
    public string JobNumber { get; set; } = string.Empty; // Single-job invariant

    [Required]
    public string OriginYard { get; set; } = "Shep North";

    public string OrderSuffix { get; set; } = "C";

    public string? DestinationYard { get; set; }

    /// <summary>
    /// Where material goes upon exiting Materials Department custody:
    /// "Driver / External Client", "Driver / Inter-Yard", "Assembly", "Fabrication",
    /// "Hydro", "Structural", "Paint", "QA", "Subcontractor".
    /// </summary>
    public string DestinationDepartment { get; set; } = "Driver / External Client";

    public string ShipTo { get; set; } = string.Empty;

    public string Type { get; set; } = "Shiploose"; // "Shiploose", "Assembly", "Department Issue"

    public string Priorities { get; set; } = string.Empty;

    /// <summary>
    /// Workflow states:
    /// "Open - Pending Kitting" -> "In Progress - Kitting" -> "Staged - Pending Admin Review"
    /// -> "Approved - Ready for Driver" (if Driver) OR "Complete - Custody Transferred" (if Shop Dept)
    /// -> "Dispatched to Driver" (after Driver sign-off on Shipping).
    /// </summary>
    public string Status { get; set; } = "Open - Pending Kitting";

    public string? AssignedKitter { get; set; }
    public string? StartedByKitter { get; set; }
    public DateTime? StartedAt { get; set; }

    public string? SubmittedByKitter { get; set; }
    public DateTime? SubmittedAt { get; set; }

    public string? ApprovedByAdmin { get; set; }
    public DateTime? ApprovedAt { get; set; }

    public string? CustodyTransferredTo { get; set; }
    public string? CustodyPaperTrailJson { get; set; }

    public int AssemblyCartCount { get; set; } = 0;
    public int PalletCount { get; set; } = 0;
    public int CrateCount { get; set; } = 0;
    public int BoxCount { get; set; } = 0;

    public int RevisionVersion { get; set; } = 1;
    public DateTime? LastAdminEditedAt { get; set; }
    public string? LastAdminEditedBy { get; set; }
    public string? AdminChangeSummary { get; set; }

    public string? Notes { get; set; }
    public DateTime DateCreated { get; set; } = DateTime.UtcNow;
    public string CustomFieldsJson { get; set; } = string.Empty;

    public List<KittingLineItem> LineItems { get; set; } = new();
}
```

### `HUB.Modules.Materials/Models/MaterialItem.cs`
```csharp
namespace MaterialsAlstar.Models;

public class MaterialItem
{
    public int Id { get; set; }
    public string InventoryId { get; set; } = string.Empty; // Canonical ID e.g. INV-251078-AS-SN-0001
    public string OrderId { get; set; } = string.Empty;
    public string InspectionId { get; set; } = string.Empty;
    public string PurchaserType { get; set; } = "AS"; // AS, CS, IY
    public string JobNumber { get; set; } = string.Empty;
    public string PoNumber { get; set; } = string.Empty;
    public string ReceiverId { get; set; } = string.Empty;
    public string VendorName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string BomId { get; set; } = string.Empty;
    public decimal QuantityShipped { get; set; }
    public decimal QuantityReceived { get; set; }
    public string Unit { get; set; } = "EA";
    public string HeatNumber { get; set; } = string.Empty;
    public string SerialNumber { get; set; } = string.Empty;
    public string BinLocation { get; set; } = string.Empty;
    public string ReceivedBy { get; set; } = string.Empty;
    public DateTime? ReceivedDate { get; set; }
    public string Status { get; set; } = "Received";

    // Extended Inventory Ledger fields (CNRL - Inventory - 251078.csv & cross-log sync)
    public string TransactionType { get; set; } = "Rec"; // "Rec", "Kitted // Issued", "Transfer Out", "Transfer In", "Surplus", "Quarantine", "Shipped"
    public string FormNumber { get; set; } = string.Empty; // Packing Slip / Form #
    public string Category { get; set; } = string.Empty;
    public string Subcategory { get; set; } = string.Empty;
    public string Dimensions { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public int? LinkedErrorId { get; set; }
    public int? LinkedBolId { get; set; }

    // Multi-yard location, inter-yard transit loop, and kitting exit fields
    public string OrderSuffix { get; set; } = "C";
    public string YardName { get; set; } = "Shep North";
    public string? OriginYard { get; set; }
    public string? DestinationYard { get; set; }
    public string? PreviousBinLocation { get; set; }
    public bool IsOutboundCleared { get; set; } = false;
    public string? KittingType { get; set; } // "Fabrication", "Assembly", "Shiploose"
    public string? ControlNumber { get; set; } // e.g., "10101A"
    public string? Priority { get; set; } // e.g., "101"
    public int? SourceBolLineItemId { get; set; } // Links Staged/Outbound/Transfer In rows to exact BolLineItem for partial-receipt tracking

    // Pressurized classification & QA Audit status
    public bool IsPressurized { get; set; }
    public bool IsPressureOverridden { get; set; }
    public string? PressureOverrideBy { get; set; }
    public string? PressureOverrideReason { get; set; }
    public bool IsQaApproved { get; set; } = true;

    // Cross-log Relational Foreign Keys (1-to-Many parent linkage)
    public int? ExpectedOrderId { get; set; }
    public int? ReceivingLogEntryId { get; set; }
    public int? InspectionLineItemId { get; set; }
    public int? SourceMaterialItemId { get; set; }
    public string CustomFieldsJson { get; set; } = string.Empty;
}
```

### `HUB.Modules.Materials/Models/ReceivingLogEntry.cs`
```csharp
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
```

