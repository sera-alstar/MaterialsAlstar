using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MaterialsAlstar.Services;

public class UserPersona
{
    public string Id { get; init; } = "dev-admin";
    public string DisplayName { get; init; } = "Aaron Victoria";
    public string Initials { get; init; } = "AV";
    public string RoleTitle { get; init; } = "Dev Admin — Global Overview";
    public string AvatarBg { get; init; } = "#ff7a59";
    public string? AssignedYard { get; init; }
    public string RoleCategory { get; init; } = "DevAdmin"; // "DevAdmin", "IT", "SCM", "PM", "Drafting", "QA", "Admin", "Unloader", "Receiver", "Kitter", "HR", "Payroll", "Estimating", "AccountsPayable", "Fabrication"

    public bool IsDevAdmin => string.Equals(RoleCategory, "DevAdmin", StringComparison.OrdinalIgnoreCase);
    public bool IsUpstreamRole => string.Equals(RoleCategory, "SCM", StringComparison.OrdinalIgnoreCase)
        || string.Equals(RoleCategory, "PM", StringComparison.OrdinalIgnoreCase)
        || string.Equals(RoleCategory, "Drafting", StringComparison.OrdinalIgnoreCase);
    public bool IsQaRole => string.Equals(RoleCategory, "QA", StringComparison.OrdinalIgnoreCase);
    public bool IsHubDepartmentOnlyRole => string.Equals(RoleCategory, "HR", StringComparison.OrdinalIgnoreCase)
        || string.Equals(RoleCategory, "Payroll", StringComparison.OrdinalIgnoreCase)
        || string.Equals(RoleCategory, "Estimating", StringComparison.OrdinalIgnoreCase)
        || string.Equals(RoleCategory, "AccountsPayable", StringComparison.OrdinalIgnoreCase)
        || string.Equals(RoleCategory, "Fabrication", StringComparison.OrdinalIgnoreCase);
    public bool IsGlobalViewer => IsDevAdmin || IsUpstreamRole || IsQaRole;
    public bool IsYardOrDevAdmin => IsDevAdmin || string.Equals(RoleCategory, "Admin", StringComparison.OrdinalIgnoreCase);
    public bool IsFloorWorker => !IsYardOrDevAdmin && !IsUpstreamRole && !IsQaRole && !IsHubDepartmentOnlyRole;

    public string HubDepartmentBadge => RoleCategory.ToUpperInvariant() switch
    {
        "DEVADMIN" or "IT" => "Dev & IT (All Modules)",
        "HR" or "PAYROLL" => "HR & Payroll",
        "ESTIMATING" or "ACCOUNTSPAYABLE" => "Estimating & AP",
        "FABRICATION" => "Shop Fabrication",
        _ => "Materials & Logistics"
    };

    public bool CanAccessHubModule(string? moduleId)
    {
        if (string.IsNullOrWhiteSpace(moduleId)) return false;
        if (IsDevAdmin || string.Equals(RoleCategory, "IT", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return moduleId.Trim().ToLowerInvariant() switch
        {
            "materials" => !IsHubDepartmentOnlyRole,
            "ithelpdesk" => false, // IT falls under Devs
            "administration" => string.Equals(RoleCategory, "HR", StringComparison.OrdinalIgnoreCase)
                                || string.Equals(RoleCategory, "Payroll", StringComparison.OrdinalIgnoreCase),
            "estimating" => string.Equals(RoleCategory, "Estimating", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(RoleCategory, "AccountsPayable", StringComparison.OrdinalIgnoreCase),
            "fabrication" => string.Equals(RoleCategory, "Fabrication", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }
}

public interface IUserPersonaService
{
    UserPersona CurrentPersona { get; }
    IReadOnlyList<UserPersona> AvailablePersonas { get; }
    IReadOnlyList<string> Yards { get; }
    bool IsPersonaSwitcherEnabled { get; }
    bool CanAccessYard(string? yardName);
    bool CanAccessError(string? yardName, string? originYard);
    bool CanAccessHubModule(string? moduleId);
    bool CanManageScmOrders { get; }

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

    /// <summary>
    /// True for QA Lead or Dev Admin to audit and approve pressurized shipments for VISTA export.
    /// </summary>
    bool CanApproveQaAudit(string? yardName);

    /// <summary>
    /// True for Materials Admin (of that yard) or Dev Admin to approve non-pressurized shipments for VISTA export.
    /// </summary>
    bool CanApproveMaterialsAdminAudit(string? yardName);

    /// <summary>
    /// True for Yard Admin or Dev Admin to override pressure classification in Inventory Log.
    /// </summary>
    bool CanOverridePressure(string? yardName);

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

        // Upstream Ordering Dashboard Roles (SCM, PM/PC, Drafting)
        new UserPersona
        {
            Id = "scm-lead",
            DisplayName = "Jordan Mercer",
            Initials = "JM",
            RoleTitle = "SCM Lead — Procurement & Scheduling",
            AvatarBg = "#0ea5e9",
            AssignedYard = null,
            RoleCategory = "SCM"
        },
        new UserPersona
        {
            Id = "pm-lead",
            DisplayName = "Ryan Kallis",
            Initials = "RK",
            RoleTitle = "Project Manager / PC — Project Controls",
            AvatarBg = "#6366f1",
            AssignedYard = null,
            RoleCategory = "PM"
        },
        new UserPersona
        {
            Id = "drafting-lead",
            DisplayName = "Alex Chen",
            Initials = "AC",
            RoleTitle = "Drafting Lead — BOM & Requisitions",
            AvatarBg = "#14b8a6",
            AssignedYard = null,
            RoleCategory = "Drafting"
        },

        // QA & Quality Audit Roles (Audit Log, MTR verification & Error Log)
        new UserPersona
        {
            Id = "qa-lead",
            DisplayName = "Devon Miller",
            Initials = "DM",
            RoleTitle = "QA Lead — MTR & Quality Audit",
            AvatarBg = "#8b5cf6",
            AssignedYard = null,
            RoleCategory = "QA"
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
        },

        // Non-Materials AlstarHUB Department Test Personas (HR, Payroll, Estimating, AP, Shop Fabrication)
        new UserPersona
        {
            Id = "hr-specialist",
            DisplayName = "Claire Bennett",
            Initials = "CB",
            RoleTitle = "HR Specialist — Human Resources",
            AvatarBg = "#ec4899",
            AssignedYard = null,
            RoleCategory = "HR"
        },
        new UserPersona
        {
            Id = "payroll-specialist",
            DisplayName = "Noah Patel",
            Initials = "NP",
            RoleTitle = "Payroll Specialist — Payroll & Timeclock",
            AvatarBg = "#a855f7",
            AssignedYard = null,
            RoleCategory = "Payroll"
        },
        new UserPersona
        {
            Id = "estimating-lead",
            DisplayName = "Lucas Grant",
            Initials = "LG",
            RoleTitle = "Estimator — Bids & Proposals",
            AvatarBg = "#10b981",
            AssignedYard = null,
            RoleCategory = "Estimating"
        },
        new UserPersona
        {
            Id = "accounts-payable",
            DisplayName = "Sofia Alvarez",
            Initials = "SA",
            RoleTitle = "Accounts Payable — Vendor Invoicing & AP",
            AvatarBg = "#059669",
            AssignedYard = null,
            RoleCategory = "AccountsPayable"
        },
        new UserPersona
        {
            Id = "shop-fab",
            DisplayName = "Travis Miller",
            Initials = "TM",
            RoleTitle = "Shop Fabrication Lead — Pipe & Spool Fab",
            AvatarBg = "#3b82f6",
            AssignedYard = null,
            RoleCategory = "Fabrication"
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

    public bool CanManageScmOrders
    {
        get
        {
            var persona = CurrentPersona;
            return persona.IsDevAdmin
                || string.Equals(persona.RoleCategory, "SCM", StringComparison.OrdinalIgnoreCase)
                || persona.IsYardOrDevAdmin;
        }
    }

    public bool CanAccessYard(string? yardName)
    {
        var persona = CurrentPersona;
        if (persona.IsGlobalViewer)
        {
            return true;
        }

        var effectiveYard = string.IsNullOrWhiteSpace(yardName) ? "Shep North" : yardName.Trim();
        return string.Equals(persona.AssignedYard, effectiveYard, StringComparison.OrdinalIgnoreCase);
    }

    public bool CanAccessHubModule(string? moduleId) => CurrentPersona.CanAccessHubModule(moduleId);

    public bool CanPerformFloorOps(string? yardName)
    {
        var persona = CurrentPersona;
        if (persona.IsUpstreamRole || persona.IsQaRole || persona.IsHubDepartmentOnlyRole)
        {
            return false;
        }
        return CanAccessYard(yardName);
    }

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

    public bool CanApproveQaAudit(string? yardName)
    {
        var persona = CurrentPersona;
        return persona.IsDevAdmin || persona.IsQaRole;
    }

    public bool CanApproveMaterialsAdminAudit(string? yardName)
    {
        var persona = CurrentPersona;
        if (!persona.IsYardOrDevAdmin)
        {
            return false;
        }
        return CanAccessYard(yardName);
    }

    public bool CanOverridePressure(string? yardName)
    {
        var persona = CurrentPersona;
        if (!persona.IsYardOrDevAdmin)
        {
            return false;
        }
        return CanAccessYard(yardName);
    }

    public bool CanAccessError(string? yardName, string? originYard)
    {
        var persona = CurrentPersona;
        if (persona.IsGlobalViewer)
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

public sealed class PersonaForbidAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "AlstarPersona";

    public PersonaForbidAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        => Task.FromResult(AuthenticateResult.NoResult());

    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Context.Response.StatusCode = StatusCodes.Status403Forbidden;
        if (!Context.Response.HasStarted)
        {
            Context.Response.ContentType = "text/plain; charset=utf-8";
            await Context.Response.WriteAsync("403 Forbidden — Dev Admin privileges required for this action.");
        }
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }
}
