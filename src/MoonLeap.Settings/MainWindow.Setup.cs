using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MoonLeap.Settings.ViewModels;

namespace MoonLeap.Settings;

// Navigation for the Get started page and the guide: "Learn more" links on every page open the matching guide section.
public partial class MainWindow
{
    public const string GetStartedTitle = "Get started", GuideTitle = "Guide";

    private static int PageNumber(string title) => SettingsViewModel.Pages.ToList().FindIndex(p => p.Title == title);

    /// <summary>Opens the guide at a section (a <see cref="Core.Nlu.GuideTopics"/> id, or null for everything), scrolled to the top.</summary>
    public void OpenGuide(string? topic)
    {
        ViewModel.Guide.OpenTopic(topic);
        ViewModel.PageIndex = PageNumber(GuideTitle);
        ScrollPageToTop(GuideTopicsPanel);
    }

    /// <summary>The window opens on Get started until MoonLeap is set up, and on General after that.</summary>
    private void ChooseStartPage()
    {
        if (!ViewModel.IsSetupComplete) return; // Get started is the first page
        ViewModel.PageIndex = PageNumber("General");
    }

    // ---- Brains: the vision add-on under a built-in model ----

    private async void OnInstallVisionClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not BrainVisionItem item) return;
        if (ViewModel.IsInstallingVision) { MessageBox.Show(this, "The other vision add-on is downloading. Wait for it to finish or cancel it first.", "MoonLeap"); return; }
        await ViewModel.InstallVisionAsync(item);
    }

    private void OnCancelVisionClicked(object sender, RoutedEventArgs e) => ViewModel.CancelVisionInstall();

    private void OnRemoveVisionClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not BrainVisionItem item) return;
        var answer = MessageBox.Show(this, $"Remove the vision add-on for {item.Model.Title.Split(" (")[0]}?\n\nIt frees {item.SizeText}. The brain keeps working without screenshots.", "Remove vision add-on", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) ViewModel.RemoveVision(item);
    }

    private static void ScrollPageToTop(DependencyObject inside)
    {
        for (var e = inside; e is not null; e = VisualTreeHelper.GetParent(e))
            if (e is ScrollViewer scroller) { scroller.ScrollToTop(); return; }
    }
}
