using System.Net;
using System.Text;

namespace MaterialsAlstar.Services;

/// <summary>
/// Shared security and data-integrity helpers for SQL readiness,
/// external spreadsheet/document URLs, CSV formula-injection defense,
/// local redirect validation, and deterministic hashing.
/// </summary>
public static class UrlSafetyHelper
{
    private static readonly HashSet<string> AllowedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp"
    };

    /// <summary>
    /// Strict local-redirect check preventing open redirects ("//evil.com", "/\evil.com")
    /// and ASP.NET Core Results.LocalRedirect HTTP 500 exceptions on non-rooted paths ("Shipping").
    /// </summary>
    public static bool IsSafeLocalReturnUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var trimmed = url.Trim();
        if (!trimmed.StartsWith('/')) return false;
        if (trimmed.StartsWith("//") || trimmed.StartsWith("/\\")) return false;
        if (trimmed.Contains('\r') || trimmed.Contains('\n')) return false;
        return Uri.IsWellFormedUriString(trimmed, UriKind.Relative);
    }

    /// <summary>
    /// Validates external spreadsheet/document URLs (e.g., Google Sheets, SharePoint, Drive):
    /// requires HTTPS and blocks javascript:/data:/file: schemes as well as loopback/private SSRF targets.
    /// </summary>
    public static bool IsSafeExternalSpreadsheetUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var trimmed = url.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        if (string.IsNullOrWhiteSpace(uri.Host)) return false;

        var host = uri.Host.Trim().ToLowerInvariant();
        if (host == "localhost" || host.EndsWith(".local") || host.EndsWith(".internal")) return false;

        if (IPAddress.TryParse(host, out var ip))
        {
            if (IPAddress.IsLoopback(ip)) return false;
            var bytes = ip.GetAddressBytes();
            if (bytes.Length == 4)
            {
                // Block 10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16, 169.254.0.0/16 (cloud metadata), 0.0.0.0/8
                if (bytes[0] == 10 || bytes[0] == 0 || bytes[0] == 127) return false;
                if (bytes[0] == 169 && bytes[1] == 254) return false;
                if (bytes[0] == 192 && bytes[1] == 168) return false;
                if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) return false;
            }
            else if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Returns the trimmed URL if it passes IsSafeExternalSpreadsheetUrl; otherwise null.
    /// </summary>
    public static string? SanitizeExternalUrl(string? url)
    {
        return IsSafeExternalSpreadsheetUrl(url) ? url!.Trim() : null;
    }

    /// <summary>
    /// Neutralizes spreadsheet formula injection (Excel / Google Sheets cells starting with =, +, -, @, tab, CR)
    /// and returns an RFC-4180 CSV-escaped value.
    /// </summary>
    public static string SanitizeCsvCell(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var clean = value;
        char first = clean[0];
        if (first == '=' || first == '+' || first == '-' || first == '@' || first == '\t' || first == '\r')
        {
            clean = "'" + clean;
        }
        return $"\"{clean.Replace("\"", "\"\"")}\"";
    }

    /// <summary>
    /// Strict image upload extension allowlist (blocks .html, .svg, .exe, .cshtml, etc.).
    /// </summary>
    public static bool IsAllowedPhotoExtension(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        var ext = Path.GetExtension(fileName);
        return !string.IsNullOrWhiteSpace(ext) && AllowedImageExtensions.Contains(ext);
    }

    public static bool IsAllowedPdfExtension(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        return string.Equals(Path.GetExtension(fileName), ".pdf", StringComparison.OrdinalIgnoreCase);
    }

    public static bool HasPdfMagicHeader(ReadOnlySpan<byte> headerBytes)
    {
        return headerBytes.Length >= 5
            && headerBytes[0] == 0x25
            && headerBytes[1] == 0x50
            && headerBytes[2] == 0x44
            && headerBytes[3] == 0x46
            && headerBytes[4] == 0x2D;
    }

    public static bool IsSafeAuditPdfPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var trimmed = path.Trim();
        if (!trimmed.StartsWith("/uploads/audit-pdfs/", StringComparison.OrdinalIgnoreCase)) return false;
        if (!trimmed.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return false;
        if (trimmed.Contains("..") || trimmed.Contains("//") || trimmed.Contains("/\\") || trimmed.Contains('\\') || trimmed.Contains('\r') || trimmed.Contains('\n'))
        {
            return false;
        }
        return true;
    }

    /// <summary>
    /// Deterministic FNV-1a 32-bit hash modulo bucketCount (unlike string.GetHashCode(), never randomized per process
    /// and never throws OverflowException on Math.Abs(int.MinValue)).
    /// </summary>
    public static int ComputeStableBucket(string? key, int bucketCount)
    {
        if (bucketCount <= 0) return 0;
        var text = (key ?? string.Empty).Trim().ToUpperInvariant();
        unchecked
        {
            uint hash = 2166136261u;
            foreach (byte b in Encoding.UTF8.GetBytes(text))
            {
                hash ^= b;
                hash *= 16777619u;
            }
            return (int)(hash % (uint)bucketCount);
        }
    }
}
