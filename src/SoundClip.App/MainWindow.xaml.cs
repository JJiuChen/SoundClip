using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SoundClip.App.Infrastructure;
using SoundClip.App.ViewModels;

namespace SoundClip.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _shutdownComplete;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        // Never open larger than the usable desktop (150% / 200% DPI displays make the
        // nominal window bigger than the screen if left unchecked).
        var workArea = SystemParameters.WorkArea;
        if (Width > workArea.Width - 24) Width = Math.Max(900, workArea.Width - 24);
        if (Height > workArea.Height - 24) Height = Math.Max(600, workArea.Height - 24);
        MinWidth = Math.Min(MinWidth, Width);
        MinHeight = Math.Min(MinHeight, Height);
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        AppWindowHelper.ApplyDarkChrome(this);
        _viewModel.AttachWindow(this);
        _viewModel.OnLoaded();
    }

    private async void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_shutdownComplete) return;

        e.Cancel = true;
        try
        {
            await _viewModel.ShutdownAsync();
        }
        catch
        {
            // Never block the user inside the closing sequence.
        }

        _shutdownComplete = true;

        // Close() cannot run while the Closing event is still on the stack; queue it so WPF
        // has finished cancelling this attempt first.
        _ = Dispatcher.BeginInvoke(new Action(() => Close()), DispatcherPriority.Normal);
    }

    private void OnLibraryDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // A double click on a row plays it; double clicking the row buttons should not.
        if (FindAncestor<Button>(e.OriginalSource as DependencyObject) is not null) return;
        if (LibraryList.SelectedItem is RecordingItemViewModel item)
            _viewModel.PlayEntryCommand.Execute(item);
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match) return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }
}
