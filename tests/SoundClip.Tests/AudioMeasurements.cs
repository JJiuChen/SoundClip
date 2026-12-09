using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace SoundClip.Tests;

internal sealed class AudioStats
{
    public double Rms { get; set; }
    public double Peak { get; set; }
    public long SampleCount { get; set; }

    public override string ToString() => $"rms={Rms:0.00000} peak={Peak:0.00000} samples={SampleCount}";
}

/// <summary>Accumulates RMS/peak from raw WASAPI buffers, whatever the endpoint format is.</summary>
internal sealed class SampleAccumulator
{
    private readonly WaveFormat _format;
    private double _sumSquares;
    private long _samples;
    private double _peak;

    public SampleAccumulator(WaveFormat format) => _format = format;

    public void Add(byte[] buffer, int bytes)
    {
        if (bytes <= 0) return;

        if (_format.Encoding == WaveFormatEncoding.IeeeFloat && _format.BitsPerSample == 32)
        {
            var count = bytes / 4;
            for (var i = 0; i < count; i++)
            {
                var value = BitConverter.ToSingle(buffer, i * 4);
                Accumulate(value);
            }
        }
        else if (_format.Encoding == WaveFormatEncoding.Pcm && _format.BitsPerSample == 16)
        {
            var count = bytes / 2;
            for (var i = 0; i < count; i++)
            {
                var value = BitConverter.ToInt16(buffer, i * 2) / 32768.0;
                Accumulate(value);
            }
        }
        else if (_format.BitsPerSample == 24)
        {
            var count = bytes / 3;
            for (var i = 0; i < count; i++)
            {
                var b0 = buffer[i * 3];
                var b1 = buffer[i * 3 + 1];
                var b2 = buffer[i * 3 + 2];
                var value = ((b2 << 16) | (b1 << 8) | b0) / 8388608.0;
                if (value > 1) value -= 2;
                Accumulate(value);
            }
        }
        else
        {
            // Unknown format: treat as 16-bit so the test still produces a number.
            var count = bytes / 2;
            for (var i = 0; i < count; i++)
                Accumulate(BitConverter.ToInt16(buffer, i * 2) / 32768.0);
        }
    }

    private void Accumulate(double value)
    {
        _sumSquares += value * value;
        _samples++;
        var abs = Math.Abs(value);
        if (abs > _peak) _peak = abs;
    }

    public AudioStats Build() => new()
    {
        Rms = _samples == 0 ? 0 : Math.Sqrt(_sumSquares / _samples),
        Peak = _peak,
        SampleCount = _samples,
    };

    public void Reset()
    {
        _sumSquares = 0;
        _samples = 0;
        _peak = 0;
    }
}

internal static class AudioMeasurements
{
    /// <summary>Captures the loopback of a render endpoint (what the local speakers are playing).</summary>
    public static AudioStats MeasureLoopback(TimeSpan duration, string? renderDeviceId = null)
    {
        using var enumerator = new MMDeviceEnumerator();
        var device = string.IsNullOrWhiteSpace(renderDeviceId)
            ? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
            : enumerator.GetDevice(renderDeviceId);

        using var capture = new WasapiLoopbackCapture(device);
        return Capture(capture, duration);
    }

    /// <summary>Captures a real capture endpoint, e.g. CABLE Output (what other apps receive).</summary>
    public static AudioStats MeasureCaptureEndpoint(string friendlyNameContains, TimeSpan duration)
    {
        using var enumerator = new MMDeviceEnumerator();
        MMDevice? target = null;
        var collection = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
        foreach (var device in collection)
        {
            if (device.FriendlyName.Contains(friendlyNameContains, StringComparison.OrdinalIgnoreCase))
            {
                target = device;
                break;
            }
            device.Dispose();
        }

        if (target is null)
            throw new SkipTestException($"未找到包含“{friendlyNameContains}”的录音端点");

        using (target)
        using (var capture = new WasapiCapture(target))
        {
            return Capture(capture, duration);
        }
    }

    private static AudioStats Capture(IWaveIn capture, TimeSpan duration)
    {
        var accumulator = new SampleAccumulator(capture.WaveFormat);
        using var stopped = new ManualResetEventSlim(false);
        capture.DataAvailable += (_, e) => accumulator.Add(e.Buffer, e.BytesRecorded);
        capture.RecordingStopped += (_, _) => stopped.Set();

        capture.StartRecording();
        Thread.Sleep(duration);
        capture.StopRecording();
        stopped.Wait(5000);
        return accumulator.Build();
    }

    /// <summary>Reads RMS/peak straight from a WAV file.</summary>
    public static AudioStats MeasureFile(string path, int maxSeconds = 6)
    {
        using var reader = new AudioFileReader(path);
        var buffer = new float[reader.WaveFormat.SampleRate * reader.WaveFormat.Channels];
        var accumulator = new SampleAccumulator(WaveFormat.CreateIeeeFloatWaveFormat(reader.WaveFormat.SampleRate, reader.WaveFormat.Channels));
        var maxSamples = (long)maxSeconds * reader.WaveFormat.SampleRate * reader.WaveFormat.Channels;
        long read = 0;
        while (read < maxSamples)
        {
            var count = reader.Read(buffer, 0, buffer.Length);
            if (count <= 0) break;
            var bytes = new byte[count * 4];
            Buffer.BlockCopy(buffer, 0, bytes, 0, bytes.Length);
            accumulator.Add(bytes, bytes.Length);
            read += count;
        }
        return accumulator.Build();
    }
}

/// <summary>Continuous test tone rendered to the default speakers while recording.</summary>
internal sealed class TestTonePlayer : IDisposable
{
    private readonly WasapiOut _output;
    private readonly MMDevice _device;

    public TestTonePlayer(string? renderDeviceId, double gain = 0.12)
    {
        var enumerator = new MMDeviceEnumerator();
        _device = string.IsNullOrWhiteSpace(renderDeviceId)
            ? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
            : enumerator.GetDevice(renderDeviceId);
        enumerator.Dispose();

        var generator = new NAudio.Wave.SampleProviders.SignalGenerator(48000, 2)
        {
            Gain = gain,
            Frequency = 440,
            Type = NAudio.Wave.SampleProviders.SignalGeneratorType.Sin,
        };
        var volume = new NAudio.Wave.SampleProviders.VolumeSampleProvider(generator);
        var wave = new NAudio.Wave.SampleProviders.SampleToWaveProvider(volume);
        _output = new WasapiOut(_device, AudioClientShareMode.Shared, true, 80);
        _output.Init(wave);
        _output.Play();
    }

    public void Dispose()
    {
        try { _output.Stop(); } catch { }
        try { _output.Dispose(); } catch { }
        try { _device.Dispose(); } catch { }
    }
}
