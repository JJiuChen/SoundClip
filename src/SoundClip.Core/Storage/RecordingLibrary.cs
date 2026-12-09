using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using NAudio.Wave;
using SoundClip.Core.Audio;
using SoundClip.Core.Infrastructure;

namespace SoundClip.Core.Storage;

/// <summary>
/// The media library on disk. A JSON side-car stores display names and creation times, but
/// the folder itself is the source of truth: every Recording_*.wav found on startup is
/// imported, so recordings survive app reinstalls and can be copied in from another machine.
/// </summary>
public sealed class RecordingLibrary
{
    private sealed class LibraryFile
    {
        public int Version { get; set; } = 1;
        public List<RecordingRecord> Recordings { get; set; } = new();
    }

    private sealed class RecordingRecord
    {
        public string Id { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public DateTimeOffset CreatedAt { get; set; }
        public double DurationMs { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _gate = new();
    private List<RecordingEntry> _entries = new();

    public RecordingLibrary(string directoryPath)
    {
        DirectoryPath = directoryPath;
        Directory.CreateDirectory(directoryPath);
    }

    public string DirectoryPath { get; }
    public string MetadataFilePath => Path.Combine(DirectoryPath, "soundclip-library.json");

    public IReadOnlyList<RecordingEntry> Entries
    {
        get { lock (_gate) return _entries.ToArray(); }
    }

    public int Count { get { lock (_gate) return _entries.Count; } }

    /// <summary>Rebuilds the in-memory list from disk, merging metadata with the files actually present.</summary>
    public void Reload()
    {
        lock (_gate)
        {
            Directory.CreateDirectory(DirectoryPath);
            var records = ReadMetadata();
            var recordByName = records
                .Where(r => !string.IsNullOrWhiteSpace(r.FileName))
                .GroupBy(r => r.FileName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var files = Directory.EnumerateFiles(DirectoryPath, "*.wav", SearchOption.TopDirectoryOnly)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var entries = new List<RecordingEntry>();
            var changed = false;

            foreach (var path in files)
            {
                var fileName = Path.GetFileName(path);
                recordByName.TryGetValue(fileName, out var record);

                TimeSpan duration;
                WaveFormat? format;
                var readable = WavFileInfo.TryRead(path, out duration, out format);

                if (record is not null && record.DurationMs > 0)
                    duration = TimeSpan.FromMilliseconds(record.DurationMs);

                var createdAt = record?.CreatedAt ?? GetFileCreatedAt(path);
                var id = string.IsNullOrWhiteSpace(record?.Id) ? Guid.NewGuid().ToString("N") : record!.Id;
                var displayName = string.IsNullOrWhiteSpace(record?.DisplayName)
                    ? Path.GetFileNameWithoutExtension(fileName)
                    : record!.DisplayName;

                if (record is null || record.DurationMs <= 0)
                    changed = true;

                entries.Add(new RecordingEntry
                {
                    Id = id,
                    FilePath = path,
                    DisplayName = displayName,
                    CreatedAt = createdAt,
                    Duration = duration,
                    SizeBytes = new FileInfo(path).Length,
                });

                if (!readable && duration == TimeSpan.Zero)
                    AppLog.Warn($"录音文件可能已损坏：{fileName}");
            }

            var presentNames = files.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (records.Any(r => !presentNames.Contains(r.FileName))) changed = true;

            entries.Sort((a, b) => b.CreatedAt.CompareTo(a.CreatedAt));
            _entries = entries;

            if (changed) SaveLocked();
        }
    }

    private static DateTimeOffset GetFileCreatedAt(string path)
    {
        try
        {
            var created = File.GetCreationTime(path);
            if (created.Year > 2000) return new DateTimeOffset(created);
            return new DateTimeOffset(File.GetLastWriteTime(path));
        }
        catch
        {
            return DateTimeOffset.Now;
        }
    }

    /// <summary>Adds a just-recorded file. The display name defaults to the file name.</summary>
    public RecordingEntry Add(RecordingResult result)
    {
        lock (_gate)
        {
            var fileName = Path.GetFileName(result.FilePath);
            var entry = new RecordingEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                FilePath = result.FilePath,
                DisplayName = Path.GetFileNameWithoutExtension(fileName),
                CreatedAt = DateTimeOffset.Now,
                Duration = result.Duration,
                SizeBytes = File.Exists(result.FilePath) ? new FileInfo(result.FilePath).Length : result.SizeBytes,
            };

            _entries.RemoveAll(e => string.Equals(e.FilePath, entry.FilePath, StringComparison.OrdinalIgnoreCase));
            _entries.Add(entry);
            _entries.Sort((a, b) => b.CreatedAt.CompareTo(a.CreatedAt));
            SaveLocked();
            return entry;
        }
    }

    /// <summary>Renames both the file on disk and its display name. Never overwrites another recording.</summary>
    public RecordingEntry Rename(RecordingEntry entry, string requestedName)
    {
        if (entry is null) throw new ArgumentNullException(nameof(entry));

        var safeName = MakeSafeFileName(requestedName);
        if (string.IsNullOrWhiteSpace(safeName))
            throw new RecordingException("录音名称不能为空。");

        lock (_gate)
        {
            var current = _entries.FirstOrDefault(e => e.Id == entry.Id)
                ?? throw new RecordingException("这条录音已不在录音库中。");

            var targetPath = Path.Combine(DirectoryPath, safeName + ".wav");
            if (!string.Equals(current.FilePath, targetPath, StringComparison.OrdinalIgnoreCase))
            {
                targetPath = MakeUniquePath(targetPath);
                try
                {
                    File.Move(current.FilePath, targetPath);
                }
                catch (Exception ex)
                {
                    throw new RecordingException($"重命名失败：{ex.Message}", ex);
                }
            }

            current.FilePath = targetPath;
            current.DisplayName = Path.GetFileNameWithoutExtension(targetPath);
            current.SizeBytes = File.Exists(targetPath) ? new FileInfo(targetPath).Length : current.SizeBytes;
            SaveLocked();
            AppLog.Info($"录音已重命名为 {current.DisplayName}");
            return current;
        }
    }

    public void Delete(RecordingEntry entry)
    {
        if (entry is null) throw new ArgumentNullException(nameof(entry));

        lock (_gate)
        {
            var current = _entries.FirstOrDefault(e => e.Id == entry.Id);
            if (current is null) return;

            try
            {
                if (File.Exists(current.FilePath)) File.Delete(current.FilePath);
            }
            catch (Exception ex)
            {
                throw new RecordingException($"删除录音失败：{ex.Message}", ex);
            }

            _entries.Remove(current);
            SaveLocked();
            AppLog.Info($"录音已删除：{current.FileName}");
        }
    }

    /// <summary>Used by the recorder before capture starts, so the UI can show the file name immediately.</summary>
    public string GetUniqueRecordingPath() => LoopbackRecorder.GetUniqueRecordingPath(DirectoryPath);

    public void Save()
    {
        lock (_gate) SaveLocked();
    }

    private void SaveLocked()
    {
        try
        {
            var file = new LibraryFile
            {
                Recordings = _entries.Select(e => new RecordingRecord
                {
                    Id = e.Id,
                    FileName = e.FileName,
                    DisplayName = e.DisplayName,
                    CreatedAt = e.CreatedAt,
                    DurationMs = e.Duration.TotalMilliseconds,
                }).ToList(),
            };

            var json = JsonSerializer.Serialize(file, JsonOptions);
            var temp = MetadataFilePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, MetadataFilePath, true);
        }
        catch (Exception ex)
        {
            AppLog.Error("保存录音库索引失败", ex);
        }
    }

    private List<RecordingRecord> ReadMetadata()
    {
        try
        {
            if (!File.Exists(MetadataFilePath)) return new List<RecordingRecord>();
            var json = File.ReadAllText(MetadataFilePath);
            var file = JsonSerializer.Deserialize<LibraryFile>(json, JsonOptions);
            return file?.Recordings ?? new List<RecordingRecord>();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"录音库索引损坏，将按文件重建：{ex.Message}");
            try { File.Move(MetadataFilePath, MetadataFilePath + ".bad", true); } catch { }
            return new List<RecordingRecord>();
        }
    }

    private static string MakeSafeFileName(string name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];
        foreach (var invalid in Path.GetInvalidFileNameChars())
            trimmed = trimmed.Replace(invalid, '_');
        trimmed = trimmed.Trim('.', ' ');
        if (trimmed.Length > 80) trimmed = trimmed[..80].Trim();
        return trimmed;
    }

    private static string MakeUniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        var directory = Path.GetDirectoryName(path)!;
        var baseName = Path.GetFileNameWithoutExtension(path);
        for (var index = 2; index < 10_000; index++)
        {
            var candidate = Path.Combine(directory, $"{baseName} ({index}).wav");
            if (!File.Exists(candidate)) return candidate;
        }
        throw new RecordingException("无法生成唯一的录音文件名。");
    }
}
