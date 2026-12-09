using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using SoundClip.App.ViewModels;
using SoundClip.Core.Infrastructure;

namespace SoundClip.App;

public partial class App : Application
{
    private MainViewModel? _viewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) AppLog.Error("未处理的后台异常", ex);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("未观察的任务异常", args.Exception);
            args.SetObserved();
        };

        try
        {
            _viewModel = new MainViewModel();
            var window = new MainWindow(_viewModel);
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            AppLog.Error("启动 SoundClip 失败", ex);
            MessageBox.Show(
                "SoundClip 启动失败：\n" + ex.Message + "\n\n详细信息已写入日志：\n" + AppPaths.DefaultLogFilePath,
                "SoundClip",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("界面线程未处理异常", e.Exception);
        MessageBox.Show(
            "发生了一个未预期的错误：\n" + e.Exception.Message + "\n\nSoundClip 会继续运行，详细信息已写入日志。",
            "SoundClip",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _viewModel?.ShutdownAsync().Wait(TimeSpan.FromSeconds(8));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"退出清理时出现问题：{ex.Message}");
        }
        base.OnExit(e);
    }
}
