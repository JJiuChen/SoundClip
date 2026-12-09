using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SoundClip.App.Dialogs;

public enum MessageWindowKind
{
    Info,
    Error,
}

public partial class MessageWindow : Window
{
    public MessageWindow(string title, string message, MessageWindowKind kind)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;

        if (kind == MessageWindowKind.Info)
        {
            IconBackground.Background = new SolidColorBrush(Color.FromRgb(0x14, 0x31, 0x28));
            IconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(0x38, 0xD6, 0xA8));
            IconGlyph.Text = "\uE946";
        }
    }

    public static void Show(Window? owner, string title, string message, MessageWindowKind kind = MessageWindowKind.Info)
    {
        var window = new MessageWindow(title, message, kind);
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
