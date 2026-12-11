using TrafficChecker.Models;

namespace TrafficChecker.Services;

public interface ITrafficProvider
{
    string ProviderName { get; }
    Task<GeoPoint> GeocodeAsync(string addressOrQuery, string apiKey, CancellationToken cancellationToken = default);
    Task<List<RouteOption>> GetRoutesAsync(GeoPoint origin, GeoPoint dest, TravelMode travelMode, string apiKey, CancellationToken cancellationToken = default);
    Task<List<TrafficIncident>> GetIncidentsAsync(GeoPoint origin, GeoPoint dest, IReadOnlyList<GeoPoint> routePoints, string apiKey, CancellationToken cancellationToken = default)
        => Task.FromResult(new List<TrafficIncident>());
}
