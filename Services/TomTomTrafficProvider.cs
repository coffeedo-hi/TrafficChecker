using System.Globalization;
using System.Net;
using System.Text.Json;
using TrafficChecker.Models;
using TrafficChecker.Security;

namespace TrafficChecker.Services;

public sealed class TomTomTrafficProvider : ITrafficProvider
{
    private readonly HttpClient _httpClient;

    public string ProviderName => "TomTom";

    public TomTomTrafficProvider(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? CreateSecureHttpClient();
    }

    public static HttpClient CreateSecureHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            SslOptions = new System.Net.Security.SslClientAuthenticationOptions
            {
                // Let Windows 10/11 SChannel negotiate the highest mutually supported TLS version (TLS 1.2/1.3)
                EnabledSslProtocols = System.Security.Authentication.SslProtocols.None
            },
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };

        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TrafficChecker/1.0");
        return client;
    }

    public async Task<GeoPoint> GeocodeAsync(string addressOrQuery, string apiKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("尚未設定 TomTom API Key。");
        }

        string safeQuery = SecurityGuard.SanitizeAddressInput(addressOrQuery);
        if (string.IsNullOrWhiteSpace(safeQuery))
        {
            throw new ArgumentException("地址不可為空。");
        }

        string url = $"https://api.tomtom.com/search/2/search/{Uri.EscapeDataString(safeQuery)}.json" +
                     $"?key={Uri.EscapeDataString(apiKey.Trim())}&countrySet=TW&language=zh-TW&limit=1";

        using HttpResponseMessage response = await _httpClient.GetAsync(url, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"TomTom 地址解析失敗 (HTTP {(int)response.StatusCode})", null, response.StatusCode);
        }

        string json = await response.Content.ReadAsStringAsync(cancellationToken);
        return ParseGeocodeJson(json, safeQuery);
    }

    public async Task<List<RouteOption>> GetRoutesAsync(GeoPoint origin, GeoPoint dest, TravelMode travelMode, string apiKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("尚未設定 TomTom API Key。");
        }

        if (!SecurityGuard.IsValidCoordinates(origin.Lat, origin.Lon) ||
            !SecurityGuard.IsValidCoordinates(dest.Lat, dest.Lon))
        {
            throw new ArgumentException("起訖點座標格式無效。");
        }

        string mode = travelMode == TravelMode.Motorcycle ? "motorcycle" : "car";
        string coords = string.Format(
            CultureInfo.InvariantCulture,
            "{0:F6},{1:F6}:{2:F6},{3:F6}",
            origin.Lat, origin.Lon, dest.Lat, dest.Lon);

        string url = $"https://api.tomtom.com/routing/1/calculateRoute/{coords}/json" +
                     $"?key={Uri.EscapeDataString(apiKey.Trim())}&traffic=true&travelMode={mode}&maxAlternatives=2&computeTravelTimeFor=all&sectionType=traffic&departAt=now";

        using HttpResponseMessage response = await _httpClient.GetAsync(url, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"TomTom 路況查詢失敗 (HTTP {(int)response.StatusCode})", null, response.StatusCode);
        }

        string json = await response.Content.ReadAsStringAsync(cancellationToken);
        return ParseRoutesJson(json, DateTimeOffset.Now);
    }

    public static GeoPoint ParseGeocodeJson(string json, string fallbackName)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out JsonElement results) || results.GetArrayLength() == 0)
        {
            throw new InvalidOperationException($"找不到「{fallbackName}」的座標位置。");
        }

        JsonElement first = results[0];
        JsonElement pos = first.GetProperty("position");
        double lat = pos.GetProperty("lat").GetDouble();
        double lon = pos.GetProperty("lon").GetDouble();

        string display = fallbackName;
        if (first.TryGetProperty("address", out JsonElement addr) &&
            addr.TryGetProperty("freeformAddress", out JsonElement freeform) &&
            !string.IsNullOrWhiteSpace(freeform.GetString()))
        {
            display = freeform.GetString()!;
        }

        return new GeoPoint { Lat = lat, Lon = lon, DisplayName = display };
    }

    public static List<RouteOption> ParseRoutesJson(string json, DateTimeOffset now)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("routes", out JsonElement routesEl) || routesEl.GetArrayLength() == 0)
        {
            throw new InvalidOperationException("TomTom 未回傳任何可行路線。");
        }

        var list = new List<RouteOption>();
        int idx = 0;

        foreach (JsonElement routeEl in routesEl.EnumerateArray())
        {
            idx++;
            JsonElement summary = routeEl.GetProperty("summary");

            int travelSec = summary.GetProperty("travelTimeInSeconds").GetInt32();
            int delaySec = summary.TryGetProperty("trafficDelayInSeconds", out JsonElement delayEl)
                ? delayEl.GetInt32()
                : 0;
            int freeFlowSec = summary.TryGetProperty("noTrafficTravelTimeInSeconds", out JsonElement noTrafficEl)
                ? noTrafficEl.GetInt32()
                : Math.Max(1, travelSec - delaySec);
            double distMeters = summary.GetProperty("lengthInMeters").GetDouble();

            DateTimeOffset arrival = now.AddSeconds(travelSec);
            if (summary.TryGetProperty("arrivalTime", out JsonElement arrivalEl) &&
                DateTimeOffset.TryParse(arrivalEl.GetString(), out DateTimeOffset parsedArrival))
            {
                arrival = parsedArrival.ToLocalTime();
            }

            CongestionLevel level = CongestionEvaluator.Evaluate(delaySec, freeFlowSec, hasLiveTraffic: true);
            string label = idx == 1 ? "建議路線" : $"替代路線 {idx - 1}";

            List<GeoPoint> pathPoints = ParseTomTomPoints(routeEl);
            List<TrafficSegment> congestedSegments = ParseTomTomTrafficSections(routeEl, pathPoints.Count);

            list.Add(new RouteOption
            {
                Index = idx,
                Label = label,
                TravelTimeSeconds = travelSec,
                FreeFlowTimeSeconds = freeFlowSec,
                TrafficDelaySeconds = delaySec,
                DistanceMeters = distMeters,
                EstimatedArrival = arrival,
                CongestionLevel = level,
                HasLiveTraffic = true,
                PathPoints = pathPoints,
                CongestedSegments = congestedSegments
            });

            if (list.Count >= 3)
            {
                break;
            }
        }

        return list;
    }

    private static List<GeoPoint> ParseTomTomPoints(JsonElement routeEl)
    {
        var points = new List<GeoPoint>();
        if (!routeEl.TryGetProperty("legs", out JsonElement legsEl))
        {
            return points;
        }

        foreach (JsonElement legEl in legsEl.EnumerateArray())
        {
            if (!legEl.TryGetProperty("points", out JsonElement ptsEl))
            {
                continue;
            }

            foreach (JsonElement pt in ptsEl.EnumerateArray())
            {
                if (pt.TryGetProperty("latitude", out JsonElement latEl) &&
                    pt.TryGetProperty("longitude", out JsonElement lonEl))
                {
                    points.Add(new GeoPoint { Lat = latEl.GetDouble(), Lon = lonEl.GetDouble() });
                }
            }
        }

        return points;
    }

    private static List<TrafficSegment> ParseTomTomTrafficSections(JsonElement routeEl, int pointCount)
    {
        var segments = new List<TrafficSegment>();
        if (pointCount < 2 || !routeEl.TryGetProperty("sections", out JsonElement sectionsEl))
        {
            return segments;
        }

        foreach (JsonElement sec in sectionsEl.EnumerateArray())
        {
            string? secType = sec.TryGetProperty("sectionType", out JsonElement typeEl) ? typeEl.GetString() : null;
            if (!string.Equals(secType, "TRAFFIC", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(secType, "JAM", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!sec.TryGetProperty("startPointIndex", out JsonElement startEl) ||
                !sec.TryGetProperty("endPointIndex", out JsonElement endEl))
            {
                continue;
            }

            int start = Math.Clamp(startEl.GetInt32(), 0, pointCount - 1);
            int end = Math.Clamp(endEl.GetInt32(), 0, pointCount - 1);
            if (end <= start)
            {
                continue;
            }

            string magnitude = string.Empty;
            if (sec.TryGetProperty("magnitudeOfDelay", out JsonElement magEl))
            {
                magnitude = magEl.ValueKind switch
                {
                    JsonValueKind.Number => magEl.GetInt32().ToString(CultureInfo.InvariantCulture),
                    JsonValueKind.String => (magEl.GetString() ?? string.Empty).ToUpperInvariant(),
                    _ => string.Empty
                };
            }

            CongestionLevel segLevel = magnitude switch
            {
                "MAJOR" or "UNDEFINED" or "4" or "3" => CongestionLevel.Congested,
                "MODERATE" or "MINOR" or "2" or "1" => CongestionLevel.Moderate,
                _ => string.Equals(secType, "JAM", StringComparison.OrdinalIgnoreCase)
                    ? CongestionLevel.Congested
                    : CongestionLevel.Moderate
            };

            segments.Add(new TrafficSegment
            {
                StartIndex = start,
                EndIndex = end,
                Level = segLevel
            });
        }

        return segments;
    }
}
