using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using SoundClip.Core.Audio;
using SoundClip.Core.Storage;

namespace SoundClip.Tests;

internal static class UnitTests
{
    public static void Run(TestContext context, string workingDirectory)
    {
        var toneFile = Path.Combine(workingDirectory, "tone.wav");
        TestData.CreateToneWav(toneFile, TimeSpan.FromSeconds(1.2), 440, 0.2);

        context.Run("WAV 时长读取正确", () =>
        {
            Assert.True(WavFileInfo.TryRead(toneFile, out var duration, out var format), "无法读取测试 WAV");
            Assert.InRange(duration.TotalSeconds, 1.1, 1.3, "时长不正确");
            Assert.Equal(48000, format!.SampleRate, "采样率不正确");
        });

        context.Run("虚拟声卡名称识别", () =>
        {
            Assert.True(VirtualCableDetector.IsVirtualCableRender("CABLE Input (VB-Audio Virtual Cable)"), "未识别 CABLE Input");
            Assert.True(VirtualCableDetector.IsVirtualCableCapture("CABLE Output (VB-Audio Virtual Cable)"), "未识别 CABLE Output");
            Assert.True(VirtualCableDetector.IsVirtualCableRender("VoiceMeeter Input (VB-Audio VoiceMeeter VAIO)"), "未识别 VoiceMeeter");
            Assert.True(!VirtualCableDetector.IsVirtualCableRender("扬声器 (Realtek(R) Audio)"), "普通扬声器被误判为虚拟声卡");
        });

        context.Run("声道矩阵：立体声转单声道", () =>
        {
            var source = new BufferSampleProvider(new[] { 1f, -1f, 0.5f, 0.5f, -1f, 1f, 0f, 0f }, 48000, 2);
            var converter = new ChannelMatrixSampleProvider(source, 1);
            var output = new float[8];
            var read = converter.Read(output, 0, output.Length);
            Assert.Equal(4, read, "输出样本数不正确");
            Assert.InRange(output[0], -0.001, 0.001, "第 1 帧平均不正确");
            Assert.InRange(output[1], 0.49, 0.51, "第 2 帧平均不正确");
            Assert.InRange(output[2], -0.001, 0.001, "第 3 帧平均不正确");
            Assert.InRange(output[3], -0.001, 0.001, "第 4 帧平均不正确");
        });

        context.Run("声道矩阵：单声道转立体声", () =>
        {
            var source = new BufferSampleProvider(new[] { 0.25f, -0.25f }, 44100, 1);
            var converter = new ChannelMatrixSampleProvider(source, 2);
            var output = new float[8];
            var read = converter.Read(output, 0, output.Length);
            Assert.Equal(4, read, "输出样本数不正确");
            Assert.InRange(output[0], 0.249, 0.251, "左声道不正确");
            Assert.InRange(output[1], 0.249, 0.251, "右声道不正确");
            Assert.InRange(output[2], -0.251, -0.249, "第二帧左声道不正确");
        });

        context.Run("录音库：100 条录音独立保存且不覆盖", () =>
        {
            var directory = Path.Combine(workingDirectory, "library100");
            Directory.CreateDirectory(directory);
            var library = new RecordingLibrary(directory);
            for (var index = 0; index < 100; index++)
            {
                var path = library.GetUniqueRecordingPath();
                TestData.CreateToneWav(path, TimeSpan.FromSeconds(0.15), 300 + index, 0.1);
                var result = new RecordingResult
                {
                    FilePath = path,
                    Duration = TimeSpan.FromSeconds(0.15),
                    SizeBytes = new FileInfo(path).Length,
                };
                library.Add(result);
            }

            Assert.Equal(100, library.Count, "录音数量不正确");
            Assert.Equal(100, Directory.GetFiles(directory, "*.wav").Length, "磁盘文件数量不正确");
            Assert.Equal(100, library.Entries.Select(e => e.FilePath).Distinct(StringComparer.OrdinalIgnoreCase).Count(), "存在重复文件");
        });

        context.Run("录音库：重启后历史录音仍然存在", () =>
        {
            var directory = Path.Combine(workingDirectory, "library100");
            var reopened = new RecordingLibrary(directory);
            reopened.Reload();
            Assert.Equal(100, reopened.Count, "重新加载后数量不正确");
            Assert.True(reopened.Entries.Any(e => e.DisplayName == "Recording_001"), "找不到最早的文件名");
            Assert.True(reopened.Entries.All(e => e.Duration > TimeSpan.Zero && e.SizeBytes > 0), "存在缺少时长/大小的条目");
        });

        context.Run("录音库：重命名会同步修改文件且不覆盖", () =>
        {
            var directory = Path.Combine(workingDirectory, "rename");
            Directory.CreateDirectory(directory);
            var library = new RecordingLibrary(directory);
            var pathA = library.GetUniqueRecordingPath();
            TestData.CreateToneWav(pathA, TimeSpan.FromSeconds(0.3), 440, 0.1);
            var entryA = library.Add(new RecordingResult { FilePath = pathA, Duration = TimeSpan.FromSeconds(0.3), SizeBytes = new FileInfo(pathA).Length });

            var pathB = library.GetUniqueRecordingPath();
            TestData.CreateToneWav(pathB, TimeSpan.FromSeconds(0.3), 440, 0.1);
            var entryB = library.Add(new RecordingResult { FilePath = pathB, Duration = TimeSpan.FromSeconds(0.3), SizeBytes = new FileInfo(pathB).Length });

            var renamed = library.Rename(entryA, entryB.DisplayName);
            Assert.True(File.Exists(renamed.FilePath), "重命名后的文件不存在");
            Assert.True(!File.Exists(pathA), "旧文件仍然存在");
            Assert.True(renamed.FilePath != entryB.FilePath, "重命名覆盖了另一个录音");
            Assert.True(File.Exists(entryB.FilePath), "另一个录音文件被误删");
            Assert.Equal(2, library.Count, "重命名后数量不正确");
            Assert.Equal(2, Directory.GetFiles(directory, "*.wav").Length, "重命名后文件数量不正确");
        });

        context.Run("录音库：删除一条不影响其他录音", () =>
        {
            var directory = Path.Combine(workingDirectory, "delete");
            Directory.CreateDirectory(directory);
            var library = new RecordingLibrary(directory);
            var results = new List<RecordingResult>();
            for (var index = 0; index < 3; index++)
            {
                var path = library.GetUniqueRecordingPath();
                TestData.CreateToneWav(path, TimeSpan.FromSeconds(0.2), 440, 0.1);
                results.Add(new RecordingResult { FilePath = path, Duration = TimeSpan.FromSeconds(0.2), SizeBytes = new FileInfo(path).Length });
                library.Add(results[^1]);
            }

            var target = library.Entries.First(e => e.FilePath == results[1].FilePath);
            library.Delete(target);
            Assert.Equal(2, library.Count, "删除后数量不正确");
            Assert.True(!File.Exists(results[1].FilePath), "目标文件未删除");
            Assert.True(File.Exists(results[0].FilePath) && File.Exists(results[2].FilePath), "其他录音被误删");
        });

        context.Run("录音库：外部放入的 WAV 会被导入", () =>
        {
            var directory = Path.Combine(workingDirectory, "import");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "手工放入.wav");
            TestData.CreateToneWav(path, TimeSpan.FromSeconds(0.5), 440, 0.1);
            var library = new RecordingLibrary(directory);
            library.Reload();
            Assert.Equal(1, library.Count, "未导入外部 WAV");
            Assert.Equal("手工放入", library.Entries[0].DisplayName, "显示名称不正确");
        });

        context.Run("录音库：损坏的索引文件不会丢录音", () =>
        {
            var directory = Path.Combine(workingDirectory, "badmeta");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "Recording_001.wav");
            TestData.CreateToneWav(path, TimeSpan.FromSeconds(0.2), 440, 0.1);
            File.WriteAllText(Path.Combine(directory, "soundclip-library.json"), "{ this is not json");
            var library = new RecordingLibrary(directory);
            library.Reload();
            Assert.Equal(1, library.Count, "损坏索引后无法恢复录音");
        });

        context.Run("设置持久化", () =>
        {
            var path = Path.Combine(workingDirectory, "settings.json");
            var store = new SettingsStore(path);
            var settings = new AppSettings
            {
                OutputMode = OutputMode.VirtualMicOnly,
                LocalVolume = 0.42,
                VirtualVolume = 0.77,
                Muted = true,
                Loop = true,
                LocalDeviceId = "device-a",
                VirtualDeviceId = "device-b",
            };
            store.Save(settings);
            var loaded = store.Load();
            Assert.Equal(OutputMode.VirtualMicOnly, loaded.OutputMode, "输出模式未保存");
            Assert.InRange(loaded.LocalVolume, 0.419, 0.421, "本地音量未保存");
            Assert.InRange(loaded.VirtualVolume, 0.769, 0.771, "虚拟音量未保存");
            Assert.True(loaded.Muted && loaded.Loop, "静音/循环未保存");
            Assert.Equal("device-a", loaded.LocalDeviceId, "本地设备未保存");
            Assert.Equal("device-b", loaded.VirtualDeviceId, "虚拟设备未保存");
        });

        context.Run("损坏的 WAV 不会影响录音库加载", () =>
        {
            var directory = Path.Combine(workingDirectory, "corruptlib");
            Directory.CreateDirectory(directory);
            var good = Path.Combine(directory, "Recording_001.wav");
            TestData.CreateToneWav(good, TimeSpan.FromSeconds(0.2), 440, 0.1);
            File.WriteAllBytes(Path.Combine(directory, "Recording_002.wav"), new byte[] { 1, 2, 3, 4, 5 });
            var library = new RecordingLibrary(directory);
            library.Reload();
            Assert.Equal(2, library.Count, "损坏文件导致整个录音库加载失败");
        });
    }
}

/// <summary>Deterministic sample provider used by the channel-matrix tests.</summary>
internal sealed class BufferSampleProvider : ISampleProvider
{
    private readonly float[] _samples;
    private int _position;

    public BufferSampleProvider(float[] samples, int sampleRate, int channels)
    {
        _samples = samples;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        var available = Math.Min(count, _samples.Length - _position);
        if (available <= 0) return 0;
        Array.Copy(_samples, _position, buffer, offset, available);
        _position += available;
        return available;
    }
}

internal static class TestData
{
    public static void CreateToneWav(string path, TimeSpan duration, double frequency = 440, double gain = 0.2)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var format = new WaveFormat(48000, 16, 2);
        using var writer = new WaveFileWriter(path, format);
        var frames = (int)(duration.TotalSeconds * format.SampleRate);
        var buffer = new byte[4800 * 4];
        var phase = 0.0;
        var phaseStep = 2 * Math.PI * frequency / format.SampleRate;

        var written = 0;
        while (written < frames)
        {
            var chunks = Math.Min(1200, frames - written);
            var bytes = chunks * 4;
            for (var frame = 0; frame < chunks; frame++)
            {
                var sample = (short)(Math.Sin(phase) * gain * short.MaxValue);
                phase += phaseStep;
                if (phase > 2 * Math.PI) phase -= 2 * Math.PI;
                var offset = frame * 4;
                buffer[offset] = (byte)(sample & 0xFF);
                buffer[offset + 1] = (byte)((sample >> 8) & 0xFF);
                buffer[offset + 2] = buffer[offset];
                buffer[offset + 3] = buffer[offset + 1];
            }
            writer.Write(buffer, 0, bytes);
            written += chunks;
        }
    }
}
