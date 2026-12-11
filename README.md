# TrafficChecker — Windows 10 即時交通擁塞查詢與互動地圖工具

以 **C# (.NET 8.0 WinForms)** 開發的 Windows 10 輕量桌面通勤路況工具（單一獨立執行檔 `TrafficChecker.exe`），讓您在上班、下班或外出前一眼掌握路況、行車時間、替代路線與互動地圖。

## ✨ 主要功能

- **🗺️ 內建互動式擁塞地圖（免外部瀏覽器）**
  - 原生 WinForms 雙緩衝互動地圖，支援滑鼠拖曳平移、以游標為中心的滾輪縮放、`＋`/`－` 與 `🎯 置中路線`。
  - 載入 OpenStreetMap 底圖（自動備援 CartoDB），填入 TomTom Key 時可疊加 **TomTom 全區即時路況圖層 (`flow/relative0`)**、路線分段紅/黃/綠塞車標示，以及**沿線交通事件標記**。
  - 點擊左側「替代路線比較」可高亮地圖路線；點擊「**⚠️ 交通事件**」清單任一列，地圖自動平移縮放定位並顯示事件浮動詳情卡片。
- **⚠️ TomTom 即時交通事件整合 (Traffic Incident Details API v5)**
  - 填入 TomTom API Key 後，自動查詢通勤路線沿線周邊的即時交通事件（繁體中文），涵蓋 **💥 車禍事故、🏗️ 道路施工、🚧 車道封閉、⛔ 道路封閉、🔧 故障車輛、🚗 嚴重壅塞、🌧️ 天氣/積水警示**，並依嚴重度與延誤時間排序。
  - 地圖上方提供 `⚠️ 事件標記` 核取方塊可隨時開關顯示。
- **🆓 無 API Key 也可即開即用（免費備援引擎）**
  - 未填入 TomTom Key 或 TomTom 失效時，自動無縫切換至免 Key HTTPS 免費引擎：**BRouter (OSM)**（平行取得最多 3 條替代路線與完整道路折線）+ **OSM Nominatim / Photon**（免費地址解析）。
  - 隨時可在「⚙️ 設定」貼入免費的 TomTom API Key（支援顯示/隱藏與一鍵清除），立即升級為台灣即時塞車延誤與全區路況紅黃綠線。
- **📍 主畫面快速起訖點與通勤一鍵切換**
  - 主畫面頂部直接內建「**📍 起點 / 🏁 終點**」輸入列，支援輸入地址、地標或 `緯度,經度`，按 `Enter` 立即查詢、`⇄` 一鍵對調，以及 `⭐ 存為常用` 一鍵收藏。
  - 支援設定住家與公司地址（附 `⇄ 對調` 按鈕），一鍵切換 `☀️ 上班 (家→公司)` / `🌙 下班 (公司→家)` 與 `🚗 開車 / 🏍️ 機車`。
- **⏱️ 自動更新倒數、⚡ 立即更新與系統匣常駐**
  - 底部提供自動更新頻率快速切換（`關閉 / 每 1 / 3 / 5 / 10 / 15 / 30 分`）、每秒即時倒數顯示，以及 **`⚡ 立即更新`** 按鈕（免等倒數立刻刷新路況與地圖圖層）。
  - 關閉視窗縮小至右下角系統匣常駐，系統匣圖示隨路況動態變色（綠/黃/紅/藍）；支援平日「上班前 / 下班前」定時自動推播通知。
  - 內嵌專屬多解析度交通號誌程式圖示（`Assets/app.ico`）。
- **🔒 內建資安防護**
  - TomTom API Key 以 **Windows DPAPI (`CurrentUser`)** 加密儲存於 `%AppData%\TrafficChecker\settings.json`，絕不明文落地。
  - 強制 HTTPS 連線驗證、經緯度與地址防注入驗證、外部 Google Maps 連結白名單防護，以及錯誤訊息金鑰自動脫敏。

---

## 🚀 快速開始

1. **直接執行**：
   - 下載並雙擊專案根目錄的 `TrafficChecker.exe`（單一獨立執行檔，需 Windows 10/11 與 [.NET 8.0 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)）。
   - 未填入任何 API Key 即可直接以免費引擎（BRouter / OSM）查詢路線、時間與互動地圖。
2. **選填免費 TomTom API Key（啟用即時塞車延誤與全區路況圖層）**：
   - 前往 [TomTom Developer Portal](https://developer.tomtom.com/) 免費註冊（免綁信用卡，每日提供 2,500 次免費額度）。
   - 開啟本程式「⚙️ 設定」→ 貼入 `TomTom API Key` → 按「💾 儲存設定」立即生效；留空儲存即可清除。

---

## 🛠️ 自行建置與測試

需要 `.NET 8.0 SDK`，執行專案內的 `build.bat` 即可自動完成測試、套件漏洞掃描與單一執行檔發行：

```bat
build.bat
```

或手動執行指令：

```powershell
# 執行全部單元與資安測試
dotnet test TrafficChecker.Tests\TrafficChecker.Tests.csproj -c Release

# 發行單一獨立執行檔
dotnet publish TrafficChecker.csproj -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:DebugType=None -p:DebugSymbols=false -o publish
```

---

## 📁 專案結構

```text
TrafficChecker/
├── Assets/app.ico                 # 多解析度交通號誌程式 ICON
├── Controls/TrafficMapControl.cs  # 原生 WinForms 互動式擁塞地圖元件
├── Forms/
│   ├── MainForm.cs                # 主視窗（起訖點列、路況卡片、替代路線、地圖、系統匣）
│   ├── SettingsForm.cs            # 設定視窗（TomTom Key、家/公司、自動更新與提醒排程）
│   └── RouteManagerForm.cs        # 常用路線管理視窗
├── Models/                        # AppSettings、RouteItem、TrafficResult 資料模型
├── Security/                      # DPAPI 金鑰加密 (SecretProtector) 與輸入/URL 防護 (SecurityGuard)
├── Services/                      # TomTom、BRouter/OSRM/Nominatim/Photon、圖磚快取、擁塞判定、排程
├── TrafficChecker.Tests/          # xUnit 單元、投影、容錯、交通事件與資安測試（31 項）
├── build.bat                      # 一鍵測試、掃描與單檔發行腳本
├── SECURITY_AUDIT.md              # 資安檢核報告
└── TrafficChecker.exe             # 預先打包的單一執行檔 (win-x64)
```
