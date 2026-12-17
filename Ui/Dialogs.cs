using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace DVDMaker.Ui;

/// <summary>Minimal modal message dialogs (Avalonia has no built-in MessageBox).</summary>
public static class Dialogs
{
    public static Task Info(Window owner, string message) => Show(owner, "DVDMaker", message);
    public static Task Error(Window owner, string message) => Show(owner, "DVDMaker — Error", message);

    public static async Task<bool> Confirm(Window owner, string message)
    {
        var confirmed = false;
        var cancel = new Button
        {
            Content = "Cancel",
            Padding = new Thickness(18, 6, 18, 6),
        };
        var accept = new Button
        {
            Content = "Reset",
            Padding = new Thickness(18, 6, 18, 6),
        };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10 };
        actions.Children.Add(cancel);
        actions.Children.Add(accept);
        var dlg = new Window
        {
            Title = "Confirm reset",
            SizeToContent = SizeToContent.WidthAndHeight,
            MaxWidth = 560,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Content = new StackPanel
            {
                Margin = new Thickness(22),
                Spacing = 18,
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    actions,
                },
            },
        };
        cancel.Click += (_, _) => dlg.Close();
        accept.Click += (_, _) => { confirmed = true; dlg.Close(); };
        await dlg.ShowDialog(owner);
        return confirmed;
    }

    private static async Task Show(Window owner, string title, string message)
    {
        var ok = new Button
        {
            Content = "OK",
            HorizontalAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(28, 6, 28, 6),
        };
        var dlg = new Window
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            MaxWidth = 560,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Content = new StackPanel
            {
                Margin = new Thickness(22),
                Spacing = 18,
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    ok,
                },
            },
        };
        ok.Click += (_, _) => dlg.Close();
        await dlg.ShowDialog(owner);
    }
}
