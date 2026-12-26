using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PrintOnAnyPaper.App.Helpers;

namespace PrintOnAnyPaper.App.Views;

public static class PromptDialog
{
    public static string? Show(Window owner, string title, string label, string defaultValue = "")
    {
        bool isDark = owner.DataContext is ViewModels.MainViewModel vm && vm.IsDarkTheme;

        var win = new Window
        {
            Title = title,
            Owner = owner,
            Width = 400,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Background = owner.TryFindResource("SurfaceBrush") as Brush ?? Brushes.White
        };

        win.SourceInitialized += (_, _) => WindowThemeHelper.ApplyTitleBarTheme(win, isDark);

        var root = new StackPanel { Margin = new Thickness(18) };
        var lbl = new TextBlock
        {
            Text = label,
            Margin = new Thickness(0, 0, 0, 8),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = owner.TryFindResource("TextPrimaryBrush") as Brush ?? Brushes.Black
        };
        root.Children.Add(lbl);

        var box = new TextBox
        {
            Text = defaultValue,
            Margin = new Thickness(0, 0, 0, 16)
        };
        if (owner.TryFindResource("StudioTextBox") is Style tbStyle)
        {
            box.Style = tbStyle;
        }
        box.SelectAll();
        root.Children.Add(box);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button
        {
            Content = "Cancel",
            MinWidth = 84,
            Margin = new Thickness(0, 0, 8, 0),
            IsCancel = true
        };
        if (owner.TryFindResource("StudioButton") is Style btnStyle)
        {
            cancelBtn.Style = btnStyle;
        }

        var okBtn = new Button
        {
            Content = "OK",
            MinWidth = 84,
            IsDefault = true
        };
        if (owner.TryFindResource("PrimaryButton") is Style primaryStyle)
        {
            okBtn.Style = primaryStyle;
        }
        okBtn.Click += (_, _) => { win.DialogResult = true; win.Close(); };

        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(okBtn);
        root.Children.Add(buttons);

        win.Content = root;
        win.Loaded += (_, _) => box.Focus();

        return win.ShowDialog() == true && !string.IsNullOrWhiteSpace(box.Text)
            ? box.Text.Trim()
            : null;
    }
}
