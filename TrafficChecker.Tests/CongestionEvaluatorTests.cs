using TrafficChecker.Models;
using TrafficChecker.Services;
using Xunit;

namespace TrafficChecker.Tests;

public class CongestionEvaluatorTests
{
    [Theory]
    [InlineData(0, 1200, CongestionLevel.Smooth)]
    [InlineData(120, 1200, CongestionLevel.Smooth)]      // 2 min, 10%
    [InlineData(180, 1800, CongestionLevel.Moderate)]    // 3 min threshold
    [InlineData(150, 900, CongestionLevel.Moderate)]     // 16.7% ratio threshold
    [InlineData(600, 3600, CongestionLevel.Congested)]   // 10 min threshold
    [InlineData(350, 900, CongestionLevel.Congested)]    // 38.8% ratio threshold
    public void Evaluate_LiveTraffic_ReturnsExpectedLevel(int delaySec, int freeFlowSec, CongestionLevel expected)
    {
        CongestionLevel actual = CongestionEvaluator.Evaluate(delaySec, freeFlowSec, hasLiveTraffic: true);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Evaluate_NoLiveTraffic_ReturnsFallbackBaseline()
    {
        CongestionLevel actual = CongestionEvaluator.Evaluate(0, 1000, hasLiveTraffic: false);
        Assert.Equal(CongestionLevel.FallbackBaseline, actual);
    }
}
