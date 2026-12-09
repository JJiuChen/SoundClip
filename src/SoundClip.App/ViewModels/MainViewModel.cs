using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using SoundClip.App.Dialogs;
using SoundClip.App.Infrastructure;
using SoundClip.Core.Audio;
using SoundClip.Core.Infrastructure;
using SoundClip.Core.Storage;

namespace SoundClip.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly AudioDeviceService _audio = new();
    private readonly SettingsStore _settingsStore = new();
    private readonly RecordingLibrary _library;
    private readonly LoopbackRecorder _recorder = new();
    private readonly PlaybackEngine _engine = new();

    private readonly DispatcherTimer _uiTimer;
    private readonly DispatcherTimer _deviceTimer;
    private readonly DispatcherTimer _saveTimer;

    private AppSettings _settings;
    private Window? _owner;
    private RecordingItemViewModel? _activeItem;
    private bool _suppressSelectionChanges;
    private bool _stoppingRecording;
    private bool _shuttingDown;
    private int _tickCounter;

    private bool _isRecording;
    private string _recordElapsedText = "00:00.0";
    private string _recordingDetailText = "点击开始录音，SoundClip 会录制电脑正在播放的声音";
    private double _recordLevel;

    private string _statusMessage = string.Empty;
    private string _virtualCableState = "missing";
    private string _virtualCableStatusText = "未检测到 VB-CABLE";
    private string _virtualCableHeadline = "未检测到 VB-CABLE 虚拟声卡";
    private string _virtualCableHint = "安装官方 VB-CABLE 后，SoundClip 就能把录音发送到 Discord、微信、OBS 等软件的麦克风输入。";
    private string _virtualCableDetail = string.Empty;
    private bool _showVirtualCableBanner = true;
    private string _systemDefaultWarning = string.Empty;

    private OutputMode _outputMode = OutputMode.Both;
    private AudioDeviceInfo? _selectedLocalDevice;
    private AudioDeviceInfo? _selectedVirtualDevice;
    private double _localVolumePercent = 80;
    private double _virtualVolumePercent = 100;
    private bool _isMuted;
    private bool _isLoop;

    private bool _isPlaying;
    private bool _isPaused;
    private bool _isBusy;
    private string _currentPlayingFileName = "未选择录音";
    private string _playbackStateText = "就绪";
    private string _playbackPositionText = "00:00";
    private string _playbackDurationText = "00:00";
    private double _playbackProgress;
    private double _localLevel;
    private double _virtualLevel;
    private RecordingItemViewModel? _selectedRecording;

    public MainViewModel()
    {
        _settings = _settingsStore.Load();
        var recordingsDirectory = string.IsNullOrWhiteSpace(_settings.RecordingsDirectory)
            ? AppPaths.DefaultRecordingsDirectory
            : _settings.RecordingsDirectory!;
        AppPaths.EnsureCreated(recordingsDirectory);
        _library = new RecordingLibrary(recordingsDirectory);

        ToggleRecordingCommand = new RelayCommand(async () => await ToggleRecordingAsync());
        RefreshLibraryCommand = new RelayCommand(() => RefreshLibrary());
        PlayEntryCommand = new RelayCommand(async parameter => await PlayEntryAsync(parameter));
        RenameEntryCommand = new RelayCommand(async parameter => await RenameEntryAsync(parameter));
        DeleteEntryCommand = new RelayCommand(async parameter => await DeleteEntryAsync(parameter));
        PauseResumeCommand = new RelayCommand(() => PauseResume());
        StopPlaybackCommand = new RelayCommand(async () => await StopPlaybackAsync());
        RefreshDevicesCommand = new RelayCommand(() => RefreshDevices(true));
        OpenRecordingsFolderCommand = new RelayCommand(OpenRecordingsFolder);
        ShowVirtualCableGuideCommand = new RelayCommand(ShowVirtualCableGuide);

        _audio.Refresh();
        _library.Reload();
        BuildDeviceLists();
        ApplyInitialSelections();
        ReloadRecordings();
        UpdateVirtualCableState(_audio.VirtualCable);

        _outputMode = _settings.OutputMode;
        _localVolumePercent = Math.Round(_settings.LocalVolume * 100);
        _virtualVolumePercent = Math.Round(_settings.VirtualVolume * 100);
        _isMuted = _settings.Muted;
        _isLoop = _settings.Loop;
        _engine.SetLoop(_isLoop);
        _engine.SetVolumes((float)(_localVolumePercent / 100), (float)(_virtualVolumePercent / 100), _isMuted);

        _recorder.Completed += OnRecordingCompleted;
        _engine.StateChanged += OnEngineStateChanged;

        _uiTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(100) };
        _uiTimer.Tick += (_, _) => OnUiTick();
        _uiTimer.Start();

        _deviceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _deviceTimer.Tick += (_, _) => PollDevices();
        _deviceTimer.Start();

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveSettingsNow();
        };

        StatusMessage = _audio.VirtualCable.IsReady
            ? "就绪。选择一条录音即可播放，默认同时输出到本地与虚拟麦克风。"
            : "就绪，但未检测到 VB-CABLE 虚拟声卡。请先安装虚拟声卡。";

        AppLog.Info("SoundClip 主界面已初始化。");
    }

    public RelayCommand ToggleRecordingCommand { get; }
    public RelayCommand RefreshLibraryCommand { get; }
    public RelayCommand PlayEntryCommand { get; }
    public RelayCommand RenameEntryCommand { get; }
    public RelayCommand DeleteEntryCommand { get; }
    public RelayCommand PauseResumeCommand { get; }
    public RelayCommand StopPlaybackCommand { get; }
    public RelayCommand RefreshDevicesCommand { get; }
    public RelayCommand OpenRecordingsFolderCommand { get; }
    public RelayCommand ShowVirtualCableGuideCommand { get; }

    public ObservableCollection<RecordingItemViewModel> Recordings { get; } = new();
    public ObservableCollection<AudioDeviceInfo> LocalDevices { get; } = new();
    public ObservableCollection<AudioDeviceInfo> VirtualDevices { get; } = new();

    public string RecordingsDirectory => _library.DirectoryPath;

    public RecordingItemViewModel? SelectedRecording
    {
        get => _selectedRecording;
        set => SetProperty(ref _selectedRecording, value);
    }

    public bool IsRecording
    {
        get => _isRecording;
        private set
        {
            if (!SetProperty(ref _isRecording, value)) return;
            OnPropertyChanged(nameof(RecordButtonText));
            OnPropertyChanged(nameof(RecordButtonTag));
            OnPropertyChanged(nameof(RecordingStateText));
            OnPropertyChanged(nameof(RecordingDetailText));
        }
    }

    public string RecordButtonText => _isRecording ? "停止录音" : "开始录音";
    public string RecordButtonTag => _isRecording ? "Recording" : "Idle";
    public string RecordingStateText => _isRecording ? "正在录制" : "就绪";

    public string RecordElapsedText
    {
        get => _recordElapsedText;
        private set => SetProperty(ref _recordElapsedText, value);
    }

    public string RecordingDetailText
    {
        get => _recordingDetailText;
        private set => SetProperty(ref _recordingDetailText, value);
    }

    public double RecordLevel
    {
        get => _recordLevel;
        private set => SetProperty(ref _recordLevel, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public string VirtualCableState
    {
        get => _virtualCableState;
        private set => SetProperty(ref _virtualCableState, value);
    }

    public string VirtualCableStatusText
    {
        get => _virtualCableStatusText;
        private set => SetProperty(ref _virtualCableStatusText, value);
    }

    public string VirtualCableHeadline
    {
        get => _virtualCableHeadline;
        private set => SetProperty(ref _virtualCableHeadline, value);
    }

    public string VirtualCableHint
    {
        get => _virtualCableHint;
        private set => SetProperty(ref _virtualCableHint, value);
    }

    public string VirtualCableDetail
    {
        get => _virtualCableDetail;
        private set => SetProperty(ref _virtualCableDetail, value);
    }

    public bool ShowVirtualCableBanner
    {
        get => _showVirtualCableBanner;
        private set => SetProperty(ref _showVirtualCableBanner, value);
    }

    public string SystemDefaultWarning
    {
        get => _systemDefaultWarning;
        private set => SetProperty(ref _systemDefaultWarning, value);
    }

    public OutputMode OutputMode
    {
        get => _outputMode;
        set
        {
            if (!SetProperty(ref _outputMode, value)) return;
            _settings.OutputMode = value;
            ScheduleSave();
            if (_engine.IsActive) StopForRoutingChange();
        }
    }

    public AudioDeviceInfo? SelectedLocalDevice
    {
        get => _selectedLocalDevice;
        set
        {
            if (!SetProperty(ref _selectedLocalDevice, value)) return;
            if (_suppressSelectionChanges) return;
            _settings.LocalDeviceId = value?.Id;
            ScheduleSave();
            if (_engine.IsActive) StopForRoutingChange();
        }
    }

    public AudioDeviceInfo? SelectedVirtualDevice
    {
        get => _selectedVirtualDevice;
        set
        {
            if (!SetProperty(ref _selectedVirtualDevice, value)) return;
            if (_suppressSelectionChanges) return;
            _settings.VirtualDeviceId = value?.Id;
            ScheduleSave();
            UpdateVirtualCableState(_audio.VirtualCable);
            if (_engine.IsActive) StopForRoutingChange();
        }
    }

    public double LocalVolumePercent
    {
        get => _localVolumePercent;
        set
        {
            if (!SetProperty(ref _localVolumePercent, Math.Clamp(value, 0, 100))) return;
            ApplyVolumes();
            ScheduleSave();
        }
    }

    public double VirtualVolumePercent
    {
        get => _virtualVolumePercent;
        set
        {
            if (!SetProperty(ref _virtualVolumePercent, Math.Clamp(value, 0, 100))) return;
            ApplyVolumes();
            ScheduleSave();
        }
    }

    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (!SetProperty(ref _isMuted, value)) return;
            ApplyVolumes();
            ScheduleSave();
        }
    }

    public bool IsLoop
    {
        get => _isLoop;
        set
        {
            if (!SetProperty(ref _isLoop, value)) return;
            _engine.SetLoop(value);
            _settings.Loop = value;
            ScheduleSave();
        }
    }

    public bool IsPlaying
    {
        get => _isPlaying;
        private set
        {
            if (!SetProperty(ref _isPlaying, value)) return;
            OnPropertyChanged(nameof(CanControlPlayback));
            OnPropertyChanged(nameof(PauseResumeText));
            OnPropertyChanged(nameof(PauseResumeGlyph));
        }
    }

    public bool IsPaused
    {
        get => _isPaused;
        private set
        {
            if (!SetProperty(ref _isPaused, value)) return;
            OnPropertyChanged(nameof(CanControlPlayback));
            OnPropertyChanged(nameof(PauseResumeText));
            OnPropertyChanged(nameof(PauseResumeGlyph));
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public bool CanControlPlayback => _isPlaying || _isPaused;
    public string PauseResumeText => _isPaused ? "继续" : "暂停";
    public string PauseResumeGlyph => _isPaused ? "\uE768" : "\uE769";

    public string CurrentPlayingFileName
    {
        get => _currentPlayingFileName;
        private set => SetProperty(ref _currentPlayingFileName, value);
    }

    public string PlaybackStateText
    {
        get => _playbackStateText;
        private set => SetProperty(ref _playbackStateText, value);
    }

    public string PlaybackPositionText
    {
        get => _playbackPositionText;
        private set => SetProperty(ref _playbackPositionText, value);
    }

    public string PlaybackDurationText
    {
        get => _playbackDurationText;
        private set => SetProperty(ref _playbackDurationText, value);
    }

    public double PlaybackProgress
    {
        get => _playbackProgress;
        private set => SetProperty(ref _playbackProgress, value);
    }

    public double LocalLevel
    {
        get => _localLevel;
        private set => SetProperty(ref _localLevel, value);
    }

    public double VirtualLevel
    {
        get => _virtualLevel;
        private set => SetProperty(ref _virtualLevel, value);
    }

    public bool HasRecordings => Recordings.Count > 0;
    public string LibrarySummary => Recordings.Count == 0 ? "暂无录音" : $"共 {Recordings.Count} 条录音";

    public void AttachWindow(Window window) => _owner = window;

    public void OnLoaded()
    {
        if (!_audio.VirtualCable.IsReady && !_settings.HasSeenVirtualCableGuide)
        {
            _settings.HasSeenVirtualCableGuide = true;
            SaveSettingsNow();
            ShowVirtualCableGuide();
        }
    }

    private void BuildDeviceLists()
    {
        var render = _audio.RenderDevices;

        _suppressSelectionChanges = true;
        LocalDevices.Clear();
        foreach (var device in render.Where(d => !d.IsVirtualCable)
                                     .OrderByDescending(d => d.IsDefault)
                                     .ThenBy(d => d.Name, StringComparer.CurrentCulture))
            LocalDevices.Add(device);

        VirtualDevices.Clear();
        foreach (var device in render.OrderByDescending(d => d.IsVirtualCable)
                                     .ThenByDescending(d => d.IsDefault)
                                     .ThenBy(d => d.Name, StringComparer.CurrentCulture))
            VirtualDevices.Add(device);
        _suppressSelectionChanges = false;
    }

    private void ApplyInitialSelections()
    {
        var local = LocalDevices.FirstOrDefault(d => d.Id == _settings.LocalDeviceId)
                    ?? LocalDevices.FirstOrDefault(d => d.IsDefault)
                    ?? LocalDevices.FirstOrDefault();

        AudioDeviceInfo? virtualDevice = null;
        if (!string.IsNullOrWhiteSpace(_settings.VirtualDeviceId))
            virtualDevice = VirtualDevices.FirstOrDefault(d => d.Id == _settings.VirtualDeviceId);
        virtualDevice ??= _audio.VirtualCable.RenderDevice is { } cable
            ? VirtualDevices.FirstOrDefault(d => d.Id == cable.Id)
            : null;
        virtualDevice ??= VirtualDevices.FirstOrDefault(d => d.IsVirtualCable);

        _suppressSelectionChanges = true;
        SelectedLocalDevice = local;
        SelectedVirtualDevice = virtualDevice;
        _suppressSelectionChanges = false;

        _settings.LocalDeviceId = local?.Id;
        _settings.VirtualDeviceId = virtualDevice?.Id;
    }

    private void RefreshDevices(bool userInitiated)
    {
        var status = _audio.Refresh();
        BuildDeviceLists();

        _suppressSelectionChanges = true;
        var local = LocalDevices.FirstOrDefault(d => d.Id == SelectedLocalDevice?.Id)
                    ?? LocalDevices.FirstOrDefault(d => d.IsDefault)
                    ?? LocalDevices.FirstOrDefault();
        var virtualDevice = VirtualDevices.FirstOrDefault(d => d.Id == SelectedVirtualDevice?.Id)
                            ?? VirtualDevices.FirstOrDefault(d => d.Id == _audio.VirtualCable.RenderDevice?.Id)
                            ?? VirtualDevices.FirstOrDefault(d => d.IsVirtualCable);
        SelectedLocalDevice = local;
        SelectedVirtualDevice = virtualDevice;
        _suppressSelectionChanges = false;

        _settings.LocalDeviceId = local?.Id;
        _settings.VirtualDeviceId = virtualDevice?.Id;

        UpdateVirtualCableState(status);
        if (userInitiated)
            StatusMessage = status.Summary;
    }

    private void UpdateVirtualCableState(VirtualCableStatus status)
    {
        var defaultDevice = _audio.DefaultRenderDevice;
        if (defaultDevice is not null && defaultDevice.IsVirtualCable)
        {
            SystemDefaultWarning = "Windows 默认播放设备当前是虚拟声卡：其他软件的声音可能不会从耳机/扬声器发出。" +
                                   "请在 Windows「设置 → 系统 → 声音」中把默认输出改回耳机或扬声器；" +
                                   "SoundClip 录音使用上方选择的本地监听设备，不受此影响。";
        }
        else
        {
            SystemDefaultWarning = string.Empty;
        }

        VirtualCableState = status.IsReady ? "ready" : status.RenderDevice is not null || status.CaptureDevice is not null || status.InstalledButDisabled ? "partial" : "missing";
        VirtualCableStatusText = status.IsReady ? "虚拟麦克风已就绪" : VirtualCableState == "partial" ? "虚拟麦克风未完整安装" : "未检测到 VB-CABLE";
        ShowVirtualCableBanner = !status.IsReady;

        if (status.IsReady)
        {
            VirtualCableHeadline = "虚拟麦克风已就绪";
            VirtualCableHint = "在 Discord / QQ / 微信 / OBS / 会议软件中选择麦克风 “" + status.CaptureDevice!.Name + "”，即可收到 SoundClip 的声音。";
            var outputName = SelectedVirtualDevice?.Name ?? status.RenderDevice!.Name;
            VirtualCableDetail = $"SoundClip 输出到：{outputName}；其他软件麦克风请选择：{status.CaptureDevice.Name}";
        }
        else if (VirtualCableState == "partial")
        {
            VirtualCableHeadline = "虚拟麦克风未完整安装";
            VirtualCableHint = status.Summary + "。请重新安装 VB-CABLE 或重启电脑后再试。";
            VirtualCableDetail = status.Summary;
        }
        else
        {
            VirtualCableHeadline = "未检测到 VB-CABLE 虚拟声卡";
            VirtualCableHint = "安装官方 VB-CABLE 后，SoundClip 就能把录音发送到 Discord、微信、OBS 等软件的麦克风输入。";
            VirtualCableDetail = "未检测到 CABLE Input / CABLE Output。安装后点击“重新检测”。";
        }
    }

    private void PollDevices()
    {
        if (_shuttingDown) return;
        try
        {
            var renderCount = _audio.RenderDevices.Count;
            var captureCount = _audio.CaptureDevices.Count;
            var defaultId = _audio.DefaultRenderDevice?.Id;
            var wasReady = _audio.VirtualCable.IsReady;

            var status = _audio.Refresh();
            var changed = renderCount != _audio.RenderDevices.Count ||
                          captureCount != _audio.CaptureDevices.Count ||
                          !string.Equals(defaultId, _audio.DefaultRenderDevice?.Id, StringComparison.OrdinalIgnoreCase) ||
                          wasReady != status.IsReady;

            if (changed)
            {
                RefreshDevices(false);
                StatusMessage = "检测到音频设备变化，已刷新设备列表。";
            }
            else
            {
                UpdateVirtualCableState(status);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"轮询音频设备失败：{ex.Message}");
        }
    }

    private async Task ToggleRecordingAsync()
    {
        if (IsRecording)
        {
            await StopRecordingAsync();
            return;
        }

        if (_shuttingDown) return;

        var path = _library.GetUniqueRecordingPath();
        // Recording from the device the user actually listens to avoids capturing the virtual
        // cable when VB-CABLE happens to be the Windows default playback device.
        var recordDeviceId = SelectedLocalDevice?.Id;
        try
        {
            await Task.Run(() => _recorder.Start(path, recordDeviceId));
            IsRecording = true;
            RecordingDetailText = $"正在录制 → {Path.GetFileName(path)}";
            RecordElapsedText = "00:00.0";
            RecordLevel = 0;
            StatusMessage = $"正在录制电脑声音 → {Path.GetFileName(path)}";
            AppLog.Info("用户点击开始录音。");
        }
        catch (Exception ex)
        {
            AppLog.Error("开始录音失败", ex);
            ShowError("无法开始录音", ex.Message);
            StatusMessage = "录音启动失败：" + ex.Message;
        }
    }

    private async Task StopRecordingAsync()
    {
        if (!IsRecording || _stoppingRecording) return;
        _stoppingRecording = true;
        StatusMessage = "正在保存录音…";
        try
        {
            await _recorder.StopAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("停止录音失败", ex);
            ShowError("停止录音失败", ex.Message);
        }
        finally
        {
            _stoppingRecording = false;
            IsRecording = false;
            RecordLevel = 0;
            RecordElapsedText = "00:00.0";
            RecordingDetailText = "点击开始录音，SoundClip 会录制电脑正在播放的声音";
        }
    }

    private void OnRecordingCompleted(object? sender, RecordingResult result)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;

        dispatcher.BeginInvoke(new Action(() =>
        {
            IsRecording = false;
            RecordLevel = 0;
            RecordElapsedText = "00:00.0";
            RecordingDetailText = "点击开始录音，SoundClip 会录制电脑正在播放的声音";

            if (result.SizeBytes <= 0 || result.Duration <= TimeSpan.Zero)
            {
                StatusMessage = "录音未保存：没有采集到任何音频数据。";
                return;
            }

            var entry = _library.Add(result);
            ReloadRecordings(entry);
            StatusMessage = $"录音已保存：{entry.DisplayName}（{entry.DurationText}，{entry.SizeText}）";

            if (result.HadError)
                ShowError("录音已保存但存在问题", result.Warning ?? "音频写入不完整。");
        }));
    }

    private async Task PlayEntryAsync(object? parameter)
    {
        if (parameter is not RecordingItemViewModel item) return;
        if (_shuttingDown) return;
        var entry = item.Entry;

        if (_engine.State == PlaybackState.Playing && IsSameFile(entry.FilePath))
        {
            _engine.Pause();
            return;
        }
        if (_engine.State == PlaybackState.Paused && IsSameFile(entry.FilePath))
        {
            _engine.Resume();
            return;
        }
        if (!File.Exists(entry.FilePath))
        {
            ShowError("无法播放", $"录音文件不存在：{entry.FileName}。它可能已被移动或删除，请刷新录音库。");
            return;
        }

        var mode = OutputMode;
        var cable = _audio.VirtualCable;
        if (mode == OutputMode.VirtualMicOnly && !cable.IsRenderAvailable)
        {
            StatusMessage = "未检测到 VB-CABLE，无法发送到虚拟麦克风。";
            ShowVirtualCableGuide();
            return;
        }
        if (mode == OutputMode.Both && !cable.IsRenderAvailable)
        {
            mode = OutputMode.LocalOnly;
            StatusMessage = "未检测到 VB-CABLE，本次仅从本地设备播放。";
        }

        var options = new PlaybackOptions
        {
            FilePath = entry.FilePath,
            Mode = mode,
            LocalDeviceId = SelectedLocalDevice?.Id,
            VirtualDeviceId = SelectedVirtualDevice?.Id ?? cable.RenderDevice?.Id,
            LocalVolume = (float)(LocalVolumePercent / 100),
            VirtualVolume = (float)(VirtualVolumePercent / 100),
            Muted = IsMuted,
            Loop = IsLoop,
            LatencyMilliseconds = _settings.PlaybackLatencyMs,
        };

        try
        {
            IsBusy = true;
            await _engine.PlayAsync(options);
            CurrentPlayingFileName = entry.DisplayName;
            SetActiveItem(item);
            StatusMessage = $"正在播放：{entry.DisplayName}（{mode.ToDisplayName()}）";
        }
        catch (Exception ex)
        {
            AppLog.Error("播放失败", ex);
            ShowError("播放失败", ex.Message);
            StatusMessage = "播放失败：" + ex.Message;
            ResetPlaybackUi();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool IsSameFile(string path) =>
        string.Equals(_engine.CurrentFilePath, path, StringComparison.OrdinalIgnoreCase);

    private void PauseResume()
    {
        if (_engine.State == PlaybackState.Playing)
        {
            _engine.Pause();
        }
        else if (_engine.State == PlaybackState.Paused)
        {
            _engine.Resume();
        }
    }

    private async Task StopPlaybackAsync()
    {
        try
        {
            await _engine.StopAsync();
            StatusMessage = "已停止播放。";
        }
        catch (Exception ex)
        {
            AppLog.Error("停止播放失败", ex);
        }
        finally
        {
            ResetPlaybackUi();
        }
    }

    private void OnEngineStateChanged(object? sender, PlaybackStateChangedEventArgs e)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;

        dispatcher.BeginInvoke(new Action(() =>
        {
            switch (e.State)
            {
                case PlaybackState.Playing:
                    IsPlaying = true;
                    IsPaused = false;
                    PlaybackStateText = "播放中";
                    if (!string.IsNullOrEmpty(e.FilePath))
                        CurrentPlayingFileName = Path.GetFileNameWithoutExtension(e.FilePath);
                    if (e.DeviceSummary is not null)
                        StatusMessage = $"正在播放 · {e.DeviceSummary}";
                    UpdateActiveItemFromEngine();
                    break;

                case PlaybackState.Paused:
                    IsPlaying = false;
                    IsPaused = true;
                    PlaybackStateText = "已暂停";
                    StatusMessage = "播放已暂停（虚拟麦克风同步停止发送）。";
                    break;

                case PlaybackState.Idle:
                    IsPlaying = false;
                    IsPaused = false;
                    if (e.Error is not null)
                    {
                        PlaybackStateText = "播放出错";
                        StatusMessage = "播放出错：" + e.Error.Message;
                        ShowError("播放出错", e.Error.Message);
                    }
                    else
                    {
                        PlaybackStateText = e.Completed ? "播放完成" : "已停止";
                        if (e.Completed)
                            StatusMessage = $"播放完成：{Path.GetFileName(e.FilePath ?? CurrentPlayingFileName)}";
                    }
                    PlaybackProgress = e.Completed ? 100 : 0;
                    if (e.Completed) PlaybackPositionText = PlaybackDurationText;
                    ClearActiveItem();
                    break;
            }
        }));
    }

    private void UpdateActiveItemFromEngine()
    {
        var path = _engine.CurrentFilePath;
        if (string.IsNullOrEmpty(path)) return;
        var item = Recordings.FirstOrDefault(r => string.Equals(r.FilePath, path, StringComparison.OrdinalIgnoreCase));
        if (item is not null) SetActiveItem(item);
    }

    private void SetActiveItem(RecordingItemViewModel item)
    {
        if (_activeItem is not null && !ReferenceEquals(_activeItem, item))
        {
            _activeItem.IsCurrent = false;
            _activeItem.IsCurrentPlaying = false;
            _activeItem.Progress = 0;
        }
        _activeItem = item;
        item.IsCurrent = true;
        item.IsCurrentPlaying = _engine.State == PlaybackState.Playing;
    }

    private void ClearActiveItem()
    {
        if (_activeItem is null) return;
        _activeItem.IsCurrent = false;
        _activeItem.IsCurrentPlaying = false;
        _activeItem.Progress = 0;
        _activeItem = null;
    }

    private void OnUiTick()
    {
        _tickCounter++;

        if (IsRecording)
        {
            RecordElapsedText = FormatElapsed(_recorder.Elapsed);
            RecordLevel = Smooth(_recorder.PeakLevel, RecordLevel, 0.82);
            var recordingFile = _recorder.CurrentFilePath;
            RecordingDetailText = $"正在录制 → {(recordingFile is null ? "…" : Path.GetFileName(recordingFile))}";

            if (_tickCounter % 30 == 0) CheckDiskSpaceWhileRecording();
        }

        if (_engine.IsActive)
        {
            var duration = _engine.Duration;
            var position = _engine.Position;
            PlaybackDurationText = FormatClock(duration);
            PlaybackPositionText = FormatClock(position);
            PlaybackProgress = duration.TotalSeconds > 0.05
                ? Math.Clamp(position.TotalSeconds / duration.TotalSeconds * 100, 0, 100)
                : 0;

            LocalLevel = Smooth(_engine.LocalLevel, LocalLevel, 0.78);
            VirtualLevel = Smooth(_engine.VirtualLevel, VirtualLevel, 0.78);

            if (_activeItem is not null)
            {
                _activeItem.Progress = PlaybackProgress;
                _activeItem.IsCurrent = true;
                _activeItem.IsCurrentPlaying = _engine.State == PlaybackState.Playing;
            }
        }
        else
        {
            LocalLevel = Smooth(0, LocalLevel, 0.8);
            VirtualLevel = Smooth(0, VirtualLevel, 0.8);
        }
    }

    private static double Smooth(double target, double current, double decay)
    {
        var decayed = current * decay;
        var value = Math.Max(target, decayed);
        return value < 0.005 ? 0 : Math.Min(1, value);
    }

    private void CheckDiskSpaceWhileRecording()
    {
        try
        {
            var root = Path.GetPathRoot(_library.DirectoryPath);
            if (string.IsNullOrEmpty(root)) return;
            var drive = new DriveInfo(root);
            if (drive.AvailableFreeSpace < 80L * 1024 * 1024)
            {
                _ = StopRecordingAsync();
                StatusMessage = "磁盘空间不足，已自动停止录音。";
                ShowError("磁盘空间不足", "剩余空间低于 80 MB，SoundClip 已停止录音以保护已录制的文件。");
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"检查磁盘空间失败：{ex.Message}");
        }
    }

    private void RefreshLibrary()
    {
        try
        {
            _library.Reload();
            ReloadRecordings();
            StatusMessage = $"录音库已刷新：{LibrarySummary}。";
        }
        catch (Exception ex)
        {
            AppLog.Error("刷新录音库失败", ex);
            ShowError("刷新录音库失败", ex.Message);
        }
    }

    private void ReloadRecordings(RecordingEntry? focus = null)
    {
        var focusId = focus?.Id ?? SelectedRecording?.Entry.Id;
        var currentPath = _engine.CurrentFilePath;

        _activeItem = null;
        Recordings.Clear();
        foreach (var entry in _library.Entries)
            Recordings.Add(new RecordingItemViewModel(entry));

        SelectedRecording = Recordings.FirstOrDefault(r => r.Entry.Id == focusId) ?? Recordings.FirstOrDefault();

        if (!string.IsNullOrEmpty(currentPath))
        {
            var active = Recordings.FirstOrDefault(r => string.Equals(r.FilePath, currentPath, StringComparison.OrdinalIgnoreCase));
            if (active is not null) SetActiveItem(active);
        }

        OnPropertyChanged(nameof(HasRecordings));
        OnPropertyChanged(nameof(LibrarySummary));
    }

    private async Task RenameEntryAsync(object? parameter)
    {
        if (parameter is not RecordingItemViewModel item) return;

        var newName = PromptWindow.Show(_owner, "重命名录音", "输入新的录音名称，磁盘上的 WAV 文件会同步改名。", item.DisplayName);
        if (string.IsNullOrWhiteSpace(newName)) return;
        if (string.Equals(newName.Trim(), item.DisplayName, StringComparison.Ordinal)) return;

        try
        {
            if (IsSameFile(item.FilePath)) await _engine.StopAsync();
            var updated = _library.Rename(item.Entry, newName);
            ReloadRecordings(updated);
            StatusMessage = $"已重命名为：{updated.DisplayName}";
        }
        catch (Exception ex)
        {
            AppLog.Error("重命名录音失败", ex);
            ShowError("重命名失败", ex.Message);
        }
    }

    private async Task DeleteEntryAsync(object? parameter)
    {
        if (parameter is not RecordingItemViewModel item) return;

        var confirmed = ConfirmWindow.Show(
            _owner,
            "删除录音",
            $"确定要删除录音“{item.DisplayName}”吗？\n文件将从磁盘删除，且无法恢复。",
            "删除");
        if (!confirmed) return;

        try
        {
            if (IsSameFile(item.FilePath)) await _engine.StopAsync();
            _library.Delete(item.Entry);
            ReloadRecordings();
            StatusMessage = $"已删除录音：{item.DisplayName}";
        }
        catch (Exception ex)
        {
            AppLog.Error("删除录音失败", ex);
            ShowError("删除失败", ex.Message);
        }
    }

    private void ApplyVolumes()
    {
        _engine.SetVolumes((float)(LocalVolumePercent / 100), (float)(VirtualVolumePercent / 100), IsMuted);
        _settings.LocalVolume = LocalVolumePercent / 100;
        _settings.VirtualVolume = VirtualVolumePercent / 100;
        _settings.Muted = IsMuted;
    }

    private void StopForRoutingChange()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await _engine.StopAsync();
            }
            catch (Exception ex)
            {
                AppLog.Warn($"切换输出设置时停止播放失败：{ex.Message}");
            }

            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                ResetPlaybackUi();
                StatusMessage = "输出设置已更新，当前播放已停止。";
            }));
        });
    }

    private void ResetPlaybackUi()
    {
        IsPlaying = false;
        IsPaused = false;
        PlaybackProgress = 0;
        PlaybackPositionText = "00:00";
        LocalLevel = 0;
        VirtualLevel = 0;
        ClearActiveItem();
    }

    private void OpenRecordingsFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{_library.DirectoryPath}\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            ShowError("无法打开文件夹", ex.Message);
        }
    }

    private void ShowVirtualCableGuide()
    {
        try
        {
            _settings.HasSeenVirtualCableGuide = true;
            SaveSettingsNow();
            VirtualCableGuideWindow.Show(_owner, this);
            RefreshDevices(false);
        }
        catch (Exception ex)
        {
            AppLog.Error("显示 VB-CABLE 安装引导失败", ex);
            ShowError("无法打开安装说明", ex.Message);
        }
    }

    private void ShowError(string title, string message)
    {
        try
        {
            MessageWindow.Show(_owner, title, message, MessageWindowKind.Error);
        }
        catch
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveSettingsNow()
    {
        _settings.OutputMode = OutputMode;
        _settings.LocalDeviceId = SelectedLocalDevice?.Id;
        _settings.VirtualDeviceId = SelectedVirtualDevice?.Id;
        _settings.LocalVolume = LocalVolumePercent / 100;
        _settings.VirtualVolume = VirtualVolumePercent / 100;
        _settings.Muted = IsMuted;
        _settings.Loop = IsLoop;
        _settings.RecordingsDirectory = _library.DirectoryPath;
        _settingsStore.Save(_settings);
    }

    public async Task ShutdownAsync()
    {
        if (_shuttingDown) return;
        _shuttingDown = true;

        _uiTimer.Stop();
        _deviceTimer.Stop();
        _saveTimer.Stop();

        try
        {
            if (IsRecording)
            {
                var stopTask = _recorder.StopAsync();
                await Task.WhenAny(stopTask, Task.Delay(6000)).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"退出时停止录音失败：{ex.Message}");
        }

        try
        {
            await _engine.StopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"退出时停止播放失败：{ex.Message}");
        }

        SaveSettingsNow();

        try { _recorder.Dispose(); } catch { }
        try { _engine.Dispose(); } catch { }
        try { _audio.Dispose(); } catch { }

        AppLog.Info("SoundClip 已退出。");
    }

    private static string FormatClock(TimeSpan time)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{time.Minutes:00}:{time.Seconds:00}";
    }

    private static string FormatElapsed(TimeSpan time)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds / 100}";
    }
}
