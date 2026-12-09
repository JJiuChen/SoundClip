using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using SoundClip.Core.Infrastructure;

namespace SoundClip.Core.Audio;

/// <summary>
/// Plays one WAV file to the local speakers, to the virtual cable, or to both at once.
///
/// Each leg has its own reader and WASAPI output, which keeps the two streams independent
/// (different device formats, independent volumes) while starting them back-to-back in the
/// same millisecond so they stay in sync. Only one playback session can exist at a time.
/// </summary>
public sealed class PlaybackEngine : IDisposable
{
    private sealed class Leg : IDisposable
    {
        public required AudioFileReader Reader { get; init; }
        public required VolumeSampleProvider Volume { get; init; }
        public required MeteringSampleProvider Meter { get; init; }
        public required CountingSampleProvider Counter { get; init; }
        public required WasapiOut Output { get; init; }
        public MediaFoundationResampler? Resampler { get; init; }
        public required MMDevice Device { get; init; }
        public required bool IsLocal { get; init; }
        public required string DeviceName { get; init; }
        public required int SampleRate { get; init; }
        public long SessionId { get; init; }

        public void Dispose()
        {
            try { Output.PlaybackStopped -= OnStopped; } catch { }
            try { Output.Stop(); } catch { }
            try { Output.Dispose(); } catch { }
            try { Resampler?.Dispose(); } catch { }
            try { Reader.Dispose(); } catch { }
            try { Device.Dispose(); } catch { }
        }

        public EventHandler<StoppedEventArgs>? OnStopped { get; set; }
    }

    private readonly object _sync = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    private List<Leg> _legs = new();
    private PlaybackOptions? _options;
    private PlaybackState _state = PlaybackState.Idle;
    private TimeSpan _duration;
    private TimeSpan _lastPosition;
    private long _sessionId;
    private bool _endHandled;
    private bool _disposed;
    private float _localVolume = 1f;
    private float _virtualVolume = 1f;
    private bool _muted;
    private bool _loop;

    public event EventHandler<PlaybackStateChangedEventArgs>? StateChanged;

    public PlaybackState State { get { lock (_sync) return _state; } }
    public string? CurrentFilePath { get { lock (_sync) return _options?.FilePath; } }
    public TimeSpan Duration { get { lock (_sync) return _duration; } }
    public OutputMode Mode { get { lock (_sync) return _options?.Mode ?? OutputMode.Both; } }
    public bool IsActive => State is PlaybackState.Playing or PlaybackState.Paused or PlaybackState.Starting;

    public TimeSpan Position
    {
        get
        {
            List<Leg> legs;
            lock (_sync) legs = _legs.ToList();
            if (legs.Count == 0) return TimeSpan.Zero;
            var primary = legs.FirstOrDefault(l => l.IsLocal) ?? legs[0];
            var seconds = primary.Counter.ElapsedSeconds;
            lock (_sync)
            {
                if (_duration > TimeSpan.Zero && seconds > _duration.TotalSeconds) seconds = _duration.TotalSeconds;
            }
            return TimeSpan.FromSeconds(Math.Max(0, seconds));
        }
    }

    public float LocalLevel
    {
        get
        {
            lock (_sync)
            {
                var leg = _legs.FirstOrDefault(l => l.IsLocal);
                return leg?.Meter.Peak ?? 0f;
            }
        }
    }

    public float VirtualLevel
    {
        get
        {
            lock (_sync)
            {
                var leg = _legs.FirstOrDefault(l => !l.IsLocal);
                return leg?.Meter.Peak ?? 0f;
            }
        }
    }

    public string? ActiveDeviceSummary
    {
        get
        {
            lock (_sync)
            {
                if (_legs.Count == 0) return null;
                return string.Join("  +  ", _legs.Select(l => (l.IsLocal ? "本地：" : "虚拟：") + l.DeviceName));
            }
        }
    }

    public void SetVolumes(float localVolume, float virtualVolume, bool muted)
    {
        lock (_sync)
        {
            _localVolume = Math.Clamp(localVolume, 0f, 1f);
            _virtualVolume = Math.Clamp(virtualVolume, 0f, 1f);
            _muted = muted;
            foreach (var leg in _legs)
                leg.Volume.Volume = _muted ? 0f : (leg.IsLocal ? _localVolume : _virtualVolume);
        }
    }

    public void SetLoop(bool loop)
    {
        lock (_sync) _loop = loop;
    }

    public async Task PlayAsync(PlaybackOptions options, CancellationToken cancellationToken = default)
    {
        if (options is null) throw new ArgumentNullException(nameof(options));
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
            Interlocked.Increment(ref _sessionId);
            _options = options;
            _loop = options.Loop;
            _localVolume = options.LocalVolume;
            _virtualVolume = options.VirtualVolume;
            _muted = options.Muted;
            _endHandled = false;
            _state = PlaybackState.Starting;

            var sessionId = Interlocked.Read(ref _sessionId);
            var (legs, duration) = await Task.Run(() => BuildLegs(options, sessionId), cancellationToken).ConfigureAwait(false);

            lock (_sync)
            {
                _legs = legs;
                _duration = duration;
                _lastPosition = TimeSpan.Zero;
                _state = PlaybackState.Playing;
            }

            // Start both WASAPI streams as close together as possible.
            foreach (var leg in legs) leg.Output.Play();

            AppLog.Info($"开始播放：{Path.GetFileName(options.FilePath)} [{options.Mode}] {ActiveDeviceSummary}");
            Raise(new PlaybackStateChangedEventArgs
            {
                State = PlaybackState.Playing,
                FilePath = options.FilePath,
                DeviceSummary = ActiveDeviceSummary,
            });
        }
        catch (Exception ex)
        {
            await StopCoreAsync().ConfigureAwait(false);
            lock (_sync) _state = PlaybackState.Idle;
            Raise(new PlaybackStateChangedEventArgs { State = PlaybackState.Idle, FilePath = options.FilePath });
            throw Normalize(ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    private (List<Leg> Legs, TimeSpan Duration) BuildLegs(PlaybackOptions options, long sessionId)
    {
        var service = new AudioDeviceService();
        var legs = new List<Leg>();
        try
        {
            // Fresh snapshot so the virtual cable lookup works even though this service was
            // just constructed on a worker thread.
            service.Refresh();

            if (!File.Exists(options.FilePath))
                throw new AudioFileException($"录音文件不存在：{Path.GetFileName(options.FilePath)}，可能已被移动或删除。");

            TimeSpan duration = TimeSpan.Zero;

            if (options.NeedsLocal)
            {
                var device = service.OpenRenderDevice(options.LocalDeviceId);
                if (device.IsVirtualCable(service))
                {
                    device.Dispose();
                    throw new DeviceNotAvailableException("本地输出设备不能是虚拟声卡，请在输出设置中选择耳机或扬声器。");
                }
                var leg = CreateLeg(device, options.FilePath, true, options.LocalVolume, options.Muted, options.LatencyMilliseconds, sessionId);
                legs.Add(leg);
                duration = leg.Reader.TotalTime;
            }

            if (options.NeedsVirtual)
            {
                var virtualInfo = service.ResolveVirtualCableRender(options.VirtualDeviceId)
                    ?? throw new VirtualCableNotReadyException(
                        "未检测到 VB-CABLE 虚拟声卡，无法发送到虚拟麦克风。请先安装 VB-CABLE。");
                var device = service.OpenRenderDevice(virtualInfo.Id);
                var leg = CreateLeg(device, options.FilePath, false, options.VirtualVolume, options.Muted, options.LatencyMilliseconds, sessionId);
                legs.Add(leg);
                duration = leg.Reader.TotalTime;
            }

            if (legs.Count == 0)
                throw new DeviceNotAvailableException("没有可用的输出设备。");

            return (legs, duration);
        }
        catch
        {
            foreach (var leg in legs) leg.Dispose();
            throw;
        }
        finally
        {
            service.Dispose();
        }
    }

    private Leg CreateLeg(MMDevice device, string filePath, bool isLocal, float volume, bool muted, int latencyMs, long sessionId)
    {
        var mix = device.AudioClient.MixFormat;
        var targetRate = mix.SampleRate > 0 ? mix.SampleRate : 48000;
        var targetChannels = Math.Max(1, mix.Channels);

        var reader = new AudioFileReader(filePath);
        ISampleProvider chain = reader;
        if (chain.WaveFormat.Channels != targetChannels)
            chain = new ChannelMatrixSampleProvider(chain, targetChannels);
        if (chain.WaveFormat.SampleRate != targetRate)
            chain = new WdlResamplingSampleProvider(chain, targetRate);

        var volumeProvider = new VolumeSampleProvider(chain)
        {
            Volume = muted ? 0f : Math.Clamp(volume, 0f, 1f),
        };
        var meter = new MeteringSampleProvider(volumeProvider);
        var counter = new CountingSampleProvider(meter);

        // Match the endpoint's exact mix format. For >2 channels Windows rejects a plain
        // WaveFormat and requires the WAVEFORMATEXTENSIBLE channel mask that MixFormat carries.
        var mixFormat = device.AudioClient.MixFormat;
        var standardFormat = mixFormat is WaveFormatExtensible extensible
            ? extensible.ToStandardWaveFormat()
            : mixFormat;
        var isFloat32 = standardFormat.Encoding == WaveFormatEncoding.IeeeFloat && standardFormat.BitsPerSample == 32;
        var isPcm16 = standardFormat.Encoding == WaveFormatEncoding.Pcm && standardFormat.BitsPerSample == 16;

        IWaveProvider waveProvider;
        MediaFoundationResampler? resampler = null;
        if (isFloat32)
        {
            waveProvider = new WaveFormatOverrideProvider(new SampleToWaveProvider(counter), mixFormat);
        }
        else if (isPcm16)
        {
            waveProvider = new WaveFormatOverrideProvider(new SampleToWaveProvider16(counter), mixFormat);
        }
        else
        {
            // Unusual endpoint encoding (24/32-bit PCM, etc.): let Media Foundation produce
            // exactly the mix format from our float stream.
            resampler = new MediaFoundationResampler(new SampleToWaveProvider(counter), mixFormat);
            waveProvider = resampler;
        }

        WasapiOut? output = null;
        try
        {
            output = new WasapiOut(device, AudioClientShareMode.Shared, true, latencyMs);
            output.Init(waveProvider);
            var leg = new Leg
            {
                Reader = reader,
                Volume = volumeProvider,
                Meter = meter,
                Counter = counter,
                Output = output,
                Resampler = resampler,
                Device = device,
                IsLocal = isLocal,
                DeviceName = device.FriendlyName,
                SampleRate = targetRate,
                SessionId = sessionId,
            };
            EventHandler<StoppedEventArgs> handler = (sender, args) => OnLegStopped(sessionId, isLocal, args);
            leg.OnStopped = handler;
            output.PlaybackStopped += handler;
            return leg;
        }
        catch (Exception ex)
        {
            AppLog.Error($"创建播放支路失败（{device.FriendlyName}，目标 {targetRate} Hz / {targetChannels} ch）", ex);
            try { resampler?.Dispose(); } catch { }
            try { output?.Dispose(); } catch { }
            try { reader.Dispose(); } catch { }
            try { device.Dispose(); } catch { }
            throw new SoundClipAudioException(
                $"无法在设备“{device.FriendlyName}”上播放：{ex.Message}", ex);
        }
    }

    private void OnLegStopped(long sessionId, bool isLocal, StoppedEventArgs args)
    {
        if (args.Exception is not null)
            AppLog.Error($"{(isLocal ? "本地" : "虚拟")}播放线程异常结束", args.Exception);

        // Never call Stop() from this callback: it runs on the WASAPI playback thread and
        // Stop() joins that same thread.
        _ = Task.Run(() => HandleSessionEndAsync(sessionId, args.Exception));
    }

    private async Task HandleSessionEndAsync(long sessionId, Exception? error)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (sessionId != Interlocked.Read(ref _sessionId)) return;
            if (_state is PlaybackState.Idle) return;
            if (_endHandled) return;
            _endHandled = true;

            var options = _options;
            var shouldLoop = _loop && error is null && options is not null;

            lock (_sync) _lastPosition = Position;
            await StopCoreAsync().ConfigureAwait(false);

            if (shouldLoop && options is not null)
            {
                try
                {
                    var restartSessionId = Interlocked.Read(ref _sessionId);
                    var (legs, duration) = await Task.Run(() => BuildLegs(options, restartSessionId)).ConfigureAwait(false);
                    lock (_sync)
                    {
                        _legs = legs;
                        _duration = duration;
                        _state = PlaybackState.Playing;
                    }
                    foreach (var leg in legs) leg.Output.Play();
                    _endHandled = false;
                    Raise(new PlaybackStateChangedEventArgs
                    {
                        State = PlaybackState.Playing,
                        FilePath = options.FilePath,
                        DeviceSummary = ActiveDeviceSummary,
                    });
                    return;
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            }

            lock (_sync) _state = PlaybackState.Idle;
            AppLog.Info(error is null ? "播放完成。" : $"播放结束，原因：{error.Message}");
            Raise(new PlaybackStateChangedEventArgs
            {
                State = PlaybackState.Idle,
                FilePath = options?.FilePath,
                Completed = error is null,
                Error = error,
            });
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StopCoreAsync()
    {
        List<Leg> legs;
        lock (_sync)
        {
            legs = _legs;
            _legs = new List<Leg>();
            Interlocked.Increment(ref _sessionId);
        }

        if (legs.Count == 0) return;

        await Task.Run(() =>
        {
            foreach (var leg in legs)
            {
                try { leg.Output.PlaybackStopped -= leg.OnStopped; } catch { }
                leg.Dispose();
            }
        }).ConfigureAwait(false);
    }

    public void Pause()
    {
        lock (_sync)
        {
            if (_state != PlaybackState.Playing) return;
            foreach (var leg in _legs) leg.Output.Pause();
            _state = PlaybackState.Paused;
        }
        Raise(new PlaybackStateChangedEventArgs { State = PlaybackState.Paused, FilePath = CurrentFilePath });
    }

    public void Resume()
    {
        lock (_sync)
        {
            if (_state != PlaybackState.Paused) return;
            foreach (var leg in _legs) leg.Output.Play();
            _state = PlaybackState.Playing;
        }
        Raise(new PlaybackStateChangedEventArgs { State = PlaybackState.Playing, FilePath = CurrentFilePath });
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (_sync) _lastPosition = Position;
            await StopCoreAsync().ConfigureAwait(false);
            lock (_sync) _state = PlaybackState.Idle;
            Raise(new PlaybackStateChangedEventArgs { State = PlaybackState.Idle, FilePath = CurrentFilePath });
        }
        finally
        {
            _gate.Release();
        }
    }

    private static Exception Normalize(Exception ex)
    {
        if (ex is SoundClipAudioException) return ex;
        if (ex is FileNotFoundException or IOException)
            return new AudioFileException("无法读取录音文件，文件可能已损坏或被其他程序占用。", ex);
        if (ex is NAudio.MmException or COMException)
            return new SoundClipAudioException($"音频设备无法使用：{ex.Message}", ex);
        return new SoundClipAudioException($"播放失败：{ex.Message}", ex);
    }

    private void Raise(PlaybackStateChangedEventArgs args)
    {
        try { StateChanged?.Invoke(this, args); } catch (Exception ex) { AppLog.Error("播放状态事件处理失败", ex); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { StopAsync().GetAwaiter().GetResult(); } catch { }
        _gate.Dispose();
    }
}

internal static class MmDeviceExtensions
{
    public static bool IsVirtualCable(this MMDevice device, AudioDeviceService service) =>
        VirtualCableDetector.IsVirtualCableRender(device.FriendlyName);
}
