namespace SoundClip.Core.Audio;

/// <summary>Complete description of one playback request.</summary>
public sealed class PlaybackOptions
{
    public required string FilePath { get; init; }
    public OutputMode Mode { get; init; } = OutputMode.Both;
    public string? LocalDeviceId { get; init; }
    public string? VirtualDeviceId { get; init; }
    public float LocalVolume { get; init; } = 1f;
    public float VirtualVolume { get; init; } = 1f;
    public bool Muted { get; init; }
    public bool Loop { get; init; }
    public int LatencyMilliseconds { get; init; } = 60;

    public bool NeedsLocal => Mode is OutputMode.LocalOnly or OutputMode.Both;
    public bool NeedsVirtual => Mode is OutputMode.VirtualMicOnly or OutputMode.Both;

    public PlaybackOptions With(float? localVolume = null, float? virtualVolume = null, bool? muted = null, bool? loop = null) =>
        new()
        {
            FilePath = FilePath,
            Mode = Mode,
            LocalDeviceId = LocalDeviceId,
            VirtualDeviceId = VirtualDeviceId,
            LocalVolume = localVolume ?? LocalVolume,
            VirtualVolume = virtualVolume ?? VirtualVolume,
            Muted = muted ?? Muted,
            Loop = loop ?? Loop,
            LatencyMilliseconds = LatencyMilliseconds,
        };
}

public enum PlaybackState
{
    Idle = 0,
    Starting = 1,
    Playing = 2,
    Paused = 3,
}

public sealed class PlaybackStateChangedEventArgs : EventArgs
{
    public PlaybackState State { get; init; }
    public string? FilePath { get; init; }
    public bool Completed { get; init; }
    public Exception? Error { get; init; }
    public string? DeviceSummary { get; init; }
}
