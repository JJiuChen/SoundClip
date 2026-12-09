using NAudio.CoreAudioApi;
using NAudio.Wave;
using SoundClip.Core.Audio;

namespace SoundClip.Tests;

internal static class Probe
{
    public static async Task RunAsync(string workingDirectory)
    {
        using var service = new AudioDeviceService();
        service.Refresh();
        var tone = Path.Combine(workingDirectory, "probe-tone.wav");
        TestData.CreateToneWav(tone, TimeSpan.FromSeconds(3), 440, 0.15);

        foreach (var deviceInfo in service.RenderDevices)
        {
            Console.WriteLine($"=== {deviceInfo.Name} · {deviceInfo.SampleRate} Hz / {deviceInfo.Channels} ch · default={deviceInfo.IsDefault} · virtual={deviceInfo.IsVirtualCable}");
            using (var enumerator = new MMDeviceEnumerator())
            using (var device = enumerator.GetDevice(deviceInfo.Id))
            {
                var mix = device.AudioClient.MixFormat;
                Console.WriteLine($"    encoding={mix.Encoding} bits={mix.BitsPerSample} channels={mix.Channels} rate={mix.SampleRate} blockAlign={mix.BlockAlign} extensible={mix is WaveFormatExtensible}");
                if (mix is WaveFormatExtensible ext) Console.WriteLine($"    extensible extra={ext.ExtraSize} blockAlign={ext.BlockAlign}");
                Console.WriteLine("    props: " + string.Join(",", mix.GetType().GetProperties().Select(p => p.Name)));
                Console.WriteLine("    standard methods: " + string.Join(",", mix.GetType().GetMethods().Where(m => m.Name.Contains("Standard")).Select(m => m.Name)));
            }

            using var engine = new PlaybackEngine();
            try
            {
                var options = new PlaybackOptions
                {
                    FilePath = tone,
                    Mode = OutputMode.LocalOnly,
                    LocalDeviceId = deviceInfo.Id,
                };
                await engine.PlayAsync(options).ConfigureAwait(false);
                await Task.Delay(400).ConfigureAwait(false);
                var position = engine.Position;
                await engine.StopAsync().ConfigureAwait(false);
                Console.WriteLine($"    PLAY OK · position={position.TotalSeconds:0.00}s");
            }
            catch (Exception ex)
            {
                Console.WriteLine("    PLAY FAIL: " + ex);
            }
        }
    }
}
