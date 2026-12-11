# TrafficChecker 資安檢核報告 (Security Audit Report)

- **更新日期**：2026-12-11
- **受測專案**：`TrafficChecker` (.NET 8.0-windows / WinForms)
- **檢核結果**：✅ **通過（0 項相依套件漏洞，31 / 31 功能、地圖、交通事件與資安測試全數通過）**

---

## 1. 執行期資安防護控制項

| 檢核項目 | 實作方式 | 程式碼位置 | 狀態 |
| :--- | :--- | :--- | :---: |
| **敏感金鑰加密儲存** | TomTom API Key 採用 Windows DPAPI (`ProtectedData.Protect`, `DataProtectionScope.CurrentUser`) + 應用程式 Entropy 加密後存檔，`TomTomApiKey` 明文欄位標記 `[JsonIgnore]` 絕不序列化落地。 | `Security/SecretProtector.cs`、`Models/AppSettings.cs`、`Services/SettingsService.cs` | ✅ 已實作並測試 |
| **錯誤訊息金鑰脫敏** | `SecurityGuard.RedactSecrets` 以正規表達式遮蔽 URL 參數 (`key=`, `apikey=`, `token=`, `secret=`) 與記憶體中已知金鑰，替換為 `***REDACTED***`，避免錯誤提示外洩金鑰。 | `Security/SecurityGuard.cs` | ✅ 已實作並測試 |
| **傳輸層安全 (TLS)** | `SocketsHttpHandler` 採用 Windows OS 自動協商現代 TLS（`SslProtocols.None`），保留系統預設憑證鏈驗證，所有對外 API 與圖磚皆使用 `https://`，並設定 10 秒請求逾時。 | `Services/TomTomTrafficProvider.cs`、`Services/OsrmNominatimProvider.cs`、`Services/MapTileService.cs` | ✅ 已實作 |
| **輸入驗證與防注入** | 嚴格驗證經緯度數值範圍（`-90..90`、`-180..180`、拒收 `NaN`/`Infinity`）；地址輸入去除控制字元並限制長度上限 200 字元；所有查詢參數以 `Uri.EscapeDataString` 編碼。 | `Security/SecurityGuard.cs` | ✅ 已實作並測試 |
| **外部連結白名單防護** | 呼叫 `Process.Start(UseShellExecute = true)` 前，強制通過 `SecurityGuard.IsAllowedExternalUrl` 檢查：僅允許 `https://`、禁止 `UserInfo`、主機白名單僅限 `www.google.com` 與 `developer.tomtom.com`，攔截 `http://`、`file://`、`javascript:` 等協議。 | `Security/SecurityGuard.cs`、`Forms/MainForm.cs`、`Forms/SettingsForm.cs` | ✅ 已實作並測試 |
| **最小化攻擊面與編譯安全** | 原生 GDI+ 地圖無嵌入式瀏覽器 / JS 攻擊面；未啟用 `<AllowUnsafeBlocks>`；動態繪製的 GDI `Icon` 與圖磚皆妥善釋放。 | `TrafficChecker.csproj`、`Controls/TrafficMapControl.cs`、`Services/TrayIconHelper.cs` | ✅ 已實作 |

---

## 2. 供應鏈與相依套件漏洞掃描 (SCA)

執行指令：
```powershell
dotnet list TrafficChecker.csproj package --vulnerable --include-transitive
```
- **直接相依套件**：僅使用 Microsoft 官方套件 `System.Security.Cryptography.ProtectedData (8.0.0)`。
- **掃描結果**：**0 漏洞**。

---

## 3. 自動化測試驗證結果

執行 `dotnet test` 共通過 **31 / 31** 項測試，涵蓋：
- Windows DPAPI 金鑰加解密驗證
- URL 查詢金鑰與已知金鑰脫敏驗證
- 座標範圍與惡意字串攔截驗證
- 外部網址 HTTPS 白名單驗證
- TomTom 交通事件 (Point / LineString) 解析與嚴重度排序驗證
- TomTom 失效自動切換免費備援（BRouter/OSM/Photon）與 GeoJSON 解析驗證
- Web Mercator 地圖投影與上下班提醒排程驗證
