using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using MoonLeap.Settings.ViewModels;

namespace MoonLeap.Settings.Views;

/// <summary>Settings > Calendar &amp; email. The secret boxes are PasswordBoxes, saved straight to DPAPI and cleared; the data context is the <see cref="SettingsViewModel"/>.</summary>
public partial class BriefingPage : UserControl
{
    public BriefingPage() => InitializeComponent();

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;

    private void OnSaveCalendarClicked(object sender, RoutedEventArgs e)
    {
        Vm?.SaveCalendarUrl(CalendarUrlBox.Password);
        CalendarUrlBox.Clear();
    }

    private void OnRemoveCalendarClicked(object sender, RoutedEventArgs e) => Vm?.RemoveCalendarUrl();

    private async void OnTestCalendarClicked(object sender, RoutedEventArgs e)
    {
        if (CalendarUrlBox.Password.Length > 0) OnSaveCalendarClicked(sender, e);
        if (Vm is { } vm) await vm.TestCalendarAsync();
    }

    private void OnSavePasswordClicked(object sender, RoutedEventArgs e)
    {
        Vm?.SaveMailPassword(MailPasswordBox.Password);
        MailPasswordBox.Clear();
    }

    private void OnRemovePasswordClicked(object sender, RoutedEventArgs e) => Vm?.RemoveMailPassword();

    private async void OnTestMailClicked(object sender, RoutedEventArgs e)
    {
        if (MailPasswordBox.Password.Length > 0) OnSavePasswordClicked(sender, e);
        if (Vm is { } vm) await vm.TestMailAsync();
    }

    private void OnOpenGoogleCalendarClicked(object sender, RoutedEventArgs e) => Open("https://calendar.google.com/calendar/r/settings");
    private void OnOpenAppPasswordsClicked(object sender, RoutedEventArgs e) => Open("https://myaccount.google.com/apppasswords");

    private static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { }
    }
}
