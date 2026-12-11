using System.Diagnostics;
using System.Drawing;
using TrafficChecker.Controls;
using TrafficChecker.Models;
using TrafficChecker.Security;
using TrafficChecker.Services;

namespace TrafficChecker.Forms;

public sealed class MainForm : Form
{
    private const string KeyToWork = "commute_to_work";
    private const string KeyToHome = "commute_to_home";

    private readonly SettingsService _settingsService;
    private readonly ResilientTrafficService _trafficService;
    private readonly MapTileService _mapTileService;
    private readonly CommuteAlertScheduler _alertScheduler;
    private readonly AppSettings _settings;

    private readonly Button _btnToWork;
    private readonly Button _btnToHome;
    private readonly ComboBox _cboRoutes;
    private readonly ComboBox _cboTravelMode;
    private readonly Button _btnRefresh;
    private readonly Button _btnSettings;

    private readonly TextBox _txtQuickOrigin;
    private readonly TextBox _txtQuickDest;
    private readonly Button _btnQuickSwap;
    private readonly Button _btnQuickQuery;
    private readonly Button _btnSaveQuickRoute;

    private readonly Panel _pnlSourceBanner;
    private readonly Label _lblSourceBanner;

    private readonly Panel _pnlHero;
    private readonly Panel _pnlStatusStrip;
    private readonly Label _lblRouteTitle;
    private readonly Label _lblCongestionBadge;
    private readonly Label _lblDuration;
    private readonly Label _lblDelay;
    private readonly Label _lblEtaAndDist;
    private readonly Label _lblUpdatedAt;

    private readonly ListView _lvAlternatives;
    private readonly TabPage _tabIncidents;
    private readonly Label _lblIncidentHint;
    private readonly ListView _lvIncidents;
    private readonly TrafficMapControl _mapControl;
    private readonly CheckBox _chkTrafficLayer;
    private readonly CheckBox _chkIncidentMarkers;
    private readonly Button _btnGoogleMaps;
    private readonly Button _btnManageRoutes;
    private readonly ComboBox _cboRefreshInterval;
    private readonly Button _btnInstantRefresh;
    private readonly Label _lblFooterStatus;

    private readonly NotifyIcon _notifyIcon;
    private readonly System.Windows.Forms.Timer _refreshTimer;
    private readonly System.Windows.Forms.Timer _countdownTimer;
    private readonly System.Windows.Forms.Timer _alertTimer;

    private TrafficResult? _lastResult;
    private Icon? _currentStatusIcon;
    private bool _isQuerying;
    private bool _allowExit;
    private bool _suppressSelectionEvents;
    private bool _isQuickInputEdited;
    private DateTimeOffset _nextAutoRefreshAt;

    public MainForm(
        SettingsService settingsService,
        ResilientTrafficService trafficService,
        MapTileService mapTileService,
        AppSettings settings)
    {
        _settingsService = settingsService;
        _trafficService = trafficService;
        _mapTileService = mapTileService;
        _settings = settings;
        _alertScheduler = new CommuteAlertScheduler();

        Text = "TrafficChecker — 即時交通擁塞查詢與互動地圖";
        Size = new Size(1180, 650);
        MinimumSize = new Size(980, 560);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft JhengHei UI", 9.5F);
        BackColor = Color.FromArgb(248, 250, 252);

        // 1. Top Toolbar
        var pnlTop = new Panel
        {
            Dock = DockStyle.Top,
            Height = 56,
            BackColor = Color.White,
            Padding = new Padding(12, 10, 12, 10)
        };

        _btnToWork = CreateToolbarButton("☀️ 上班 (家→公司)", 132, Color.FromArgb(37, 99, 235), Color.White);
        _btnToWork.Location = new Point(12, 11);
        _btnToWork.Click += async (_, _) => await SelectCommuteDirectionAsync(KeyToWork);

        _btnToHome = CreateToolbarButton("🌙 下班 (公司→家)", 132, Color.FromArgb(71, 85, 105), Color.White);
        _btnToHome.Location = new Point(150, 11);
        _btnToHome.Click += async (_, _) => await SelectCommuteDirectionAsync(KeyToHome);

        _cboRoutes = new ComboBox
        {
            Location = new Point(290, 14),
            Width = 170,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _cboRoutes.SelectedIndexChanged += async (_, _) =>
        {
            if (!_suppressSelectionEvents)
            {
                SyncQuickInputsFromSelectedPreset();
                await RefreshTrafficAsync();
            }
        };

        _cboTravelMode = new ComboBox
        {
            Location = new Point(468, 14),
            Width = 92,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _cboTravelMode.Items.AddRange(["🚗 開車", "🏍️ 機車"]);
        _cboTravelMode.SelectedIndex = _settings.DefaultTravelMode == TravelMode.Motorcycle ? 1 : 0;
        _cboTravelMode.SelectedIndexChanged += async (_, _) =>
        {
            if (!_suppressSelectionEvents)
            {
                _settings.DefaultTravelMode = _cboTravelMode.SelectedIndex == 1 ? TravelMode.Motorcycle : TravelMode.Car;
                _settingsService.Save(_settings);
                await RefreshTrafficAsync();
            }
        };

        _btnRefresh = CreateToolbarButton("🔄 立即查詢", 95, Color.FromArgb(22, 163, 74), Color.White);
        _btnRefresh.Location = new Point(568, 11);
        _btnRefresh.Click += async (_, _) => await RefreshTrafficAsync();

        _btnSettings = CreateToolbarButton("⚙️ 設定", 78, Color.FromArgb(241, 245, 249), Color.FromArgb(30, 41, 59));
        _btnSettings.Location = new Point(670, 11);
        _btnSettings.Click += async (_, _) => await OpenSettingsAsync();

        pnlTop.Controls.AddRange([_btnToWork, _btnToHome, _cboRoutes, _cboTravelMode, _btnRefresh, _btnSettings]);

        // 1.5 Quick Origin & Destination Bar (direct user input on main screen)
        var pnlQuickRoute = new Panel
        {
            Dock = DockStyle.Top,
            Height = 44,
            BackColor = Color.FromArgb(241, 245, 249),
            Padding = new Padding(12, 7, 12, 7)
        };

        var lblQuickO = new Label
        {
            Text = "📍 起點：",
            Location = new Point(12, 12),
            AutoSize = true,
            Font = new Font("Microsoft JhengHei UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 41, 59)
        };

        _txtQuickOrigin = new TextBox
        {
            Location = new Point(76, 9),
            Width = 315,
            PlaceholderText = "輸入起點地址、地標或 緯度,經度"
        };
        _txtQuickOrigin.TextChanged += (_, _) =>
        {
            if (!_suppressSelectionEvents)
            {
                _isQuickInputEdited = true;
            }
        };
        _txtQuickOrigin.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await RefreshTrafficAsync();
            }
        };

        _btnQuickSwap = CreateMapMiniButton("⇄", 34);
        _btnQuickSwap.Location = new Point(397, 8);
        _btnQuickSwap.Height = 27;
        _btnQuickSwap.BackColor = Color.White;

        var lblQuickD = new Label
        {
            Text = "🏁 終點：",
            Location = new Point(439, 12),
            AutoSize = true,
            Font = new Font("Microsoft JhengHei UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 41, 59)
        };

        _txtQuickDest = new TextBox
        {
            Location = new Point(503, 9),
            Width = 315,
            PlaceholderText = "輸入終點地址、地標或 緯度,經度"
        };
        _txtQuickDest.TextChanged += (_, _) =>
        {
            if (!_suppressSelectionEvents)
            {
                _isQuickInputEdited = true;
            }
        };
        _txtQuickDest.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await RefreshTrafficAsync();
            }
        };

        _btnQuickSwap.Click += async (_, _) =>
        {
            (_txtQuickOrigin.Text, _txtQuickDest.Text) = (_txtQuickDest.Text, _txtQuickOrigin.Text);
            _isQuickInputEdited = true;
            await RefreshTrafficAsync();
        };

        _btnQuickQuery = CreateMapMiniButton("🔍 查詢此路線", 104);
        _btnQuickQuery.Location = new Point(826, 8);
        _btnQuickQuery.Height = 27;
        _btnQuickQuery.BackColor = Color.FromArgb(37, 99, 235);
        _btnQuickQuery.ForeColor = Color.White;
        _btnQuickQuery.Click += async (_, _) => await RefreshTrafficAsync();

        _btnSaveQuickRoute = CreateMapMiniButton("⭐ 存為常用", 92);
        _btnSaveQuickRoute.Location = new Point(936, 8);
        _btnSaveQuickRoute.Height = 27;
        _btnSaveQuickRoute.BackColor = Color.White;
        _btnSaveQuickRoute.Click += (_, _) => SaveQuickRouteAsFavorite();

        pnlQuickRoute.Controls.AddRange([lblQuickO, _txtQuickOrigin, _btnQuickSwap, lblQuickD, _txtQuickDest, _btnQuickQuery, _btnSaveQuickRoute]);

        // 2. Data Source Banner
        _pnlSourceBanner = new Panel
        {
            Dock = DockStyle.Top,
            Height = 32,
            BackColor = Color.FromArgb(239, 246, 255),
            Padding = new Padding(14, 6, 14, 4)
        };
        _lblSourceBanner = new Label
        {
            Dock = DockStyle.Fill,
            Text = "準備查詢路況...",
            ForeColor = Color.FromArgb(30, 64, 175),
            Font = new Font("Microsoft JhengHei UI", 9F, FontStyle.Bold)
        };
        _pnlSourceBanner.Controls.Add(_lblSourceBanner);

        // 3. Main Content Split Container (Left: Info & Alternatives, Right: Interactive Map)
        var splitMain = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 6,
            BackColor = Color.FromArgb(226, 232, 240)
        };

        var pnlLeft = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12, 10, 6, 8),
            BackColor = Color.FromArgb(248, 250, 252)
        };

        // Hero Status Card
        _pnlHero = new Panel
        {
            Dock = DockStyle.Top,
            Height = 165,
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        _pnlStatusStrip = new Panel
        {
            Dock = DockStyle.Left,
            Width = 10,
            BackColor = Color.FromArgb(107, 114, 128)
        };

        _lblRouteTitle = new Label
        {
            Location = new Point(20, 12),
            Size = new Size(340, 26),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 41, 59),
            Text = "尚未查詢路線"
        };

        _lblCongestionBadge = new Label
        {
            Location = new Point(370, 10),
            Size = new Size(135, 32),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Bold),
            BackColor = Color.FromArgb(243, 244, 246),
            ForeColor = Color.FromArgb(71, 85, 105),
            Text = "⚪ 等待查詢"
        };

        _lblDuration = new Label
        {
            Location = new Point(18, 46),
            Size = new Size(210, 56),
            Font = new Font("Microsoft JhengHei UI", 26F, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            Text = "-- 分鐘"
        };

        _lblDelay = new Label
        {
            Location = new Point(235, 62),
            Size = new Size(270, 30),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 116, 139),
            Text = "塞車延誤：--"
        };

        _lblEtaAndDist = new Label
        {
            Location = new Point(20, 106),
            Size = new Size(490, 22),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            AutoEllipsis = true,
            Font = new Font("Microsoft JhengHei UI", 9F),
            ForeColor = Color.FromArgb(51, 65, 85),
            Text = "起：-- → 終：--"
        };

        _lblUpdatedAt = new Label
        {
            Location = new Point(20, 132),
            Size = new Size(490, 22),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Font = new Font("Microsoft JhengHei UI", 8.8F),
            ForeColor = Color.FromArgb(100, 116, 139),
            Text = "預計抵達：-- | 距離：-- km | 最後更新：--"
        };

        _pnlHero.Controls.AddRange([_lblRouteTitle, _lblCongestionBadge, _lblDuration, _lblDelay, _lblEtaAndDist, _lblUpdatedAt, _pnlStatusStrip]);

        // Lower-left tabbed panel: Alternative Routes + Traffic Incidents
        var tabBottomLeft = new TabControl
        {
            Dock = DockStyle.Fill,
            Padding = new Point(10, 4),
            Font = new Font("Microsoft JhengHei UI", 9.2F)
        };

        var tabRoutes = new TabPage("📊 替代路線比較");
        _lvAlternatives = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            GridLines = true,
            BackColor = Color.White,
            Font = new Font("Microsoft JhengHei UI", 9F)
        };
        _lvAlternatives.Columns.Add("路線", 140);
        _lvAlternatives.Columns.Add("時間", 66);
        _lvAlternatives.Columns.Add("延誤", 80);
        _lvAlternatives.Columns.Add("距離", 66);
        _lvAlternatives.Columns.Add("抵達", 62);
        _lvAlternatives.Columns.Add("狀態", 88);
        _lvAlternatives.SelectedIndexChanged += (_, _) => OnAlternativeRouteSelected();
        tabRoutes.Controls.Add(_lvAlternatives);

        _tabIncidents = new TabPage("⚠️ 交通事件 (0)");
        _lblIncidentHint = new Label
        {
            Dock = DockStyle.Top,
            Height = 26,
            Padding = new Padding(6, 5, 6, 0),
            BackColor = Color.FromArgb(248, 250, 252),
            ForeColor = Color.FromArgb(71, 85, 105),
            Font = new Font("Microsoft JhengHei UI", 8.5F),
            Text = "點選事件可於右側地圖定位（需填入 TomTom Key 取得即時事件）"
        };
        _lvIncidents = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            GridLines = true,
            BackColor = Color.White,
            Font = new Font("Microsoft JhengHei UI", 8.8F)
        };
        _lvIncidents.Columns.Add("類型", 108);
        _lvIncidents.Columns.Add("路段 / 位置", 160);
        _lvIncidents.Columns.Add("事件說明", 180);
        _lvIncidents.Columns.Add("延誤", 60);
        _lvIncidents.SelectedIndexChanged += (_, _) => OnIncidentSelected();
        _tabIncidents.Controls.Add(_lvIncidents);
        _tabIncidents.Controls.Add(_lblIncidentHint);

        tabBottomLeft.TabPages.Add(tabRoutes);
        tabBottomLeft.TabPages.Add(_tabIncidents);

        var pnlTabSpacer = new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Color.Transparent };
        pnlLeft.Controls.Add(tabBottomLeft);
        pnlLeft.Controls.Add(pnlTabSpacer);
        pnlLeft.Controls.Add(_pnlHero);
        splitMain.Panel1.Controls.Add(pnlLeft);

        // Right Panel: Interactive Traffic Map
        var pnlRight = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(6, 10, 12, 8),
            BackColor = Color.FromArgb(248, 250, 252)
        };

        var pnlMapBorder = new Panel
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.White
        };

        _mapControl = new TrafficMapControl(_mapTileService)
        {
            Dock = DockStyle.Fill,
            TomTomApiKey = _settings.TomTomApiKey,
            ShowTrafficFlowOverlay = true
        };
        pnlMapBorder.Controls.Add(_mapControl);

        var pnlMapHeader = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 36,
            BackColor = Color.White,
            Padding = new Padding(6, 4, 6, 2),
            WrapContents = false
        };

        var btnZoomIn = CreateMapMiniButton("＋", 32);
        btnZoomIn.Click += (_, _) => _mapControl.ZoomIn();

        var btnZoomOut = CreateMapMiniButton("－", 32);
        btnZoomOut.Click += (_, _) => _mapControl.ZoomOut();

        var btnFit = CreateMapMiniButton("🎯 置中路線", 92);
        btnFit.Click += (_, _) => _mapControl.FitToRoutes();

        _chkTrafficLayer = new CheckBox
        {
            Text = "🚦 路況圖層",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(8, 5, 4, 0),
            Font = new Font("Microsoft JhengHei UI", 8.8F)
        };
        _chkTrafficLayer.CheckedChanged += (_, _) => _mapControl.ShowTrafficFlowOverlay = _chkTrafficLayer.Checked;

        _chkIncidentMarkers = new CheckBox
        {
            Text = "⚠️ 事件標記",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(6, 5, 4, 0),
            Font = new Font("Microsoft JhengHei UI", 8.8F)
        };
        _chkIncidentMarkers.CheckedChanged += (_, _) => _mapControl.ShowIncidentMarkers = _chkIncidentMarkers.Checked;

        pnlMapHeader.Controls.AddRange([btnZoomIn, btnZoomOut, btnFit, _chkTrafficLayer, _chkIncidentMarkers]);

        pnlRight.Controls.Add(pnlMapBorder);
        pnlRight.Controls.Add(pnlMapHeader);
        splitMain.Panel2.Controls.Add(pnlRight);

        // 4. Bottom Action Bar
        var pnlBottom = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 52,
            BackColor = Color.White,
            Padding = new Padding(12, 9, 12, 9)
        };

        _btnGoogleMaps = CreateToolbarButton("🗺️ Google Maps 即時路況", 175, Color.FromArgb(241, 245, 249), Color.FromArgb(30, 41, 59));
        _btnGoogleMaps.Location = new Point(12, 9);
        _btnGoogleMaps.Click += (_, _) => OpenGoogleMaps();

        _btnManageRoutes = CreateToolbarButton("📍 管理常用路線", 130, Color.FromArgb(241, 245, 249), Color.FromArgb(30, 41, 59));
        _btnManageRoutes.Location = new Point(195, 9);
        _btnManageRoutes.Click += async (_, _) => await OpenRouteManagerAsync();

        var lblRefreshQuick = new Label
        {
            Text = "自動更新：",
            Location = new Point(340, 16),
            AutoSize = true,
            ForeColor = Color.FromArgb(71, 85, 105),
            Font = new Font("Microsoft JhengHei UI", 8.8F)
        };

        _cboRefreshInterval = new ComboBox
        {
            Location = new Point(408, 12),
            Width = 88,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _cboRefreshInterval.Items.AddRange([
            new RefreshIntervalEntry(false, 0, "關閉"),
            new RefreshIntervalEntry(true, 1, "每 1 分"),
            new RefreshIntervalEntry(true, 3, "每 3 分"),
            new RefreshIntervalEntry(true, 5, "每 5 分"),
            new RefreshIntervalEntry(true, 10, "每 10 分"),
            new RefreshIntervalEntry(true, 15, "每 15 分"),
            new RefreshIntervalEntry(true, 30, "每 30 分")
        ]);
        _cboRefreshInterval.SelectedIndexChanged += (_, _) => OnQuickRefreshIntervalChanged();

        _btnInstantRefresh = CreateToolbarButton("⚡ 立即更新", 104, Color.FromArgb(22, 163, 74), Color.White);
        _btnInstantRefresh.Location = new Point(504, 9);
        _btnInstantRefresh.Click += async (_, _) =>
        {
            _mapTileService.ClearTrafficOverlayCache();
            _mapControl.Invalidate();
            await RefreshTrafficAsync();
        };

        _lblFooterStatus = new Label
        {
            Location = new Point(618, 16),
            Size = new Size(532, 22),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = Color.FromArgb(71, 85, 105),
            Font = new Font("Microsoft JhengHei UI", 8.8F, FontStyle.Bold),
            Text = "系統匣常駐已啟用"
        };

        pnlBottom.Controls.AddRange([_btnGoogleMaps, _btnManageRoutes, lblRefreshQuick, _cboRefreshInterval, _btnInstantRefresh, _lblFooterStatus]);

        // 5. Bottom-left window border credit bar
        var pnlCreditBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 22,
            BackColor = Color.FromArgb(241, 245, 249),
            Padding = new Padding(10, 2, 10, 2)
        };
        var lblCredit = new Label
        {
            Dock = DockStyle.Left,
            AutoSize = true,
            Text = "ㄚ龍ㄟ唉製作",
            ForeColor = Color.FromArgb(100, 116, 139),
            Font = new Font("Microsoft JhengHei UI", 8.5F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        };
        pnlCreditBar.Controls.Add(lblCredit);

        Controls.Add(splitMain);
        Controls.Add(_pnlSourceBanner);
        Controls.Add(pnlQuickRoute);
        Controls.Add(pnlTop);
        Controls.Add(pnlBottom);
        Controls.Add(pnlCreditBar);

        Load += (_, _) =>
        {
            splitMain.Panel1MinSize = 460;
            splitMain.Panel2MinSize = 360;
            splitMain.SplitterDistance = 545;
        };

        // 5. System Tray Icon & Context Menu
        _notifyIcon = new NotifyIcon
        {
            Visible = true,
            Text = "TrafficChecker 即時交通查詢"
        };
        _notifyIcon.DoubleClick += (_, _) => RestoreFromTray();

        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("開啟主視窗", null, (_, _) => RestoreFromTray());
        trayMenu.Items.Add("🔄 立即更新路況", null, async (_, _) => await RefreshTrafficAsync());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("☀️ 切換上班 (家→公司)", null, async (_, _) => await SelectCommuteDirectionAsync(KeyToWork));
        trayMenu.Items.Add("🌙 切換下班 (公司→家)", null, async (_, _) => await SelectCommuteDirectionAsync(KeyToHome));
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("結束程式", null, (_, _) => ExitApplication());
        _notifyIcon.ContextMenuStrip = trayMenu;

        // Keep embedded app.ico on window titlebar/taskbar; tray icon dynamically shows congestion light
        try
        {
            Icon? exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (exeIcon != null)
            {
                Icon = exeIcon;
            }
        }
        catch
        {
            // Fallback to dynamic status icon if extraction fails
        }

        ApplyStatusIcon(CongestionLevel.Unknown);

        // 6. Timers
        _refreshTimer = new System.Windows.Forms.Timer();
        _refreshTimer.Tick += async (_, _) => await RefreshTrafficAsync();

        _countdownTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _countdownTimer.Tick += (_, _) => UpdateCountdownLabel();
        _countdownTimer.Start();

        _alertTimer = new System.Windows.Forms.Timer { Interval = 30_000 };
        _alertTimer.Tick += async (_, _) => await CheckCommuteAlertsAsync();
        _alertTimer.Start();

        PopulateRouteDropdown();
        SyncQuickInputsFromSelectedPreset();
        SyncRefreshDropdownFromSettings();
        ConfigureAutoRefreshTimer();

        Shown += async (_, _) => await RefreshTrafficAsync();
    }

    private static Button CreateToolbarButton(string text, int width, Color backColor, Color foreColor)
    {
        return new Button
        {
            Text = text,
            Size = new Size(width, 32),
            BackColor = backColor,
            ForeColor = foreColor,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand
        };
    }

    private static Button CreateMapMiniButton(string text, int width)
    {
        return new Button
        {
            Text = text,
            Size = new Size(width, 26),
            BackColor = Color.FromArgb(241, 245, 249),
            ForeColor = Color.FromArgb(30, 41, 59),
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 1, 5, 0)
        };
    }

    private void OnAlternativeRouteSelected()
    {
        if (_lastResult == null || _lvAlternatives.SelectedIndices.Count == 0)
        {
            return;
        }

        int idx = _lvAlternatives.SelectedIndices[0];
        if (idx >= 0 && idx < _lastResult.Routes.Count)
        {
            RenderHeroCard(_lastResult, _lastResult.Routes[idx]);
            _mapControl.SetSelectedRouteIndex(idx);
        }
    }

    private void OnIncidentSelected()
    {
        if (_lastResult == null || _lvIncidents.SelectedIndices.Count == 0)
        {
            return;
        }

        int idx = _lvIncidents.SelectedIndices[0];
        if (idx >= 0 && idx < _lastResult.Incidents.Count)
        {
            _mapControl.FocusIncident(idx);
        }
    }

    private void PopulateRouteDropdown()
    {
        _suppressSelectionEvents = true;
        try
        {
            _cboRoutes.Items.Clear();
            _cboRoutes.Items.Add(new ComboRouteEntry(KeyToWork, "☀️ 上班 (家→公司)"));
            _cboRoutes.Items.Add(new ComboRouteEntry(KeyToHome, "🌙 下班 (公司→家)"));

            foreach (RouteItem custom in _settings.CustomRoutes)
            {
                _cboRoutes.Items.Add(new ComboRouteEntry(custom.Id, $"📍 {custom.Name}"));
            }

            int selectIdx = 0;
            for (int i = 0; i < _cboRoutes.Items.Count; i++)
            {
                if (_cboRoutes.Items[i] is ComboRouteEntry entry && entry.Key == _settings.LastSelectedRouteKey)
                {
                    selectIdx = i;
                    break;
                }
            }

            _cboRoutes.SelectedIndex = selectIdx;
        }
        finally
        {
            _suppressSelectionEvents = false;
        }
    }

    private RouteItem GetSelectedRoute()
    {
        TravelMode selectedMode = _cboTravelMode.SelectedIndex == 1 ? TravelMode.Motorcycle : TravelMode.Car;

        if (_isQuickInputEdited)
        {
            string quickOrigin = SecurityGuard.SanitizeAddressInput(_txtQuickOrigin.Text);
            string quickDest = SecurityGuard.SanitizeAddressInput(_txtQuickDest.Text);
            if (!string.IsNullOrWhiteSpace(quickOrigin) && !string.IsNullOrWhiteSpace(quickDest))
            {
                return new RouteItem
                {
                    Id = "quick_custom",
                    Name = "快速查詢路線",
                    OriginText = quickOrigin,
                    DestText = quickDest,
                    TravelMode = selectedMode
                };
            }
        }

        string key = (_cboRoutes.SelectedItem as ComboRouteEntry)?.Key ?? KeyToWork;

        if (key == KeyToWork)
        {
            return new RouteItem
            {
                Id = KeyToWork,
                Name = "上班 (家 → 公司)",
                OriginText = _settings.HomeAddress,
                OriginLat = _settings.HomeLat,
                OriginLon = _settings.HomeLon,
                DestText = _settings.WorkAddress,
                DestLat = _settings.WorkLat,
                DestLon = _settings.WorkLon,
                TravelMode = selectedMode
            };
        }

        if (key == KeyToHome)
        {
            return new RouteItem
            {
                Id = KeyToHome,
                Name = "下班 (公司 → 家)",
                OriginText = _settings.WorkAddress,
                OriginLat = _settings.WorkLat,
                OriginLon = _settings.WorkLon,
                DestText = _settings.HomeAddress,
                DestLat = _settings.HomeLat,
                DestLon = _settings.HomeLon,
                TravelMode = selectedMode
            };
        }

        RouteItem? custom = _settings.CustomRoutes.FirstOrDefault(r => r.Id == key);
        if (custom != null)
        {
            return new RouteItem
            {
                Id = custom.Id,
                Name = custom.Name,
                OriginText = custom.OriginText,
                OriginLat = custom.OriginLat,
                OriginLon = custom.OriginLon,
                DestText = custom.DestText,
                DestLat = custom.DestLat,
                DestLon = custom.DestLon,
                TravelMode = selectedMode
            };
        }

        return new RouteItem
        {
            Id = KeyToWork,
            Name = "上班 (家 → 公司)",
            OriginText = _settings.HomeAddress,
            OriginLat = _settings.HomeLat,
            OriginLon = _settings.HomeLon,
            DestText = _settings.WorkAddress,
            DestLat = _settings.WorkLat,
            DestLon = _settings.WorkLon,
            TravelMode = selectedMode
        };
    }

    private async Task SelectCommuteDirectionAsync(string routeKey)
    {
        _suppressSelectionEvents = true;
        try
        {
            for (int i = 0; i < _cboRoutes.Items.Count; i++)
            {
                if (_cboRoutes.Items[i] is ComboRouteEntry entry && entry.Key == routeKey)
                {
                    _cboRoutes.SelectedIndex = i;
                    break;
                }
            }
        }
        finally
        {
            _suppressSelectionEvents = false;
        }

        SyncQuickInputsFromSelectedPreset();
        await RefreshTrafficAsync();
    }

    private void SyncQuickInputsFromSelectedPreset()
    {
        _suppressSelectionEvents = true;
        try
        {
            _isQuickInputEdited = false;
            RouteItem preset = GetSelectedRoute();
            _txtQuickOrigin.Text = preset.OriginText;
            _txtQuickDest.Text = preset.DestText;
        }
        finally
        {
            _suppressSelectionEvents = false;
        }
    }

    private void SaveQuickRouteAsFavorite()
    {
        string origin = SecurityGuard.SanitizeAddressInput(_txtQuickOrigin.Text);
        string dest = SecurityGuard.SanitizeAddressInput(_txtQuickDest.Text);

        if (string.IsNullOrWhiteSpace(origin) || string.IsNullOrWhiteSpace(dest))
        {
            MessageBox.Show("請先在主畫面輸入起點與終點地址。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string defaultName = $"{(origin.Length > 8 ? origin[..8] : origin)} → {(dest.Length > 8 ? dest[..8] : dest)}";
        string? name = PromptRouteName(defaultName);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var newItem = new RouteItem
        {
            Name = SecurityGuard.SanitizeAddressInput(name),
            OriginText = origin,
            OriginLat = _lastResult?.OriginDisplay == origin ? _lastResult.OriginPoint.Lat : null,
            OriginLon = _lastResult?.OriginDisplay == origin ? _lastResult.OriginPoint.Lon : null,
            DestText = dest,
            DestLat = _lastResult?.DestDisplay == dest ? _lastResult.DestPoint.Lat : null,
            DestLon = _lastResult?.DestDisplay == dest ? _lastResult.DestPoint.Lon : null,
            TravelMode = _cboTravelMode.SelectedIndex == 1 ? TravelMode.Motorcycle : TravelMode.Car
        };

        _settings.CustomRoutes.Add(newItem);
        _settings.LastSelectedRouteKey = newItem.Id;
        _settingsService.Save(_settings);

        PopulateRouteDropdown();
        SyncQuickInputsFromSelectedPreset();
        MessageBox.Show($"已將「{newItem.Name}」加入常用路線！", "儲存成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static string? PromptRouteName(string defaultName)
    {
        using var form = new Form
        {
            Text = "⭐ 存為常用路線",
            Size = new Size(380, 150),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            Font = new Font("Microsoft JhengHei UI", 9.5F)
        };

        var lbl = new Label { Text = "請輸入此常用路線名稱：", Location = new Point(14, 14), AutoSize = true };
        var txt = new TextBox { Location = new Point(14, 40), Width = 335, Text = defaultName };
        var btnOk = new Button { Text = "儲存", DialogResult = DialogResult.OK, Location = new Point(190, 74), Size = new Size(75, 28) };
        var btnCancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point(274, 74), Size = new Size(75, 28) };

        form.Controls.AddRange([lbl, txt, btnOk, btnCancel]);
        form.AcceptButton = btnOk;
        form.CancelButton = btnCancel;

        return form.ShowDialog() == DialogResult.OK ? txt.Text.Trim() : null;
    }

    private async Task RefreshTrafficAsync(bool showBalloonNotification = false, string? balloonTitlePrefix = null)
    {
        if (_isQuerying)
        {
            return;
        }

        _isQuerying = true;
        _btnRefresh.Enabled = false;
        _btnInstantRefresh.Enabled = false;
        _btnInstantRefresh.Text = "⏳ 更新中...";
        _lblFooterStatus.Text = "正在查詢即時路況...";

        try
        {
            RouteItem route = GetSelectedRoute();
            if (route.Id != "quick_custom")
            {
                _settings.LastSelectedRouteKey = route.Id;
                _settingsService.Save(_settings);
            }

            TrafficResult result = await _trafficService.QueryTrafficAsync(route, _settings);
            _lastResult = result;
            RenderResult(result);

            ConfigureAutoRefreshTimer();

            if (showBalloonNotification && result.PrimaryRoute is RouteOption primary)
            {
                string title = $"{balloonTitlePrefix ?? "通勤路況提醒"} — {CongestionEvaluator.GetStatusEmoji(primary.CongestionLevel)} {CongestionEvaluator.GetStatusText(primary.CongestionLevel)}";
                string delayPart = primary.HasLiveTraffic ? $"（塞車延誤 +{primary.TrafficDelayMinutes} 分）" : "（免費備援基準時間）";
                string body = $"{result.RouteName}\n預估行車 {primary.TravelTimeMinutes} 分鐘 {delayPart}\n預計抵達：{primary.EstimatedArrival:HH:mm}";
                ToolTipIcon tipIcon = primary.CongestionLevel == CongestionLevel.Congested ? ToolTipIcon.Warning : ToolTipIcon.Info;
                _notifyIcon.ShowBalloonTip(8000, title, body, tipIcon);
            }
        }
        catch (Exception ex)
        {
            string safeErr = SecurityGuard.RedactSecrets(ex.Message, _settings.TomTomApiKey);
            _pnlSourceBanner.BackColor = Color.FromArgb(254, 242, 242);
            _lblSourceBanner.ForeColor = Color.FromArgb(185, 28, 28);
            _lblSourceBanner.Text = $"❌ 查詢失敗：{safeErr}";
            _lblFooterStatus.Text = "查詢失敗，請檢查網路或設定";
            ApplyStatusIcon(CongestionLevel.Unknown);
        }
        finally
        {
            _isQuerying = false;
            _btnRefresh.Enabled = true;
            _btnInstantRefresh.Enabled = true;
            _btnInstantRefresh.Text = "⚡ 立即更新";
        }
    }

    private void RenderResult(TrafficResult result)
    {
        RouteOption? primary = result.PrimaryRoute;
        if (primary == null)
        {
            return;
        }

        // Source banner
        switch (result.DataSource)
        {
            case TrafficDataSource.TomTomLive:
                _pnlSourceBanner.BackColor = Color.FromArgb(236, 253, 245);
                _lblSourceBanner.ForeColor = Color.FromArgb(22, 101, 52);
                _lblSourceBanner.Text = "🟢 資料來源：TomTom 即時路況 API（含即時塞車延誤）";
                break;
            case TrafficDataSource.FreeOsrmFallback:
                _pnlSourceBanner.BackColor = Color.FromArgb(239, 246, 255);
                _lblSourceBanner.ForeColor = Color.FromArgb(30, 64, 175);
                _lblSourceBanner.Text = $"🔵 免費模式 (BRouter/OSM 基準路線與地圖；如需即時塞車延誤，可隨時至「⚙️ 設定」填入 TomTom Key) — {result.FallbackReason}";
                break;
            case TrafficDataSource.Demo:
                _pnlSourceBanner.BackColor = Color.FromArgb(239, 246, 255);
                _lblSourceBanner.ForeColor = Color.FromArgb(30, 64, 175);
                _lblSourceBanner.Text = "🧪 模擬測試模式（尚未呼叫外部 API；可至「⚙️ 設定」填入 TomTom Key 或關閉模擬模式）";
                break;
        }

        RenderHeroCard(result, primary);

        // Alternative routes table
        _lvAlternatives.BeginUpdate();
        _lvAlternatives.Items.Clear();
        foreach (RouteOption opt in result.Routes)
        {
            var item = new ListViewItem(opt.Label);
            item.SubItems.Add($"{opt.TravelTimeMinutes} 分");
            item.SubItems.Add(opt.HasLiveTraffic ? $"+{opt.TrafficDelayMinutes} 分" : "無即時");
            item.SubItems.Add($"{opt.DistanceKm:F1} km");
            item.SubItems.Add(opt.EstimatedArrival.ToString("HH:mm"));
            item.SubItems.Add($"{CongestionEvaluator.GetStatusEmoji(opt.CongestionLevel)} {CongestionEvaluator.GetStatusText(opt.CongestionLevel)}");
            item.ForeColor = CongestionEvaluator.GetStatusColor(opt.CongestionLevel);
            _lvAlternatives.Items.Add(item);
        }
        if (_lvAlternatives.Items.Count > 0)
        {
            _lvAlternatives.Items[0].Selected = true;
        }
        _lvAlternatives.EndUpdate();

        // Populate traffic incidents tab
        RenderIncidentsList(result);

        // Update interactive map
        _mapControl.TomTomApiKey = _settings.TomTomApiKey;
        _mapControl.SetTrafficResult(result, selectedRouteIndex: 0, fitBounds: true);

        // Update tray icon & tooltip (must stay <= 63 chars)
        ApplyStatusIcon(primary.CongestionLevel);
        string tooltip = $"{CongestionEvaluator.GetStatusText(primary.CongestionLevel)} {primary.TravelTimeMinutes}分 | {result.RouteName}";
        _notifyIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
    }

    private void RenderHeroCard(TrafficResult result, RouteOption option)
    {
        Color statusColor = CongestionEvaluator.GetStatusColor(option.CongestionLevel);
        Color lightBg = CongestionEvaluator.GetLightBackgroundColor(option.CongestionLevel);
        string modeLabel = result.TravelMode == TravelMode.Motorcycle ? "🏍️ 機車" : "🚗 開車";

        _pnlStatusStrip.BackColor = statusColor;
        _lblRouteTitle.Text = $"{result.RouteName} [{modeLabel}] — {option.Label}";

        _lblCongestionBadge.BackColor = lightBg;
        _lblCongestionBadge.ForeColor = statusColor;
        _lblCongestionBadge.Text = $"{CongestionEvaluator.GetStatusEmoji(option.CongestionLevel)} {CongestionEvaluator.GetStatusText(option.CongestionLevel)}";

        _lblDuration.Text = $"{option.TravelTimeMinutes} 分鐘";
        _lblDelay.ForeColor = option.HasLiveTraffic ? statusColor : Color.FromArgb(37, 99, 235);
        _lblDelay.Text = option.HasLiveTraffic
            ? (option.TrafficDelayMinutes > 0 ? $"塞車延誤 +{option.TrafficDelayMinutes} 分鐘" : "目前無明顯延誤")
            : "備援基準時間（無即時塞車）";

        _lblEtaAndDist.Text = $"起：{result.OriginDisplay} → 終：{result.DestDisplay}";
        string incNote = result.Incidents.Count > 0 ? $" | ⚠️ {result.Incidents.Count} 起事件" : string.Empty;
        _lblUpdatedAt.Text = $"抵達 {option.EstimatedArrival:HH:mm} | {option.DistanceKm:F1} km | {result.QueriedAt:HH:mm}{incNote}";
    }

    private void RenderIncidentsList(TrafficResult result)
    {
        _tabIncidents.Text = $"⚠️ 交通事件 ({result.Incidents.Count})";

        if (result.DataSource == TrafficDataSource.FreeOsrmFallback)
        {
            _lblIncidentHint.ForeColor = Color.FromArgb(30, 64, 175);
            _lblIncidentHint.Text = "ℹ️ 免費模式不含即時交通事件；至「⚙️ 設定」填入 TomTom Key 即可啟用。";
        }
        else if (result.Incidents.Count == 0)
        {
            _lblIncidentHint.ForeColor = Color.FromArgb(22, 101, 52);
            _lblIncidentHint.Text = "✅ 目前沿線周邊無重大交通事件。";
        }
        else
        {
            _lblIncidentHint.ForeColor = Color.FromArgb(180, 83, 9);
            _lblIncidentHint.Text = $"⚠️ 沿線周邊共 {result.Incidents.Count} 起交通事件（點擊任一列可於右側地圖定位詳情）";
        }

        _lvIncidents.BeginUpdate();
        _lvIncidents.Items.Clear();
        foreach (TrafficIncident inc in result.Incidents)
        {
            var item = new ListViewItem(inc.CategoryName);
            item.SubItems.Add(inc.RoadLocation);
            item.SubItems.Add(inc.Description);
            item.SubItems.Add(inc.DelayMinutes > 0 ? $"+{inc.DelayMinutes} 分" : "--");
            item.ForeColor = inc.Severity == CongestionLevel.Congested
                ? Color.FromArgb(185, 28, 28)
                : Color.FromArgb(180, 83, 9);
            _lvIncidents.Items.Add(item);
        }
        _lvIncidents.EndUpdate();
    }

    private void ApplyStatusIcon(CongestionLevel level)
    {
        Icon newIcon = TrayIconHelper.CreateStatusIcon(level);
        Icon? oldIcon = _currentStatusIcon;

        _currentStatusIcon = newIcon;
        _notifyIcon.Icon = newIcon;

        oldIcon?.Dispose();
    }

    private void SyncRefreshDropdownFromSettings()
    {
        _suppressSelectionEvents = true;
        try
        {
            int targetIdx = 0;
            if (!_settings.AutoRefreshEnabled)
            {
                targetIdx = 0;
            }
            else
            {
                bool found = false;
                for (int i = 0; i < _cboRefreshInterval.Items.Count; i++)
                {
                    if (_cboRefreshInterval.Items[i] is RefreshIntervalEntry entry &&
                        entry.Enabled && entry.Minutes == _settings.AutoRefreshMinutes)
                    {
                        targetIdx = i;
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    // Add custom user-configured interval from SettingsForm
                    var customEntry = new RefreshIntervalEntry(true, _settings.AutoRefreshMinutes, $"每 {_settings.AutoRefreshMinutes} 分");
                    _cboRefreshInterval.Items.Add(customEntry);
                    targetIdx = _cboRefreshInterval.Items.Count - 1;
                }
            }

            _cboRefreshInterval.SelectedIndex = targetIdx;
        }
        finally
        {
            _suppressSelectionEvents = false;
        }
    }

    private void OnQuickRefreshIntervalChanged()
    {
        if (_suppressSelectionEvents || _cboRefreshInterval.SelectedItem is not RefreshIntervalEntry entry)
        {
            return;
        }

        _settings.AutoRefreshEnabled = entry.Enabled;
        if (entry.Enabled)
        {
            _settings.AutoRefreshMinutes = entry.Minutes;
        }

        _settingsService.Save(_settings);
        ConfigureAutoRefreshTimer();
    }

    private void ConfigureAutoRefreshTimer()
    {
        _refreshTimer.Stop();
        if (!_settings.AutoRefreshEnabled)
        {
            UpdateCountdownLabel();
            return;
        }

        int minutes = Math.Clamp(_settings.AutoRefreshMinutes, 1, 120);
        _refreshTimer.Interval = minutes * 60 * 1000;
        _nextAutoRefreshAt = DateTimeOffset.Now.AddMinutes(minutes);
        _refreshTimer.Start();
        UpdateCountdownLabel();
    }

    private void UpdateCountdownLabel()
    {
        if (_isQuerying)
        {
            return;
        }

        if (!_settings.AutoRefreshEnabled)
        {
            _lblFooterStatus.Text = "⏸️ 自動更新已關閉（可由左側選單或設定開啟）";
            return;
        }

        TimeSpan remaining = _nextAutoRefreshAt - DateTimeOffset.Now;
        if (remaining < TimeSpan.Zero)
        {
            remaining = TimeSpan.Zero;
        }

        _lblFooterStatus.Text = $"⏱️ 下次自動更新：{remaining:mm\\:ss}（每 {_settings.AutoRefreshMinutes} 分鐘）";
    }

    private async Task CheckCommuteAlertsAsync()
    {
        CommuteAlertType due = _alertScheduler.CheckDueAlert(_settings, DateTime.Now);
        if (due == CommuteAlertType.MorningToWork)
        {
            await SelectCommuteDirectionAsync(KeyToWork);
            await RefreshTrafficAsync(showBalloonNotification: true, balloonTitlePrefix: "☀️ 上班出門路況提醒");
        }
        else if (due == CommuteAlertType.EveningToHome)
        {
            await SelectCommuteDirectionAsync(KeyToHome);
            await RefreshTrafficAsync(showBalloonNotification: true, balloonTitlePrefix: "🌙 下班回家路況提醒");
        }
    }

    private async Task OpenSettingsAsync()
    {
        using var dlg = new SettingsForm(_settings, _trafficService);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _settingsService.Save(_settings);
            if (dlg.ApiKeyChanged)
            {
                _mapTileService.ClearTrafficOverlayCache();
            }

            _mapControl.TomTomApiKey = _settings.TomTomApiKey;
            SyncQuickInputsFromSelectedPreset();
            SyncRefreshDropdownFromSettings();
            ConfigureAutoRefreshTimer();
            await RefreshTrafficAsync();
        }
    }

    private async Task OpenRouteManagerAsync()
    {
        using var dlg = new RouteManagerForm(_settings, _trafficService);
        dlg.ShowDialog(this);
        _settingsService.Save(_settings);
        PopulateRouteDropdown();
        await RefreshTrafficAsync();
    }

    private void OpenGoogleMaps()
    {
        if (_lastResult == null)
        {
            MessageBox.Show("請先完成一次路況查詢後再開啟 Google Maps。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try
        {
            string url = SecurityGuard.BuildSafeGoogleMapsUrl(_lastResult.OriginPoint, _lastResult.DestPoint, _lastResult.TravelMode);
            if (!SecurityGuard.IsAllowedExternalUrl(url))
            {
                MessageBox.Show("已攔截非預期外部連結。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"無法開啟 Google Maps：{ex.Message}", "錯誤", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void ExitApplication()
    {
        _allowExit = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowExit && _settings.MinimizeToTrayOnClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            _notifyIcon.ShowBalloonTip(3000, "TrafficChecker 仍在背景運行", "程式已縮小至右下角系統匣，將持續定時更新路況與提醒。", ToolTipIcon.Info);
            return;
        }

        _refreshTimer.Dispose();
        _countdownTimer.Dispose();
        _alertTimer.Dispose();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _currentStatusIcon?.Dispose();
        base.OnFormClosing(e);
    }

    private sealed record ComboRouteEntry(string Key, string Display)
    {
        public override string ToString() => Display;
    }

    private sealed record RefreshIntervalEntry(bool Enabled, int Minutes, string Display)
    {
        public override string ToString() => Display;
    }
}
