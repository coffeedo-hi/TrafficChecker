using TrafficChecker.Forms;
using TrafficChecker.Models;
using TrafficChecker.Security;
using TrafficChecker.Services;

namespace TrafficChecker;

internal static class Program
{
    private const string SingleInstanceMutexName = "Global\\TrafficChecker_SingleInstance_v1";

    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show("TrafficChecker 已在執行中（請查看右下角系統匣圖示）。", "TrafficChecker", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        var settingsService = new SettingsService();
        AppSettings settings = settingsService.Load();

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, args) =>
        {
            MessageBox.Show($"發生未預期錯誤：\n{SecurityGuard.RedactSecrets(args.Exception.Message, settings.TomTomApiKey)}",
                "錯誤", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };

        using HttpClient sharedHttp = TomTomTrafficProvider.CreateSecureHttpClient();
        var primaryProvider = new TomTomTrafficProvider(sharedHttp);
        var freeFallbackProvider = new OsrmNominatimProvider(sharedHttp);
        var resilientService = new ResilientTrafficService(primaryProvider, freeFallbackProvider);
        using var mapTileService = new MapTileService(sharedHttp);

        Application.Run(new MainForm(settingsService, resilientService, mapTileService, settings));
    }
}
