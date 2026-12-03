namespace MaterialsAlstar.Services;

public static class PressureClassificationService
{
    private static readonly HashSet<string> PressurizedCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Pipe",
        "Pipes",
        "Flange",
        "Flanges",
        "Fitting",
        "Fittings",
        "Flanges & Fittings",
        "Flange & Fitting",
        "Valve",
        "Valves"
    };

    private static readonly HashSet<string> NonPressurizedCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "SNG",
        "Studs, Nuts, & Gaskets",
        "Studs, Nuts & Gaskets",
        "Stud",
        "Studs",
        "Nut",
        "Nuts",
        "Gasket",
        "Gaskets",
        "Support",
        "Supports",
        "Cover",
        "Covers",
        "Electrical",
        "Instrumentation",
        "Instrument",
        "Instruments",
        "Misc",
        "Miscellaneous",
        "Consumable",
        "Consumables",
        "Paint",
        "Coating",
        "Structural"
    };

    /// <summary>
    /// Determines if a material or item category / description corresponds to pressurized material.
    /// Default logic: Pipe, Flanges, Fittings, Valves are pressurized.
    /// SNG, supports, covers, electrical, instrumentation, misc are non-pressurized.
    /// </summary>
    public static bool IsPressurized(string? category, string? description, string? loadType = null)
    {
        // 1. Direct Category check
        if (!string.IsNullOrWhiteSpace(category))
        {
            var catClean = category.Trim();
            if (PressurizedCategories.Contains(catClean)) return true;
            if (NonPressurizedCategories.Contains(catClean)) return false;

            if (catClean.Contains("Pipe", StringComparison.OrdinalIgnoreCase) ||
                catClean.Contains("Flange", StringComparison.OrdinalIgnoreCase) ||
                catClean.Contains("Fitting", StringComparison.OrdinalIgnoreCase) ||
                catClean.Contains("Valve", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // 2. Load type check
        if (!string.IsNullOrWhiteSpace(loadType))
        {
            var loadClean = loadType.Trim();
            if (PressurizedCategories.Contains(loadClean)) return true;
            if (NonPressurizedCategories.Contains(loadClean)) return false;

            if (loadClean.Contains("Pipe", StringComparison.OrdinalIgnoreCase) ||
                loadClean.Contains("Flange", StringComparison.OrdinalIgnoreCase) ||
                loadClean.Contains("Fitting", StringComparison.OrdinalIgnoreCase) ||
                loadClean.Contains("Valve", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // 3. Description keyword analysis
        if (!string.IsNullOrWhiteSpace(description))
        {
            var desc = description.ToLowerInvariant();

            // Check non-pressurized negative keywords first (e.g. "pipe support", "valve cover")
            if (desc.Contains("support") || desc.Contains("cover") || desc.Contains("stud") ||
                desc.Contains("gasket") || desc.Contains("nut") || desc.Contains("bolt") ||
                desc.Contains("instrument") || desc.Contains("electrical") || desc.Contains("cable"))
            {
                return false;
            }

            // Check pressurized keywords
            if (desc.Contains("pipe") || desc.Contains("flange") || desc.Contains("fitting") ||
                desc.Contains("valve") || desc.Contains("elbow") || desc.Contains("tee") ||
                desc.Contains("reducer") || desc.Contains("o-let") || desc.Contains("weldolet") ||
                desc.Contains("sockolet") || desc.Contains("threadolet"))
            {
                return true;
            }
        }

        return false;
    }
}
