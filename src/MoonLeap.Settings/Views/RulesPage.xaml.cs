using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MoonLeap.Settings.ViewModels;

namespace MoonLeap.Settings.Views;

/// <summary>Settings > Rules. The data context is the <see cref="SettingsViewModel"/>; the list is its <see cref="SettingsViewModel.RulesPage"/>.</summary>
public partial class RulesPage : UserControl
{
    public RulesPage() => InitializeComponent();

    private RulesViewModel? Rules => (DataContext as SettingsViewModel)?.RulesPage;

    // rules.json may have changed by voice since the page was last shown.
    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true) Rules?.Reload();
    }

    private void OnCheckClicked(object sender, RoutedEventArgs e) => Rules?.Check();

    private void OnSaveClicked(object sender, RoutedEventArgs e) => Rules?.Save();

    private void OnRuleKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Rules is not { } rules) return;
        if (rules.HasPending) rules.Save(); else rules.Check();
        e.Handled = true;
    }

    private void OnDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id }) Rules?.Delete(id);
    }
}
