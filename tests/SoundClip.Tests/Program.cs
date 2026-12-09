using System.Text;
using SoundClip.Core.Audio;
using SoundClip.Core.Infrastructure;

namespace SoundClip.Tests;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var mode = args.Length > 0 ? args[0].ToLowerInvariant() : "all";

        var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var artifacts = Path.Combine(AppPaths.AppDataDirectory, "test-runs", timestamp);
        Directory.CreateDirectory(artifacts);

        AppPaths.EnsureCreated(Path.GetTempPath());
        AppLog.LogFile = Path.Combine(artifacts, "test.log");

        if (mode == "probe")
        {
            await Probe.RunAsync(artifacts).ConfigureAwait(false);
            return 0;
        }

        if (mode == "devices")
        {
            using var service = new AudioDeviceService();
            var status = service.Refresh();
            Console.WriteLine("渲染设备：");
            foreach (var device in service.RenderDevices)
                Console.WriteLine($"  {(device.IsDefault ? "*" : " ")} {device.Name} [{device.SampleRate} Hz / {device.Channels} ch] virtual={device.IsVirtualCable} id={device.Id}");
            Console.WriteLine("录音设备：");
            foreach (var device in service.CaptureDevices)
                Console.WriteLine($"  {(device.IsDefault ? "*" : " ")} {device.Name} virtual={device.IsVirtualCable} id={device.Id}");
            Console.WriteLine(status.Summary);
            return 0;
        }

        var context = new TestContext(artifacts);
        Console.WriteLine($"SoundClip 自动化测试 · {mode} · {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        Console.WriteLine($"测试产物目录：{artifacts}");
        Console.WriteLine();

        if (mode is "unit" or "all")
        {
            Console.WriteLine("--- 单元测试 ---");
            UnitTests.Run(context, Path.Combine(artifacts, "unit"));
        }

        if (mode is "audio" or "all")
        {
            Console.WriteLine();
            Console.WriteLine("--- 真实音频测试 ---");
            try
            {
                await AudioTests.RunAsync(context, artifacts).ConfigureAwait(false);
            }
            catch (SkipTestException ex)
            {
                Console.WriteLine($"[SKIP] 真实音频测试：{ex.Message}");
            }
        }

        context.PrintSummary();

        var reportPath = Path.Combine(artifacts, "results.json");
        context.SaveJson(reportPath);
        Console.WriteLine($"JSON 结果：{reportPath}");
        Console.WriteLine($"日志：{AppLog.LogFile}");

        return context.Failed > 0 ? 1 : 0;
    }
}
