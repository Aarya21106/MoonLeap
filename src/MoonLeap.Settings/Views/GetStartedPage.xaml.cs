using System.Windows;
using System.Windows.Controls;
using MoonLeap.Settings.ViewModels;

namespace MoonLeap.Settings.Views;

/// <summary>Settings > Get started: the one-click setup, the checklist and the self-test. The data context is the <see cref="SettingsViewModel"/>.</summary>
public partial class GetStartedPage : UserControl
{
    public GetStartedPage() => InitializeComponent();

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;

    private async void OnSetupClicked(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) await vm.RunSetupAsync();
    }

    private void OnCancelSetupClicked(object sender, RoutedEventArgs e) => Vm?.CancelSetup();

    private async void OnSelfTestClicked(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) await vm.RunSelfTestAsync();
    }
}
