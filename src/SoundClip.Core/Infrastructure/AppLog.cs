using System.Globalization;
using System.IO;

namespace SoundClip.Core.Infrastructure;

/// <summary>
/// Tiny append-only text log. Audio problems are often invisible from the UI, so a
/// plain log file next to the settings makes support and self-testing much easier.
/// </summary>
public static class AppLog
{
    private static readonly object Gate = new();
    private static string _logFile = AppPaths.DefaultLogFilePath;

    public static string LogFile
    {
        get { lock (Gate) return _logFile; }
        set { lock (Gate) _logFile = value; }
    }

    public static void Info(string message) => Write("INFO ", message);
    public static void Warn(string message) => Write("WARN ", message);
    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message} :: {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}");

    private static void Write(string level, string message)
    {
        var line = string.Format(
            CultureInfo.InvariantCulture,
            "{0:yyyy-MM-dd HH:mm:ss.fff} [{1}] tid={2} {3}",
            DateTime.Now,
            level,
            Environment.CurrentManagedThreadId,
            message);

        lock (Gate)
        {
            try
            {
                var directory = Path.GetDirectoryName(_logFile);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                // Keep individual log files small so they never grow without bound.
                var info = new FileInfo(_logFile);
                if (info.Exists && info.Length > 4 * 1024 * 1024)
                {
                    var archived = Path.ChangeExtension(_logFile, ".old.log");
                    if (File.Exists(archived)) File.Delete(archived);
                    File.Move(_logFile, archived);
                }

                File.AppendAllText(_logFile, line + Environment.NewLine);
            }
            catch
            {
                // Logging must never take the application down.
            }
        }
    }
}
