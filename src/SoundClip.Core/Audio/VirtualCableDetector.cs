namespace SoundClip.Core.Audio;

/// <summary>
/// Name heuristics for VB-Audio Virtual Cable and compatible products. SoundClip does not
/// install or bundle any driver; it only recognises already-installed endpoints.
/// </summary>
public static class VirtualCableDetector
{
    private static readonly string[] RenderFragments =
    {
        "cable input",
        "cable-a input",
        "cable-b input",
        "vb-audio",
        "voicemeeter input",
    };

    private static readonly string[] CaptureFragments =
    {
        "cable output",
        "cable-a output",
        "cable-b output",
        "vb-audio",
        "voicemeeter out",
    };

    public static bool IsVirtualCableRender(string? friendlyName) =>
        ContainsAny(friendlyName, RenderFragments);

    public static bool IsVirtualCableCapture(string? friendlyName) =>
        ContainsAny(friendlyName, CaptureFragments);

    private static bool ContainsAny(string? value, string[] fragments)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        foreach (var fragment in fragments)
        {
            if (value.Contains(fragment, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}

/// <summary>Result of looking for the virtual cable on the machine.</summary>
public sealed class VirtualCableStatus
{
    public AudioDeviceInfo? RenderDevice { get; init; }
    public AudioDeviceInfo? CaptureDevice { get; init; }
    public bool InstalledButDisabled { get; init; }

    public bool IsReady => RenderDevice is not null && CaptureDevice is not null;
    public bool IsRenderAvailable => RenderDevice is not null;

    public string Summary
    {
        get
        {
            if (IsReady)
                return $"虚拟麦克风已就绪：{RenderDevice!.Name}  →  {CaptureDevice!.Name}";

            if (RenderDevice is not null)
                return $"已找到 {RenderDevice.Name}，但缺少录音端 CABLE Output，请确认驱动安装完整";

            if (InstalledButDisabled)
                return "检测到 VB-CABLE 驱动，但音频设备被禁用或未启用";

            return "未检测到 VB-CABLE 虚拟声卡";
        }
    }
}
