using System.Globalization;
using System.Text.Json;
using TrafficChecker.Models;
using TrafficChecker.Security;

namespace TrafficChecker.Services;

/// <summary>
/// Free, no-API-key provider using:
/// - Routing: BRouter HTTPS (primary, supports 3 alternatives + full road geometry) with OSRM HTTPS fallback
/// - Geocoding: OpenStreetMap Nominatim HTTPS with Komoot Photon HTTPS fallback
/// </summary>
public sealed class OsrmNominatimProvider : ITrafficProvider
{
    private readonly HttpClient _httpClient;

    public string ProviderName => "免費備援 (BRouter/OSM)";

    public OsrmNominatimProvider(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? TomTomTrafficProvider.CreateSecureHttpClient();
    }

    public async Task<GeoPoint> GeocodeAsync(string addressOrQuery, string apiKey, CancellationToken cancellationToken = default)
    {
        string safeQuery = SecurityGuard.SanitizeAddressInput(addressOrQuery);
        if (string.IsNullOrWhiteSpace(safeQuery))
        {
            throw new ArgumentException("地址不可為空。");
        }

        // 1. Primary free geocoder: OSM Nominatim
        try
        {
            string url = $"https://nominatim.openstreetmap.org/search?q={Uri.EscapeDataString(safeQuery)}&format=json&countrycodes=tw&limit=1";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("TrafficChecker/1.0 (Windows Desktop Commute App)");
            request.Headers.AcceptLanguage.ParseAdd("zh-TW,zh;q=0.9");

            using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                string json = await response.Content.ReadAsStringAsync(cancellationToken);
                return ParseNominatimJson(json, safeQuery);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fall through to Photon
        }

        // 2. Backup free geocoder: Photon (Komoot)
        string photonUrl = $"https://photon.komoot.io/api/?q={Uri.EscapeDataString(safeQuery)}&limit=1";
        using var photonReq = new HttpRequestMessage(HttpMethod.Get, photonUrl);
        photonReq.Headers.UserAgent.ParseAdd("TrafficChecker/1.0 (Windows Desktop Commute App)");

        using HttpResponseMessage photonResp = await _httpClient.SendAsync(photonReq, cancellationToken);
        if (!photonResp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"免費地址解析失敗 (HTTP {(int)photonResp.StatusCode})", null, photonResp.StatusCode);
        }

        string photonJson = await photonResp.Content.ReadAsStringAsync(cancellationToken);
        return ParsePhotonJson(photonJson, safeQuery);
    }

    public async Task<List<RouteOption>> GetRoutesAsync(GeoPoint origin, GeoPoint dest, TravelMode travelMode, string apiKey, CancellationToken cancellationToken = default)
    {
        if (!SecurityGuard.IsValidCoordinates(origin.Lat, origin.Lon) ||
            !SecurityGuard.IsValidCoordinates(dest.Lat, dest.Lon))
        {
            throw new ArgumentException("起訖點座標格式無效。");
        }

        // 1. Primary free HTTPS router: BRouter (supports up to 3 alternative routes over TLS 1.2)
        Exception? lastException = null;
        try
        {
            List<RouteOption> brouterRoutes = await QueryBRouterAlternativesAsync(origin, dest, cancellationToken);
            if (brouterRoutes.Count > 0)
            {
                return brouterRoutes;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            lastException = ex;
        }

        // 2. Secondary free HTTPS router: OSRM public mirrors
        string coords = string.Format(
            CultureInfo.InvariantCulture,
            "{0:F6},{1:F6};{2:F6},{3:F6}",
            origin.Lon, origin.Lat, dest.Lon, dest.Lat);

        string[] candidateUrls =
        [
            $"https://router.project-osrm.org/route/v1/driving/{coords}?overview=full&geometries=geojson&alternatives=true",
            $"https://routing.openstreetmap.de/routed-car/route/v1/driving/{coords}?overview=full&geometries=geojson&alternatives=true"
        ];

        foreach (string url in candidateUrls)
        {
            try
            {
                using HttpResponseMessage response = await _httpClient.GetAsync(url, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    lastException = new HttpRequestException($"OSRM 免費備援路線查詢失敗 (HTTP {(int)response.StatusCode})", null, response.StatusCode);
                    continue;
                }

                string json = await response.Content.ReadAsStringAsync(cancellationToken);
                return ParseOsrmJson(json, DateTimeOffset.Now);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastException = ex;
            }
        }

        throw lastException ?? new HttpRequestException("免費備援路線伺服器皆暫時無法連線。");
    }

    private async Task<List<RouteOption>> QueryBRouterAlternativesAsync(GeoPoint origin, GeoPoint dest, CancellationToken cancellationToken)
    {
        string lonlats = string.Format(
            CultureInfo.InvariantCulture,
            "{0:F6},{1:F6}|{2:F6},{3:F6}",
            origin.Lon, origin.Lat, dest.Lon, dest.Lat);

        DateTimeOffset now = DateTimeOffset.Now;
        Task<RouteOption?>[] tasks = new[] { 0, 1, 2 }
            .Select(altIdx => FetchSingleBRouterRouteAsync(lonlats, altIdx, now, cancellationToken))
            .ToArray();

        RouteOption?[] results = await Task.WhenAll(tasks);

        var routes = new List<RouteOption>();
        var seenSignatures = new HashSet<string>();

        foreach (RouteOption? opt in results)
        {
            if (opt == null)
            {
                continue;
            }

            // Deduplicate identical alternative routes
            string sig = $"{opt.TravelTimeSeconds}:{Math.Round(opt.DistanceMeters / 50.0)}";
            if (!seenSignatures.Add(sig))
            {
                continue;
            }

            int idx = routes.Count + 1;
            routes.Add(new RouteOption
            {
                Index = idx,
                Label = idx == 1 ? "免費建議路線 (基準)" : $"免費替代路線 {idx - 1}",
                TravelTimeSeconds = opt.TravelTimeSeconds,
                FreeFlowTimeSeconds = opt.FreeFlowTimeSeconds,
                TrafficDelaySeconds = 0,
                DistanceMeters = opt.DistanceMeters,
                EstimatedArrival = opt.EstimatedArrival,
                CongestionLevel = CongestionLevel.FallbackBaseline,
                HasLiveTraffic = false,
                PathPoints = opt.PathPoints
            });
        }

        return routes;
    }

    private async Task<RouteOption?> FetchSingleBRouterRouteAsync(string lonlats, int altIdx, DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            string url = $"https://brouter.de/brouter?lonlats={lonlats}&profile=car-fast&alternativeidx={altIdx}&format=geojson";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("TrafficChecker/1.0 (Windows Desktop Commute App)");

            using HttpResponseMessage resp = await _httpClient.SendAsync(req, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            string json = await resp.Content.ReadAsStringAsync(cancellationToken);
            return ParseBRouterGeoJson(json, altIdx + 1, now);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    public static RouteOption ParseBRouterGeoJson(string json, int index, DateTimeOffset now)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("features", out JsonElement features) || features.GetArrayLength() == 0)
        {
            throw new InvalidOperationException("BRouter 未回傳任何路線。");
        }

        JsonElement feat = features[0];
        JsonElement props = feat.GetProperty("properties");

        int totalSec = ParseNumericProperty(props, "total-time");
        double trackMeters = ParseDoubleProperty(props, "track-length");
        List<GeoPoint> pathPoints = ParseGeoJsonLineCoordinates(feat);

        if (totalSec <= 0)
        {
            // Fallback estimate at 35 km/h if total-time is absent
            totalSec = Math.Max(60, (int)Math.Round(trackMeters / (35_000.0 / 3600.0)));
        }

        return new RouteOption
        {
            Index = index,
            Label = index == 1 ? "免費建議路線 (基準)" : $"免費替代路線 {index - 1}",
            TravelTimeSeconds = totalSec,
            FreeFlowTimeSeconds = totalSec,
            TrafficDelaySeconds = 0,
            DistanceMeters = trackMeters,
            EstimatedArrival = now.AddSeconds(totalSec),
            CongestionLevel = CongestionLevel.FallbackBaseline,
            HasLiveTraffic = false,
            PathPoints = pathPoints
        };
    }

    public static GeoPoint ParsePhotonJson(string json, string fallbackName)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("features", out JsonElement features) || features.GetArrayLength() == 0)
        {
            throw new InvalidOperationException($"免費備援 (Photon) 找不到「{fallbackName}」的座標。");
        }

        JsonElement first = features[0];
        JsonElement coords = first.GetProperty("geometry").GetProperty("coordinates");
        double lon = coords[0].GetDouble();
        double lat = coords[1].GetDouble();

        if (!SecurityGuard.IsValidCoordinates(lat, lon))
        {
            throw new InvalidOperationException("Photon 回傳的座標無效。");
        }

        string display = fallbackName;
        if (first.TryGetProperty("properties", out JsonElement props) &&
            props.TryGetProperty("name", out JsonElement nameEl) &&
            !string.IsNullOrWhiteSpace(nameEl.GetString()))
        {
            display = nameEl.GetString()!;
        }

        return new GeoPoint { Lat = lat, Lon = lon, DisplayName = display };
    }

    public static GeoPoint ParseNominatimJson(string json, string fallbackName)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
        {
            throw new InvalidOperationException($"免費備援 (Nominatim) 找不到「{fallbackName}」的座標。");
        }

        JsonElement first = doc.RootElement[0];
        string latStr = first.GetProperty("lat").GetString() ?? string.Empty;
        string lonStr = first.GetProperty("lon").GetString() ?? string.Empty;

        if (!double.TryParse(latStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) ||
            !double.TryParse(lonStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double lon) ||
            !SecurityGuard.IsValidCoordinates(lat, lon))
        {
            throw new InvalidOperationException("免費備援回傳的座標格式無效。");
        }

        string display = first.TryGetProperty("display_name", out JsonElement dispEl) && !string.IsNullOrWhiteSpace(dispEl.GetString())
            ? dispEl.GetString()!
            : fallbackName;

        return new GeoPoint { Lat = lat, Lon = lon, DisplayName = display };
    }

    public static List<RouteOption> ParseOsrmJson(string json, DateTimeOffset now)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("routes", out JsonElement routesEl) || routesEl.GetArrayLength() == 0)
        {
            throw new InvalidOperationException("OSRM 免費備援未回傳任何可行路線。");
        }

        var list = new List<RouteOption>();
        int idx = 0;

        foreach (JsonElement routeEl in routesEl.EnumerateArray())
        {
            idx++;
            int durationSec = (int)Math.Round(routeEl.GetProperty("duration").GetDouble());
            double distMeters = routeEl.GetProperty("distance").GetDouble();

            string label = idx == 1 ? "免費建議路線 (基準)" : $"免費替代路線 {idx - 1}";
            List<GeoPoint> pathPoints = ParseGeoJsonLineCoordinates(routeEl);

            list.Add(new RouteOption
            {
                Index = idx,
                Label = label,
                TravelTimeSeconds = durationSec,
                FreeFlowTimeSeconds = durationSec,
                TrafficDelaySeconds = 0,
                DistanceMeters = distMeters,
                EstimatedArrival = now.AddSeconds(durationSec),
                CongestionLevel = CongestionLevel.FallbackBaseline,
                HasLiveTraffic = false,
                PathPoints = pathPoints
            });

            if (list.Count >= 3)
            {
                break;
            }
        }

        return list;
    }

    private static int ParseNumericProperty(JsonElement obj, string propName)
    {
        if (!obj.TryGetProperty(propName, out JsonElement el))
        {
            return 0;
        }

        return el.ValueKind switch
        {
            JsonValueKind.Number => (int)Math.Round(el.GetDouble()),
            JsonValueKind.String when double.TryParse(el.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) => (int)Math.Round(v),
            _ => 0
        };
    }

    private static double ParseDoubleProperty(JsonElement obj, string propName)
    {
        if (!obj.TryGetProperty(propName, out JsonElement el))
        {
            return 0;
        }

        return el.ValueKind switch
        {
            JsonValueKind.Number => el.GetDouble(),
            JsonValueKind.String when double.TryParse(el.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) => v,
            _ => 0
        };
    }

    private static List<GeoPoint> ParseGeoJsonLineCoordinates(JsonElement containerEl)
    {
        var points = new List<GeoPoint>();
        if (!containerEl.TryGetProperty("geometry", out JsonElement geomEl) ||
            !geomEl.TryGetProperty("coordinates", out JsonElement coordsEl) ||
            coordsEl.ValueKind != JsonValueKind.Array)
        {
            return points;
        }

        foreach (JsonElement pair in coordsEl.EnumerateArray())
        {
            if (pair.ValueKind == JsonValueKind.Array && pair.GetArrayLength() >= 2)
            {
                // GeoJSON order is [longitude, latitude(, elevation)]
                double lon = pair[0].GetDouble();
                double lat = pair[1].GetDouble();
                if (SecurityGuard.IsValidCoordinates(lat, lon))
                {
                    points.Add(new GeoPoint { Lat = lat, Lon = lon });
                }
            }
        }

        return points;
    }
}
