using System.Collections.Concurrent;
using System.Drawing;

namespace TrafficChecker.Services;

public enum MapTileLayer
{
    BaseMap,
    TomTomTrafficFlow
}

/// <summary>
/// Web Mercator projection helpers and async cached map tile fetcher
/// supporting OpenStreetMap (with CartoDB fallback) and TomTom live traffic flow overlays.
/// </summary>
public sealed class MapTileService : IDisposable
{
    public const int TileSize = 256;
    private const int MaxCachedTilesPerLayer = 260;

    private readonly HttpClient _httpClient;
    private readonly SemaphoreSlim _concurrencyLimiter = new(6, 6);

    private readonly ConcurrentDictionary<string, Bitmap> _baseTiles = new();
    private readonly ConcurrentDictionary<string, Bitmap> _trafficTiles = new();
    private readonly ConcurrentDictionary<string, byte> _inFlight = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _failedUntil = new();

    private bool _disposed;

    public event Action? TileLoaded;

    public MapTileService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public static (double WorldX, double WorldY) LatLonToWorldPixel(double lat, double lon, int zoom)
    {
        double clampedLat = Math.Clamp(lat, -85.05112878, 85.05112878);
        double clampedLon = Math.Clamp(lon, -180.0, 180.0);
        double mapSize = TileSize * Math.Pow(2, zoom);

        double x = (clampedLon + 180.0) / 360.0 * mapSize;
        double sinLat = Math.Sin(clampedLat * Math.PI / 180.0);
        double y = (0.5 - Math.Log((1.0 + sinLat) / (1.0 - sinLat)) / (4.0 * Math.PI)) * mapSize;
        return (x, y);
    }

    public static (double Lat, double Lon) WorldPixelToLatLon(double worldX, double worldY, int zoom)
    {
        double mapSize = TileSize * Math.Pow(2, zoom);
        double x = Math.Clamp(worldX, 0, mapSize) / mapSize - 0.5;
        double y = 0.5 - Math.Clamp(worldY, 0, mapSize) / mapSize;

        double lat = 90.0 - 360.0 * Math.Atan(Math.Exp(-y * 2.0 * Math.PI)) / Math.PI;
        double lon = 360.0 * x;
        return (lat, lon);
    }

    public static (int TileX, int TileY) LatLonToTile(double lat, double lon, int zoom)
    {
        var (wx, wy) = LatLonToWorldPixel(lat, lon, zoom);
        int maxTile = (1 << zoom) - 1;
        int tx = Math.Clamp((int)Math.Floor(wx / TileSize), 0, maxTile);
        int ty = Math.Clamp((int)Math.Floor(wy / TileSize), 0, maxTile);
        return (tx, ty);
    }

    public Bitmap? GetTileOrRequestAsync(MapTileLayer layer, int zoom, int x, int y, string? tomTomApiKey = null)
    {
        if (_disposed || zoom < 0 || zoom > 19)
        {
            return null;
        }

        int tileCount = 1 << zoom;
        if (x < 0 || x >= tileCount || y < 0 || y >= tileCount)
        {
            return null;
        }

        if (layer == MapTileLayer.TomTomTrafficFlow && string.IsNullOrWhiteSpace(tomTomApiKey))
        {
            return null;
        }

        string key = $"{(int)layer}:{zoom}:{x}:{y}";
        var cache = layer == MapTileLayer.BaseMap ? _baseTiles : _trafficTiles;

        if (cache.TryGetValue(key, out Bitmap? cached))
        {
            return cached;
        }

        if (_failedUntil.TryGetValue(key, out DateTimeOffset retryAfter) && DateTimeOffset.UtcNow < retryAfter)
        {
            return null;
        }

        if (_inFlight.TryAdd(key, 0))
        {
            _ = FetchTileAsync(layer, zoom, x, y, key, tomTomApiKey);
        }

        return null;
    }

    public void ClearTrafficOverlayCache()
    {
        foreach (string key in _trafficTiles.Keys.ToList())
        {
            _trafficTiles.TryRemove(key, out _);
        }
    }

    private async Task FetchTileAsync(MapTileLayer layer, int zoom, int x, int y, string cacheKey, string? tomTomApiKey)
    {
        bool acquired = false;
        try
        {
            await _concurrencyLimiter.WaitAsync();
            acquired = true;

            if (_disposed)
            {
                return;
            }

            string[] urls = layer == MapTileLayer.BaseMap
                ? [
                    $"https://tile.openstreetmap.org/{zoom}/{x}/{y}.png",
                    $"https://a.basemaps.cartocdn.com/rastertiles/voyager/{zoom}/{x}/{y}.png"
                ]
                : [
                    $"https://api.tomtom.com/traffic/map/4/tile/flow/relative0/{zoom}/{x}/{y}.png?key={Uri.EscapeDataString(tomTomApiKey!.Trim())}"
                ];

            foreach (string url in urls)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    req.Headers.UserAgent.ParseAdd("TrafficChecker/1.0 (Windows Desktop Commute App)");

                    using HttpResponseMessage resp = await _httpClient.SendAsync(req);
                    if (!resp.IsSuccessStatusCode)
                    {
                        continue;
                    }

                    byte[] bytes = await resp.Content.ReadAsByteArrayAsync();
                    if (bytes.Length == 0)
                    {
                        continue;
                    }

                    using var ms = new MemoryStream(bytes);
                    using var rawImg = Image.FromStream(ms);
                    var bmp = new Bitmap(rawImg);

                    var cache = layer == MapTileLayer.BaseMap ? _baseTiles : _trafficTiles;
                    if (cache.Count >= MaxCachedTilesPerLayer)
                    {
                        // Evict a small batch to keep memory bounded
                        foreach (string oldKey in cache.Keys.Take(40))
                        {
                            cache.TryRemove(oldKey, out _);
                        }
                    }

                    cache[cacheKey] = bmp;
                    _failedUntil.TryRemove(cacheKey, out _);
                    TileLoaded?.Invoke();
                    return;
                }
                catch
                {
                    // Try next fallback URL or back off cleanly
                }
            }

            // Back off failed tiles for 30 seconds
            _failedUntil[cacheKey] = DateTimeOffset.UtcNow.AddSeconds(30);
        }
        finally
        {
            _inFlight.TryRemove(cacheKey, out _);
            if (acquired)
            {
                _concurrencyLimiter.Release();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (Bitmap bmp in _baseTiles.Values)
        {
            bmp.Dispose();
        }
        foreach (Bitmap bmp in _trafficTiles.Values)
        {
            bmp.Dispose();
        }

        _baseTiles.Clear();
        _trafficTiles.Clear();
        _concurrencyLimiter.Dispose();
    }
}
