using System;
using System.IO;

namespace SoundClip.Core.Storage;

/// <summary>One WAV file in the media library.</summary>
public sealed class RecordingEntry
{
    public required string Id { get; init; }
    public string FilePath { get; internal set; } = string.Empty;
    public string DisplayName { get; internal set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; init; }
    public TimeSpan Duration { get; internal set; }
    public long SizeBytes { get; internal set; }

    public string FileName => Path.GetFileName(FilePath);

    public string DurationText => Duration.TotalHours >= 1
        ? $"{(int)Duration.TotalHours}:{Duration.Minutes:00}:{Duration.Seconds:00}"
        : $"{Duration.Minutes:00}:{Duration.Seconds:00}";

    public string CreatedAtText => CreatedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss");

    public string SizeText => FormatSize(SizeBytes);

    public static string FormatSize(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / 1024.0 / 1024 / 1024:0.00} GB";
        if (bytes >= 1024L * 1024) return $"{bytes / 1024.0 / 1024:0.0} MB";
        if (bytes >= 1024) return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes} B";
    }
}
