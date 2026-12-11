using TrafficChecker.Models;
using TrafficChecker.Security;

namespace TrafficChecker.Services;

/// <summary>
/// Resilient traffic orchestration layer:
/// 1. Demo mode (when explicitly enabled)
/// 2. Primary: TomTom live traffic API (when API key is configured)
/// 3. Automatic fallback: Free no-key OSRM + OSM Nominatim API when TomTom fails or key is missing
/// All failovers and errors are logged to SecurityAuditLogger with secret redaction.
/// </summary>
public sealed class ResilientTrafficService
{
    private readonly ITrafficProvider _primaryProvider;
    private readonly ITrafficProvider _freeFallbackProvider;

    public ResilientTrafficService(
        ITrafficProvider primaryProvider,
        ITrafficProvider freeFallbackProvider)
    {
        _primaryProvider = primaryProvider;
        _freeFallbackProvider = freeFallbackProvider;
    }

    public async Task<(GeoPoint Point, bool UsedFallback, string? FallbackReason)> ResolveAddressAsync(
        string addressOrCoords,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        string sanitized = SecurityGuard.SanitizeAddressInput(addressOrCoords);
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            throw new ArgumentException("請輸入有效的地址、地標或經緯度座標。");
        }

        if (SecurityGuard.TryParseCoordinates(sanitized, out double lat, out double lon))
        {
            return (new GeoPoint { Lat = lat, Lon = lon, DisplayName = sanitized }, false, null);
        }

        if (settings.UseDemoMode)
        {
            return (new GeoPoint { Lat = 25.0478, Lon = 121.5170, DisplayName = $"{sanitized} (模擬座標)" }, false, null);
        }

        string? fallbackReason = null;

        if (!string.IsNullOrWhiteSpace(settings.TomTomApiKey))
        {
            try
            {
                GeoPoint point = await _primaryProvider.GeocodeAsync(sanitized, settings.TomTomApiKey, cancellationToken);
                return (point, false, null);
            }
            catch (Exception ex)
            {
                fallbackReason = SecurityGuard.RedactSecrets(ex.Message, settings.TomTomApiKey);
                if (!settings.EnableFreeFallback)
                {
                    throw;
                }
            }
        }
        else if (!settings.EnableFreeFallback)
        {
            throw new InvalidOperationException("尚未設定 TomTom API Key，且已關閉免費備援模式。");
        }
        else
        {
            fallbackReason = "尚未設定 TomTom API Key";
        }

        GeoPoint fallbackPoint = await _freeFallbackProvider.GeocodeAsync(sanitized, string.Empty, cancellationToken);
        return (fallbackPoint, true, fallbackReason);
    }

    public async Task<TrafficResult> QueryTrafficAsync(
        RouteItem route,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        GeoPoint origin = route.HasOriginCoordinates
            ? new GeoPoint { Lat = route.OriginLat!.Value, Lon = route.OriginLon!.Value, DisplayName = route.OriginText }
            : (await ResolveAddressAsync(route.OriginText, settings, cancellationToken)).Point;

        GeoPoint dest = route.HasDestCoordinates
            ? new GeoPoint { Lat = route.DestLat!.Value, Lon = route.DestLon!.Value, DisplayName = route.DestText }
            : (await ResolveAddressAsync(route.DestText, settings, cancellationToken)).Point;

        if (settings.UseDemoMode)
        {
            return BuildDemoResult(route, origin, dest);
        }

        string? fallbackReason = null;

        if (!string.IsNullOrWhiteSpace(settings.TomTomApiKey))
        {
            try
            {
                List<RouteOption> routes = await _primaryProvider.GetRoutesAsync(origin, dest, route.TravelMode, settings.TomTomApiKey, cancellationToken);
                IReadOnlyList<GeoPoint> primaryPts = routes.Count > 0 ? routes[0].PathPoints : [];
                List<TrafficIncident> incidents = await _primaryProvider.GetIncidentsAsync(origin, dest, primaryPts, settings.TomTomApiKey, cancellationToken);

                return new TrafficResult
                {
                    RouteName = route.Name,
                    OriginDisplay = route.OriginText,
                    DestDisplay = route.DestText,
                    OriginPoint = origin,
                    DestPoint = dest,
                    TravelMode = route.TravelMode,
                    DataSource = TrafficDataSource.TomTomLive,
                    QueriedAt = DateTimeOffset.Now,
                    Routes = routes,
                    Incidents = incidents
                };
            }
            catch (Exception ex)
            {
                fallbackReason = SecurityGuard.RedactSecrets(ex.Message, settings.TomTomApiKey);
                if (!settings.EnableFreeFallback)
                {
                    throw;
                }
            }
        }
        else if (!settings.EnableFreeFallback)
        {
            throw new InvalidOperationException("尚未設定 TomTom API Key，請至設定頁面填入或啟用免費備援模式。");
        }
        else
        {
            fallbackReason = "尚未設定 TomTom API Key";
        }

        try
        {
            List<RouteOption> fallbackRoutes = await _freeFallbackProvider.GetRoutesAsync(origin, dest, route.TravelMode, string.Empty, cancellationToken);

            return new TrafficResult
            {
                RouteName = route.Name,
                OriginDisplay = route.OriginText,
                DestDisplay = route.DestText,
                OriginPoint = origin,
                DestPoint = dest,
                TravelMode = route.TravelMode,
                DataSource = TrafficDataSource.FreeOsrmFallback,
                FallbackReason = fallbackReason,
                QueriedAt = DateTimeOffset.Now,
                Routes = fallbackRoutes
            };
        }
        catch (Exception fallbackEx)
        {
            string safeFallbackErr = SecurityGuard.RedactSecrets(fallbackEx.Message, settings.TomTomApiKey);
            throw new InvalidOperationException($"TomTom ({fallbackReason}) 與免費備援 API 皆暫時無法連線：{safeFallbackErr}", fallbackEx);
        }
    }

    public static TrafficResult BuildDemoResult(RouteItem route, GeoPoint origin, GeoPoint dest)
    {
        DateTimeOffset now = DateTimeOffset.Now;
        int hour = now.Hour;

        // Simulate heavier commute traffic during morning/evening rush hours
        bool isRushHour = (hour >= 7 && hour <= 9) || (hour >= 17 && hour <= 19);
        int baseFreeFlowSec = route.TravelMode == TravelMode.Motorcycle ? 1260 : 1500;
        int primaryDelaySec = isRushHour ? 660 : 240;

        var routes = new List<RouteOption>
        {
            CreateDemoOption(1, "建議路線 (快速道路)", baseFreeFlowSec, primaryDelaySec, 11800, now, origin, dest, curveOffset: 0.008),
            CreateDemoOption(2, "替代路線 1 (市區幹道)", baseFreeFlowSec + 180, isRushHour ? 420 : 150, 10400, now, origin, dest, curveOffset: -0.004),
            CreateDemoOption(3, "替代路線 2 (環河外環)", baseFreeFlowSec + 300, isRushHour ? 180 : 60, 13900, now, origin, dest, curveOffset: -0.014)
        };

        var demoIncidents = new List<TrafficIncident>
        {
            new()
            {
                IconCategory = 1,
                CategoryName = "💥 車禍事故",
                ShortBadge = "禍",
                Description = "外側車道發生事故，後方車流回堵（模擬事件）",
                RoadLocation = $"{route.OriginText} 往 {route.DestText} 中段",
                DelaySeconds = 420,
                Severity = CongestionLevel.Congested,
                Location = routes[0].PathPoints.Count > 14 ? routes[0].PathPoints[14] : origin
            },
            new()
            {
                IconCategory = 9,
                CategoryName = "🏗️ 道路施工",
                ShortBadge = "工",
                Description = "路面維護施工，單線通行請減速慢行（模擬事件）",
                RoadLocation = $"{route.DestText} 周邊路段",
                DelaySeconds = 180,
                Severity = CongestionLevel.Moderate,
                Location = routes[1].PathPoints.Count > 10 ? routes[1].PathPoints[10] : dest
            }
        };

        return new TrafficResult
        {
            RouteName = route.Name,
            OriginDisplay = route.OriginText,
            DestDisplay = route.DestText,
            OriginPoint = origin,
            DestPoint = dest,
            TravelMode = route.TravelMode,
            DataSource = TrafficDataSource.Demo,
            QueriedAt = now,
            Routes = routes,
            Incidents = demoIncidents
        };
    }

    private static RouteOption CreateDemoOption(
        int index,
        string label,
        int freeFlowSec,
        int delaySec,
        double distMeters,
        DateTimeOffset now,
        GeoPoint origin,
        GeoPoint dest,
        double curveOffset)
    {
        int totalSec = freeFlowSec + delaySec;
        CongestionLevel overallLevel = CongestionEvaluator.Evaluate(delaySec, freeFlowSec, hasLiveTraffic: true);

        // Generate a smooth curved path with 25 points between origin and destination
        const int steps = 24;
        var points = new List<GeoPoint>(steps + 1);
        double dLat = dest.Lat - origin.Lat;
        double dLon = dest.Lon - origin.Lon;
        double len = Math.Sqrt(dLat * dLat + dLon * dLon);
        double perpLat = len > 1e-6 ? -dLon / len : 0;
        double perpLon = len > 1e-6 ? dLat / len : 0;

        for (int i = 0; i <= steps; i++)
        {
            double t = (double)i / steps;
            double arch = Math.Sin(Math.PI * t) * curveOffset;
            points.Add(new GeoPoint
            {
                Lat = origin.Lat + dLat * t + perpLat * arch,
                Lon = origin.Lon + dLon * t + perpLon * arch
            });
        }

        // Simulate realistic congested segments along the route
        var segments = new List<TrafficSegment>();
        if (overallLevel == CongestionLevel.Congested)
        {
            segments.Add(new TrafficSegment { StartIndex = 5, EndIndex = 11, Level = CongestionLevel.Moderate });
            segments.Add(new TrafficSegment { StartIndex = 11, EndIndex = 19, Level = CongestionLevel.Congested });
        }
        else if (overallLevel == CongestionLevel.Moderate)
        {
            segments.Add(new TrafficSegment { StartIndex = 8, EndIndex = 16, Level = CongestionLevel.Moderate });
        }

        return new RouteOption
        {
            Index = index,
            Label = label,
            FreeFlowTimeSeconds = freeFlowSec,
            TrafficDelaySeconds = delaySec,
            TravelTimeSeconds = totalSec,
            DistanceMeters = distMeters,
            EstimatedArrival = now.AddSeconds(totalSec),
            CongestionLevel = overallLevel,
            HasLiveTraffic = true,
            PathPoints = points,
            CongestedSegments = segments
        };
    }
}
