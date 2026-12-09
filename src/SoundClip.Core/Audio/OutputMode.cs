namespace SoundClip.Core.Audio;

/// <summary>Where a playback stream is sent.</summary>
public enum OutputMode
{
    /// <summary>Only the selected local speakers / headphones.</summary>
    LocalOnly = 0,

    /// <summary>Only the virtual cable's render endpoint (so other apps hear it as a microphone).</summary>
    VirtualMicOnly = 1,

    /// <summary>Both the local device and the virtual cable, in parallel.</summary>
    Both = 2,
}

public static class OutputModeExtensions
{
    public static string ToDisplayName(this OutputMode mode) => mode switch
    {
        OutputMode.LocalOnly => "仅电脑本地播放",
        OutputMode.VirtualMicOnly => "仅虚拟麦克风",
        OutputMode.Both => "双路同时播放",
        _ => mode.ToString(),
    };
}
