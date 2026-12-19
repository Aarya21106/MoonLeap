using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace MoonLeap.Settings.Controls;

/// <summary>
/// The one-line "What this does" strip under a page's title, with a "Learn more" link to the matching guide section
/// (<see cref="Topic"/> is a <see cref="Core.Nlu.GuideTopics"/> id; empty opens the whole guide).
/// </summary>
public sealed class PageIntro : Border
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(PageIntro),
        new PropertyMetadata("", (d, e) => ((PageIntro)d)._text.Text = (string?)e.NewValue ?? ""));
    public static readonly DependencyProperty TopicProperty = DependencyProperty.Register(nameof(Topic), typeof(string), typeof(PageIntro));

    private readonly Run _text = new();

    public PageIntro()
    {
        SetResourceReference(BackgroundProperty, "Brush.AccentSoft");
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(14, 10, 14, 10);
        Margin = new Thickness(0, 16, 0, 0);

        var icon = new TextBlock { Text = "\uE946", FontSize = 14, Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.SetResourceReference(StyleProperty, "Text.Icon");
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Accent");

        var link = new Hyperlink(new Run("Learn more")) { TextDecorations = null };
        link.SetResourceReference(TextElement.ForegroundProperty, "Brush.Accent");
        link.Click += (_, _) => (Window.GetWindow(this) as MainWindow)?.OpenGuide(Topic);
        var linkText = new TextBlock(link) { FontWeight = FontWeights.SemiBold, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        System.Windows.Automation.AutomationProperties.SetName(linkText, "Learn more in the guide");

        var label = new Run("What this does: ") { FontWeight = FontWeights.SemiBold };
        var body = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
        body.Inlines.Add(label);
        body.Inlines.Add(_text);
        body.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");

        var dock = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(linkText, Dock.Right);
        dock.Children.Add(icon);
        dock.Children.Add(linkText);
        dock.Children.Add(body);
        Child = dock;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
    }

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string? Topic { get => (string?)GetValue(TopicProperty); set => SetValue(TopicProperty, value); }
}
