using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TrafficChecker.Models;

namespace TrafficChecker.Security;

public static partial class SecurityGuard
{
    private const int MaxAddressLength = 200;

    private static readonly HashSet<string> AllowedExternalHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "www.google.com",
        "developer.tomtom.com"
    };

    [GeneratedRegex(@"([?&](?:key|apikey|api_key|token|secret)=)([^&\s]+)", RegexOptions.IgnoreCase)]
    private static partial Regex QuerySecretRegex();

    /// <summary>
    /// Redacts API keys and secret query parameters so they never leak to logs or UI messages.
    /// </summary>
    public static string RedactSecrets(string? input, params string?[] knownSecrets)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        string result = QuerySecretRegex().Replace(input, "$1***REDACTED***");

        foreach (string? secret in knownSecrets)
        {
            if (!string.IsNullOrWhiteSpace(secret) && secret.Trim().Length >= 4)
            {
                result = result.Replace(secret.Trim(), "***REDACTED***", StringComparison.Ordinal);
            }
        }

        return result;
    }

    /// <summary>
    /// Validates and sanitizes user-entered address text by stripping control characters and enforcing max length.
    /// </summary>
    public static string SanitizeAddressInput(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(Math.Min(input.Length, MaxAddressLength));
        foreach (char c in input.Trim())
        {
            if (!char.IsControl(c))
            {
                sb.Append(c);
                if (sb.Length >= MaxAddressLength)
                {
                    break;
                }
            }
        }

        return sb.ToString().Trim();
    }

    /// <summary>
    /// Strictly validates geographic coordinates (latitude -90..90, longitude -180..180).
    /// </summary>
    public static bool IsValidCoordinates(double lat, double lon)
    {
        return !double.IsNaN(lat) && !double.IsInfinity(lat)
            && !double.IsNaN(lon) && !double.IsInfinity(lon)
            && lat >= -90.0 && lat <= 90.0
            && lon >= -180.0 && lon <= 180.0;
    }

    /// <summary>
    /// Parses a "lat,lon" coordinate pair strictly using invariant culture.
    /// </summary>
    public static bool TryParseCoordinates(string? input, out double lat, out double lon)
    {
        lat = 0;
        lon = 0;

        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string[] parts = input.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 2)
        {
            return false;
        }

        if (double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedLat) &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedLon) &&
            IsValidCoordinates(parsedLat, parsedLon))
        {
            lat = parsedLat;
            lon = parsedLon;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Enforces HTTPS-only and strict host allowlist before launching an external browser URL.
    /// </summary>
    public static bool IsAllowedExternalUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        return AllowedExternalHosts.Contains(uri.Host);
    }

    public static string BuildSafeGoogleMapsUrl(GeoPoint origin, GeoPoint dest, TravelMode mode)
    {
        if (!IsValidCoordinates(origin.Lat, origin.Lon) || !IsValidCoordinates(dest.Lat, dest.Lon))
        {
            throw new ArgumentException("座標數值超出有效範圍。");
        }

        string o = $"{origin.Lat.ToString("F6", CultureInfo.InvariantCulture)},{origin.Lon.ToString("F6", CultureInfo.InvariantCulture)}";
        string d = $"{dest.Lat.ToString("F6", CultureInfo.InvariantCulture)},{dest.Lon.ToString("F6", CultureInfo.InvariantCulture)}";
        string travelMode = mode == TravelMode.Motorcycle ? "two-wheeler" : "driving";

        return $"https://www.google.com/maps/dir/?api=1&origin={Uri.EscapeDataString(o)}&destination={Uri.EscapeDataString(d)}&travelmode={travelMode}";
    }
}
