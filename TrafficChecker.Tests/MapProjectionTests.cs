using TrafficChecker.Services;
using Xunit;

namespace TrafficChecker.Tests;

public class MapProjectionTests
{
    [Fact]
    public void LatLonToTile_TaipeiMainStation_Zoom12_MatchesStandardOsmTile()
    {
        var (tx, ty) = MapTileService.LatLonToTile(25.0478, 121.5170, 12);
        Assert.Equal(3430, tx);
        Assert.Equal(1753, ty);
    }

    [Theory]
    [InlineData(25.0478, 121.5170, 12)]
    [InlineData(25.0797, 121.5753, 15)]
    [InlineData(22.6273, 120.3014, 14)]
    public void WorldPixelRoundTrip_PreservesCoordinatesWithinTolerance(double lat, double lon, int zoom)
    {
        var (wx, wy) = MapTileService.LatLonToWorldPixel(lat, lon, zoom);
        var (outLat, outLon) = MapTileService.WorldPixelToLatLon(wx, wy, zoom);

        Assert.InRange(Math.Abs(outLat - lat), 0, 0.0001);
        Assert.InRange(Math.Abs(outLon - lon), 0, 0.0001);
    }
}
