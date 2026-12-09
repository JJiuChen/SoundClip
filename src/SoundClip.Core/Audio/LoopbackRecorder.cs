using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SoundClip.Core.Infrastructure;

namespace SoundClip.Core.Audio;

/// <summary>
/// Records whatever the computer is playing using WASAPI loopback capture.
///
/// Design notes:
///  * The capture callback never writes to disk. It copies each buffer into a queue and a
///    dedicated writer thread appends it to the WAV file, so a slow disk cannot stall the
///    audio engine and cause dropouts.
///  * On stop the file is padded with silence up to the wall-clock length of the recording.
///    WASAPI loopback does not deliver packets while the machine is completely silent, and
///    without padding a five minute recording of a quiet desktop could become a 0.2 s file.
///  * A recording never reuses a file name. <see cref="GetUniqueRecordingPath"/> probes the
///    media library folder until it finds an unused Recording_NNN.wav.
/// </summary>
public sealed class LoopbackRecorder : IDisposable
{
    private const long MinimumFreeBytes = 200L * 1024 * 1024;

    private readonly object _gate = new();
    private readonly Stopwatch _stopwatch = new();

    private WasapiLoopbackCapture? _capture;
    private MMDevice? _device;
    private WaveFileWriter? _writer;
    private BlockingCollection<byte[]>? _queue;
    private Thread? _writerThread;
    private TaskCompletionSource<bool>? _stoppedSignal;
    private Task<RecordingResult?>? _finalizeTask;
    private TimeSpan? _elapsedAtStop;
    private string? _filePath;
    private WaveFormat? _captureFormat;
    private WaveFormat? _writeFormat;
    private long _capturedBytes;
    private int _peakBits;
    private bool _stopRequested;
    private bool _disposed;
    private string? _writerError;

    public bool IsRecording
    {
        get { lock (_gate) return _capture is not null && !_stopRequested; }
    }

    public string? CurrentFilePath { get { lock (_gate) return _filePath; } }
    public WaveFormat? Format { get { lock (_gate) return _writeFormat; } }
    public TimeSpan Elapsed
    {
        get { lock (_gate) return _elapsedAtStop ?? _stopwatch.Elapsed; }
    }

    public long CapturedBytes => Interlocked.Read(ref _capturedBytes);

    /// <summary>Peak of the most recent capture buffer (0..1); used by the recording meter.</summary>
    public float PeakLevel
    {
        get
        {
            var value = BitConverter.Int32BitsToSingle(Volatile.Read(ref _peakBits));
            return float.IsNaN(value) ? 0f : Math.Clamp(value, 0f, 1f);
        }
    }

    /// <summary>Raised exactly once per recording, from a background thread.</summary>
    public event EventHandler<RecordingResult>? Completed;

    /// <summary>Builds a new, never used Recording_NNN.wav path inside <paramref name="directory"/>.</summary>
    public static string GetUniqueRecordingPath(string directory, string prefix = "Recording")
    {
        Directory.CreateDirectory(directory);
        for (var index = 1; index < 1_000_000; index++)
        {
            var name = index < 1000 ? $"{prefix}_{index:000}.wav" : $"{prefix}_{index}.wav";
            var candidate = Path.Combine(directory, name);
            if (!File.Exists(candidate)) return candidate;
        }
        throw new RecordingException("无法生成新的录音文件名，请检查录音文件夹。");
    }

    /// <summary>Starts capturing immediately and creates the WAV file before returning.</summary>
    public void Start(string filePath, string? renderDeviceId = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_gate)
        {
            if (_capture is not null)
                throw new RecordingException("已经在录音中。");

            _filePath = filePath;
            _stopRequested = false;
            _elapsedAtStop = null;
            _writerError = null;
            _capturedBytes = 0;
            _peakBits = 0;
            _finalizeTask = null;
            _stoppedSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            var directory = Path.GetDirectoryName(filePath);
            if (string.IsNullOrEmpty(directory))
                throw new RecordingException("录音文件路径无效。");
            Directory.CreateDirectory(directory);
            EnsureFreeSpace(filePath);

            var service = new AudioDeviceService();
            try
            {
                _device = service.OpenRenderDevice(renderDeviceId);
            }
            catch (Exception ex)
            {
                throw new NoAudioDeviceException($"无法开始录音：{ex.Message}");
            }
            finally
            {
                service.Dispose();
            }

            try
            {
                _capture = new WasapiLoopbackCapture(_device);
                _captureFormat = _capture.WaveFormat;
                // Multichannel endpoints (7.1 headsets etc.) would otherwise produce huge
                // 8-channel WAVs; fold them down to stereo float, which every player accepts.
                _writeFormat = SelectWriteFormat(_captureFormat);
                _writer = new WaveFileWriter(filePath, _writeFormat);
                _queue = new BlockingCollection<byte[]>(new ConcurrentQueue<byte[]>());
                _writerThread = new Thread(WriterLoop)
                {
                    IsBackground = true,
                    Name = "SoundClip.WavWriter",
                };
                _writerThread.Start();

                _capture.DataAvailable += OnDataAvailable;
                _capture.RecordingStopped += OnRecordingStopped;

                _stopwatch.Restart();
                _capture.StartRecording();
                AppLog.Info($"开始录音：{filePath}（写入 {_writeFormat.SampleRate} Hz / {_writeFormat.Channels} ch，采集 {_captureFormat.SampleRate} Hz / {_captureFormat.Channels} ch）");
            }
            catch (Exception ex)
            {
                CleanupAfterFailedStart();
                throw new RecordingException("无法开始录音，请检查播放设备是否可用。", ex);
            }
        }
    }

    private static void EnsureFreeSpace(string filePath)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(filePath));
            if (string.IsNullOrEmpty(root)) return;
            var drive = new DriveInfo(root);
            if (drive.AvailableFreeSpace < MinimumFreeBytes)
                throw new InsufficientStorageException(
                    $"磁盘剩余空间不足（{FormatBytes(drive.AvailableFreeSpace)}），录音至少需要 200 MB。");
        }
        catch (InsufficientStorageException) { throw; }
        catch (Exception ex)
        {
            AppLog.Warn($"检查磁盘空间失败：{ex.Message}");
        }
    }

    private static string FormatBytes(long bytes) =>
        bytes >= 1024L * 1024 * 1024
            ? $"{bytes / 1024.0 / 1024 / 1024:0.0} GB"
            : $"{bytes / 1024.0 / 1024:0.0} MB";

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0) return;

        var captureFormat = _captureFormat;
        var writeFormat = _writeFormat;
        if (captureFormat is null || writeFormat is null) return;

        // The capture engine reuses its buffer, so copy before handing it to the writer thread.
        var copy = captureFormat.Channels > writeFormat.Channels
            ? DownmixToStereo(e.Buffer, e.BytesRecorded, captureFormat)
            : CopyBuffer(e.Buffer, e.BytesRecorded);
        Interlocked.Add(ref _capturedBytes, copy.Length);

        Volatile.Write(ref _peakBits, BitConverter.SingleToInt32Bits(ComputePeak(copy, copy.Length, writeFormat)));

        try
        {
            _queue?.Add(copy);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"音频写入队列已关闭：{ex.Message}");
        }
    }

    private static WaveFormat SelectWriteFormat(WaveFormat captureFormat)
    {
        if (captureFormat.Channels > 2 &&
            captureFormat.Encoding == WaveFormatEncoding.IeeeFloat &&
            captureFormat.BitsPerSample == 32)
        {
            return WaveFormat.CreateIeeeFloatWaveFormat(captureFormat.SampleRate, 2);
        }
        return captureFormat;
    }

    private static byte[] CopyBuffer(byte[] buffer, int bytes)
    {
        var copy = new byte[bytes];
        Buffer.BlockCopy(buffer, 0, copy, 0, bytes);
        return copy;
    }

    /// <summary>Folds a multichannel float buffer down to stereo with simple speaker weights.</summary>
    private static byte[] DownmixToStereo(byte[] buffer, int bytes, WaveFormat sourceFormat)
    {
        var channels = sourceFormat.Channels;
        var frameSize = channels * 4;
        var frames = bytes / frameSize;
        var result = new byte[frames * 8];

        for (var frame = 0; frame < frames; frame++)
        {
            var baseIndex = frame * frameSize;
            var left = 0f;
            var right = 0f;

            for (var channel = 0; channel < channels; channel++)
            {
                var value = BitConverter.ToSingle(buffer, baseIndex + channel * 4);
                var (l, r) = channel switch
                {
                    0 => (1f, 0f),
                    1 => (0f, 1f),
                    2 => (0.5f, 0.5f),
                    3 => (0.25f, 0.25f),
                    4 => (0.5f, 0f),
                    5 => (0f, 0.5f),
                    6 => (0.5f, 0f),
                    7 => (0f, 0.5f),
                    _ => channel % 2 == 0 ? (0.35f, 0f) : (0f, 0.35f),
                };
                left += value * l;
                right += value * r;
            }

            var outIndex = frame * 8;
            BitConverter.TryWriteBytes(result.AsSpan(outIndex, 4), Math.Clamp(left, -1f, 1f));
            BitConverter.TryWriteBytes(result.AsSpan(outIndex + 4, 4), Math.Clamp(right, -1f, 1f));
        }

        return result;
    }

    private static float ComputePeak(byte[] buffer, int bytes, WaveFormat format)
    {
        var peak = 0f;
        if (format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32)
        {
            var samples = bytes / 4;
            for (var i = 0; i < samples; i++)
            {
                var value = Math.Abs(BitConverter.ToSingle(buffer, i * 4));
                if (value > peak) peak = value;
            }
        }
        else if (format.Encoding == WaveFormatEncoding.Pcm && format.BitsPerSample == 16)
        {
            var samples = bytes / 2;
            for (var i = 0; i < samples; i++)
            {
                var value = Math.Abs(BitConverter.ToInt16(buffer, i * 2) / 32768f);
                if (value > peak) peak = value;
            }
        }
        return Math.Clamp(peak, 0f, 1f);
    }

    private void WriterLoop()
    {
        try
        {
            foreach (var chunk in _queue!.GetConsumingEnumerable())
            {
                _writer?.Write(chunk, 0, chunk.Length);
            }
        }
        catch (Exception ex)
        {
            _writerError = ex.Message;
            AppLog.Error("写入 WAV 文件失败", ex);
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is not null)
            AppLog.Error("录音线程异常停止", e.Exception);

        lock (_gate)
        {
            _stopwatch.Stop();
            _elapsedAtStop ??= _stopwatch.Elapsed;
            _stoppedSignal?.TrySetResult(true);
        }

        // If the device disappeared on its own, finalise right away so the bytes already
        // captured are not lost.
        if (!_stopRequested) _ = FinalizeAsync();
    }

    /// <summary>Stops the capture, flushes the writer, pads with silence and finalises the WAV.</summary>
    public async Task<RecordingResult?> StopAsync()
    {
        WasapiLoopbackCapture? capture = null;
        TaskCompletionSource<bool>? stoppedSignal = null;
        Task<RecordingResult?>? existingFinalize = null;

        lock (_gate)
        {
            if (_capture is null)
            {
                existingFinalize = _finalizeTask ?? Task.FromResult<RecordingResult?>(null);
            }
            else
            {
                capture = _capture;
                _stopRequested = true;
                _stopwatch.Stop();
                _elapsedAtStop ??= _stopwatch.Elapsed;
                stoppedSignal = _stoppedSignal;
            }
        }

        if (existingFinalize is not null)
            return await existingFinalize.ConfigureAwait(false);

        try
        {
            capture!.StopRecording();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"停止录音时出现问题：{ex.Message}");
        }

        if (stoppedSignal is not null)
            await Task.WhenAny(stoppedSignal.Task, Task.Delay(6000)).ConfigureAwait(false);

        return await FinalizeAsync().ConfigureAwait(false);
    }

    private Task<RecordingResult?> FinalizeAsync()
    {
        lock (_gate)
        {
            return _finalizeTask ??= Task.Run(FinalizeCore);
        }
    }

    private RecordingResult? FinalizeCore()
    {
        WaveFileWriter? writer;
        string? filePath;
        WaveFormat? format;
        TimeSpan elapsed;
        RecordingException? failure = null;

        lock (_gate)
        {
            writer = _writer;
            filePath = _filePath;
            format = _writeFormat;
            elapsed = _elapsedAtStop ?? _stopwatch.Elapsed;
        }

        if (writer is null || filePath is null || format is null)
        {
            ResetState();
            return null;
        }

        try
        {
            try
            {
                _queue?.CompleteAdding();
                if (_writerThread is not null && !_writerThread.Join(TimeSpan.FromSeconds(30)))
                    AppLog.Warn("等待 WAV 写入线程超时，可能有少量音频未写入磁盘。");
            }
            catch (Exception ex)
            {
                AppLog.Warn($"关闭写入队列失败：{ex.Message}");
            }

            if (_writerError is not null)
                failure = new RecordingException($"录音文件写入失败：{_writerError}");

            // Keep the recording length equal to the real recording time.
            PadSilence(writer, format, elapsed);

            writer.Dispose();
            writer = null;

            var size = new FileInfo(filePath).Length;
            var dataBytes = Math.Max(0, size - 44);
            var duration = TimeSpan.FromSeconds(dataBytes / (double)Math.Max(1, format.AverageBytesPerSecond));

            AppLog.Info($"录音完成：{filePath}，时长 {duration:mm\\:ss}，大小 {size} 字节");

            var result = new RecordingResult
            {
                FilePath = filePath,
                Duration = duration,
                SizeBytes = size,
                Format = format,
                HadError = failure is not null,
                Warning = failure?.Message,
            };

            ResetState();
            try { Completed?.Invoke(this, result); } catch (Exception ex) { AppLog.Error("录音完成事件处理失败", ex); }
            return result;
        }
        catch (Exception ex)
        {
            AppLog.Error("完成录音文件失败", ex);
            try { writer?.Dispose(); } catch { /* ignore */ }
            ResetState();
            var result = new RecordingResult
            {
                FilePath = filePath,
                Duration = TimeSpan.Zero,
                SizeBytes = File.Exists(filePath) ? new FileInfo(filePath).Length : 0,
                Format = format,
                HadError = true,
                Warning = ex.Message,
            };
            try { Completed?.Invoke(this, result); } catch { /* ignore */ }
            return result;
        }
    }

    private static void PadSilence(WaveFileWriter writer, WaveFormat format, TimeSpan elapsed)
    {
        if (elapsed <= TimeSpan.Zero || format.AverageBytesPerSecond <= 0) return;

        var blockAlign = Math.Max(1, format.BlockAlign);
        var target = (long)(elapsed.TotalSeconds * format.AverageBytesPerSecond);
        target -= target % blockAlign;

        var written = writer.Length;
        if (written >= target) return;

        var bufferSize = 1024 * 1024;
        bufferSize -= bufferSize % blockAlign;
        var silence = new byte[Math.Max(bufferSize, blockAlign)];
        var remaining = target - written;
        while (remaining > 0)
        {
            var count = (int)Math.Min(remaining, silence.Length);
            writer.Write(silence, 0, count);
            remaining -= count;
        }
    }

    private void CleanupAfterFailedStart()
    {
        try
        {
            if (_filePath is not null && File.Exists(_filePath) && new FileInfo(_filePath).Length == 0)
                File.Delete(_filePath);
        }
        catch { }

        try { _capture?.Dispose(); } catch { }
        try { _writer?.Dispose(); } catch { }
        try { _device?.Dispose(); } catch { }
        try { _queue?.CompleteAdding(); } catch { }
        _capture = null;
        _writer = null;
        _device = null;
        _queue = null;
        _writerThread = null;
        _stopwatch.Reset();
    }

    private void ResetState()
    {
        lock (_gate)
        {
            if (_capture is not null)
            {
                try { _capture.DataAvailable -= OnDataAvailable; } catch { }
                try { _capture.RecordingStopped -= OnRecordingStopped; } catch { }
                try { _capture.Dispose(); } catch { }
            }
            try { _device?.Dispose(); } catch { }
            _capture = null;
            _device = null;
            _writer = null;
            _queue = null;
            _writerThread = null;
            _stopwatch.Reset();
            _elapsedAtStop = null;
            _stopRequested = false;
            _captureFormat = null;
            _writeFormat = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (IsRecording) StopAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"释放录音器时停止录音失败：{ex.Message}");
        }
        ResetState();
    }
}
