using System.Net;
using TrafficChecker.Models;
using TrafficChecker.Security;
using TrafficChecker.Services;
using Xunit;

namespace TrafficChecker.Tests;

public class ResilientFallbackTests
{
    private sealed class FakeProvider : ITrafficProvider
    {
        public string ProviderName { get; init; } = "Fake";
        public Exception? ThrowOnRoutes { get; init; }
        public List<RouteOption> RoutesToReturn { get; init; } = [];

        public Task<GeoPoint> GeocodeAsync(string addressOrQuery, string apiKey, CancellationToken cancellationToken = default)
        {
            if (ThrowOnRoutes != null)
            {
                throw ThrowOnRoutes;
            }

            return Task.FromResult(new GeoPoint { Lat = 25.05, Lon = 121.52, DisplayName = addressOrQuery });
        }

        public Task<List<RouteOption>> GetRoutesAsync(GeoPoint origin, GeoPoint dest, TravelMode travelMode, string apiKey, CancellationToken cancellationToken = default)
        {
            if (ThrowOnRoutes != null)
            {
                throw ThrowOnRoutes;
            }

            return Task.FromResult(RoutesToReturn);
        }
    }

    [Fact]
    public async Task QueryTrafficAsync_WhenTomTomFailsWith429_AutomaticallyFallsBackToFreeApi()
    {
        const string secretKey = "TOMTOM_EXHAUSTED_KEY_999";

        var settings = new AppSettings
        {
            TomTomApiKey = secretKey,
            EnableFreeFallback = true,
            UseDemoMode = false
        };

        var primary = new FakeProvider
        {
            ProviderName = "TomTom",
            ThrowOnRoutes = new HttpRequestException($"HTTP 429 quota exceeded for key={secretKey}", null, HttpStatusCode.TooManyRequests)
        };

        var freeFallback = new FakeProvider
        {
            ProviderName = "OSRM+Nominatim",
            RoutesToReturn =
            [
                new RouteOption
                {
                    Index = 1,
                    Label = "備援建議路線 (基準)",
                    TravelTimeSeconds = 1200,
                    FreeFlowTimeSeconds = 1200,
                    TrafficDelaySeconds = 0,
                    DistanceMeters = 10500,
                    EstimatedArrival = DateTimeOffset.Now.AddMinutes(20),
                    CongestionLevel = CongestionLevel.FallbackBaseline,
                    HasLiveTraffic = false
                }
            ]
        };

        var service = new ResilientTrafficService(primary, freeFallback);

        var route = new RouteItem
        {
            Name = "上班",
            OriginText = "台北車站",
            OriginLat = 25.0478,
            OriginLon = 121.5170,
            DestText = "內湖科學園區",
            DestLat = 25.0797,
            DestLon = 121.5753,
            TravelMode = TravelMode.Car
        };

        TrafficResult result = await service.QueryTrafficAsync(route, settings);

        Assert.Equal(TrafficDataSource.FreeOsrmFallback, result.DataSource);
        Assert.Single(result.Routes);
        Assert.Equal(CongestionLevel.FallbackBaseline, result.PrimaryRoute!.CongestionLevel);
        Assert.DoesNotContain(secretKey, result.FallbackReason ?? string.Empty);
    }

    [Fact]
    public void TomTomAndOsrmParsers_ParseValidJsonCorrectly()
    {
        const string tomtomJson = """
        {
          "routes": [
            {
              "summary": {
                "lengthInMeters": 12400,
                "travelTimeInSeconds": 1800,
                "trafficDelayInSeconds": 420,
                "noTrafficTravelTimeInSeconds": 1380
              },
              "legs": [
                {
                  "points": [
                    { "latitude": 25.0478, "longitude": 121.5170 },
                    { "latitude": 25.0600, "longitude": 121.5400 },
                    { "latitude": 25.0797, "longitude": 121.5753 }
                  ]
                }
              ],
              "sections": [
                {
                  "startPointIndex": 0,
                  "endPointIndex": 1,
                  "sectionType": "TRAFFIC",
                  "magnitudeOfDelay": 2
                },
                {
                  "startPointIndex": 1,
                  "endPointIndex": 2,
                  "sectionType": "TRAFFIC",
                  "magnitudeOfDelay": 3
                }
              ]
            }
          ]
        }
        """;

        List<RouteOption> ttRoutes = TomTomTrafficProvider.ParseRoutesJson(tomtomJson, DateTimeOffset.Now);
        Assert.Single(ttRoutes);
        Assert.Equal(30, ttRoutes[0].TravelTimeMinutes);
        Assert.Equal(7, ttRoutes[0].TrafficDelayMinutes);
        Assert.Equal(CongestionLevel.Moderate, ttRoutes[0].CongestionLevel);
        Assert.Equal(3, ttRoutes[0].PathPoints.Count);
        Assert.Equal(2, ttRoutes[0].CongestedSegments.Count);
        Assert.Equal(CongestionLevel.Moderate, ttRoutes[0].CongestedSegments[0].Level);
        Assert.Equal(CongestionLevel.Congested, ttRoutes[0].CongestedSegments[1].Level);

        const string osrmJson = """
        {
          "routes": [
            {
              "duration": 1500.4,
              "distance": 11200.0,
              "geometry": {
                "type": "LineString",
                "coordinates": [
                  [121.5170, 25.0478],
                  [121.5753, 25.0797]
                ]
              }
            },
            { "duration": 1680.2, "distance": 12800.0 }
          ]
        }
        """;

        List<RouteOption> osrmRoutes = OsrmNominatimProvider.ParseOsrmJson(osrmJson, DateTimeOffset.Now);
        Assert.Equal(2, osrmRoutes.Count);
        Assert.Equal(25, osrmRoutes[0].TravelTimeMinutes);
        Assert.Equal(CongestionLevel.FallbackBaseline, osrmRoutes[0].CongestionLevel);
        Assert.Equal(2, osrmRoutes[0].PathPoints.Count);
        Assert.Equal(25.0478, osrmRoutes[0].PathPoints[0].Lat, 4);
        Assert.Equal(121.5170, osrmRoutes[0].PathPoints[0].Lon, 4);
    }

    [Fact]
    public void BRouterAndPhotonParsers_ParseValidGeoJsonCorrectly()
    {
        const string brouterJson = """
        {
          "type": "FeatureCollection",
          "features": [
            {
              "type": "Feature",
              "properties": {
                "track-length": "13788",
                "total-time": "1078"
              },
              "geometry": {
                "type": "LineString",
                "coordinates": [
                  [121.414033, 25.007762, 10],
                  [121.463422, 25.061079, 12]
                ]
              }
            }
          ]
        }
        """;

        RouteOption opt = OsrmNominatimProvider.ParseBRouterGeoJson(brouterJson, 1, DateTimeOffset.Now);
        Assert.Equal(18, opt.TravelTimeMinutes);
        Assert.Equal(13.8, opt.DistanceKm);
        Assert.Equal(CongestionLevel.FallbackBaseline, opt.CongestionLevel);
        Assert.Equal(2, opt.PathPoints.Count);
        Assert.Equal(25.007762, opt.PathPoints[0].Lat, 5);

        const string photonJson = """
        {
          "type": "FeatureCollection",
          "features": [
            {
              "geometry": { "coordinates": [121.5170, 25.0478], "type": "Point" },
              "properties": { "name": "台北車站" }
            }
          ]
        }
        """;

        GeoPoint pt = OsrmNominatimProvider.ParsePhotonJson(photonJson, "fallback");
        Assert.Equal(25.0478, pt.Lat, 4);
        Assert.Equal(121.5170, pt.Lon, 4);
        Assert.Equal("台北車站", pt.DisplayName);
    }
}
