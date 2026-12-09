using System;
using NAudio.Wave;

namespace SoundClip.Core.Audio;

/// <summary>
/// Measures the peak of the audio actually leaving the pipeline. Values are held for a
/// short moment so a 10 ms UI timer never misses a transient, then decay naturally.
/// </summary>
public sealed class MeteringSampleProvider : ISampleProvider
{
    private const int HoldMilliseconds = 350;
    private readonly ISampleProvider _source;
    private int _peakBits;
    private long _peakTimestamp;

    public MeteringSampleProvider(ISampleProvider source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        WaveFormat = source.WaveFormat;
    }

    public WaveFormat WaveFormat { get; }

    public float Peak
    {
        get
        {
            var timestamp = Interlocked.Read(ref _peakTimestamp);
            if (timestamp == 0 || Environment.TickCount64 - timestamp > HoldMilliseconds) return 0f;
            return BitConverter.Int32BitsToSingle(Volatile.Read(ref _peakBits));
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        var read = _source.Read(buffer, offset, count);
        var peak = 0f;
        for (var i = 0; i < read; i++)
        {
            var value = Math.Abs(buffer[offset + i]);
            if (value > peak) peak = value;
        }

        Volatile.Write(ref _peakBits, BitConverter.SingleToInt32Bits(peak));
        Interlocked.Exchange(ref _peakTimestamp, Environment.TickCount64);
        return read;
    }
}

/// <summary>Counts frames delivered to WASAPI so the UI can show an accurate play position.</summary>
public sealed class CountingSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private long _framesRead;

    public CountingSampleProvider(ISampleProvider source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        WaveFormat = source.WaveFormat;
    }

    public WaveFormat WaveFormat { get; }

    public long FramesRead => Interlocked.Read(ref _framesRead);

    public double ElapsedSeconds => WaveFormat.SampleRate == 0 ? 0 : FramesRead / (double)WaveFormat.SampleRate;

    public int Read(float[] buffer, int offset, int count)
    {
        var read = _source.Read(buffer, offset, count);
        var channels = WaveFormat.Channels;
        if (channels > 0) Interlocked.Add(ref _framesRead, read / channels);
        return read;
    }
}
