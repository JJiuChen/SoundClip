namespace SoundClip.Core.Audio;

public enum AudioDeviceKind
{
    Render,
    Capture,
}

/// <summary>Snapshot of a Windows audio endpoint (the MMDevice object itself is not kept alive).</summary>
public sealed class AudioDeviceInfo
{
    public AudioDeviceInfo(
        string id,
        string name,
        AudioDeviceKind kind,
        bool isDefault,
        bool isVirtualCable,
        int sampleRate,
        int channels,
        bool isActive)
    {
        Id = id;
        Name = name;
        Kind = kind;
        IsDefault = isDefault;
        IsVirtualCable = isVirtualCable;
        SampleRate = sampleRate;
        Channels = channels;
        IsActive = isActive;
    }

    public string Id { get; }
    public string Name { get; }
    public AudioDeviceKind Kind { get; }
    public bool IsDefault { get; }
    public bool IsVirtualCable { get; }
    public int SampleRate { get; }
    public int Channels { get; }
    public bool IsActive { get; }

    /// <summary>Name with the default marker appended, used by the device combo boxes.</summary>
    public string DisplayName =>
        (IsDefault ? "（默认）" : string.Empty) + Name +
        (SampleRate > 0 ? $"  ·  {SampleRate / 1000.0:0.#} kHz" : string.Empty);

    public override string ToString() => DisplayName;
}
