namespace TrafficChecker.Models;

public enum CongestionLevel
{
    Unknown,
    Smooth,
    Moderate,
    Congested,
    FallbackBaseline
}

public enum TrafficDataSource
{
    TomTomLive,
    FreeOsrmFallback,
    Demo
}

public sealed class GeoPoint
{
    public double Lat { get; init; }
    public double Lon { get; init; }
    public string DisplayName { get; init; } = string.Empty;
}

public sealed class TrafficSegment
{
    public int StartIndex { get; init; }
    public int EndIndex { get; init; }
    public CongestionLevel Level { get; init; }
}

public sealed class RouteOption
{
    public int Index { get; init; }
    public string Label { get; init; } = string.Empty;
    public int TravelTimeSeconds { get; init; }
    public int FreeFlowTimeSeconds { get; init; }
    public int TrafficDelaySeconds { get; init; }
    public double DistanceMeters { get; init; }
    public DateTimeOffset EstimatedArrival { get; init; }
    public CongestionLevel CongestionLevel { get; init; }
    public bool HasLiveTraffic { get; init; }
    public List<GeoPoint> PathPoints { get; init; } = [];
    public List<TrafficSegment> CongestedSegments { get; init; } = [];

    public int TravelTimeMinutes => Math.Max(1, (int)Math.Round(TravelTimeSeconds / 60.0));
    public int TrafficDelayMinutes => Math.Max(0, (int)Math.Round(TrafficDelaySeconds / 60.0));
    public double DistanceKm => Math.Round(DistanceMeters / 1000.0, 1);
}

public sealed class TrafficIncident
{
    public int IconCategory { get; init; }
    public string CategoryName { get; init; } = string.Empty;
    public string ShortBadge { get; init; } = "!";
    public string Description { get; init; } = string.Empty;
    public string RoadLocation { get; init; } = string.Empty;
    public int DelaySeconds { get; init; }
    public CongestionLevel Severity { get; init; } = CongestionLevel.Moderate;
    public GeoPoint Location { get; init; } = new();

    public int DelayMinutes => Math.Max(0, (int)Math.Round(DelaySeconds / 60.0));
}

public sealed class TrafficResult
{
    public string RouteName { get; init; } = string.Empty;
    public string OriginDisplay { get; init; } = string.Empty;
    public string DestDisplay { get; init; } = string.Empty;
    public GeoPoint OriginPoint { get; init; } = new();
    public GeoPoint DestPoint { get; init; } = new();
    public TravelMode TravelMode { get; init; }
    public TrafficDataSource DataSource { get; init; }
    public string? FallbackReason { get; init; }
    public DateTimeOffset QueriedAt { get; init; } = DateTimeOffset.Now;
    public List<RouteOption> Routes { get; init; } = [];
    public List<TrafficIncident> Incidents { get; init; } = [];

    public RouteOption? PrimaryRoute => Routes.FirstOrDefault();
}
