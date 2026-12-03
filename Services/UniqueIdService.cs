namespace MaterialsAlstar.Services;

/// <summary>
/// Generates and normalizes canonical Unique IDs across the MaterialsAlstar lifecycle:
/// - Order ID (Ordering Dashboard / Expected Receiving): ORD-{Job6}-{AS|CS}-{YardCode}-{Seq4}
/// - Inspection ID (Inspection Log — Ready to be Received): INS-{Job6}-{AS|CS|IY}-{YardCode}-{Seq4}
/// - Error ID (Error Log): ERR-{Job6}-{AS|CS|IY}-{YardCode}-{Seq4}
/// - Inventory ID (Inventory Log): INV-{Job6}-{AS|CS|IY}-{YardCode}-{Seq4}
/// - BOL ID (Kitting Log &amp; Shipping Log): BOL-{Job6}-{OriginYardCode}-{DestCode}-{Seq4}
/// Sequence numbers increment monotonically per Job # (regardless of yard/purchaser).
/// </summary>
public static class UniqueIdService
{
    public static string NormalizeJobSegment(string? jobNumber)
    {
        if (string.IsNullOrWhiteSpace(jobNumber))
        {
            return "UNKN";
        }

        var clean = jobNumber.Trim().ToUpperInvariant().Replace(" ", "");
        int end = clean.Length;
        while (end > 0 && char.IsLetter(clean[end - 1]))
        {
            end--;
        }

        var stripped = end > 0 ? clean[..end] : clean;
        return string.IsNullOrWhiteSpace(stripped) ? "UNKN" : stripped;
    }

    public static string ToPurchaserCode(string? value, bool isInterYard = false)
    {
        if (isInterYard)
        {
            return "IY";
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            return "AS";
        }

        var norm = value.Trim().ToUpperInvariant();
        if (norm is "IY" or "INTER-YARD" or "INTERYARD" or "TRANSFER" or "INTER-YARD TRANSFER")
        {
            return "IY";
        }

        if (norm is "CS" or "CLIENT" or "CLIENT SUPPLIED" or "FREE ISSUE" or "Y" or "YES" or "TRUE" or "1")
        {
            return "CS";
        }

        return "AS";
    }

    public static string ToYardCode(string? yardOrSite, string defaultCode = "SN")
    {
        if (string.IsNullOrWhiteSpace(yardOrSite))
        {
            return defaultCode;
        }

        var norm = yardOrSite.Trim().ToUpperInvariant();
        return norm switch
        {
            "SN" or "SHEP NORTH" or "SHEPHARD NORTH" or "SHEPARD NORTH" => "SN",
            "SS" or "SHEP SOUTH" or "SHEPHARD SOUTH" or "SHEPARD SOUTH" => "SS",
            "L" or "LEDUC" or "LD" => "L",
            "F" or "FULTON" or "FL" => "F",
            "S" or "SITE" or "FIELD" or "EXTERNAL" => "S",
            _ when norm.Contains("NORTH") => "SN",
            _ when norm.Contains("SOUTH") => "SS",
            _ when norm.Contains("LEDUC") => "L",
            _ when norm.Contains("FULTON") => "F",
            _ => "S"
        };
    }

    public static string ToBolDestinationCode(string? destinationDepartment, string? destinationYard)
    {
        if (!string.IsNullOrWhiteSpace(destinationYard))
        {
            return ToYardCode(destinationYard, "S");
        }

        if (string.IsNullOrWhiteSpace(destinationDepartment))
        {
            return "S";
        }

        var norm = destinationDepartment.Trim().ToUpperInvariant();
        if (norm.Contains("INTER-YARD") || norm.Contains("INTERYARD"))
        {
            return string.IsNullOrWhiteSpace(destinationYard) ? "S" : ToYardCode(destinationYard, "S");
        }

        if (norm.Contains("EXTERNAL") || norm.Contains("SITE") || norm == "S")
        {
            return "S";
        }

        if (norm.Contains("ASSEMBLY") || norm == "ASM")
        {
            return "ASM";
        }

        if (norm.Contains("FABRICATION") || norm == "FAB")
        {
            return "FAB";
        }

        if (norm.Contains("HYDRO") || norm == "HYD")
        {
            return "HYD";
        }

        if (norm.Contains("STRUCTURAL") || norm == "STR")
        {
            return "STR";
        }

        if (norm.Contains("PAINT") || norm == "PNT")
        {
            return "PNT";
        }

        if (norm == "QA" || norm == "QC" || norm.Contains("QUALITY"))
        {
            return "QA";
        }

        if (norm.Contains("SUBCONTRACTOR") || norm == "SUB")
        {
            return "SUB";
        }

        return "S";
    }

    public static string NextSequenceForJob(IEnumerable<string?> existingIds, string prefix, string jobSegment)
    {
        string matchPrefix = $"{prefix}-{jobSegment}-";
        int maxSeq = 0;

        if (existingIds != null)
        {
            foreach (var raw in existingIds)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var trimmed = raw.Trim();
                if (!trimmed.StartsWith(matchPrefix, StringComparison.OrdinalIgnoreCase)) continue;

                int lastDash = trimmed.LastIndexOf('-');
                if (lastDash < 0 || lastDash >= trimmed.Length - 1) continue;

                if (int.TryParse(trimmed[(lastDash + 1)..], out int seq) && seq > maxSeq)
                {
                    maxSeq = seq;
                }
            }
        }

        return (maxSeq + 1).ToString("D4");
    }

    public static string GenerateOrderId(
        IEnumerable<string?> existingOrderIds,
        string? jobNumber,
        string? purchaserType,
        string? orderingYard)
    {
        string job = NormalizeJobSegment(jobNumber);
        string purch = ToPurchaserCode(purchaserType, isInterYard: false);
        string yard = ToYardCode(orderingYard, "SN");
        string seq = NextSequenceForJob(existingOrderIds, "ORD", job);
        return $"ORD-{job}-{purch}-{yard}-{seq}";
    }

    public static string GenerateInspectionId(
        IEnumerable<string?> existingInspectionIds,
        string? jobNumber,
        string? purchaserType,
        string? yardName,
        bool isInterYard = false)
    {
        string job = NormalizeJobSegment(jobNumber);
        string purch = ToPurchaserCode(purchaserType, isInterYard);
        string yard = ToYardCode(yardName, "SN");
        string seq = NextSequenceForJob(existingInspectionIds, "INS", job);
        return $"INS-{job}-{purch}-{yard}-{seq}";
    }

    public static string GenerateErrorId(
        IEnumerable<string?> existingErrorIds,
        string? jobNumber,
        string? purchaserType,
        string? yardName,
        bool isInterYard = false)
    {
        string job = NormalizeJobSegment(jobNumber);
        string purch = ToPurchaserCode(purchaserType, isInterYard);
        string yard = ToYardCode(yardName, "SN");
        string seq = NextSequenceForJob(existingErrorIds, "ERR", job);
        return $"ERR-{job}-{purch}-{yard}-{seq}";
    }

    public static string GenerateInventoryId(
        IEnumerable<string?> existingInventoryIds,
        string? jobNumber,
        string? purchaserType,
        string? yardName,
        bool isInterYard = false)
    {
        string job = NormalizeJobSegment(jobNumber);
        string purch = ToPurchaserCode(purchaserType, isInterYard);
        string yard = ToYardCode(yardName, "SN");
        string seq = NextSequenceForJob(existingInventoryIds, "INV", job);
        return $"INV-{job}-{purch}-{yard}-{seq}";
    }

    public static string GenerateBolId(
        IEnumerable<string?> existingBolNumbers,
        string? jobNumber,
        string? originYard,
        string? destinationDepartment = null,
        string? destinationYard = null)
    {
        string job = NormalizeJobSegment(jobNumber);
        string origin = ToYardCode(originYard, "SN");
        string dest = ToBolDestinationCode(destinationDepartment, destinationYard);
        string seq = NextSequenceForJob(existingBolNumbers, "BOL", job);
        return $"BOL-{job}-{origin}-{dest}-{seq}";
    }
}
