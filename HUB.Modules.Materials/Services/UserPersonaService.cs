using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MaterialsAlstar.Services;

public class UserPersona
{
    public string Id { get; init; } = "dev-admin";
    public string DisplayName { get; init; } = "Aaron Victoria";
    public string Initials { get; init; } = "AV";
    public string RoleTitle { get; init; } = "Dev Admin — Global Overview";
    public string AvatarBg { get; init; } = "#ff7a59";
    public string? AssignedYard { get; init; }
    public string RoleCategory { get; init; } = "DevAdmin"; // "DevAdmin", "Admin", "Unloader", "Receiver", "Kitter"

    public bool IsDevAdmin => string.IsNullOrWhiteSpace(AssignedYard);
    public bool IsYardOrDevAdmin => IsDevAdmin || string.Equals(RoleCategory, "Admin", StringComparison.OrdinalIgnoreCase);
    public bool IsFloorWorker => !IsYardOrDevAdmin;
}

public interface IUserPersonaService
{
    UserPersona CurrentPersona { get; }
    IReadOnlyList<UserPersona> AvailablePersonas { get; }
    IReadOnlyList<string> Yards { get; }
    bool IsPersonaSwitcherEnabled { get; }
    bool CanAccessYard(string? yardName);
    bool CanAccessError(string? yardName, string? originYard);

    /// <summary>
    /// True for Unloader, Receiver, Kitter, Yard Admin, and Dev Admin within their assigned yard
    /// (all yard personnel belong to one Materials Department with shared floor access).
    /// </summary>
    bool CanPerformFloorOps(string? yardName);

    /// <summary>
    /// True ONLY for Yard Admin (of that yard) or Dev Admin. Required before approving/finalizing
    /// any action that transfers custody out of the Materials Department (Driver, Assembly, Fab,
    /// Hydro, Structural, Paint, QA, Subcontractor, Vendor, PM, Client).
    /// </summary>
    bool CanApproveDepartmentExit(string? yardName);

    /// <summary>
    /// True ONLY for Yard Admin (of that yard) or Dev Admin to edit an active Pick List prior to Kitter staging sign-off.
    /// </summary>
    bool CanEditActivePickList(string? yardName);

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
        ActiveJobsCatalog.BuildClientJobsMap(includeLegacyTestJobs: true);

    public static readonly IReadOnlyList<string> AllClients = ActiveJobsCatalog.AllClients;

    public static readonly IReadOnlyList<string> AllYards = new[]
    {
        "Shep North",
        "Shep South",
        "Fulton",
        "Leduc"
    };

    private static readonly IReadOnlyList<UserPersona> Personas = new[]
    {
        // Global Overview Admin
        new UserPersona
        {
            Id = "dev-admin",
            DisplayName = "Aaron Victoria",
            Initials = "AV",
            RoleTitle = "Dev Admin — Global Overview",
            AvatarBg = "#ff7a59",
            AssignedYard = null,
            RoleCategory = "DevAdmin"
        },

        // Legacy & Yard Admin IDs (preserved for full backward compatibility + department-exit approvers)
        new UserPersona
        {
            Id = "shep-north",
            DisplayName = "Marcus Vance",
            Initials = "MV",
            RoleTitle = "Materials Admin — Shep North",
            AvatarBg = "#0d6efd",
            AssignedYard = "Shep North",
            RoleCategory = "Admin"
        },
        new UserPersona
        {
            Id = "shep-south",
            DisplayName = "Elena Rostova",
            Initials = "ER",
            RoleTitle = "Materials Admin — Shep South",
            AvatarBg = "#198754",
            AssignedYard = "Shep South",
            RoleCategory = "Admin"
        },
        new UserPersona
        {
            Id = "fulton",
            DisplayName = "Devon Brooks",
            Initials = "DB",
            RoleTitle = "Materials Admin — Fulton",
            AvatarBg = "#6f42c1",
            AssignedYard = "Fulton",
            RoleCategory = "Admin"
        },
        new UserPersona
        {
            Id = "leduc",
            DisplayName = "Tasha Sterling",
            Initials = "TS",
            RoleTitle = "Materials Admin — Leduc",
            AvatarBg = "#fd7e14",
            AssignedYard = "Leduc",
            RoleCategory = "Admin"
        },

        // Shep North Floor Team (Unloader, Receiver, Kitter)
        new UserPersona
        {
            Id = "shep-north-unloader",
            DisplayName = "Liam Novak",
            Initials = "LN",
            RoleTitle = "Unloader — Shep North",
            AvatarBg = "#0b5ed7",
            AssignedYard = "Shep North",
            RoleCategory = "Unloader"
        },
        new UserPersona
        {
            Id = "shep-north-receiver",
            DisplayName = "Priya Nair",
            Initials = "PN",
            RoleTitle = "Receiver — Shep North",
            AvatarBg = "#3d8bfd",
            AssignedYard = "Shep North",
            RoleCategory = "Receiver"
        },
        new UserPersona
        {
            Id = "shep-north-kitter",
            DisplayName = "Cole Mercer",
            Initials = "CM",
            RoleTitle = "Kitter — Shep North",
            AvatarBg = "#1d4ed8",
            AssignedYard = "Shep North",
            RoleCategory = "Kitter"
        },

        // Shep South Floor Team (Unloader, Receiver, Kitter)
        new UserPersona
        {
            Id = "shep-south-unloader",
            DisplayName = "Owen Reid",
            Initials = "OR",
            RoleTitle = "Unloader — Shep South",
            AvatarBg = "#157347",
            AssignedYard = "Shep South",
            RoleCategory = "Unloader"
        },
        new UserPersona
        {
            Id = "shep-south-receiver",
            DisplayName = "Hannah Cho",
            Initials = "HC",
            RoleTitle = "Receiver — Shep South",
            AvatarBg = "#20c997",
            AssignedYard = "Shep South",
            RoleCategory = "Receiver"
        },
        new UserPersona
        {
            Id = "shep-south-kitter",
            DisplayName = "Derek Solis",
            Initials = "DS",
            RoleTitle = "Kitter — Shep South",
            AvatarBg = "#0f5132",
            AssignedYard = "Shep South",
            RoleCategory = "Kitter"
        },

        // Fulton Floor Team (Unloader, Receiver, Kitter)
        new UserPersona
        {
            Id = "fulton-unloader",
            DisplayName = "Gabe Morales",
            Initials = "GM",
            RoleTitle = "Unloader — Fulton",
            AvatarBg = "#59359a",
            AssignedYard = "Fulton",
            RoleCategory = "Unloader"
        },
        new UserPersona
        {
            Id = "fulton-receiver",
            DisplayName = "Maya Lin",
            Initials = "ML",
            RoleTitle = "Receiver — Fulton",
            AvatarBg = "#8c68cd",
            AssignedYard = "Fulton",
            RoleCategory = "Receiver"
        },
        new UserPersona
        {
            Id = "fulton-kitter",
            DisplayName = "Brett Kowalski",
            Initials = "BK",
            RoleTitle = "Kitter — Fulton",
            AvatarBg = "#4c1d95",
            AssignedYard = "Fulton",
            RoleCategory = "Kitter"
        },

        // Leduc Floor Team (Unloader, Receiver, Kitter)
        new UserPersona
        {
            Id = "leduc-unloader",
            DisplayName = "Nolan Park",
            Initials = "NP",
            RoleTitle = "Unloader — Leduc",
            AvatarBg = "#ca6510",
            AssignedYard = "Leduc",
            RoleCategory = "Unloader"
        },
        new UserPersona
        {
            Id = "leduc-receiver",
            DisplayName = "Claire Bouchard",
            Initials = "CB",
            RoleTitle = "Receiver — Leduc",
            AvatarBg = "#f59e0b",
            AssignedYard = "Leduc",
            RoleCategory = "Receiver"
        },
        new UserPersona
        {
            Id = "leduc-kitter",
            DisplayName = "Wyatt Dempsey",
            Initials = "WD",
            RoleTitle = "Kitter — Leduc",
            AvatarBg = "#b45309",
            AssignedYard = "Leduc",
            RoleCategory = "Kitter"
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
        // Least-privilege fallback in non-Development environments (floor worker at Shep North, never Dev Admin or Yard Admin)
        _fallbackPersonaId = env.IsDevelopment() ? "dev-admin" : "shep-north-unloader";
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
                    // Production claim resolution: only explicit "persona" id grants Admin/DevAdmin;
                    // bare "yard" claims map strictly to that yard's least-privilege floor persona.
                    var claimPersona = httpContext.User.FindFirst("persona")?.Value;
                    if (!string.IsNullOrWhiteSpace(claimPersona))
                    {
                        var exactPersona = Personas.FirstOrDefault(p =>
                            string.Equals(p.Id, claimPersona.Trim(), StringComparison.OrdinalIgnoreCase));
                        if (exactPersona != null)
                        {
                            return exactPersona;
                        }
                    }

                    var claimYard = httpContext.User.FindFirst("yard")?.Value ?? claimPersona;
                    var normalizedYard = NormalizeYardName(claimYard);
                    if (normalizedYard != null)
                    {
                        return ResolveFloorPersonaForYard(normalizedYard);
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

    public bool CanPerformFloorOps(string? yardName) => CanAccessYard(yardName);

    public bool CanApproveDepartmentExit(string? yardName)
    {
        var persona = CurrentPersona;
        if (!persona.IsYardOrDevAdmin)
        {
            return false;
        }
        return CanAccessYard(yardName);
    }

    public bool CanEditActivePickList(string? yardName) => CanApproveDepartmentExit(yardName);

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

    public static UserPersona ResolveFloorPersonaForYard(string? yardName)
    {
        var normalized = NormalizeYardName(yardName) ?? "Shep North";
        return Personas.FirstOrDefault(p =>
                   string.Equals(p.AssignedYard, normalized, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(p.RoleCategory, "Unloader", StringComparison.OrdinalIgnoreCase))
               ?? Personas.First(p => p.Id == "shep-north-unloader");
    }

    public static UserPersona ResolvePersona(string? idOrYard)
    {
        if (string.IsNullOrWhiteSpace(idOrYard)) return Personas[0];
        var clean = idOrYard.Trim();
        return Personas.FirstOrDefault(p =>
                   string.Equals(p.Id, clean, StringComparison.OrdinalIgnoreCase))
               ?? Personas.FirstOrDefault(p =>
                   !string.IsNullOrWhiteSpace(p.AssignedYard) &&
                   string.Equals(p.AssignedYard, clean, StringComparison.OrdinalIgnoreCase) &&
                   p.IsYardOrDevAdmin)
               ?? Personas[0];
    }
}
