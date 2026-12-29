using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ets2ControlKeeper.App.Views;

public partial class MessageDialog : Window
{
    private MessageDialog(
        Window? owner,
        string title,
        string message,
        string? details,
        string okText,
        string? cancelText,
        bool danger,
        string iconGlyph)
    {
        InitializeComponent();
        if (owner is not null)
        {
            Owner = owner;
        }

        TitleText.Text = title;
        MessageText.Text = message;
        if (!string.IsNullOrWhiteSpace(details))
        {
            DetailsBox.Text = details;
            DetailsBox.Visibility = Visibility.Visible;
        }

        OkButton.Content = okText;
        OkButton.IsDefault = !danger;
        OkButton.Style = (Style)FindResource(danger ? "DangerButtonStyle" : "PrimaryButtonStyle");
        if (cancelText is null)
        {
            CancelButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            CancelButton.Content = cancelText;
            CancelButton.IsCancel = true;
        }

        IconText.Text = iconGlyph;
        IconBox.Background = (Brush)FindResource(danger ? "DangerSoftBrush" : "AccentSoftBrush");
        IconText.Foreground = (Brush)FindResource(danger ? "DangerBrush" : "AccentBrush");
    }

    public static void Info(Window owner, string title, string message, string? details = null) =>
        new MessageDialog(owner, title, message, details, "OK", null, false, "i").ShowDialog();

    public static void Error(Window owner, string title, string message, string? details = null) =>
        new MessageDialog(owner, title, message, details, "OK", null, true, "!").ShowDialog();

    public static bool Confirm(Window owner, string title, string message, string? details, string confirmText, bool danger = false) =>
        new MessageDialog(owner, title, message, details, confirmText, "Cancelar", danger, "?").ShowDialog() == true;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            e.Handled = true;
        }
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
