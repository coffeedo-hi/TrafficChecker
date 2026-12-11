using System.Text.Json.Serialization;

namespace TrafficChecker.Models;

public sealed class CommuteAlertConfig
{
    public bool Enabled { get; set; } = true;
    public string TimeHHmm { get; set; } = "08:00";
    public List<DayOfWeek> ActiveDays { get; set; } =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday
    ];
}

public sealed class AppSettings
{
    /// <summary>
    /// TomTom API Key encrypted with Windows DPAPI (CurrentUser scope), Base64 encoded.
    /// Never stored in plaintext on disk.
    /// </summary>
    public string EncryptedTomTomApiKey { get; set; } = string.Empty;

    /// <summary>
    /// In-memory decrypted API key; excluded from JSON serialization.
    /// </summary>
    [JsonIgnore]
    public string TomTomApiKey { get; set; } = string.Empty;

    public bool EnableFreeFallback { get; set; } = true;
    public bool UseDemoMode { get; set; } = false;
    public bool AutoRefreshEnabled { get; set; } = true;
    public int AutoRefreshMinutes { get; set; } = 10;
    public bool MinimizeToTrayOnClose { get; set; } = true;

    public string HomeAddress { get; set; } = "台北車站";
    public double? HomeLat { get; set; } = 25.0478;
    public double? HomeLon { get; set; } = 121.5170;

    public string WorkAddress { get; set; } = "內湖科技園區";
    public double? WorkLat { get; set; } = 25.0797;
    public double? WorkLon { get; set; } = 121.5753;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public TravelMode DefaultTravelMode { get; set; } = TravelMode.Car;

    public CommuteAlertConfig MorningAlert { get; set; } = new()
    {
        Enabled = true,
        TimeHHmm = "08:00"
    };

    public CommuteAlertConfig EveningAlert { get; set; } = new()
    {
        Enabled = true,
        TimeHHmm = "17:50"
    };

    public List<RouteItem> CustomRoutes { get; set; } = [];
    public string LastSelectedRouteKey { get; set; } = "commute_to_work";
}
