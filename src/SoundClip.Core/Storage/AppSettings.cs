using SoundClip.Core.Audio;

namespace SoundClip.Core.Storage;

/// <summary>User preferences persisted between sessions.</summary>
public sealed class AppSettings
{
    public OutputMode OutputMode { get; set; } = Audio.OutputMode.Both;
    public string? LocalDeviceId { get; set; }
    public string? VirtualDeviceId { get; set; }
    public double LocalVolume { get; set; } = 0.8;
    public double VirtualVolume { get; set; } = 1.0;
    public bool Muted { get; set; }
    public bool Loop { get; set; }
    public int PlaybackLatencyMs { get; set; } = 60;
    public bool HasSeenVirtualCableGuide { get; set; }
    public string? RecordingsDirectory { get; set; }
}
