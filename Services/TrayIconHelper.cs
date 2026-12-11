using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using TrafficChecker.Models;

namespace TrafficChecker.Services;

/// <summary>
/// Dynamically renders crisp colored traffic-light icons for the system tray and window title bar.
/// </summary>
public static class TrayIconHelper
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint hIcon);

    public static Icon CreateStatusIcon(CongestionLevel level)
    {
        Color fillColor = CongestionEvaluator.GetStatusColor(level);

        using var bmp = new Bitmap(32, 32);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            // Outer dark ring
            using var borderBrush = new SolidBrush(Color.FromArgb(30, 41, 59));
            g.FillEllipse(borderBrush, 2, 2, 28, 28);

            // Main colored light
            using var fillBrush = new SolidBrush(fillColor);
            g.FillEllipse(fillBrush, 5, 5, 22, 22);

            // Subtle highlight
            using var glossBrush = new SolidBrush(Color.FromArgb(90, 255, 255, 255));
            g.FillEllipse(glossBrush, 9, 8, 9, 6);
        }

        nint hIcon = bmp.GetHicon();
        try
        {
            // Clone creates an independent managed Icon copy so we can immediately release the native handle.
            using Icon temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }
}
