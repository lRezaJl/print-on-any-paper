using System.Globalization;
using System.Windows;
using PrintOnAnyPaper.App.Helpers;
using PrintOnAnyPaper.App.Views;
using PrintOnAnyPaper.Core.Services;

namespace PrintOnAnyPaper.App;

public partial class App : Application
{
    public static void ApplyTheme(bool isDark)
    {
        var app = Current;
        if (app is null) return;

        var dicts = app.Resources.MergedDictionaries;
        dicts.Clear();
        dicts.Add(new ResourceDictionary
        {
            Source = new Uri(isDark
                ? "pack://application:,,,/PrintOnAnyPaper;component/Themes/DarkTheme.xaml"
                : "pack://application:,,,/PrintOnAnyPaper;component/Themes/LightTheme.xaml", UriKind.Absolute)
        });
        dicts.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/PrintOnAnyPaper;component/Themes/Icons.xaml", UriKind.Absolute)
        });
        dicts.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/PrintOnAnyPaper;component/Themes/SharedStyles.xaml", UriKind.Absolute)
        });

        foreach (Window w in app.Windows)
        {
            WindowThemeHelper.ApplyTitleBarTheme(w, isDark);
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Handle elevated helper CLI invocations (keeps normal UI unelevated so Drag & Drop works).
        if (e.Args.Length >= 5 && string.Equals(e.Args[0], "--register-form", StringComparison.OrdinalIgnoreCase))
        {
            string printerName = e.Args[1];
            string formName = e.Args[2];
            bool okW = double.TryParse(e.Args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double wMm);
            bool okH = double.TryParse(e.Args[4], NumberStyles.Float, CultureInfo.InvariantCulture, out double hMm);
            if (!okW || !okH)
            {
                Shutdown(2);
                return;
            }

            var res = WindowsFormManager.RegisterFormDirect(printerName, formName, wMm, hMm);
            Shutdown(res.Success ? 0 : (res.ErrorCode != 0 ? res.ErrorCode : 1));
            return;
        }

        if (e.Args.Length >= 3 && string.Equals(e.Args[0], "--delete-form", StringComparison.OrdinalIgnoreCase))
        {
            var res = WindowsFormManager.DeleteFormDirect(e.Args[1], e.Args[2]);
            Shutdown(res.Success ? 0 : 1);
            return;
        }

        var settings = SettingsStore.Load();
        ApplyTheme(settings.IsDarkTheme);

        var mainWindow = new MainWindow(settings);
        MainWindow = mainWindow;
        mainWindow.Show();
    }
}
