using System.Drawing;
using TrafficChecker.Models;

namespace TrafficChecker.Services;

public static class CongestionEvaluator
{
    public static CongestionLevel Evaluate(int trafficDelaySeconds, int freeFlowSeconds, bool hasLiveTraffic = true)
    {
        if (!hasLiveTraffic)
        {
            return CongestionLevel.FallbackBaseline;
        }

        int delaySec = Math.Max(0, trafficDelaySeconds);
        double delayMinutes = delaySec / 60.0;
        double ratio = freeFlowSeconds > 0 ? (double)delaySec / freeFlowSeconds : 0.0;

        if (delayMinutes >= 10.0 || ratio >= 0.35)
        {
            return CongestionLevel.Congested;
        }

        if (delayMinutes >= 3.0 || ratio >= 0.15)
        {
            return CongestionLevel.Moderate;
        }

        return CongestionLevel.Smooth;
    }

    public static string GetStatusText(CongestionLevel level) => level switch
    {
        CongestionLevel.Smooth => "順暢",
        CongestionLevel.Moderate => "略微擁塞",
        CongestionLevel.Congested => "擁塞",
        CongestionLevel.FallbackBaseline => "備援基準",
        _ => "尚未查詢"
    };

    public static string GetStatusEmoji(CongestionLevel level) => level switch
    {
        CongestionLevel.Smooth => "🟢",
        CongestionLevel.Moderate => "🟡",
        CongestionLevel.Congested => "🔴",
        CongestionLevel.FallbackBaseline => "🔵",
        _ => "⚪"
    };

    public static Color GetStatusColor(CongestionLevel level) => level switch
    {
        CongestionLevel.Smooth => Color.FromArgb(34, 139, 34),          // Forest Green
        CongestionLevel.Moderate => Color.FromArgb(217, 144, 0),        // Amber
        CongestionLevel.Congested => Color.FromArgb(204, 41, 54),       // Crimson Red
        CongestionLevel.FallbackBaseline => Color.FromArgb(37, 99, 235),// Royal Blue
        _ => Color.FromArgb(107, 114, 128)                              // Slate Gray
    };

    public static Color GetLightBackgroundColor(CongestionLevel level) => level switch
    {
        CongestionLevel.Smooth => Color.FromArgb(236, 253, 245),
        CongestionLevel.Moderate => Color.FromArgb(255, 251, 235),
        CongestionLevel.Congested => Color.FromArgb(254, 242, 242),
        CongestionLevel.FallbackBaseline => Color.FromArgb(239, 246, 255),
        _ => Color.FromArgb(243, 244, 246)
    };
}
