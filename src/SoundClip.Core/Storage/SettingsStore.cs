using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using SoundClip.Core.Infrastructure;

namespace SoundClip.Core.Storage;

/// <summary>Loads and saves <see cref="AppSettings"/> as JSON, tolerating damaged files.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public SettingsStore(string? filePath = null)
    {
        FilePath = filePath ?? AppPaths.SettingsFilePath;
    }

    public string FilePath { get; }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AppSettings();
            var json = File.ReadAllText(FilePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (settings is null) return new AppSettings();
            settings.LocalVolume = Math.Clamp(settings.LocalVolume, 0, 1);
            settings.VirtualVolume = Math.Clamp(settings.VirtualVolume, 0, 1);
            settings.PlaybackLatencyMs = Math.Clamp(settings.PlaybackLatencyMs, 20, 500);
            return settings;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"读取设置失败，将使用默认设置：{ex.Message}");
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, FilePath, true);
        }
        catch (Exception ex)
        {
            AppLog.Error("保存设置失败", ex);
        }
    }
}
