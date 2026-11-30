using System.Text.RegularExpressions;

namespace MaterialsAlstar.Services;

/// <summary>
/// Canonical yard staging and storage locations shared across Ordering (Unloading),
/// Receiving (Unloading &amp; Storage), Error Release, Kitting (Staging), and Shipping.
/// </summary>
public static class YardLocationsCatalog
{
    public const string WarehouseFloor = "Warehouse Floor";
    public const string WarehouseBin = "Warehouse Bin";
    public const string Other = "Other";
    public const string Quarantine = "Quarantine";

    /// <summary>
    /// Exact 23 staging/storage locations required across all yard modules.
    /// </summary>
    public static readonly IReadOnlyList<string> AllLocations = new[]
    {
        "Walkway",
        "1W Fence",
        "1W Tent",
        "1W Pad",
        "2W Fence",
        "2W Tent",
        "2W Pad",
        "3W",
        "4W",
        "5W",
        "6W",
        "7W",
        "Modyard",
        "Paint Tent",
        "Warehouse Floor",
        "Warehouse Bin",
        "Assembly",
        "Hydro",
        "Fabrication",
        "Structural",
        "Paint Bay",
        "Front Desk",
        "Other"
    };

    /// <summary>
    /// Physical kit container types used by Kitters when packing a Pick List.
    /// </summary>
    public static readonly IReadOnlyList<string> KitContainerTypes = new[]
    {
        "Assembly Cart",
        "Pallet",
        "Crate",
        "Box"
    };

    /// <summary>
    /// Destination departments / external recipients where Materials custody ends upon Admin approval.
    /// </summary>
    public static readonly IReadOnlyList<string> DestinationDepartments = new[]
    {
        "Driver / External Client",
        "Driver / Inter-Yard",
        "Assembly",
        "Fabrication",
        "Hydro",
        "Structural",
        "Paint",
        "QA",
        "Subcontractor"
    };

    public static readonly IReadOnlySet<string> DetailRequiredLocations = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        WarehouseFloor,
        WarehouseBin,
        Other
    };

    private static readonly Dictionary<string, string> CanonicalLookup = BuildLookup();

    private static Dictionary<string, string> BuildLookup()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var loc in AllLocations)
        {
            map[loc] = loc;
        }
        return map;
    }

    public static bool IsCanonicalLocation(string? location, bool allowQuarantine = false)
    {
        if (string.IsNullOrWhiteSpace(location)) return false;
        var trimmed = location.Trim();
        if (allowQuarantine && string.Equals(trimmed, Quarantine, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return CanonicalLookup.ContainsKey(trimmed);
    }

    public static string? NormalizeBaseLocation(string? location, bool allowQuarantine = false)
    {
        if (string.IsNullOrWhiteSpace(location)) return null;
        var trimmed = location.Trim();
        if (allowQuarantine && string.Equals(trimmed, Quarantine, StringComparison.OrdinalIgnoreCase))
        {
            return Quarantine;
        }
        return CanonicalLookup.TryGetValue(trimmed, out var canonical) ? canonical : null;
    }

    public static bool RequiresDetail(string? baseLocation)
    {
        if (string.IsNullOrWhiteSpace(baseLocation)) return false;
        var colonIdx = baseLocation.IndexOf(':');
        var basePart = colonIdx >= 0 ? baseLocation[..colonIdx].Trim() : baseLocation.Trim();
        return DetailRequiredLocations.Contains(basePart);
    }

    public static string GetDetailPlaceholder(string? baseLocation)
    {
        var normalized = NormalizeBaseLocation(baseLocation);
        return normalized switch
        {
            WarehouseFloor => "e.g. Aisle 1, Aisle 2",
            WarehouseBin => "e.g. 1C23, 3F42, 2B22",
            Other => "e.g. Stratus, Issued to Tyler W. (Hydro/Yard), Issued to Peter M. (Assembly)",
            _ => "Optional location note"
        };
    }

    /// <summary>
    /// Validates and formats a base location + optional/conditional detail into a canonical storage/staging string.
    /// Supports either separate (baseLocation, detail) or a combined string like "Warehouse Bin: 1C23".
    /// Rejects non-canonical bases or missing detail for Warehouse Floor, Warehouse Bin, and Other.
    /// </summary>
    public static bool TryFormatLocation(
        string? baseLocation,
        string? detail,
        out string formatted,
        out string? errorMessage,
        bool allowQuarantine = false)
    {
        formatted = string.Empty;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(baseLocation))
        {
            errorMessage = "Please select a staging/storage location from the 23 standard yard options.";
            return false;
        }

        string workingBase = baseLocation.Trim();
        string workingDetail = (detail ?? string.Empty).Trim();

        // Unwrap pre-formatted prefixes ("Warehouse Bin: 1C23" or "Walkway (Bay Door 2)")
        // even when explicit detail is also supplied (explicit detail takes precedence when non-empty).
        int colonIdx = workingBase.IndexOf(':');
        if (colonIdx > 0)
        {
            var left = workingBase[..colonIdx].Trim();
            if (IsCanonicalLocation(left, allowQuarantine))
            {
                if (string.IsNullOrWhiteSpace(workingDetail))
                {
                    workingDetail = workingBase[(colonIdx + 1)..].Trim();
                }
                workingBase = left;
            }
        }
        else
        {
            int parenOpen = workingBase.IndexOf('(');
            if (parenOpen > 0 && workingBase.EndsWith(")"))
            {
                var prefix = workingBase[..parenOpen].Trim();
                if (IsCanonicalLocation(prefix, allowQuarantine))
                {
                    if (string.IsNullOrWhiteSpace(workingDetail))
                    {
                        workingDetail = workingBase[(parenOpen + 1)..^1].Trim();
                    }
                    workingBase = prefix;
                }
            }
        }

        var canonical = NormalizeBaseLocation(workingBase, allowQuarantine);
        if (canonical == null)
        {
            errorMessage = $"Location '{baseLocation.Trim()}' is not a valid standard yard location. Select one of the 23 approved locations or choose 'Other' with detail.";
            return false;
        }

        if (DetailRequiredLocations.Contains(canonical))
        {
            if (string.IsNullOrWhiteSpace(workingDetail))
            {
                errorMessage = $"Additional detail is required when '{canonical}' is selected ({GetDetailPlaceholder(canonical)}).";
                return false;
            }

            formatted = $"{canonical}: {workingDetail}";
            return true;
        }

        formatted = string.IsNullOrWhiteSpace(workingDetail)
            ? canonical
            : $"{canonical} ({workingDetail})";
        return true;
    }

    /// <summary>
    /// Parses a stored location string back into (BaseLocation, Detail) for UI form pre-population.
    /// Maps unknown legacy strings gracefully to Warehouse Bin (for bin codes like 1C23) or Other.
    /// </summary>
    public static (string BaseLocation, string Detail) ParseLocation(string? storedLocation, bool allowQuarantine = false)
    {
        if (string.IsNullOrWhiteSpace(storedLocation))
        {
            return (string.Empty, string.Empty);
        }

        var trimmed = storedLocation.Trim();
        int colonIdx = trimmed.IndexOf(':');
        if (colonIdx > 0)
        {
            var left = trimmed[..colonIdx].Trim();
            var right = trimmed[(colonIdx + 1)..].Trim();
            var canonicalLeft = NormalizeBaseLocation(left, allowQuarantine);
            if (canonicalLeft != null)
            {
                return (canonicalLeft, right);
            }
        }

        var exact = NormalizeBaseLocation(trimmed, allowQuarantine);
        if (exact != null)
        {
            return (exact, string.Empty);
        }

        // Check "<Canonical> (<detail>)" pattern
        int parenOpen = trimmed.IndexOf('(');
        if (parenOpen > 0 && trimmed.EndsWith(")"))
        {
            var prefix = trimmed[..parenOpen].Trim();
            var canonicalPrefix = NormalizeBaseLocation(prefix, allowQuarantine);
            if (canonicalPrefix != null)
            {
                var inside = trimmed[(parenOpen + 1)..^1].Trim();
                return (canonicalPrefix, inside);
            }
        }

        // Map legacy bin codes like 1A11 / 1C23 / 3F42 to Warehouse Bin + detail for seamless form editing
        if (Regex.IsMatch(trimmed, @"^\d[A-Za-z]\d+$"))
        {
            return (WarehouseBin, trimmed.ToUpperInvariant());
        }

        return (Other, trimmed);
    }

    public static bool IsDriverDestination(string? destinationDepartment)
    {
        if (string.IsNullOrWhiteSpace(destinationDepartment)) return true;
        return destinationDepartment.Trim().StartsWith("Driver", StringComparison.OrdinalIgnoreCase);
    }
}
