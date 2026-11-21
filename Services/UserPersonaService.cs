using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MaterialsAlstar.Services;

public class UserPersona
{
    public string Id { get; init; } = "dev-admin";
    public string DisplayName { get; init; } = "Aaron Victoria";
    public string Initials { get; init; } = "AV";
    public string RoleTitle { get; init; } = "Dev Admin — Global Overview";
    public string AvatarBg { get; init; } = "#ff7a59";
    public string? AssignedYard { get; init; }
    public bool IsDevAdmin => string.IsNullOrWhiteSpace(AssignedYard);
}

public interface IUserPersonaService
{
    UserPersona CurrentPersona { get; }
    IReadOnlyList<UserPersona> AvailablePersonas { get; }
    IReadOnlyList<string> Yards { get; }
    bool IsPersonaSwitcherEnabled { get; }
    bool CanAccessYard(string? yardName);
    bool CanAccessError(string? yardName, string? originYard);

    // Global Client -> Job Cascading Scope
    string? ActiveClient { get; }
    string? ActiveJob { get; }
    IReadOnlyList<string> AvailableClients { get; }
    IReadOnlyList<string> AvailableJobsForActiveClient { get; }
    IReadOnlyList<string> GetJobsForClient(string? clientName);
    bool MatchesClientJobScope(string? clientName, string? jobNumber);
}

public class UserPersonaService : IUserPersonaService
{
    public const string PersonaCookieName = "MaterialsAlstar_Persona";
    public const string ClientCookieName = "MaterialsAlstar_Client";
    public const string JobCookieName = "MaterialsAlstar_Job";

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> ClientJobs =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["CNRL"] = new[] { "251078C", "251082C" },
            ["Cenovus"] = new[] { "261073C" }
        };

    public static readonly IReadOnlyList<string> AllClients = new[] { "CNRL", "Cenovus" };

    public static readonly IReadOnlyList<string> AllYards = new[]
    {
        "Shep North",
        "Shep South",
        "Fulton",
        "Leduc"
    };

    private static readonly IReadOnlyList<UserPersona> Personas = new[]
    {
        new UserPersona
        {
            Id = "dev-admin",
            DisplayName = "Aaron Victoria",
            Initials = "AV",
            RoleTitle = "Dev Admin — Global Overview",
            AvatarBg = "#ff7a59",
            AssignedYard = null
        },
        new UserPersona
        {
            Id = "shep-north",
            DisplayName = "Marcus Vance",
            Initials = "MV",
            RoleTitle = "Yard Lead — Shep North",
            AvatarBg = "#0d6efd",
            AssignedYard = "Shep North"
        },
        new UserPersona
        {
            Id = "shep-south",
            DisplayName = "Elena Rostova",
            Initials = "ER",
            RoleTitle = "Yard Lead — Shep South",
            AvatarBg = "#198754",
            AssignedYard = "Shep South"
        },
        new UserPersona
        {
            Id = "fulton",
            DisplayName = "Devon Brooks",
            Initials = "DB",
            RoleTitle = "Yard Lead — Fulton",
            AvatarBg = "#6f42c1",
            AssignedYard = "Fulton"
        },
        new UserPersona
        {
            Id = "leduc",
            DisplayName = "Tasha Sterling",
            Initials = "TS",
            RoleTitle = "Yard Lead — Leduc",
            AvatarBg = "#fd7e14",
            AssignedYard = "Leduc"
        }
    };

    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly string _fallbackPersonaId;
    private readonly bool _isSwitcherEnabled;
    private readonly string? _fallbackClient;
    private readonly string? _fallbackJob;

    // DI constructor used by ASP.NET Core runtime
    [ActivatorUtilitiesConstructor]
    public UserPersonaService(IHttpContextAccessor httpContextAccessor, IWebHostEnvironment env)
    {
        _httpContextAccessor = httpContextAccessor;
        // Least-privilege fallback in non-Development environments (never auto-escalate to dev-admin in Production)
        _fallbackPersonaId = env.IsDevelopment() ? "dev-admin" : "shep-north";
        _isSwitcherEnabled = env.IsDevelopment();
    }

    // Testing & default constructor for unit tests without HttpContext
    public UserPersonaService(
        string activePersonaId = "dev-admin",
        bool isSwitcherEnabled = true,
        string? activeClient = null,
        string? activeJob = null)
    {
        _httpContextAccessor = null;
        _fallbackPersonaId = ResolvePersona(activePersonaId).Id;
        _isSwitcherEnabled = isSwitcherEnabled;
        _fallbackClient = NormalizeClient(activeClient);
        _fallbackJob = NormalizeJobForClient(_fallbackClient, activeJob);
    }

    public IReadOnlyList<UserPersona> AvailablePersonas => Personas;
    public IReadOnlyList<string> Yards => AllYards;
    public bool IsPersonaSwitcherEnabled => _isSwitcherEnabled;
    public IReadOnlyList<string> AvailableClients => AllClients;

    public string? ActiveClient
    {
        get
        {
            var httpContext = _httpContextAccessor?.HttpContext;
            if (httpContext != null &&
                httpContext.Request.Cookies.TryGetValue(ClientCookieName, out var c) &&
                !string.IsNullOrWhiteSpace(c))
            {
                return NormalizeClient(c);
            }
            return _fallbackClient;
        }
    }

    public string? ActiveJob
    {
        get
        {
            var httpContext = _httpContextAccessor?.HttpContext;
            if (httpContext != null &&
                httpContext.Request.Cookies.TryGetValue(JobCookieName, out var j) &&
                !string.IsNullOrWhiteSpace(j))
            {
                return NormalizeJobForClient(ActiveClient, j);
            }
            return _fallbackJob;
        }
    }

    public IReadOnlyList<string> AvailableJobsForActiveClient => GetJobsForClient(ActiveClient);

    public IReadOnlyList<string> GetJobsForClient(string? clientName)
    {
        var normClient = NormalizeClient(clientName);
        if (normClient != null && ClientJobs.TryGetValue(normClient, out var jobs))
        {
            return jobs;
        }
        return ClientJobs.Values.SelectMany(v => v).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(j => j).ToList();
    }

    public bool MatchesClientJobScope(string? clientName, string? jobNumber)
    {
        var activeClient = ActiveClient;
        var activeJob = ActiveJob;
        if (string.IsNullOrWhiteSpace(activeClient) && string.IsNullOrWhiteSpace(activeJob))
        {
            return true;
        }

        string jobBase = NormalizeJobBase(jobNumber);

        if (!string.IsNullOrWhiteSpace(activeJob))
        {
            string activeJobBase = NormalizeJobBase(activeJob);
            return !string.IsNullOrEmpty(jobBase) &&
                   string.Equals(jobBase, activeJobBase, StringComparison.OrdinalIgnoreCase);
        }

        // Client-level view: include all jobs belonging to activeClient
        if (!string.IsNullOrWhiteSpace(clientName) &&
            string.Equals(clientName.Trim(), activeClient, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(jobBase) && activeClient != null && ClientJobs.TryGetValue(activeClient, out var clientJobs))
        {
            return clientJobs.Any(j => string.Equals(NormalizeJobBase(j), jobBase, StringComparison.OrdinalIgnoreCase));
        }

        return false;
    }

    public static string? InferClientForJob(string? jobNumber)
    {
        string jobBase = NormalizeJobBase(jobNumber);
        if (string.IsNullOrEmpty(jobBase)) return null;
        foreach (var kvp in ClientJobs)
        {
            if (kvp.Value.Any(j => string.Equals(NormalizeJobBase(j), jobBase, StringComparison.OrdinalIgnoreCase)))
            {
                return kvp.Key;
            }
        }
        return null;
    }

    public static string NormalizeJobBase(string? jobNumber)
    {
        if (string.IsNullOrWhiteSpace(jobNumber)) return string.Empty;
        return jobNumber.Trim().TrimEnd('C', 'c').ToUpperInvariant();
    }

    public static string? NormalizeClient(string? clientName)
    {
        if (string.IsNullOrWhiteSpace(clientName) || string.Equals(clientName.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        return AllClients.FirstOrDefault(c => string.Equals(c, clientName.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static string? NormalizeJobForClient(string? clientName, string? jobNumber)
    {
        if (string.IsNullOrWhiteSpace(jobNumber) || string.Equals(jobNumber.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var normClient = NormalizeClient(clientName);
        var validJobs = normClient != null && ClientJobs.TryGetValue(normClient, out var cj)
            ? cj
            : ClientJobs.Values.SelectMany(v => v).ToList();

        var targetBase = NormalizeJobBase(jobNumber);
        return validJobs.FirstOrDefault(j =>
            string.Equals(j, jobNumber.Trim(), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(NormalizeJobBase(j), targetBase, StringComparison.OrdinalIgnoreCase));
    }

    public UserPersona CurrentPersona
    {
        get
        {
            var httpContext = _httpContextAccessor?.HttpContext;
            if (httpContext != null)
            {
                if (_isSwitcherEnabled)
                {
                    // Allow ?persona= override ONLY on safe read-only GET/HEAD requests in Development
                    bool isSafeReadMethod = HttpMethods.IsGet(httpContext.Request.Method) || HttpMethods.IsHead(httpContext.Request.Method);
                    if (isSafeReadMethod &&
                        httpContext.Request.Query.TryGetValue("persona", out var queryPersona) &&
                        !string.IsNullOrWhiteSpace(queryPersona) &&
                        IsValidPersonaId(queryPersona.ToString()))
                    {
                        return ResolvePersona(queryPersona.ToString());
                    }

                    if (httpContext.Request.Cookies.TryGetValue(PersonaCookieName, out var cookiePersona) &&
                        !string.IsNullOrWhiteSpace(cookiePersona) &&
                        IsValidPersonaId(cookiePersona))
                    {
                        return ResolvePersona(cookiePersona);
                    }
                }
                else if (httpContext.User?.Identity?.IsAuthenticated == true)
                {
                    // Production claim-based persona resolution (ready for Entra ID / SSO)
                    var claimPersona = httpContext.User.FindFirst("persona")?.Value
                                       ?? httpContext.User.FindFirst("yard")?.Value;
                    if (!string.IsNullOrWhiteSpace(claimPersona) && IsValidPersonaId(claimPersona))
                    {
                        return ResolvePersona(claimPersona);
                    }
                }
            }

            return ResolvePersona(_fallbackPersonaId);
        }
    }

    public bool CanAccessYard(string? yardName)
    {
        var persona = CurrentPersona;
        if (persona.IsDevAdmin)
        {
            return true;
        }

        var effectiveYard = string.IsNullOrWhiteSpace(yardName) ? "Shep North" : yardName.Trim();
        return string.Equals(persona.AssignedYard, effectiveYard, StringComparison.OrdinalIgnoreCase);
    }

    public bool CanAccessError(string? yardName, string? originYard)
    {
        var persona = CurrentPersona;
        if (persona.IsDevAdmin)
        {
            return true;
        }

        var effectiveReceivingYard = string.IsNullOrWhiteSpace(yardName) ? "Shep North" : yardName.Trim();
        if (string.Equals(persona.AssignedYard, effectiveReceivingYard, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(originYard) &&
            string.Equals(persona.AssignedYard, originYard.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    public static bool IsValidPersonaId(string? idOrYard)
    {
        if (string.IsNullOrWhiteSpace(idOrYard)) return false;
        var clean = idOrYard.Trim();
        return Personas.Any(p =>
            string.Equals(p.Id, clean, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(p.AssignedYard) && string.Equals(p.AssignedYard, clean, StringComparison.OrdinalIgnoreCase)));
    }

    public static bool IsKnownYard(string? yardName)
    {
        if (string.IsNullOrWhiteSpace(yardName)) return false;
        return AllYards.Any(y => string.Equals(y, yardName.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static string? NormalizeYardName(string? yardName)
    {
        if (string.IsNullOrWhiteSpace(yardName)) return null;
        return AllYards.FirstOrDefault(y => string.Equals(y, yardName.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static UserPersona ResolvePersona(string? idOrYard)
    {
        if (string.IsNullOrWhiteSpace(idOrYard)) return Personas[0];
        var clean = idOrYard.Trim();
        return Personas.FirstOrDefault(p =>
                   string.Equals(p.Id, clean, StringComparison.OrdinalIgnoreCase) ||
                   (!string.IsNullOrWhiteSpace(p.AssignedYard) && string.Equals(p.AssignedYard, clean, StringComparison.OrdinalIgnoreCase)))
               ?? Personas[0];
    }
}
