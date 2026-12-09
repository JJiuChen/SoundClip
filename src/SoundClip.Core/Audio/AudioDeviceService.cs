using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.CoreAudioApi;
using SoundClip.Core.Infrastructure;

namespace SoundClip.Core.Audio;

/// <summary>
/// Enumerates Windows audio endpoints and opens the ones SoundClip needs.
/// Only lightweight snapshots are kept so hot-plugging a device cannot leave
/// stale COM objects behind.
/// </summary>
public sealed class AudioDeviceService : IDisposable
{
    private readonly object _gate = new();
    private List<AudioDeviceInfo> _render = new();
    private List<AudioDeviceInfo> _capture = new();
    private AudioDeviceInfo? _defaultRender;
    private AudioDeviceInfo? _defaultCapture;
    private VirtualCableStatus _virtualCable = new();
    private bool _disposed;

    public IReadOnlyList<AudioDeviceInfo> RenderDevices { get { lock (_gate) return _render.ToArray(); } }
    public IReadOnlyList<AudioDeviceInfo> CaptureDevices { get { lock (_gate) return _capture.ToArray(); } }
    public AudioDeviceInfo? DefaultRenderDevice { get { lock (_gate) return _defaultRender; } }
    public AudioDeviceInfo? DefaultCaptureDevice { get { lock (_gate) return _defaultCapture; } }
    public VirtualCableStatus VirtualCable { get { lock (_gate) return _virtualCable; } }

    /// <summary>Re-enumerates everything and updates the virtual cable state.</summary>
    public VirtualCableStatus Refresh()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var render = new List<AudioDeviceInfo>();
        var capture = new List<AudioDeviceInfo>();
        AudioDeviceInfo? defaultRender = null;
        AudioDeviceInfo? defaultCapture = null;
        var cableDisabled = false;

        using (var enumerator = new MMDeviceEnumerator())
        {
            string? defaultRenderId = TryGetDefaultId(enumerator, DataFlow.Render);
            string? defaultCaptureId = TryGetDefaultId(enumerator, DataFlow.Capture);

            Collect(enumerator, DataFlow.Render, render, defaultRenderId);
            Collect(enumerator, DataFlow.Capture, capture, defaultCaptureId);

            defaultRender = render.FirstOrDefault(d => d.IsDefault) ?? render.FirstOrDefault();
            defaultCapture = capture.FirstOrDefault(d => d.IsDefault) ?? capture.FirstOrDefault();

            cableDisabled = HasDisabledVirtualCable(enumerator, DataFlow.Render) ||
                            HasDisabledVirtualCable(enumerator, DataFlow.Capture);
        }

        var cableRender = render.FirstOrDefault(d => d.IsVirtualCable);
        var cableCapture = capture.FirstOrDefault(d => d.IsVirtualCable);
        var status = new VirtualCableStatus
        {
            RenderDevice = cableRender,
            CaptureDevice = cableCapture,
            InstalledButDisabled = cableDisabled && cableRender is null && cableCapture is null,
        };

        lock (_gate)
        {
            _render = render;
            _capture = capture;
            _defaultRender = defaultRender;
            _defaultCapture = defaultCapture;
            _virtualCable = status;
        }

        return status;
    }

    private static string? TryGetDefaultId(MMDeviceEnumerator enumerator, DataFlow flow)
    {
        try
        {
            using var device = enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia);
            return device?.ID;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"读取默认{(flow == DataFlow.Render ? "播放" : "录音")}设备失败：{ex.Message}");
            return null;
        }
    }

    private static void Collect(MMDeviceEnumerator enumerator, DataFlow flow, List<AudioDeviceInfo> target, string? defaultId)
    {
        var kind = flow == DataFlow.Render ? AudioDeviceKind.Render : AudioDeviceKind.Capture;
        MMDeviceCollection? collection = null;
        try
        {
            collection = enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active);
            foreach (var device in collection)
            {
                try
                {
                    int rate = 0;
                    int channels = 0;
                    try
                    {
                        var mix = device.AudioClient.MixFormat;
                        rate = mix.SampleRate;
                        channels = mix.Channels;
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn($"读取设备格式失败 {device.FriendlyName}：{ex.Message}");
                    }

                    var name = device.FriendlyName;
                    var isCable = kind == AudioDeviceKind.Render
                        ? VirtualCableDetector.IsVirtualCableRender(name)
                        : VirtualCableDetector.IsVirtualCableCapture(name);

                    target.Add(new AudioDeviceInfo(
                        device.ID,
                        name,
                        kind,
                        !string.IsNullOrEmpty(defaultId) && string.Equals(device.ID, defaultId, StringComparison.OrdinalIgnoreCase),
                        isCable,
                        rate,
                        channels,
                        true));
                }
                catch (Exception ex)
                {
                    AppLog.Warn($"枚举音频端点失败：{ex.Message}");
                }
                finally
                {
                    device.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"枚举 {(kind == AudioDeviceKind.Render ? "播放" : "录音")} 设备失败：{ex.Message}");
        }
        finally
        {
            collection = null;
        }
    }

    private static bool HasDisabledVirtualCable(MMDeviceEnumerator enumerator, DataFlow flow)
    {
        MMDeviceCollection? all = null;
        try
        {
            all = enumerator.EnumerateAudioEndPoints(flow, DeviceState.All);
            foreach (var device in all)
            {
                try
                {
                    if (device.State == DeviceState.Active) continue;
                    var name = device.FriendlyName;
                    if (flow == DataFlow.Render && VirtualCableDetector.IsVirtualCableRender(name)) return true;
                    if (flow == DataFlow.Capture && VirtualCableDetector.IsVirtualCableCapture(name)) return true;
                }
                catch { /* ignore individual endpoints */ }
                finally { device.Dispose(); }
            }
        }
        catch { /* enumeration of disabled endpoints is best-effort */ }
        finally { all = null; }
        return false;
    }

    /// <summary>Opens a render endpoint. A null id means "the current default device".</summary>
    public MMDevice OpenRenderDevice(string? deviceId)
    {
        return OpenDevice(deviceId, DataFlow.Render);
    }

    public MMDevice OpenCaptureDevice(string? deviceId)
    {
        return OpenDevice(deviceId, DataFlow.Capture);
    }

    private static MMDevice OpenDevice(string? deviceId, DataFlow expectedFlow)
    {
        var enumerator = new MMDeviceEnumerator();
        MMDevice? device = null;
        try
        {
            device = string.IsNullOrWhiteSpace(deviceId)
                ? enumerator.GetDefaultAudioEndpoint(expectedFlow, Role.Multimedia)
                : enumerator.GetDevice(deviceId);
        }
        catch (Exception)
        {
            device?.Dispose();
            throw new DeviceNotAvailableException(
                expectedFlow == DataFlow.Render
                    ? "无法打开播放设备，设备可能已被拔出或禁用。请在系统中重新选择输出设备。"
                    : "无法打开录音设备，设备可能已被拔出或禁用。");
        }
        finally
        {
            enumerator.Dispose();
        }

        if (device is null)
            throw new DeviceNotAvailableException("没有找到可用的音频设备。");

        if (device.DataFlow != expectedFlow)
        {
            device.Dispose();
            throw new DeviceNotAvailableException("选择的设备类型不正确。");
        }

        if (device.State != DeviceState.Active)
        {
            device.Dispose();
            throw new DeviceNotAvailableException($"设备“{device.FriendlyName}”当前不可用（未启用、被禁用或被拔出）。");
        }

        return device;
    }

    /// <summary>Finds the currently selected virtual cable render endpoint, falling back to auto-detection.</summary>
    public AudioDeviceInfo? ResolveVirtualCableRender(string? preferredId)
    {
        var render = RenderDevices;
        if (!string.IsNullOrWhiteSpace(preferredId))
        {
            var pinned = render.FirstOrDefault(d => string.Equals(d.Id, preferredId, StringComparison.OrdinalIgnoreCase));
            if (pinned is not null) return pinned;
        }
        return render.FirstOrDefault(d => d.IsVirtualCable &&
                                             d.Name.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase))
               ?? render.FirstOrDefault(d => d.IsVirtualCable);
    }

    public void Dispose()
    {
        _disposed = true;
    }
}
