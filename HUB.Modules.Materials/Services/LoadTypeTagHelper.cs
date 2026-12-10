namespace MaterialsAlstar.Services;

/// <summary>
/// Shared helper for multi-value Load Type parsing, filtering, and semantic color/icon tags
/// across Ordering Dashboard, Expected Receiving, Receiving/Inspection, Audit, Inventory, Kitting, and Shipping logs.
/// </summary>
public static class LoadTypeTagHelper
{
    private static readonly char[] SplitSeparators = [',', ';'];

    public static readonly IReadOnlyList<string> CanonicalChoices = new[]
    {
        "Pipe",
        "Valves",
        "Flanges & Fittings",
        "SNG",
        "Instrumentation",
        "Supports",
        "Electrical",
        "Assembly",
        "Shiploose",
        "Other"
    };

    /// <summary>
    /// Splits a comma/semicolon-separated LoadType string into distinct trimmed tokens.
    /// Deliberately does not split on '/' so "SNG / Bolt-Up" remains intact.
    /// </summary>
    public static List<string> SplitLoadTypes(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new List<string>();
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var part in raw.Split(SplitSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var cleaned = part.Trim();
            if (!string.IsNullOrWhiteSpace(cleaned) && seen.Add(cleaned))
            {
                result.Add(cleaned);
            }
        }

        return result;
    }

    /// <summary>
    /// Normalizes single-string and optional array selections into a deduplicated comma-separated string.
    /// </summary>
    public static string NormalizeLoadTypes(string? raw, IEnumerable<string>? selectedList = null)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AppendTokens(string? value)
        {
            foreach (var token in SplitLoadTypes(value))
            {
                if (seen.Add(token))
                {
                    result.Add(token);
                }
            }
        }

        if (selectedList != null)
        {
            foreach (var item in selectedList)
            {
                AppendTokens(item);
            }
        }

        AppendTokens(raw);
        return string.Join(", ", result);
    }

    /// <summary>
    /// Matches a record's comma-separated LoadType string against a selected filter option.
    /// </summary>
    public static bool MatchesFilter(string? recordLoadType, string? filterValue)
    {
        if (string.IsNullOrWhiteSpace(filterValue) || string.Equals(filterValue.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(recordLoadType))
        {
            return false;
        }

        var target = filterValue.Trim();
        if (string.Equals(recordLoadType.Trim(), target, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var targetKey = NormalizeAliasKey(target);
        foreach (var token in SplitLoadTypes(recordLoadType))
        {
            if (string.Equals(token, target, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(NormalizeAliasKey(token), targetKey, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Maps a single load type / category label to its dual-theme CSS class (<c>lt-*</c>).
    /// </summary>
    public static string GetBadgeClass(string? singleLoadType)
    {
        if (string.IsNullOrWhiteSpace(singleLoadType))
        {
            return "lt-other";
        }

        var lower = singleLoadType.Trim().ToLowerInvariant();
        if (lower.Contains("valve")) return "lt-valves";
        if (lower.Contains("flange") || lower.Contains("fitting") || lower.Contains("elbow") || lower.Contains("tee") || lower.Contains("reducer")) return "lt-flanges";
        if (lower.Contains("pipe")) return "lt-pipe";
        if (lower.Contains("sng") || lower.Contains("bolt") || lower.Contains("stud") || lower.Contains("nut") || lower.Contains("gasket") || lower.Contains("fastener")) return "lt-sng";
        if (lower.Contains("instrument") || lower.Contains("gauge") || lower.Contains("transmitter")) return "lt-instrumentation";
        if (lower.Contains("support") || lower.Contains("hanger") || lower.Contains("shoe")) return "lt-supports";
        if (lower.Contains("electrical") || lower.Contains("cable") || lower.Contains("conduit")) return "lt-electrical";
        if (lower.Contains("assembly") || lower.Contains("spool") || lower.Contains("skid")) return "lt-assembly";
        if (lower.Contains("shiploose") || lower.Contains("ship loose")) return "lt-shiploose";
        return "lt-other";
    }

    /// <summary>
    /// Returns a Bootstrap icon class corresponding to the load type palette.
    /// </summary>
    public static string GetIconClass(string? singleLoadType) => GetBadgeClass(singleLoadType) switch
    {
        "lt-valves" => "bi-sliders",
        "lt-flanges" => "bi-nut-fill",
        "lt-pipe" => "bi-bezier2",
        "lt-sng" => "bi-wrench-adjustable",
        "lt-instrumentation" => "bi-speedometer2",
        "lt-supports" => "bi-columns-gap",
        "lt-electrical" => "bi-lightning-charge-fill",
        "lt-assembly" => "bi-diagram-3-fill",
        "lt-shiploose" => "bi-box-seam-fill",
        _ => "bi-tags-fill"
    };

    private static string NormalizeAliasKey(string value)
    {
        var lower = value.Trim().ToLowerInvariant();
        if (lower is "sng" or "sng / bolt-up" or "sng/bolt-up") return "sng";
        if (lower is "fittings" or "flanges" or "flanges & fittings") return "flanges";
        return lower;
    }
}
