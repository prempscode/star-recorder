using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StarRecorder.App.Settings;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
    {
        WriteIndented = true,
        Converters =
        {
            new JsonStringEnumConverter()
        }
    };

    private readonly string _settingsFolder;
    private readonly string _settingsPath;

    public AppSettings Settings { get; private set; }

    public string SettingsPath => _settingsPath;

    public SettingsService()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        if (string.IsNullOrWhiteSpace(appData))
        {
            appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        if (string.IsNullOrWhiteSpace(appData))
        {
            appData = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        _settingsFolder = Path.Combine(appData, "StarRecorder");
        Directory.CreateDirectory(_settingsFolder);

        _settingsPath = Path.Combine(_settingsFolder, "settings.json");

        Settings = Load();
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                return new AppSettings();
            }

            string json = File.ReadAllText(_settingsPath);

            AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);

            if (loaded is null)
            {
                return new AppSettings();
            }

            loaded.EnsureValid();
            return loaded;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save()
    {
        Save(Settings);
    }

    public void Save(AppSettings settings)
    {
        try
        {
            settings.EnsureValid();
            Settings = settings;

            string tempPath = _settingsPath + ".tmp";

            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(tempPath, json);

            File.Move(tempPath, _settingsPath, true);
        }
        catch
        {
            // Settings saving should never crash the app.
        }
    }
}
