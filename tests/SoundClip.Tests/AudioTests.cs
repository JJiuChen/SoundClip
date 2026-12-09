using System.Diagnostics;
using SoundClip.Core.Audio;
using SoundClip.Core.Storage;

namespace SoundClip.Tests;

internal static class AudioTests
{
    public static async Task RunAsync(TestContext context, string workingDirectory)
    {
        var recordingsDirectory = Path.Combine(workingDirectory, "audio-recordings");
        Directory.CreateDirectory(recordingsDirectory);
        var library = new RecordingLibrary(recordingsDirectory);
        var engine = new PlaybackEngine();

        try
        {
            using var deviceService = new AudioDeviceService();
            var cable = deviceService.Refresh();
            if (!cable.IsReady)
                throw new SkipTestException("本机未检测到 VB-CABLE（CABLE Input / CABLE Output），跳过虚拟麦克风测试");

            var virtualDeviceId = cable.RenderDevice!.Id;
            var localDevice = deviceService.RenderDevices.FirstOrDefault(d => !d.IsVirtualCable && d.IsDefault)
                              ?? deviceService.RenderDevices.FirstOrDefault(d => !d.IsVirtualCable);
            if (localDevice is null)
                throw new SkipTestException("没有找到可用于本地播放的扬声器/耳机");

            Console.WriteLine($"       本地设备：{localDevice.Name}");
            Console.WriteLine($"       虚拟输出：{cable.RenderDevice.Name}");
            Console.WriteLine($"       虚拟录音：{cable.CaptureDevice!.Name}");

            await context.RunAsync("虚拟声卡检测：CABLE Input 与 CABLE Output 同时存在", () =>
            {
                Assert.True(cable.IsReady, "虚拟声卡未就绪");
                Assert.True(cable.RenderDevice!.Name.Contains("CABLE", StringComparison.OrdinalIgnoreCase), "输出端名称异常");
                Assert.True(cable.CaptureDevice!.Name.Contains("CABLE", StringComparison.OrdinalIgnoreCase), "录音端名称异常");
                return Task.CompletedTask;
            });

            // ---------- Recording (Test 1) ----------
            await context.RunAsync("录制 20 个独立文件：文件名不覆盖，每段都录到了真实声音", async () =>
            {
                using var tone = new TestTonePlayer(localDevice.Id);
                using var recorder = new LoopbackRecorder();
                var clips = new List<RecordingResult>();

                for (var index = 0; index < 20; index++)
                {
                    var path = library.GetUniqueRecordingPath();
                    recorder.Start(path, localDevice.Id);
                    await Task.Delay(2000).ConfigureAwait(false);
                    var result = await recorder.StopAsync().ConfigureAwait(false);
                    Assert.True(result is not null, $"第 {index + 1} 次录音没有返回结果");
                    Assert.True(File.Exists(result!.FilePath), $"第 {index + 1} 个文件不存在");
                    Assert.InRange(result.Duration.TotalSeconds, 1.6, 3.2, $"第 {index + 1} 个文件时长异常");
                    Assert.Greater(new FileInfo(result.FilePath).Length, 20_000, $"第 {index + 1} 个文件太小");
                    library.Add(result);
                    clips.Add(result);
                    await Task.Delay(80).ConfigureAwait(false);
                }

                Assert.Equal(20, clips.Select(c => c.FilePath).Distinct(StringComparer.OrdinalIgnoreCase).Count(), "存在被覆盖的录音文件");
                Assert.Equal(20, Directory.GetFiles(recordingsDirectory, "*.wav").Length, "磁盘上的 WAV 数量不正确");

                var silentClips = new List<string>();
                for (var index = 0; index < clips.Count; index++)
                {
                    var stats = AudioMeasurements.MeasureFile(clips[index].FilePath, 2);
                    if (stats.Rms < 0.003) silentClips.Add($"{Path.GetFileName(clips[index].FilePath)} rms={stats.Rms:0.00000}");
                }
                Assert.Equal(0, silentClips.Count, "以下录音没有采集到声音：" + string.Join("，", silentClips));

                library.Reload();
                Assert.Equal(20, library.Count, "录音库数量不正确");
                Assert.True(library.Entries[0].CreatedAt >= library.Entries[^1].CreatedAt, "录音库没有按最新在前排序");
                Console.WriteLine($"       最新：{library.Entries[0].DisplayName}，最早：{library.Entries[^1].DisplayName}");
            });

            var entries = library.Entries;
            Assert.True(entries.Count >= 20, "录音库条目不足 20");

            // ---------- Local playback of a random clip (Test 2) ----------
            await context.RunAsync("随机播放第 15 条录音：本地扬声器真实发声，进度前进", async () =>
            {
                var entry = entries[14];
                var options = new PlaybackOptions
                {
                    FilePath = entry.FilePath,
                    Mode = OutputMode.LocalOnly,
                    LocalDeviceId = localDevice.Id,
                    LocalVolume = 0.8f,
                };
                await engine.PlayAsync(options).ConfigureAwait(false);
                await Task.Delay(300).ConfigureAwait(false);
                var stats = await Task.Run(() => AudioMeasurements.MeasureLoopback(TimeSpan.FromMilliseconds(800), localDevice.Id)).ConfigureAwait(false);
                var position = engine.Position;
                await engine.StopAsync().ConfigureAwait(false);

                Assert.Greater(stats.Rms, 0.008, "本地回环没有拾到播放的声音");
                Assert.Greater(position.TotalSeconds, 0.4, "播放进度没有前进");
                Console.WriteLine($"       第 15 条：{entry.DisplayName}，rms={stats.Rms:0.00000}，进度={position.TotalSeconds:0.00}s");
            });

            // ---------- Dual playback of clip 3 (Test 3 + Test 9) ----------
            await context.RunAsync("双路播放第 3 条录音：本地与虚拟麦克风同时收到声音", async () =>
            {
                var entry = entries[2];
                var options = new PlaybackOptions
                {
                    FilePath = entry.FilePath,
                    Mode = OutputMode.Both,
                    LocalDeviceId = localDevice.Id,
                    VirtualDeviceId = virtualDeviceId,
                    LocalVolume = 0.8f,
                    VirtualVolume = 1.0f,
                };
                await engine.PlayAsync(options).ConfigureAwait(false);
                await Task.Delay(350).ConfigureAwait(false);

                var localTask = Task.Run(() => AudioMeasurements.MeasureLoopback(TimeSpan.FromMilliseconds(800), localDevice.Id));
                var virtualTask = Task.Run(() => AudioMeasurements.MeasureCaptureEndpoint("CABLE Output", TimeSpan.FromMilliseconds(800)));
                await Task.WhenAll(localTask, virtualTask).ConfigureAwait(false);
                await engine.StopAsync().ConfigureAwait(false);

                Assert.Greater(localTask.Result.Rms, 0.008, "本地监听没有声音");
                Assert.Greater(virtualTask.Result.Rms, 0.008, "CABLE Output（其他软件的麦克风）没有收到声音");
                Console.WriteLine($"       本地 rms={localTask.Result.Rms:0.00000}，虚拟麦克风 rms={virtualTask.Result.Rms:0.00000}");
            });

            // ---------- Virtual-mic-only playback of clip 20 (Test 4 + Test 5 + Test 6) ----------
            await context.RunAsync("仅虚拟麦克风播放第 20 条录音：CABLE Output 有声音，本机扬声器安静", async () =>
            {
                var entry = entries[0];
                var options = new PlaybackOptions
                {
                    FilePath = entry.FilePath,
                    Mode = OutputMode.VirtualMicOnly,
                    LocalDeviceId = localDevice.Id,
                    VirtualDeviceId = virtualDeviceId,
                    LocalVolume = 0.8f,
                    VirtualVolume = 1.0f,
                };
                await engine.PlayAsync(options).ConfigureAwait(false);
                await Task.Delay(350).ConfigureAwait(false);

                var localTask = Task.Run(() => AudioMeasurements.MeasureLoopback(TimeSpan.FromMilliseconds(800), localDevice.Id));
                var virtualTask = Task.Run(() => AudioMeasurements.MeasureCaptureEndpoint("CABLE Output", TimeSpan.FromMilliseconds(800)));
                await Task.WhenAll(localTask, virtualTask).ConfigureAwait(false);
                await engine.StopAsync().ConfigureAwait(false);

                Assert.Greater(virtualTask.Result.Rms, 0.008, "虚拟麦克风没有收到声音");
                Assert.Less(localTask.Result.Rms, 0.003, "仅虚拟麦克风模式下本地扬声器仍在发声");
                Console.WriteLine($"       虚拟麦克风 rms={virtualTask.Result.Rms:0.00000}，本地 rms={localTask.Result.Rms:0.00000}");
            });

            // ---------- Mute ----------
            await context.RunAsync("静音按钮：虚拟麦克风立即停止发送声音", async () =>
            {
                var options = new PlaybackOptions
                {
                    FilePath = entries[1].FilePath,
                    Mode = OutputMode.Both,
                    LocalDeviceId = localDevice.Id,
                    VirtualDeviceId = virtualDeviceId,
                    Muted = true,
                };
                await engine.PlayAsync(options).ConfigureAwait(false);
                await Task.Delay(400).ConfigureAwait(false);
                var stats = await Task.Run(() => AudioMeasurements.MeasureCaptureEndpoint("CABLE Output", TimeSpan.FromMilliseconds(700))).ConfigureAwait(false);
                var local = await Task.Run(() => AudioMeasurements.MeasureLoopback(TimeSpan.FromMilliseconds(700), localDevice.Id)).ConfigureAwait(false);
                await engine.StopAsync().ConfigureAwait(false);
                Assert.Less(stats.Rms, 0.001, "静音后虚拟麦克风仍有声音");
                Assert.Less(local.Rms, 0.001, "静音后本地仍有声音");
                Console.WriteLine($"       静音后虚拟麦克风 rms={stats.Rms:0.00000}，本地 rms={local.Rms:0.00000}");
            });

            // ---------- Independent volumes ----------
            await context.RunAsync("虚拟麦克风音量独立可调，且不影响本地监听", async () =>
            {
                var options = new PlaybackOptions
                {
                    FilePath = entries[3].FilePath,
                    Mode = OutputMode.Both,
                    LocalDeviceId = localDevice.Id,
                    VirtualDeviceId = virtualDeviceId,
                    LocalVolume = 0.8f,
                    VirtualVolume = 1.0f,
                };
                await engine.PlayAsync(options).ConfigureAwait(false);
                await Task.Delay(300).ConfigureAwait(false);
                var fullVirtualTask = Task.Run(() => AudioMeasurements.MeasureCaptureEndpoint("CABLE Output", TimeSpan.FromMilliseconds(700)));
                var fullLocalTask = Task.Run(() => AudioMeasurements.MeasureLoopback(TimeSpan.FromMilliseconds(700), localDevice.Id));
                await Task.WhenAll(fullVirtualTask, fullLocalTask).ConfigureAwait(false);

                engine.SetVolumes(0.8f, 0.25f, false);
                await Task.Delay(300).ConfigureAwait(false);
                var lowVirtualTask = Task.Run(() => AudioMeasurements.MeasureCaptureEndpoint("CABLE Output", TimeSpan.FromMilliseconds(700)));
                var lowLocalTask = Task.Run(() => AudioMeasurements.MeasureLoopback(TimeSpan.FromMilliseconds(700), localDevice.Id));
                await Task.WhenAll(lowVirtualTask, lowLocalTask).ConfigureAwait(false);
                await engine.StopAsync().ConfigureAwait(false);

                Assert.Greater(fullVirtualTask.Result.Rms, 0.008, "音量 100% 时虚拟麦克风没有声音");
                Assert.Less(lowVirtualTask.Result.Rms, fullVirtualTask.Result.Rms * 0.6, "降低虚拟麦克风音量没有生效");
                Assert.Greater(lowLocalTask.Result.Rms, 0.008, "调整虚拟麦克风音量影响了本地监听");
                Console.WriteLine($"       虚拟音量 100%→rms {fullVirtualTask.Result.Rms:0.00000}，25%→rms {lowVirtualTask.Result.Rms:0.00000}；本地 rms {fullLocalTask.Result.Rms:0.00000}→{lowLocalTask.Result.Rms:0.00000}");
            });

            // ---------- Pause / resume ----------
            await context.RunAsync("暂停后虚拟麦克风不再发送，继续后恢复播放", async () =>
            {
                var options = new PlaybackOptions
                {
                    FilePath = entries[4].FilePath,
                    Mode = OutputMode.Both,
                    LocalDeviceId = localDevice.Id,
                    VirtualDeviceId = virtualDeviceId,
                    LocalVolume = 0.8f,
                    VirtualVolume = 1.0f,
                };
                await engine.PlayAsync(options).ConfigureAwait(false);
                await Task.Delay(400).ConfigureAwait(false);
                engine.Pause();
                await Task.Delay(400).ConfigureAwait(false);
                var paused = await Task.Run(() => AudioMeasurements.MeasureCaptureEndpoint("CABLE Output", TimeSpan.FromMilliseconds(600))).ConfigureAwait(false);
                var pausedPosition = engine.Position;
                await Task.Delay(300).ConfigureAwait(false);
                var stillPausedPosition = engine.Position;
                engine.Resume();
                await Task.Delay(350).ConfigureAwait(false);
                var resumed = await Task.Run(() => AudioMeasurements.MeasureCaptureEndpoint("CABLE Output", TimeSpan.FromMilliseconds(700))).ConfigureAwait(false);
                await engine.StopAsync().ConfigureAwait(false);

                Assert.Less(paused.Rms, 0.0015, "暂停后虚拟麦克风仍有声音");
                Assert.Greater(resumed.Rms, 0.008, "继续后虚拟麦克风没有恢复声音");
                Assert.InRange((stillPausedPosition - pausedPosition).TotalMilliseconds, -1, 80, "暂停期间播放进度仍在前进");
                Console.WriteLine($"       暂停 rms={paused.Rms:0.00000}，继续 rms={resumed.Rms:0.00000}");
            });

            // ---------- Stop ----------
            await context.RunAsync("停止播放后本地与虚拟麦克风都恢复安静", async () =>
            {
                var options = new PlaybackOptions
                {
                    FilePath = entries[5].FilePath,
                    Mode = OutputMode.Both,
                    LocalDeviceId = localDevice.Id,
                    VirtualDeviceId = virtualDeviceId,
                };
                await engine.PlayAsync(options).ConfigureAwait(false);
                await Task.Delay(300).ConfigureAwait(false);
                await engine.StopAsync().ConfigureAwait(false);
                await Task.Delay(400).ConfigureAwait(false);

                var local = await Task.Run(() => AudioMeasurements.MeasureLoopback(TimeSpan.FromMilliseconds(600), localDevice.Id)).ConfigureAwait(false);
                var virtualStats = await Task.Run(() => AudioMeasurements.MeasureCaptureEndpoint("CABLE Output", TimeSpan.FromMilliseconds(600))).ConfigureAwait(false);
                Assert.Less(local.Rms, 0.001, "停止后本地仍有声音");
                Assert.Less(virtualStats.Rms, 0.001, "停止后虚拟麦克风仍有声音");
                Assert.Equal(PlaybackState.Idle, engine.State, "引擎没有回到空闲状态");
            });

            // ---------- Rapid switching (Test 11) ----------
            await context.RunAsync("连续切换 10 条录音：无卡死、无残留声音，最终仍能正常播放", async () =>
            {
                for (var index = 0; index < 10; index++)
                {
                    var options = new PlaybackOptions
                    {
                        FilePath = entries[index].FilePath,
                        Mode = OutputMode.Both,
                        LocalDeviceId = localDevice.Id,
                        VirtualDeviceId = virtualDeviceId,
                    };
                    await engine.PlayAsync(options).ConfigureAwait(false);
                    await Task.Delay(150).ConfigureAwait(false);
                }
                await engine.StopAsync().ConfigureAwait(false);
                Assert.Equal(PlaybackState.Idle, engine.State, "快速切换后引擎状态不正确");

                var finalOptions = new PlaybackOptions
                {
                    FilePath = entries[7].FilePath,
                    Mode = OutputMode.Both,
                    LocalDeviceId = localDevice.Id,
                    VirtualDeviceId = virtualDeviceId,
                };
                await engine.PlayAsync(finalOptions).ConfigureAwait(false);
                await Task.Delay(300).ConfigureAwait(false);
                var stats = await Task.Run(() => AudioMeasurements.MeasureCaptureEndpoint("CABLE Output", TimeSpan.FromMilliseconds(700))).ConfigureAwait(false);
                await engine.StopAsync().ConfigureAwait(false);
                Assert.Greater(stats.Rms, 0.008, "快速切换后无法再次播放");
            });

            // ---------- Persistence (Test 10) ----------
            await context.RunAsync("关闭并重新打开：20 条历史录音全部存在", () =>
            {
                var reopened = new RecordingLibrary(recordingsDirectory);
                reopened.Reload();
                Assert.Equal(20, reopened.Count, "重新打开后录音数量不正确");
                foreach (var entry in entries)
                    Assert.True(File.Exists(entry.FilePath), $"文件丢失：{entry.DisplayName}");
                Assert.Equal(entries[0].DisplayName, reopened.Entries[0].DisplayName, "最新录音顺序不正确");
                return Task.CompletedTask;
            });

            // ---------- Rename / delete ----------
            await context.RunAsync("重命名和删除录音：互不影响，文件同步变化", () =>
            {
                var target = entries[9];
                var oldPath = target.FilePath;
                var renamed = library.Rename(target, "第 10 条-改名测试");
                Assert.True(File.Exists(renamed.FilePath), "重命名后的文件不存在");
                Assert.True(!File.Exists(oldPath), "旧文件没有删除");
                Assert.Equal("第 10 条-改名测试", renamed.DisplayName, "显示名称未更新");

                var toDelete = entries[11];
                var deletePath = toDelete.FilePath;
                library.Delete(toDelete);
                Assert.Equal(19, library.Count, "删除后数量不正确");
                Assert.True(!File.Exists(deletePath), "删除的文件仍然存在");
                Assert.True(File.Exists(entries[10].FilePath), "相邻录音被误删");

                library.Reload();
                Assert.Equal(19, library.Count, "重新加载后数量不正确");
                return Task.CompletedTask;
            });

            // ---------- Corrupt file ----------
            await context.RunAsync("损坏的 WAV 文件给出友好错误而不是崩溃", async () =>
            {
                var corrupt = Path.Combine(workingDirectory, "broken.wav");
                File.WriteAllBytes(corrupt, new byte[] { 0x52, 0x49, 0x46, 0x46, 0x00, 0x00 });
                await Assert.ThrowsAsync<SoundClipAudioException>(async () =>
                {
                    await engine.PlayAsync(new PlaybackOptions { FilePath = corrupt, Mode = OutputMode.LocalOnly, LocalDeviceId = localDevice.Id });
                }, "损坏文件没有抛出友好异常");
                await engine.StopAsync().ConfigureAwait(false);
            });

            // ---------- Missing output device ----------
            await context.RunAsync("输出设备不存在时给出明确错误", async () =>
            {
                await Assert.ThrowsAsync<SoundClipAudioException>(async () =>
                {
                    await engine.PlayAsync(new PlaybackOptions
                    {
                        FilePath = entries[1].FilePath,
                        Mode = OutputMode.LocalOnly,
                        LocalDeviceId = "{0.0.0.00000000}.{00000000-0000-0000-0000-000000000000}",
                    });
                }, "不存在的设备没有抛出异常");
                await engine.StopAsync().ConfigureAwait(false);
            });

            // ---------- Closing while recording ----------
            await context.RunAsync("录音过程中关闭软件：已录内容仍会保存为可播放的 WAV", async () =>
            {
                using var tone = new TestTonePlayer(localDevice.Id, 0.1);
                var recorder = new LoopbackRecorder();
                var path = Path.Combine(workingDirectory, "closed-during-recording.wav");
                recorder.Start(path, localDevice.Id);
                await Task.Delay(1500).ConfigureAwait(false);
                recorder.Dispose();
                recorder.Dispose();

                Assert.True(File.Exists(path), "关闭录音器后文件不存在");
                var stats = AudioMeasurements.MeasureFile(path, 2);
                Assert.Greater(stats.Rms, 0.002, "关闭时保存的录音没有声音");
                Assert.True(WavFileInfo.TryRead(path, out var duration, out var format), "关闭时保存的 WAV 无法读取");
                Assert.InRange(duration.TotalSeconds, 1.2, 2.5, "关闭时保存的录音时长异常");
                Console.WriteLine($"       关闭时保存：{duration.TotalSeconds:0.0}s，{format!.SampleRate} Hz / {format.Channels} ch，rms={stats.Rms:0.00000}");
            });

            // ---------- Long recording (Test 12) ----------
            await context.RunAsync("长时间录音（60 秒）稳定，时长与文件完整", async () =>
            {
                using var tone = new TestTonePlayer(localDevice.Id, 0.1);
                using var recorder = new LoopbackRecorder();
                var longPath = library.GetUniqueRecordingPath();
                var stopwatch = Stopwatch.StartNew();
                recorder.Start(longPath, localDevice.Id);
                await Task.Delay(TimeSpan.FromSeconds(60)).ConfigureAwait(false);
                var result = await recorder.StopAsync().ConfigureAwait(false);
                stopwatch.Stop();

                Assert.True(result is not null, "长录音没有返回结果");
                Assert.InRange(result!.Duration.TotalSeconds, 55, 66, "长录音时长不正确");
                Assert.Greater(result.SizeBytes, 4 * 1024 * 1024, "长录音文件太小");
                var stats = AudioMeasurements.MeasureFile(result.FilePath, 3);
                Assert.Greater(stats.Rms, 0.0015, "长录音没有采集到声音");
                library.Add(result);
                Console.WriteLine($"       60 秒录音实际时长 {result.Duration.TotalSeconds:0.0}s，大小 {RecordingEntry.FormatSize(result.SizeBytes)}，wall={stopwatch.Elapsed.TotalSeconds:0.0}s");
            });
        }
        finally
        {
            try { await engine.StopAsync().ConfigureAwait(false); } catch { }
            engine.Dispose();
        }
    }
}
