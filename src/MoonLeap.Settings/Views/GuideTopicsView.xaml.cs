using System.Windows;
using System.Windows.Controls;
using MoonLeap.Settings.ViewModels;

namespace MoonLeap.Settings.Views;

/// <summary>The guide's sections in plain words, above the command list. The data context is the <see cref="GuideViewModel"/>.</summary>
public partial class GuideTopicsView : UserControl
{
    public GuideTopicsView() => InitializeComponent();

    private void OnReadMoreClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkContentElement { DataContext: GuideTopicItem topic } && Window.GetWindow(this) is MainWindow window) window.OpenGuide(topic.Id);
    }
}
