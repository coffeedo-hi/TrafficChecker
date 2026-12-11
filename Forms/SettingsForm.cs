using System.Diagnostics;
using System.Drawing;
using TrafficChecker.Models;
using TrafficChecker.Security;
using TrafficChecker.Services;

namespace TrafficChecker.Forms;

public sealed class SettingsForm : Form
{
    private readonly AppSettings _settings;
    private readonly ResilientTrafficService _trafficService;

    private readonly TextBox _txtApiKey;
    private readonly CheckBox _chkFreeFallback;
    private readonly CheckBox _chkDemoMode;
    private readonly TextBox _txtHome;
    private readonly TextBox _txtWork;
    private readonly CheckBox _chkAutoRefresh;
    private readonly NumericUpDown _numRefresh;
    private readonly CheckBox _chkMinTray;

    private readonly CheckBox _chkMorning;
    private readonly TextBox _txtMorningTime;
    private readonly CheckBox[] _morningDays;

    private readonly CheckBox _chkEvening;
    private readonly TextBox _txtEveningTime;
    private readonly CheckBox[] _eveningDays;

    private readonly Label _lblGeoStatus;

    private double? _homeLat;
    private double? _homeLon;
    private double? _workLat;
    private double? _workLon;

    private static readonly (DayOfWeek Day, string Label)[] DayMap =
    [
        (DayOfWeek.Monday, "一"),
        (DayOfWeek.Tuesday, "二"),
        (DayOfWeek.Wednesday, "三"),
        (DayOfWeek.Thursday, "四"),
        (DayOfWeek.Friday, "五"),
        (DayOfWeek.Saturday, "六"),
        (DayOfWeek.Sunday, "日")
    ];

    public bool ApiKeyChanged { get; private set; }

    public SettingsForm(AppSettings settings, ResilientTrafficService trafficService)
    {
        _settings = settings;
        _trafficService = trafficService;

        _homeLat = settings.HomeLat;
        _homeLon = settings.HomeLon;
        _workLat = settings.WorkLat;
        _workLon = settings.WorkLon;

        Text = "⚙️ 系統與通勤設定";
        Size = new Size(590, 610);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft JhengHei UI", 9.5F);
        BackColor = Color.White;

        // Group 1: API & Fallback
        var grpApi = new GroupBox
        {
            Text = "API 與備援設定（TomTom Key 可留空，隨時可填入或清除）",
            Location = new Point(16, 12),
            Size = new Size(540, 145)
        };

        grpApi.Controls.Add(new Label { Text = "TomTom API Key：", Location = new Point(14, 28), AutoSize = true });
        _txtApiKey = new TextBox
        {
            Location = new Point(142, 25),
            Width = 230,
            UseSystemPasswordChar = true,
            PlaceholderText = "留空或隨時填入 Key",
            Text = settings.TomTomApiKey
        };

        var chkShowKey = new CheckBox
        {
            Text = "顯示",
            Location = new Point(378, 27),
            AutoSize = true
        };
        chkShowKey.CheckedChanged += (_, _) => _txtApiKey.UseSystemPasswordChar = !chkShowKey.Checked;

        var btnClearKey = new Button
        {
            Text = "清除",
            Location = new Point(432, 24),
            Size = new Size(46, 25)
        };
        btnClearKey.Click += (_, _) => _txtApiKey.Clear();

        var lnkPortal = new LinkLabel
        {
            Text = "申請Key",
            Location = new Point(483, 28),
            AutoSize = true
        };
        lnkPortal.LinkClicked += (_, _) => OpenSafeUrl("https://developer.tomtom.com/");

        _chkFreeFallback = new CheckBox
        {
            Text = "TomTom API 失效或未填 Key 時，自動切換免費備援 API (OSRM + Nominatim)",
            Location = new Point(14, 62),
            AutoSize = true,
            Checked = settings.EnableFreeFallback
        };

        _chkDemoMode = new CheckBox
        {
            Text = "啟用模擬測試模式（不呼叫外部 API，使用內建模擬路況預覽畫面）",
            Location = new Point(14, 92),
            AutoSize = true,
            Checked = settings.UseDemoMode
        };

        grpApi.Controls.Add(new Label
        {
            Text = "提示：填入 Key 後按「儲存設定」立即生效；留空儲存即清除本機金鑰。",
            Location = new Point(14, 118),
            AutoSize = true,
            ForeColor = Color.FromArgb(71, 85, 105),
            Font = new Font("Microsoft JhengHei UI", 8.5F)
        });

        grpApi.Controls.AddRange([_txtApiKey, chkShowKey, btnClearKey, lnkPortal, _chkFreeFallback, _chkDemoMode]);

        // Group 2: Home & Work
        var grpCommute = new GroupBox
        {
            Text = "家與公司地址（支援中文地址、地標或 緯度,經度）",
            Location = new Point(16, 168),
            Size = new Size(540, 130)
        };

        grpCommute.Controls.Add(new Label { Text = "🏠 住家：", Location = new Point(14, 30), AutoSize = true });
        _txtHome = new TextBox { Location = new Point(90, 27), Width = 280, Text = settings.HomeAddress };
        _txtHome.TextChanged += (_, _) => { _homeLat = null; _homeLon = null; };

        grpCommute.Controls.Add(new Label { Text = "🏢 公司：", Location = new Point(14, 64), AutoSize = true });
        _txtWork = new TextBox { Location = new Point(90, 61), Width = 280, Text = settings.WorkAddress };
        _txtWork.TextChanged += (_, _) => { _workLat = null; _workLon = null; };

        var btnSwap = new Button { Text = "⇄ 對調", Location = new Point(378, 27), Size = new Size(64, 62) };
        btnSwap.Click += (_, _) => SwapHomeWork();

        var btnTestGeo = new Button { Text = "📍 解析", Location = new Point(448, 27), Size = new Size(76, 62) };
        btnTestGeo.Click += async (_, _) => await TestHomeWorkAsync();

        _lblGeoStatus = new Label
        {
            Location = new Point(14, 98),
            Size = new Size(510, 22),
            ForeColor = Color.FromArgb(71, 85, 105)
        };

        grpCommute.Controls.AddRange([_txtHome, _txtWork, btnSwap, btnTestGeo, _lblGeoStatus]);

        // Group 3: Auto Refresh & Commute Alerts
        var grpAuto = new GroupBox
        {
            Text = "定時更新與上下班出門前自動通知",
            Location = new Point(16, 308),
            Size = new Size(540, 204)
        };

        _chkAutoRefresh = new CheckBox
        {
            Text = "啟用自動更新，每",
            Location = new Point(14, 27),
            AutoSize = true,
            Checked = settings.AutoRefreshEnabled
        };

        _numRefresh = new NumericUpDown
        {
            Location = new Point(155, 24),
            Width = 62,
            Minimum = 1,
            Maximum = 120,
            Value = Math.Clamp(settings.AutoRefreshMinutes, 1, 120),
            Enabled = settings.AutoRefreshEnabled
        };
        _chkAutoRefresh.CheckedChanged += (_, _) => _numRefresh.Enabled = _chkAutoRefresh.Checked;

        var lblMinUnit = new Label
        {
            Text = "分鐘",
            Location = new Point(222, 28),
            AutoSize = true
        };

        _chkMinTray = new CheckBox
        {
            Text = "關閉視窗時縮小至系統匣",
            Location = new Point(280, 27),
            AutoSize = true,
            Checked = settings.MinimizeToTrayOnClose
        };

        // Morning alert
        _chkMorning = new CheckBox
        {
            Text = "☀️ 上班通知 (家→公司)",
            Location = new Point(14, 68),
            AutoSize = true,
            Checked = settings.MorningAlert.Enabled
        };
        _txtMorningTime = new TextBox
        {
            Location = new Point(225, 65),
            Width = 68,
            Text = settings.MorningAlert.TimeHHmm
        };
        var lblMorningFmt = new Label { Text = "(HH:mm)", Location = new Point(300, 69), AutoSize = true, ForeColor = Color.Gray };
        _morningDays = CreateDayCheckboxes(grpAuto, 34, 96, settings.MorningAlert.ActiveDays);

        // Evening alert
        _chkEvening = new CheckBox
        {
            Text = "🌙 下班通知 (公司→家)",
            Location = new Point(14, 134),
            AutoSize = true,
            Checked = settings.EveningAlert.Enabled
        };
        _txtEveningTime = new TextBox
        {
            Location = new Point(225, 131),
            Width = 68,
            Text = settings.EveningAlert.TimeHHmm
        };
        var lblEveningFmt = new Label { Text = "(HH:mm)", Location = new Point(300, 135), AutoSize = true, ForeColor = Color.Gray };
        _eveningDays = CreateDayCheckboxes(grpAuto, 34, 162, settings.EveningAlert.ActiveDays);

        // Add input controls first so they stay above labels in Z-order
        grpAuto.Controls.AddRange([_numRefresh, _txtMorningTime, _txtEveningTime, _chkAutoRefresh, lblMinUnit, _chkMinTray, _chkMorning, lblMorningFmt, _chkEvening, lblEveningFmt]);

        // Footer buttons
        var btnSave = new Button
        {
            Text = "💾 儲存設定",
            Location = new Point(340, 522),
            Size = new Size(105, 34),
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        btnSave.Click += async (_, _) => await SaveSettingsAsync();

        var btnCancel = new Button
        {
            Text = "取消",
            Location = new Point(455, 522),
            Size = new Size(100, 34),
            DialogResult = DialogResult.Cancel
        };

        Controls.AddRange([grpApi, grpCommute, grpAuto, btnSave, btnCancel]);
    }

    private static CheckBox[] CreateDayCheckboxes(Control parent, int startX, int y, List<DayOfWeek> activeDays)
    {
        var boxes = new CheckBox[DayMap.Length];
        for (int i = 0; i < DayMap.Length; i++)
        {
            boxes[i] = new CheckBox
            {
                Text = $"週{DayMap[i].Label}",
                Location = new Point(startX + i * 68, y),
                AutoSize = true,
                Checked = activeDays.Contains(DayMap[i].Day),
                Tag = DayMap[i].Day
            };
            parent.Controls.Add(boxes[i]);
        }

        return boxes;
    }

    private void SwapHomeWork()
    {
        (string tmpAddr, double? tmpLat, double? tmpLon) = (_txtHome.Text, _homeLat, _homeLon);
        (double? wLat, double? wLon) = (_workLat, _workLon);

        _txtHome.Text = _txtWork.Text;
        _txtWork.Text = tmpAddr;

        _homeLat = wLat;
        _homeLon = wLon;
        _workLat = tmpLat;
        _workLon = tmpLon;

        _lblGeoStatus.ForeColor = Color.FromArgb(37, 99, 235);
        _lblGeoStatus.Text = "⇄ 已對調住家與公司地址，請按「儲存設定」套用。";
    }

    private async Task TestHomeWorkAsync()
    {
        try
        {
            _lblGeoStatus.ForeColor = Color.FromArgb(37, 99, 235);
            _lblGeoStatus.Text = "正在解析住家與公司座標...";

            var tempSettings = new AppSettings
            {
                TomTomApiKey = _txtApiKey.Text.Trim(),
                EnableFreeFallback = _chkFreeFallback.Checked,
                UseDemoMode = _chkDemoMode.Checked
            };

            var homeRes = await _trafficService.ResolveAddressAsync(_txtHome.Text, tempSettings);
            var workRes = await _trafficService.ResolveAddressAsync(_txtWork.Text, tempSettings);

            _homeLat = homeRes.Point.Lat;
            _homeLon = homeRes.Point.Lon;
            _workLat = workRes.Point.Lat;
            _workLon = workRes.Point.Lon;

            string note = (homeRes.UsedFallback || workRes.UsedFallback) ? "（使用免費備援解析）" : "";
            _lblGeoStatus.ForeColor = Color.FromArgb(22, 163, 74);
            _lblGeoStatus.Text = $"✅ 解析成功{note}：家 ({_homeLat:F4},{_homeLon:F4}) / 公司 ({_workLat:F4},{_workLon:F4})";
        }
        catch (Exception ex)
        {
            _lblGeoStatus.ForeColor = Color.FromArgb(220, 38, 38);
            _lblGeoStatus.Text = $"❌ 解析失敗：{SecurityGuard.RedactSecrets(ex.Message, _txtApiKey.Text)}";
        }
    }

    private async Task SaveSettingsAsync()
    {
        if (!CommuteAlertScheduler.TryParseTime(_txtMorningTime.Text, out _) ||
            !CommuteAlertScheduler.TryParseTime(_txtEveningTime.Text, out _))
        {
            MessageBox.Show("提醒時間格式必須為 HH:mm（例如 08:00、17:50）。", "格式錯誤", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string newKey = _txtApiKey.Text.Trim();
        ApiKeyChanged = !string.Equals(_settings.TomTomApiKey, newKey, StringComparison.Ordinal);

        _settings.TomTomApiKey = newKey;
        _settings.EnableFreeFallback = _chkFreeFallback.Checked;
        _settings.UseDemoMode = _chkDemoMode.Checked;
        _settings.HomeAddress = SecurityGuard.SanitizeAddressInput(_txtHome.Text);
        _settings.WorkAddress = SecurityGuard.SanitizeAddressInput(_txtWork.Text);

        if (!_homeLat.HasValue || !_workLat.HasValue)
        {
            await TestHomeWorkAsync();
        }

        _settings.HomeLat = _homeLat;
        _settings.HomeLon = _homeLon;
        _settings.WorkLat = _workLat;
        _settings.WorkLon = _workLon;

        _settings.AutoRefreshEnabled = _chkAutoRefresh.Checked;
        _settings.AutoRefreshMinutes = (int)_numRefresh.Value;
        _settings.MinimizeToTrayOnClose = _chkMinTray.Checked;

        _settings.MorningAlert.Enabled = _chkMorning.Checked;
        _settings.MorningAlert.TimeHHmm = _txtMorningTime.Text.Trim();
        _settings.MorningAlert.ActiveDays = _morningDays.Where(c => c.Checked).Select(c => (DayOfWeek)c.Tag!).ToList();

        _settings.EveningAlert.Enabled = _chkEvening.Checked;
        _settings.EveningAlert.TimeHHmm = _txtEveningTime.Text.Trim();
        _settings.EveningAlert.ActiveDays = _eveningDays.Where(c => c.Checked).Select(c => (DayOfWeek)c.Tag!).ToList();

        DialogResult = DialogResult.OK;
        Close();
    }

    private void OpenSafeUrl(string url)
    {
        if (!SecurityGuard.IsAllowedExternalUrl(url))
        {
            return;
        }

        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
}
