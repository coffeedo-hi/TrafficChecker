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

    public async Task<List<TrafficIncident>> GetIncidentsAsync(
        GeoPoint origin,
        GeoPoint dest,
        IReadOnlyList<GeoPoint> routePoints,
        string apiKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return [];
        }

        double minLat = Math.Min(origin.Lat, dest.Lat);
        double maxLat = Math.Max(origin.Lat, dest.Lat);
        double minLon = Math.Min(origin.Lon, dest.Lon);
        double maxLon = Math.Max(origin.Lon, dest.Lon);

        foreach (GeoPoint pt in routePoints)
        {
            if (pt.Lat < minLat) minLat = pt.Lat;
            if (pt.Lat > maxLat) maxLat = pt.Lat;
            if (pt.Lon < minLon) minLon = pt.Lon;
            if (pt.Lon > maxLon) maxLon = pt.Lon;
        }

        // Expand ~1.5 km margin and clamp span to stay well within TomTom 10,000 km² bbox limit
        const double margin = 0.015;
        const double maxHalfSpan = 0.35;
        double centerLat = (minLat + maxLat) / 2.0;
        double centerLon = (minLon + maxLon) / 2.0;

        minLat = Math.Clamp(Math.Max(minLat - margin, centerLat - maxHalfSpan), -85.0, 85.0);
        maxLat = Math.Clamp(Math.Min(maxLat + margin, centerLat + maxHalfSpan), -85.0, 85.0);
        minLon = Math.Clamp(Math.Max(minLon - margin, centerLon - maxHalfSpan), -180.0, 180.0);
        maxLon = Math.Clamp(Math.Min(maxLon + margin, centerLon + maxHalfSpan), -180.0, 180.0);

        string bbox = string.Format(
            CultureInfo.InvariantCulture,
            "{0:F5},{1:F5},{2:F5},{3:F5}",
            minLon, minLat, maxLon, maxLat);

        const string fields = "{incidents{type,geometry{type,coordinates},properties{iconCategory,magnitudeOfDelay,delay,from,to,roadNumbers,events{description,code,iconCategory}}}}";
        string url = $"https://api.tomtom.com/traffic/services/5/incidentDetails" +
                     $"?key={Uri.EscapeDataString(apiKey.Trim())}&bbox={bbox}&fields={Uri.EscapeDataString(fields)}&language=zh-TW&timeValidityFilter=present";

        try
        {
            using HttpResponseMessage response = await _httpClient.GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return [];
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken);
            return ParseIncidentsJson(json);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Incident retrieval is supplementary; never break primary route display
            return [];
        }
    }

    public static List<TrafficIncident> ParseIncidentsJson(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("incidents", out JsonElement incidentsEl) ||
            incidentsEl.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<TrafficIncident>();

        foreach (JsonElement incEl in incidentsEl.EnumerateArray())
        {
            if (!incEl.TryGetProperty("properties", out JsonElement props))
            {
                continue;
            }

            GeoPoint? location = ExtractIncidentCenter(incEl);
            if (location == null)
            {
                continue;
            }

            int iconCategory = ReadIntFlexible(props, "iconCategory");
            int magnitude = ReadIntFlexible(props, "magnitudeOfDelay");
            int delaySec = ReadIntFlexible(props, "delay");

            string from = props.TryGetProperty("from", out JsonElement fromEl) ? (fromEl.GetString() ?? string.Empty).Trim() : string.Empty;
            string to = props.TryGetProperty("to", out JsonElement toEl) ? (toEl.GetString() ?? string.Empty).Trim() : string.Empty;

            string roadPrefix = string.Empty;
            if (props.TryGetProperty("roadNumbers", out JsonElement roadsEl) &&
                roadsEl.ValueKind == JsonValueKind.Array &&
                roadsEl.GetArrayLength() > 0)
            {
                string? firstRoad = roadsEl[0].GetString();
                if (!string.IsNullOrWhiteSpace(firstRoad))
                {
                    roadPrefix = $"[{firstRoad}] ";
                }
            }

            string roadLocation = (!string.IsNullOrEmpty(from), !string.IsNullOrEmpty(to)) switch
            {
                (true, true) => $"{roadPrefix}{from} → {to}",
                (true, false) => $"{roadPrefix}{from}",
                (false, true) => $"{roadPrefix}{to}",
                _ => string.IsNullOrEmpty(roadPrefix) ? "沿線周邊路段" : roadPrefix.Trim()
            };

            string description = string.Empty;
            if (props.TryGetProperty("events", out JsonElement eventsEl) &&
                eventsEl.ValueKind == JsonValueKind.Array)
            {
                var descriptions = new List<string>();
                foreach (JsonElement ev in eventsEl.EnumerateArray())
                {
                    if (ev.TryGetProperty("description", out JsonElement descEl) &&
                        !string.IsNullOrWhiteSpace(descEl.GetString()))
                    {
                        descriptions.Add(descEl.GetString()!.Trim());
                    }

                    if (iconCategory == 0)
                    {
                        iconCategory = ReadIntFlexible(ev, "iconCategory");
                    }
                }
                description = string.Join("；", descriptions.Distinct());
            }

            var (catName, shortBadge) = MapIncidentCategory(iconCategory);
            if (string.IsNullOrWhiteSpace(description))
            {
                description = catName;
            }

            CongestionLevel severity = magnitude switch
            {
                >= 3 => CongestionLevel.Congested,
                2 => CongestionLevel.Moderate,
                _ => (iconCategory is 1 or 8) ? CongestionLevel.Congested : CongestionLevel.Moderate
            };

            list.Add(new TrafficIncident
            {
                IconCategory = iconCategory,
                CategoryName = catName,
                ShortBadge = shortBadge,
                Description = description,
                RoadLocation = roadLocation,
                DelaySeconds = Math.Max(0, delaySec),
                Severity = severity,
                Location = location
            });
        }

        return list
            .OrderByDescending(i => i.Severity == CongestionLevel.Congested)
            .ThenByDescending(i => i.IconCategory is 1 or 8 or 7)
            .ThenByDescending(i => i.DelaySeconds)
            .Take(30)
            .ToList();
    }

    private static GeoPoint? ExtractIncidentCenter(JsonElement incEl)
    {
        if (!incEl.TryGetProperty("geometry", out JsonElement geomEl) ||
            !geomEl.TryGetProperty("coordinates", out JsonElement coordsEl) ||
            coordsEl.ValueKind != JsonValueKind.Array ||
            coordsEl.GetArrayLength() == 0)
        {
            return null;
        }

        string? geomType = geomEl.TryGetProperty("type", out JsonElement typeEl) ? typeEl.GetString() : null;
        if (string.Equals(geomType, "Point", StringComparison.OrdinalIgnoreCase) && coordsEl.GetArrayLength() >= 2)
        {
            double lon = coordsEl[0].GetDouble();
            double lat = coordsEl[1].GetDouble();
            return SecurityGuard.IsValidCoordinates(lat, lon) ? new GeoPoint { Lat = lat, Lon = lon } : null;
        }

        if (string.Equals(geomType, "LineString", StringComparison.OrdinalIgnoreCase))
        {
            int mid = coordsEl.GetArrayLength() / 2;
            JsonElement pair = coordsEl[mid];
            if (pair.ValueKind == JsonValueKind.Array && pair.GetArrayLength() >= 2)
            {
                double lon = pair[0].GetDouble();
                double lat = pair[1].GetDouble();
                return SecurityGuard.IsValidCoordinates(lat, lon) ? new GeoPoint { Lat = lat, Lon = lon } : null;
            }
        }

        return null;
    }

    private static int ReadIntFlexible(JsonElement obj, string propName)
    {
        if (!obj.TryGetProperty(propName, out JsonElement el))
        {
            return 0;
        }

        return el.ValueKind switch
        {
            JsonValueKind.Number => (int)Math.Round(el.GetDouble()),
            JsonValueKind.String when int.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) => v,
            _ => 0
        };
    }

    private static (string Name, string Badge) MapIncidentCategory(int iconCategory) => iconCategory switch
    {
        1 => ("💥 車禍事故", "禍"),
        2 => ("🌫️ 濃霧低能見度", "霧"),
        3 => ("⚠️ 危險路況", "警"),
        4 => ("🌧️ 大雨積水", "雨"),
        5 => ("❄️ 路面結冰", "冰"),
        6 => ("🚗 嚴重壅塞", "塞"),
        7 => ("🚧 車道封閉", "閉"),
        8 => ("⛔ 道路封閉", "封"),
        9 => ("🏗️ 道路施工", "工"),
        10 => ("💨 強風警示", "風"),
        11 => ("🌊 道路積水", "水"),
        14 => ("🔧 故障車輛", "障"),
        _ => ("⚠️ 交通事件", "!")
    };
}
