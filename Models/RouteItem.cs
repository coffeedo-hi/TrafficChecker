using System.Text.Json.Serialization;

namespace TrafficChecker.Models;

public enum TravelMode
{
    Car,
    Motorcycle
}

public sealed class RouteItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string OriginText { get; set; } = string.Empty;
    public double? OriginLat { get; set; }
    public double? OriginLon { get; set; }
    public string DestText { get; set; } = string.Empty;
    public double? DestLat { get; set; }
    public double? DestLon { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public TravelMode TravelMode { get; set; } = TravelMode.Car;

    public bool HasOriginCoordinates => OriginLat.HasValue && OriginLon.HasValue;
    public bool HasDestCoordinates => DestLat.HasValue && DestLon.HasValue;

    public override string ToString() => Name;
}
