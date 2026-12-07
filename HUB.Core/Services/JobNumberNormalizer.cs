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
