using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using SoundClip.App.ViewModels;

namespace SoundClip.App.Dialogs;

public partial class VirtualCableGuideWindow : Window
{
    private readonly MainViewModel _viewModel;

    public VirtualCableGuideWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    public static void Show(Window? owner, MainViewModel viewModel)
    {
        var window = new VirtualCableGuideWindow(viewModel);
        if (owner is not null && owner.IsLoaded)
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        window.ShowDialog();
    }

    private void OnDownloadClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://vb-audio.com/Cable/",
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            MessageWindow.Show(this, "无法打开浏览器", ex.Message, MessageWindowKind.Error);
        }
    }

    private void OnRedetectClick(object sender, RoutedEventArgs e)
    {
        _viewModel.RefreshDevicesCommand.Execute(null);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }
}
