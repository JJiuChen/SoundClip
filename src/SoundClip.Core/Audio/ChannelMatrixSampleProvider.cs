using System;
using NAudio.Wave;

namespace SoundClip.Core.Audio;

/// <summary>
/// Converts any channel count to the channel count the output device expects.
/// Mono is spread to every output channel, stereo is preserved, and surround
/// content is folded towards the front pair instead of being thrown away.
/// </summary>
public sealed class ChannelMatrixSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _inChannels;
    private readonly int _outChannels;
    private readonly float[][] _matrix;
    private float[] _sourceBuffer = Array.Empty<float>();

    public ChannelMatrixSampleProvider(ISampleProvider source, int outChannels)
    {
        if (outChannels < 1) throw new ArgumentOutOfRangeException(nameof(outChannels));
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _inChannels = source.WaveFormat.Channels;
        _outChannels = outChannels;
        _matrix = BuildMatrix(_inChannels, outChannels);
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, outChannels);
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        var framesRequested = count / _outChannels;
        if (framesRequested <= 0) return 0;

        var needed = framesRequested * _inChannels;
        if (_sourceBuffer.Length < needed) _sourceBuffer = new float[needed];

        var read = _source.Read(_sourceBuffer, 0, needed);
        var frames = read / _inChannels;

        for (var frame = 0; frame < frames; frame++)
        {
            var sourceBase = frame * _inChannels;
            var targetBase = offset + frame * _outChannels;

            for (var outputChannel = 0; outputChannel < _outChannels; outputChannel++)
            {
                var weights = _matrix[outputChannel];
                var sum = 0f;
                for (var inputChannel = 0; inputChannel < _inChannels; inputChannel++)
                {
                    var weight = weights[inputChannel];
                    if (weight != 0f) sum += _sourceBuffer[sourceBase + inputChannel] * weight;
                }
                buffer[targetBase + outputChannel] = sum;
            }
        }

        return frames * _outChannels;
    }

    private static float[][] BuildMatrix(int inputChannels, int outputChannels)
    {
        var matrix = new float[outputChannels][];
        for (var channel = 0; channel < outputChannels; channel++)
            matrix[channel] = new float[inputChannels];

        if (inputChannels == outputChannels)
        {
            for (var channel = 0; channel < outputChannels; channel++) matrix[channel][channel] = 1f;
            return matrix;
        }

        if (inputChannels == 1)
        {
            for (var channel = 0; channel < outputChannels; channel++) matrix[channel][0] = 1f;
            return matrix;
        }

        if (outputChannels == 1)
        {
            var weight = 1f / inputChannels;
            for (var channel = 0; channel < inputChannels; channel++) matrix[0][channel] = weight;
            return matrix;
        }

        if (outputChannels == 2)
        {
            for (var channel = 0; channel < inputChannels; channel++)
            {
                var (left, right) = channel switch
                {
                    0 => (1f, 0f),          // front left
                    1 => (0f, 1f),          // front right
                    2 => (0.5f, 0.5f),      // centre
                    3 => (0.25f, 0.25f),    // LFE
                    4 => (0.5f, 0f),        // back left
                    5 => (0f, 0.5f),        // back right
                    6 => (0.5f, 0f),        // side left
                    7 => (0f, 0.5f),        // side right
                    _ => channel % 2 == 0 ? (0.35f, 0f) : (0f, 0.35f),
                };
                matrix[0][channel] = left;
                matrix[1][channel] = right;
            }
            return matrix;
        }

        // More output channels than input: keep the source channels in their natural
        // positions and leave the remaining (surround) channels silent.
        var copied = Math.Min(inputChannels, outputChannels);
        for (var channel = 0; channel < copied; channel++) matrix[channel][channel] = 1f;
        return matrix;
    }
}
