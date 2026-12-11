using System.Drawing;
using System.Drawing.Drawing2D;
using TrafficChecker.Models;
using TrafficChecker.Services;

namespace TrafficChecker.Controls;

/// <summary>
/// Interactive native WinForms map control rendering OpenStreetMap base tiles,
/// optional TomTom live traffic flow overlays, and color-coded route congestion polylines.
/// </summary>
public sealed class TrafficMapControl : Control
{
    private const int MinZoom = 10;
    private const int MaxZoom = 18;

    private readonly MapTileService _tileService;

    private double _centerLat = 25.0630;
    private double _centerLon = 121.5460;
    private int _zoom = 12;

    private TrafficResult? _result;
    private int _selectedRouteIndex;
    private int _selectedIncidentIndex = -1;
    private bool _showTrafficFlowOverlay = true;
    private bool _showIncidentMarkers = true;
    private string _tomTomApiKey = string.Empty;

    private bool _isDragging;
    private Point _lastMousePos;

    public bool ShowTrafficFlowOverlay
    {
        get => _showTrafficFlowOverlay;
        set
        {
            if (_showTrafficFlowOverlay != value)
            {
                _showTrafficFlowOverlay = value;
                Invalidate();
            }
        }
    }

    public bool ShowIncidentMarkers
    {
        get => _showIncidentMarkers;
        set
        {
            if (_showIncidentMarkers != value)
            {
                _showIncidentMarkers = value;
                Invalidate();
            }
        }
    }

    public string TomTomApiKey
    {
        get => _tomTomApiKey;
        set => _tomTomApiKey = value ?? string.Empty;
    }

    public TrafficMapControl(MapTileService tileService)
    {
        _tileService = tileService;
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.FromArgb(226, 232, 240);
        Cursor = Cursors.Hand;

        _tileService.TileLoaded += OnTileLoaded;
    }

    public void SetTrafficResult(TrafficResult? result, int selectedRouteIndex = 0, bool fitBounds = true)
    {
        _result = result;
        _selectedRouteIndex = Math.Max(0, selectedRouteIndex);
        _selectedIncidentIndex = -1;
        if (fitBounds && result != null)
        {
            FitToRoutes();
        }
        else
        {
            Invalidate();
        }
    }

    public void FocusIncident(int incidentIndex)
    {
        if (_result == null || incidentIndex < 0 || incidentIndex >= _result.Incidents.Count)
        {
            return;
        }

        _selectedIncidentIndex = incidentIndex;
        TrafficIncident inc = _result.Incidents[incidentIndex];
        _centerLat = inc.Location.Lat;
        _centerLon = inc.Location.Lon;
        if (_zoom < 14)
        {
            _zoom = 14;
        }

        Invalidate();
    }

    public void SetSelectedRouteIndex(int index)
    {
        if (_result == null || index < 0 || index >= _result.Routes.Count)
        {
            return;
        }

        _selectedRouteIndex = index;
        Invalidate();
    }

    public void ZoomIn()
    {
        if (_zoom < MaxZoom)
        {
            _zoom++;
            Invalidate();
        }
    }

    public void ZoomOut()
    {
        if (_zoom > MinZoom)
        {
            _zoom--;
            Invalidate();
        }
    }

    public void FitToRoutes()
    {
        if (_result == null)
        {
            return;
        }

        var allPoints = new List<GeoPoint> { _result.OriginPoint, _result.DestPoint };
        foreach (RouteOption route in _result.Routes)
        {
            allPoints.AddRange(route.PathPoints);
        }

        if (allPoints.Count == 0)
        {
            return;
        }

        double minLat = allPoints.Min(p => p.Lat);
        double maxLat = allPoints.Max(p => p.Lat);
        double minLon = allPoints.Min(p => p.Lon);
        double maxLon = allPoints.Max(p => p.Lon);

        _centerLat = (minLat + maxLat) / 2.0;
        _centerLon = (minLon + maxLon) / 2.0;

        int viewW = Math.Max(200, Width - 80);
        int viewH = Math.Max(200, Height - 90);

        int bestZoom = MinZoom;
        for (int z = MaxZoom; z >= MinZoom; z--)
        {
            var (x1, y1) = MapTileService.LatLonToWorldPixel(maxLat, minLon, z);
            var (x2, y2) = MapTileService.LatLonToWorldPixel(minLat, maxLon, z);
            if (Math.Abs(x2 - x1) <= viewW && Math.Abs(y2 - y1) <= viewH)
            {
                bestZoom = z;
                break;
            }
        }

        _zoom = bestZoom;
        Invalidate();
    }

    private void OnTileLoaded()
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }

        try
        {
            BeginInvoke(Invalidate);
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            _isDragging = true;
            _lastMousePos = e.Location;
            Cursor = Cursors.SizeAll;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_isDragging)
        {
            return;
        }

        int dx = e.X - _lastMousePos.X;
        int dy = e.Y - _lastMousePos.Y;
        _lastMousePos = e.Location;

        var (cx, cy) = MapTileService.LatLonToWorldPixel(_centerLat, _centerLon, _zoom);
        (_centerLat, _centerLon) = MapTileService.WorldPixelToLatLon(cx - dx, cy - dy, _zoom);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
        {
            _isDragging = false;
            Cursor = Cursors.Hand;
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left)
        {
            ZoomAroundPoint(e.Location, +1);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int delta = e.Delta > 0 ? 1 : -1;
        ZoomAroundPoint(e.Location, delta);
    }

    private void ZoomAroundPoint(Point screenPoint, int delta)
    {
        int targetZoom = Math.Clamp(_zoom + delta, MinZoom, MaxZoom);
        if (targetZoom == _zoom)
        {
            return;
        }

        var (oldCx, oldCy) = MapTileService.LatLonToWorldPixel(_centerLat, _centerLon, _zoom);
        double cursorWorldX = oldCx + (screenPoint.X - Width / 2.0);
        double cursorWorldY = oldCy + (screenPoint.Y - Height / 2.0);
        var (cursorLat, cursorLon) = MapTileService.WorldPixelToLatLon(cursorWorldX, cursorWorldY, _zoom);

        _zoom = targetZoom;
        var (newCursorWx, newCursorWy) = MapTileService.LatLonToWorldPixel(cursorLat, cursorLon, _zoom);
        double newCx = newCursorWx - (screenPoint.X - Width / 2.0);
        double newCy = newCursorWy - (screenPoint.Y - Height / 2.0);
        (_centerLat, _centerLon) = MapTileService.WorldPixelToLatLon(newCx, newCy, _zoom);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.Bilinear;

        var (centerWx, centerWy) = MapTileService.LatLonToWorldPixel(_centerLat, _centerLon, _zoom);
        double topLeftWx = centerWx - Width / 2.0;
        double topLeftWy = centerWy - Height / 2.0;

        // 1. Draw base tiles + optional TomTom traffic flow tiles
        DrawTileLayers(g, topLeftWx, topLeftWy);

        // 2. Draw routes, congestion segments, endpoints, and traffic incidents
        if (_result != null)
        {
            DrawRoutes(g, topLeftWx, topLeftWy);
            if (_showIncidentMarkers && _result.Incidents.Count > 0)
            {
                DrawIncidents(g, topLeftWx, topLeftWy);
            }
            DrawEndpointPin(g, _result.OriginPoint, topLeftWx, topLeftWy, "起", Color.FromArgb(22, 163, 74));
            DrawEndpointPin(g, _result.DestPoint, topLeftWx, topLeftWy, "終", Color.FromArgb(220, 38, 38));
        }

        // 3. Draw HUD overlays (selected incident callout, legend & attribution)
        DrawSelectedIncidentCallout(g);
        DrawHudOverlays(g);
    }

    private void DrawTileLayers(Graphics g, double topLeftWx, double topLeftWy)
    {
        int startTileX = (int)Math.Floor(topLeftWx / MapTileService.TileSize);
        int startTileY = (int)Math.Floor(topLeftWy / MapTileService.TileSize);
        int endTileX = (int)Math.Floor((topLeftWx + Width) / MapTileService.TileSize);
        int endTileY = (int)Math.Floor((topLeftWy + Height) / MapTileService.TileSize);

        bool drawTrafficOverlay = _showTrafficFlowOverlay && !string.IsNullOrWhiteSpace(_tomTomApiKey);

        for (int tx = startTileX; tx <= endTileX; tx++)
        {
            for (int ty = startTileY; ty <= endTileY; ty++)
            {
                int screenX = (int)Math.Round(tx * MapTileService.TileSize - topLeftWx);
                int screenY = (int)Math.Round(ty * MapTileService.TileSize - topLeftWy);
                var rect = new Rectangle(screenX, screenY, MapTileService.TileSize, MapTileService.TileSize);

                Bitmap? baseTile = _tileService.GetTileOrRequestAsync(MapTileLayer.BaseMap, _zoom, tx, ty);
                if (baseTile != null)
                {
                    g.DrawImage(baseTile, rect);
                }
                else
                {
                    using var gridPen = new Pen(Color.FromArgb(203, 213, 225), 1);
                    g.DrawRectangle(gridPen, rect);
                }

                if (drawTrafficOverlay)
                {
                    Bitmap? flowTile = _tileService.GetTileOrRequestAsync(MapTileLayer.TomTomTrafficFlow, _zoom, tx, ty, _tomTomApiKey);
                    if (flowTile != null)
                    {
                        g.DrawImage(flowTile, rect);
                    }
                }
            }
        }
    }

    private void DrawRoutes(Graphics g, double topLeftWx, double topLeftWy)
    {
        if (_result == null || _result.Routes.Count == 0)
        {
            return;
        }

        // First draw unselected routes in muted slate-blue
        for (int i = 0; i < _result.Routes.Count; i++)
        {
            if (i == _selectedRouteIndex)
            {
                continue;
            }

            PointF[] pts = ConvertRouteToScreenPoints(_result.Routes[i], topLeftWx, topLeftWy);
            if (pts.Length < 2)
            {
                continue;
            }

            using var casing = new Pen(Color.FromArgb(140, 255, 255, 255), 6.5f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var line = new Pen(Color.FromArgb(150, 100, 116, 139), 4f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLines(casing, pts);
            g.DrawLines(line, pts);
        }

        // Then draw selected route on top with congestion segments
        int selIdx = Math.Clamp(_selectedRouteIndex, 0, _result.Routes.Count - 1);
        RouteOption selected = _result.Routes[selIdx];
        PointF[] selectedPts = ConvertRouteToScreenPoints(selected, topLeftWx, topLeftWy);
        if (selectedPts.Length < 2)
        {
            return;
        }

        // White outer casing
        using (var casingPen = new Pen(Color.FromArgb(235, 255, 255, 255), 9.5f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLines(casingPen, selectedPts);
        }

        // Base color: if we have specific congested segments, base line is green (smooth); otherwise overall level color
        Color baseLineColor = selected.CongestedSegments.Count > 0 && selected.HasLiveTraffic
            ? CongestionEvaluator.GetStatusColor(CongestionLevel.Smooth)
            : CongestionEvaluator.GetStatusColor(selected.CongestionLevel);

        using (var basePen = new Pen(baseLineColor, 5.5f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLines(basePen, selectedPts);
        }

        // Overlay congested segments (yellow / red)
        foreach (TrafficSegment seg in selected.CongestedSegments)
        {
            int start = Math.Clamp(seg.StartIndex, 0, selectedPts.Length - 1);
            int end = Math.Clamp(seg.EndIndex, 0, selectedPts.Length - 1);
            if (end <= start)
            {
                continue;
            }

            PointF[] slice = new PointF[end - start + 1];
            Array.Copy(selectedPts, start, slice, 0, slice.Length);

            Color segColor = CongestionEvaluator.GetStatusColor(seg.Level);
            using var segPen = new Pen(segColor, 6.2f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLines(segPen, slice);
        }
    }

    private PointF[] ConvertRouteToScreenPoints(RouteOption route, double topLeftWx, double topLeftWy)
    {
        IReadOnlyList<GeoPoint> source = route.PathPoints.Count >= 2
            ? route.PathPoints
            : [_result!.OriginPoint, _result!.DestPoint];

        var pts = new PointF[source.Count];
        for (int i = 0; i < source.Count; i++)
        {
            var (wx, wy) = MapTileService.LatLonToWorldPixel(source[i].Lat, source[i].Lon, _zoom);
            pts[i] = new PointF((float)(wx - topLeftWx), (float)(wy - topLeftWy));
        }

        return pts;
    }

    private void DrawIncidents(Graphics g, double topLeftWx, double topLeftWy)
    {
        if (_result == null)
        {
            return;
        }

        using var badgeFont = new Font("Microsoft JhengHei UI", 8f, FontStyle.Bold);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        for (int i = 0; i < _result.Incidents.Count; i++)
        {
            TrafficIncident inc = _result.Incidents[i];
            var (wx, wy) = MapTileService.LatLonToWorldPixel(inc.Location.Lat, inc.Location.Lon, _zoom);
            float sx = (float)(wx - topLeftWx);
            float sy = (float)(wy - topLeftWy);

            if (sx < -24 || sx > Width + 24 || sy < -24 || sy > Height + 24)
            {
                continue;
            }

            bool isSelected = i == _selectedIncidentIndex;
            float r = isSelected ? 14f : 11f;
            Color pinColor = inc.Severity == CongestionLevel.Congested
                ? Color.FromArgb(220, 38, 38)
                : Color.FromArgb(234, 88, 12);

            if (isSelected)
            {
                using var haloBrush = new SolidBrush(Color.FromArgb(90, 245, 158, 11));
                g.FillEllipse(haloBrush, sx - r - 5, sy - r - 5, (r + 5) * 2, (r + 5) * 2);
            }

            using var shadowBrush = new SolidBrush(Color.FromArgb(70, 0, 0, 0));
            g.FillEllipse(shadowBrush, sx - r + 1.5f, sy - r + 2f, r * 2, r * 2);

            using var borderBrush = new SolidBrush(Color.White);
            g.FillEllipse(borderBrush, sx - r, sy - r, r * 2, r * 2);

            using var fillBrush = new SolidBrush(pinColor);
            g.FillEllipse(fillBrush, sx - r + 2f, sy - r + 2f, (r - 2f) * 2, (r - 2f) * 2);

            using var textBrush = new SolidBrush(Color.White);
            g.DrawString(inc.ShortBadge, badgeFont, textBrush, new RectangleF(sx - r, sy - r, r * 2, r * 2), sf);
        }
    }

    private void DrawSelectedIncidentCallout(Graphics g)
    {
        if (!_showIncidentMarkers || _result == null || _selectedIncidentIndex < 0 || _selectedIncidentIndex >= _result.Incidents.Count)
        {
            return;
        }

        TrafficIncident inc = _result.Incidents[_selectedIncidentIndex];
        string delayText = inc.DelayMinutes > 0 ? $"（延誤 +{inc.DelayMinutes} 分）" : string.Empty;
        string title = $"{inc.CategoryName}{delayText}  {inc.RoadLocation}";
        string desc = inc.Description;

        int boxW = Math.Min(Math.Max(260, Width - 24), 460);
        var rect = new Rectangle((Width - boxW) / 2, 10, boxW, 50);

        using var bg = new SolidBrush(Color.FromArgb(242, 255, 255, 255));
        using var border = new Pen(inc.Severity == CongestionLevel.Congested ? Color.FromArgb(220, 38, 38) : Color.FromArgb(234, 88, 12), 1.6f);
        g.FillRectangle(bg, rect);
        g.DrawRectangle(border, rect);

        using var titleFont = new Font("Microsoft JhengHei UI", 8.8f, FontStyle.Bold);
        using var descFont = new Font("Microsoft JhengHei UI", 8.3f);
        using var titleBrush = new SolidBrush(Color.FromArgb(15, 23, 42));
        using var descBrush = new SolidBrush(Color.FromArgb(71, 85, 105));
        var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

        g.DrawString(title, titleFont, titleBrush, new RectangleF(rect.X + 8, rect.Y + 5, rect.Width - 16, 20), sf);
        g.DrawString(desc, descFont, descBrush, new RectangleF(rect.X + 8, rect.Y + 26, rect.Width - 16, 20), sf);
    }

    private void DrawEndpointPin(Graphics g, GeoPoint point, double topLeftWx, double topLeftWy, string label, Color color)
    {
        var (wx, wy) = MapTileService.LatLonToWorldPixel(point.Lat, point.Lon, _zoom);
        float sx = (float)(wx - topLeftWx);
        float sy = (float)(wy - topLeftWy);

        const float r = 13f;
        using var shadowBrush = new SolidBrush(Color.FromArgb(75, 0, 0, 0));
        g.FillEllipse(shadowBrush, sx - r + 1.5f, sy - r + 2f, r * 2, r * 2);

        using var borderBrush = new SolidBrush(Color.White);
        g.FillEllipse(borderBrush, sx - r, sy - r, r * 2, r * 2);

        using var fillBrush = new SolidBrush(color);
        g.FillEllipse(fillBrush, sx - r + 2.5f, sy - r + 2.5f, (r - 2.5f) * 2, (r - 2.5f) * 2);

        using var font = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Bold);
        using var textBrush = new SolidBrush(Color.White);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(label, font, textBrush, new RectangleF(sx - r, sy - r, r * 2, r * 2), sf);
    }

    private void DrawHudOverlays(Graphics g)
    {
        // Bottom-left legend
        string legendText = "● 順暢   ● 略塞   ● 擁塞   ● 備援基準";
        using var legendFont = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Bold);
        var legendRect = new Rectangle(10, Height - 32, 238, 24);

        using (var bg = new SolidBrush(Color.FromArgb(225, 255, 255, 255)))
        using (var border = new Pen(Color.FromArgb(203, 213, 225)))
        {
            g.FillRectangle(bg, legendRect);
            g.DrawRectangle(border, legendRect);
        }

        int x = legendRect.X + 8;
        int y = legendRect.Y + 4;
        DrawLegendChip(g, legendFont, ref x, y, CongestionEvaluator.GetStatusColor(CongestionLevel.Smooth), "順暢");
        DrawLegendChip(g, legendFont, ref x, y, CongestionEvaluator.GetStatusColor(CongestionLevel.Moderate), "略塞");
        DrawLegendChip(g, legendFont, ref x, y, CongestionEvaluator.GetStatusColor(CongestionLevel.Congested), "擁塞");
        DrawLegendChip(g, legendFont, ref x, y, CongestionEvaluator.GetStatusColor(CongestionLevel.FallbackBaseline), "備援");

        // Bottom-right attribution
        string attr = _showTrafficFlowOverlay && !string.IsNullOrWhiteSpace(_tomTomApiKey)
            ? $"Zoom {_zoom} | © OSM & TomTom"
            : $"Zoom {_zoom} | © OpenStreetMap";
        using var attrFont = new Font("Segoe UI", 8f);
        SizeF attrSize = g.MeasureString(attr, attrFont);
        var attrRect = new RectangleF(Width - attrSize.Width - 14, Height - 26, attrSize.Width + 8, 18);
        using (var bg = new SolidBrush(Color.FromArgb(200, 255, 255, 255)))
        {
            g.FillRectangle(bg, attrRect);
        }
        using var attrBrush = new SolidBrush(Color.FromArgb(51, 65, 85));
        g.DrawString(attr, attrFont, attrBrush, attrRect.X + 4, attrRect.Y + 1);

        _ = legendText;
    }

    private static void DrawLegendChip(Graphics g, Font font, ref int x, int y, Color color, string text)
    {
        using var dotBrush = new SolidBrush(color);
        g.FillEllipse(dotBrush, x, y + 3, 10, 10);
        x += 13;

        using var textBrush = new SolidBrush(Color.FromArgb(30, 41, 59));
        g.DrawString(text, font, textBrush, x, y);
        x += (int)Math.Ceiling(g.MeasureString(text, font).Width) + 6;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tileService.TileLoaded -= OnTileLoaded;
        }

        base.Dispose(disposing);
    }
}
