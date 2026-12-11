using System.Text;
using System.Text.Json;
using TrafficChecker.Models;
using TrafficChecker.Security;

namespace TrafficChecker.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _settingsPath;

    public string SettingsFilePath => _settingsPath;

    public SettingsService(string? customSettingsPath = null)
    {
        _settingsPath = customSettingsPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TrafficChecker",
            "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                return new AppSettings();
            }

            string json = File.ReadAllText(_settingsPath, Encoding.UTF8);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            settings.TomTomApiKey = SecretProtector.Unprotect(settings.EncryptedTomTomApiKey);
            settings.AutoRefreshMinutes = Math.Clamp(settings.AutoRefreshMinutes, 1, 120);
            settings.CustomRoutes ??= [];
            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        string? dir = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        // Encrypt API key with Windows DPAPI before persisting; plaintext is [JsonIgnore].
        settings.EncryptedTomTomApiKey = SecretProtector.Protect(settings.TomTomApiKey);
        settings.AutoRefreshMinutes = Math.Clamp(settings.AutoRefreshMinutes, 1, 120);

        string json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(_settingsPath, json, Encoding.UTF8);
    }
}
