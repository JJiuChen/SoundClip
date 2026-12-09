using NAudio.Wave;

namespace SoundClip.Core.Audio;

/// <summary>Everything the library needs to know after a recording finishes.</summary>
public sealed class RecordingResult
{
    public required string FilePath { get; init; }
    public required TimeSpan Duration { get; init; }
    public required long SizeBytes { get; init; }
    public WaveFormat? Format { get; init; }
    public bool HadError { get; init; }
    public string? Warning { get; init; }

    public string FormatDescription =>
        Format is null ? "未知格式" : $"{Format.SampleRate} Hz / {Format.Channels} 声道 / {Format.BitsPerSample} bit";
}
