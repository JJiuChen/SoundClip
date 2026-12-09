using NAudio.Wave;

namespace SoundClip.Core.Audio;

/// <summary>
/// Presents an existing wave provider under the device's exact mix format. WASAPI insists on
/// the endpoint's full WAVEFORMATEXTENSIBLE for multichannel endpoints (8-channel headsets
/// reject a plain 8-channel float format with E_INVALIDARG), while the underlying byte layout
/// is identical to the float stream we produce.
/// </summary>
public sealed class WaveFormatOverrideProvider : IWaveProvider
{
    private readonly IWaveProvider _source;

    public WaveFormatOverrideProvider(IWaveProvider source, WaveFormat waveFormat)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        WaveFormat = waveFormat ?? throw new ArgumentNullException(nameof(waveFormat));
    }

    public WaveFormat WaveFormat { get; }

    public int Read(byte[] buffer, int offset, int count) => _source.Read(buffer, offset, count);
}
