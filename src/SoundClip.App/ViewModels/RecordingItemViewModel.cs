using System;
using SoundClip.App.Infrastructure;
using SoundClip.Core.Storage;

namespace SoundClip.App.ViewModels;

/// <summary>Row in the recording library.</summary>
public sealed class RecordingItemViewModel : ObservableObject
{
    private bool _isCurrent;
    private bool _isCurrentPlaying;
    private double _progress;

    public RecordingItemViewModel(RecordingEntry entry)
    {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
    }

    public RecordingEntry Entry { get; }

    public string DisplayName => Entry.DisplayName;
    public string CreatedAtText => Entry.CreatedAtText;
    public string DurationText => Entry.DurationText;
    public string SizeText => Entry.SizeText;
    public string FileName => Entry.FileName;
    public string FilePath => Entry.FilePath;

    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            if (SetProperty(ref _isCurrent, value)) OnPropertyChanged(nameof(PlayGlyph));
        }
    }

    public bool IsCurrentPlaying
    {
        get => _isCurrentPlaying;
        set
        {
            if (SetProperty(ref _isCurrentPlaying, value)) OnPropertyChanged(nameof(PlayGlyph));
        }
    }

    public double Progress
    {
        get => _progress;
        set => SetProperty(ref _progress, value);
    }

    public string PlayGlyph => _isCurrentPlaying ? "\uE769" : "\uE768";

    public string PlayToolTip => _isCurrentPlaying ? "暂停这条录音" : "播放这条录音";

    public void RefreshAll()
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(CreatedAtText));
        OnPropertyChanged(nameof(DurationText));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(FilePath));
    }
}
