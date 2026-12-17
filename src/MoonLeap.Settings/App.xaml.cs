using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Data;
using MoonLeap.Core.Settings;
using Microsoft.Win32;

namespace MoonLeap.Settings;

public partial class App : Application
{
    private const string MutexName = @"Local\MoonLeap.Settings.SingleInstance", ShowEventName = @"Local\MoonLeap.Settings.Show";
    private Mutex? _instance;
    private EventWaitHandle? _showSignal;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        var screenshots = ArgAfter(args, "--screenshots");

        // One settings window: a second launch just brings the first one forward.
        if (screenshots is null)
        {
            _instance = new Mutex(true, MutexName, out var first);
            _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            if (!first) { _showSignal.Set(); Shutdown(); return; }
            // Settings may be opened before the host has ever run under the new name: bring the Daxon-era models and settings across first.
            MoonLeap.Platform.Windows.Settings.LegacyDataMigration.MigrateFromDaxon();
        }

        var window = new MainWindow(ArgAfter(args, "--page"));
        MainWindow = window;
        ThemeManager.Apply(window.ViewModel.CurrentTheme);
        SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(() => ThemeManager.Apply(window.ViewModel.CurrentTheme));

        if (screenshots is not null)
        {
            var size = ArgAfter(args, "--size")?.Split('x') is [var w, var h] && double.TryParse(w, CultureInfo.InvariantCulture, out var width) && double.TryParse(h, CultureInfo.InvariantCulture, out var height)
                ? (width, height) : (1100d, 760d);
            if (ArgAfter(args, "--query") is { } query) window.ViewModel.Guide.Query = query; // capture the command guide with a search typed in
            window.CaptureAllPages(screenshots, size.Item1, size.Item2);
            return;
        }

        window.Show();
        var signal = _showSignal!;
        new Thread(() =>
        {
            while (signal.WaitOne()) Dispatcher.BeginInvoke(window.BringToFront);
        }) { IsBackground = true, Name = "MoonLeap.Settings.Show" }.Start();
    }

    private static string? ArgAfter(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instance?.Dispose();
        base.OnExit(e);
    }
}

/// <summary>Switches the colour palette and the built-in Windows 11 control theme together.</summary>
public static class ThemeManager
{
    public static bool IsDark(ThemeChoice choice) => choice switch
    {
        ThemeChoice.Dark => true,
        ThemeChoice.Light => false,
        _ => SystemUsesDarkApps(),
    };

    public static void Apply(ThemeChoice choice)
    {
        var dark = IsDark(choice);
        var app = Application.Current;
        var palette = new ResourceDictionary { Source = new Uri($"Resources/Theme.{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative) };
        app.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light; // may insert the built-in Fluent dictionary, so find ours by name rather than by index
        var dictionaries = app.Resources.MergedDictionaries;
        var index = dictionaries.ToList().FindIndex(d => d.Source?.OriginalString.Contains("Resources/Theme.", StringComparison.Ordinal) == true);
        if (index >= 0) dictionaries[index] = palette; else dictionaries.Insert(0, palette);
    }

    private static bool SystemUsesDarkApps()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch (Exception) { return false; }
    }
}

/// <summary>Shows an element only when the bound value equals the converter parameter (used to pick the visible page).</summary>
public sealed class EqualsToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.Equals(System.Convert.ToString(value, culture), System.Convert.ToString(parameter, culture), StringComparison.Ordinal)
            ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Shows an element only when the bound count is above zero (column labels above a list that has rows).</summary>
public sealed class CountToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int count && count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Shows an element only while the bound flag is false (a note that explains why a card is switched off).</summary>
public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
