using System.Drawing;
using TrafficChecker.Models;
using TrafficChecker.Security;
using TrafficChecker.Services;

namespace TrafficChecker.Forms;

public sealed class RouteManagerForm : Form
{
    private readonly AppSettings _settings;
    private readonly ResilientTrafficService _trafficService;

    private readonly ListBox _lstRoutes;
    private readonly TextBox _txtName;
    private readonly TextBox _txtOrigin;
    private readonly TextBox _txtDest;
    private readonly ComboBox _cboMode;
    private readonly Label _lblStatus;

    private double? _editingOriginLat;
    private double? _editingOriginLon;
    private double? _editingDestLat;
    private double? _editingDestLon;

    public RouteManagerForm(AppSettings settings, ResilientTrafficService trafficService)
    {
        _settings = settings;
        _trafficService = trafficService;

        Text = "📍 管理常用路線";
        Size = new Size(680, 420);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft JhengHei UI", 9.5F);
        BackColor = Color.White;

        var lblList = new Label { Text = "已儲存的常用路線：", Location = new Point(16, 16), AutoSize = true };
        _lstRoutes = new ListBox { Location = new Point(16, 42), Size = new Size(220, 270) };
        _lstRoutes.SelectedIndexChanged += (_, _) => LoadSelectedRoute();

        var btnNew = new Button { Text = "➕ 新增空白", Location = new Point(16, 322), Size = new Size(105, 32) };
        btnNew.Click += (_, _) => ClearEditor();

        var btnDelete = new Button { Text = "🗑️ 刪除", Location = new Point(131, 322), Size = new Size(105, 32) };
        btnDelete.Click += (_, _) => DeleteSelectedRoute();

        int rx = 258;
        Controls.Add(new Label { Text = "路線名稱：", Location = new Point(rx, 42), AutoSize = true });
        _txtName = new TextBox { Location = new Point(rx, 66), Width = 385, PlaceholderText = "例如：去客戶公司、假日去大賣場" };

        Controls.Add(new Label { Text = "起點（地址、地標或 緯度,經度）：", Location = new Point(rx, 104), AutoSize = true });
        _txtOrigin = new TextBox { Location = new Point(rx, 128), Width = 385, PlaceholderText = "例如：台北車站 或 25.0478,121.5170" };
        _txtOrigin.TextChanged += (_, _) => { _editingOriginLat = null; _editingOriginLon = null; };

        Controls.Add(new Label { Text = "終點（地址、地標或 緯度,經度）：", Location = new Point(rx, 166), AutoSize = true });
        _txtDest = new TextBox { Location = new Point(rx, 190), Width = 385, PlaceholderText = "例如：桃園國際機場" };
        _txtDest.TextChanged += (_, _) => { _editingDestLat = null; _editingDestLon = null; };

        Controls.Add(new Label { Text = "預設交通工具：", Location = new Point(rx, 228), AutoSize = true });
        _cboMode = new ComboBox
        {
            Location = new Point(rx, 252),
            Width = 160,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _cboMode.Items.AddRange(["🚗 開車", "🏍️ 機車"]);
        _cboMode.SelectedIndex = 0;

        var btnTestResolve = new Button { Text = "📍 測試解析座標", Location = new Point(rx + 175, 250), Size = new Size(135, 30) };
        btnTestResolve.Click += async (_, _) => await TestResolveAsync();

        _lblStatus = new Label
        {
            Location = new Point(rx, 290),
            Size = new Size(385, 24),
            ForeColor = Color.FromArgb(71, 85, 105)
        };

        var btnSaveRoute = new Button
        {
            Text = "💾 儲存此路線",
            Location = new Point(rx, 322),
            Size = new Size(130, 32),
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        btnSaveRoute.Click += async (_, _) => await SaveRouteAsync();

        var btnClose = new Button
        {
            Text = "完成關閉",
            Location = new Point(rx + 280, 322),
            Size = new Size(105, 32),
            DialogResult = DialogResult.OK
        };

        Controls.AddRange([lblList, _lstRoutes, btnNew, btnDelete, _txtName, _txtOrigin, _txtDest, _cboMode, btnTestResolve, _lblStatus, btnSaveRoute, btnClose]);

        RefreshList();
    }

    private void RefreshList()
    {
        _lstRoutes.Items.Clear();
        foreach (RouteItem r in _settings.CustomRoutes)
        {
            _lstRoutes.Items.Add(r);
        }
    }

    private void LoadSelectedRoute()
    {
        if (_lstRoutes.SelectedItem is not RouteItem item)
        {
            return;
        }

        _txtName.Text = item.Name;
        _txtOrigin.Text = item.OriginText;
        _txtDest.Text = item.DestText;
        _editingOriginLat = item.OriginLat;
        _editingOriginLon = item.OriginLon;
        _editingDestLat = item.DestLat;
        _editingDestLon = item.DestLon;
        _cboMode.SelectedIndex = item.TravelMode == TravelMode.Motorcycle ? 1 : 0;
        _lblStatus.Text = string.Empty;
    }

    private void ClearEditor()
    {
        _lstRoutes.ClearSelected();
        _txtName.Clear();
        _txtOrigin.Clear();
        _txtDest.Clear();
        _editingOriginLat = null;
        _editingOriginLon = null;
        _editingDestLat = null;
        _editingDestLon = null;
        _cboMode.SelectedIndex = 0;
        _lblStatus.Text = "請輸入新路線資訊後按「儲存此路線」。";
    }

    private void DeleteSelectedRoute()
    {
        if (_lstRoutes.SelectedItem is not RouteItem item)
        {
            return;
        }

        _settings.CustomRoutes.Remove(item);
        RefreshList();
        ClearEditor();
    }

    private async Task TestResolveAsync()
    {
        try
        {
            _lblStatus.ForeColor = Color.FromArgb(37, 99, 235);
            _lblStatus.Text = "正在解析起訖點座標...";

            var oRes = await _trafficService.ResolveAddressAsync(_txtOrigin.Text, _settings);
            var dRes = await _trafficService.ResolveAddressAsync(_txtDest.Text, _settings);

            _editingOriginLat = oRes.Point.Lat;
            _editingOriginLon = oRes.Point.Lon;
            _editingDestLat = dRes.Point.Lat;
            _editingDestLon = dRes.Point.Lon;

            string src = (oRes.UsedFallback || dRes.UsedFallback) ? "（使用免費備援解析）" : "";
            _lblStatus.ForeColor = Color.FromArgb(22, 163, 74);
            _lblStatus.Text = $"✅ 座標解析成功{src}";
        }
        catch (Exception ex)
        {
            _lblStatus.ForeColor = Color.FromArgb(220, 38, 38);
            _lblStatus.Text = $"❌ 解析失敗：{SecurityGuard.RedactSecrets(ex.Message, _settings.TomTomApiKey)}";
        }
    }

    private async Task SaveRouteAsync()
    {
        string name = SecurityGuard.SanitizeAddressInput(_txtName.Text);
        string origin = SecurityGuard.SanitizeAddressInput(_txtOrigin.Text);
        string dest = SecurityGuard.SanitizeAddressInput(_txtDest.Text);

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(origin) || string.IsNullOrWhiteSpace(dest))
        {
            MessageBox.Show("請完整填寫路線名稱、起點與終點。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!_editingOriginLat.HasValue || !_editingDestLat.HasValue)
        {
            await TestResolveAsync();
        }

        TravelMode mode = _cboMode.SelectedIndex == 1 ? TravelMode.Motorcycle : TravelMode.Car;

        if (_lstRoutes.SelectedItem is RouteItem existing)
        {
            existing.Name = name;
            existing.OriginText = origin;
            existing.OriginLat = _editingOriginLat;
            existing.OriginLon = _editingOriginLon;
            existing.DestText = dest;
            existing.DestLat = _editingDestLat;
            existing.DestLon = _editingDestLon;
            existing.TravelMode = mode;
        }
        else
        {
            _settings.CustomRoutes.Add(new RouteItem
            {
                Name = name,
                OriginText = origin,
                OriginLat = _editingOriginLat,
                OriginLon = _editingOriginLon,
                DestText = dest,
                DestLat = _editingDestLat,
                DestLon = _editingDestLon,
                TravelMode = mode
            });
        }

        RefreshList();
        _lblStatus.ForeColor = Color.FromArgb(22, 163, 74);
        _lblStatus.Text = "✅ 路線已儲存。";
    }
}
