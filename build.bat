@echo off
chcp 65001 >nul
echo ============================================
echo   TrafficChecker 單一執行檔建置與資安測試
echo ============================================
echo.

echo [1/4] 執行單元測試與資安測試...
dotnet test "%~dp0TrafficChecker.Tests\TrafficChecker.Tests.csproj" -c Release
if %ERRORLEVEL% NEQ 0 (
    echo 測試失敗！
    pause
    exit /b 1
)

echo.
echo [2/4] 掃描 NuGet 相依套件資安漏洞...
dotnet list "%~dp0TrafficChecker.csproj" package --vulnerable --include-transitive

echo.
echo [3/4] 發行單一獨立執行檔 (Single-File EXE)...
dotnet publish "%~dp0TrafficChecker.csproj" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o "%~dp0publish"
if %ERRORLEVEL% NEQ 0 (
    echo 發行失敗！
    pause
    exit /b 1
)

echo.
echo [4/4] 複製單一執行檔至專案根目錄...
copy /Y "%~dp0publish\TrafficChecker.exe" "%~dp0TrafficChecker.exe" >nul

echo.
echo ✅ 完成！單一執行檔位置（可單獨複製到任意資料夾執行）：
echo    %~dp0TrafficChecker.exe
pause
