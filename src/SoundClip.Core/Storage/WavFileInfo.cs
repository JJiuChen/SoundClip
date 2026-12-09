using System;
using System.IO;
using NAudio.Wave;
using SoundClip.Core.Infrastructure;

namespace SoundClip.Core.Storage;

/// <summary>Reads just the header information needed for the media library.</summary>
public static class WavFileInfo
{
    public static bool TryRead(string path, out TimeSpan duration, out WaveFormat? format)
    {
        duration = TimeSpan.Zero;
        format = null;
        try
        {
            if (!File.Exists(path)) return false;
            using var reader = new WaveFileReader(path);
            duration = reader.TotalTime;
            format = reader.WaveFormat;
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"无法读取 WAV 文件 {Path.GetFileName(path)}：{ex.Message}");
            return false;
        }
    }

    public static double DurationMsOrZero(string path)
    {
        return TryRead(path, out var duration, out _) ? duration.TotalMilliseconds : 0;
    }
}
