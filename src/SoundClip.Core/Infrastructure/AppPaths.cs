using System.IO;

namespace SoundClip.Core.Infrastructure;

/// <summary>
/// Central place for every location SoundClip writes to. Keeping these paths in one
/// class makes the storage layout easy to explain in the README and easy to test.
/// </summary>
public static class AppPaths
{
    public static string AppDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoundClip");

    public static string LogDirectory => Path.Combine(AppDataDirectory, "logs");

    public static string SettingsFilePath => Path.Combine(AppDataDirectory, "settings.json");

    /// <summary>Default library: Documents\SoundClip\Recordings (survives reinstalls of the app).</summary>
    public static string DefaultRecordingsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SoundClip", "Recordings");

    public static void EnsureCreated(string recordingsDirectory)
    {
        Directory.CreateDirectory(AppDataDirectory);
        Directory.CreateDirectory(LogDirectory);
        Directory.CreateDirectory(recordingsDirectory);
    }

    public static string DefaultLogFilePath =>
        Path.Combine(LogDirectory, $"soundclip-{DateTime.Now:yyyyMMdd}.log");
}
