using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace SoundClip.Tests;

internal enum TestStatus { Pass, Fail, Skip }

internal sealed class TestResult
{
    public string Name { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public TestStatus Status { get; set; }
    public string? Detail { get; set; }
    public double DurationSeconds { get; set; }
}

internal sealed class TestContext
{
    private readonly List<TestResult> _results = new();
    private readonly Stopwatch _stopwatch = new();

    public string ArtifactsDirectory { get; }
    public IReadOnlyList<TestResult> Results => _results;
    public int Passed => _results.Count(r => r.Status == TestStatus.Pass);
    public int Failed => _results.Count(r => r.Status == TestStatus.Fail);
    public int Skipped => _results.Count(r => r.Status == TestStatus.Skip);

    public TestContext(string artifactsDirectory)
    {
        ArtifactsDirectory = artifactsDirectory;
        Directory.CreateDirectory(artifactsDirectory);
    }

    public void Run(string name, Action body, string category = "unit")
    {
        var result = new TestResult { Name = name, Category = category };
        _stopwatch.Restart();
        try
        {
            body();
            result.Status = TestStatus.Pass;
        }
        catch (SkipTestException ex)
        {
            result.Status = TestStatus.Skip;
            result.Detail = ex.Message;
        }
        catch (Exception ex)
        {
            result.Status = TestStatus.Fail;
            result.Detail = ex.Message;
        }
        finally
        {
            result.DurationSeconds = Math.Round(_stopwatch.Elapsed.TotalSeconds, 2);
            _results.Add(result);
            Print(result);
        }
    }

    public async Task RunAsync(string name, Func<Task> body, string category = "audio")
    {
        var result = new TestResult { Name = name, Category = category };
        _stopwatch.Restart();
        try
        {
            await body().ConfigureAwait(false);
            result.Status = TestStatus.Pass;
            result.Detail = null;
        }
        catch (SkipTestException ex)
        {
            result.Status = TestStatus.Skip;
            result.Detail = ex.Message;
        }
        catch (Exception ex)
        {
            result.Status = TestStatus.Fail;
            result.Detail = ex.Message;
        }
        finally
        {
            result.DurationSeconds = Math.Round(_stopwatch.Elapsed.TotalSeconds, 2);
            _results.Add(result);
            Print(result);
        }
    }

    private static void Print(TestResult result)
    {
        var badge = result.Status switch
        {
            TestStatus.Pass => "PASS",
            TestStatus.Fail => "FAIL",
            _ => "SKIP",
        };
        var color = result.Status switch
        {
            TestStatus.Pass => ConsoleColor.Green,
            TestStatus.Fail => ConsoleColor.Red,
            _ => ConsoleColor.Yellow,
        };
        Console.ForegroundColor = color;
        Console.Write($"[{badge}] ");
        Console.ResetColor();
        Console.WriteLine($"{result.Name} ({result.DurationSeconds:0.00}s)");
        if (!string.IsNullOrWhiteSpace(result.Detail))
            Console.WriteLine($"       → {result.Detail}");
    }

    public void PrintSummary()
    {
        Console.WriteLine();
        Console.WriteLine(new string('=', 70));
        Console.WriteLine($"测试完成：通过 {Passed}，失败 {Failed}，跳过 {Skipped}，共 {_results.Count} 项");
        Console.WriteLine(new string('=', 70));
    }

    public void SaveJson(string path)
    {
        var payload = new
        {
            generatedAt = DateTimeOffset.Now,
            machine = Environment.MachineName,
            os = Environment.OSVersion.ToString(),
            framework = Environment.Version.ToString(),
            summary = new { passed = Passed, failed = Failed, skipped = Skipped, total = _results.Count },
            results = _results.Select(r => new
            {
                name = r.Name,
                category = r.Category,
                status = r.Status.ToString().ToLowerInvariant(),
                detail = r.Detail,
                durationSeconds = r.DurationSeconds,
            }),
        };
        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json, new UTF8Encoding(true));
    }
}

internal sealed class SkipTestException : Exception
{
    public SkipTestException(string message) : base(message) { }
}

internal static class Assert
{
    public static void True(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void Equal<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{message}：期望 {expected}，实际 {actual}");
    }

    public static void Greater(double actual, double threshold, string message)
    {
        if (!(actual > threshold))
            throw new Exception($"{message}：{actual:0.00000} 未大于阈值 {threshold:0.00000}");
    }

    public static void Less(double actual, double threshold, string message)
    {
        if (!(actual < threshold))
            throw new Exception($"{message}：{actual:0.00000} 未小于阈值 {threshold:0.00000}");
    }

    public static void InRange(double actual, double min, double max, string message)
    {
        if (actual < min || actual > max)
            throw new Exception($"{message}：{actual:0.00000} 不在 {min:0.00000}..{max:0.00000} 范围");
    }

    public static async Task ThrowsAsync<T>(Func<Task> body, string message) where T : Exception
    {
        try
        {
            await body().ConfigureAwait(false);
        }
        catch (T)
        {
            return;
        }
        catch (Exception ex)
        {
            throw new Exception($"{message}：抛出了 {ex.GetType().Name} 而不是 {typeof(T).Name}（{ex.Message}）");
        }
        throw new Exception($"{message}：没有抛出 {typeof(T).Name}");
    }
}
