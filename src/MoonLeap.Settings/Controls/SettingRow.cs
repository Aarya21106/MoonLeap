using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace MoonLeap.Settings.Controls;

/// <summary>One line in a settings card: title and description on the left, the control (switch, list, slider, button) on the right.</summary>
public sealed class SettingRow : ContentControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingRow));
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(nameof(Description), typeof(string), typeof(SettingRow));
    public static readonly DependencyProperty BadgeProperty = DependencyProperty.Register(nameof(Badge), typeof(string), typeof(SettingRow));
    public static readonly DependencyProperty ShowDividerProperty = DependencyProperty.Register(nameof(ShowDivider), typeof(bool), typeof(SettingRow), new PropertyMetadata(true));

    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(string), typeof(SettingRow));
    private static readonly DependencyPropertyKey IsStackedKey = DependencyProperty.RegisterReadOnly(nameof(IsStacked), typeof(bool), typeof(SettingRow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsStackedProperty = IsStackedKey.DependencyProperty;

    // Below this width a list, slider or button no longer fits beside the text, so it moves underneath.
    private const double StackBelowWidth = 500;

    static SettingRow() => DefaultStyleKeyProperty.OverrideMetadata(typeof(SettingRow), new FrameworkPropertyMetadata(typeof(SettingRow)));

    public string? Title { get => (string?)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Description { get => (string?)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    /// <summary>Short muted note after the title, such as "Needs restart".</summary>
    public string? Badge { get => (string?)GetValue(BadgeProperty); set => SetValue(BadgeProperty, value); }
    /// <summary>A Segoe Fluent Icons glyph shown in front of the title.</summary>
    public string? Icon { get => (string?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    /// <summary>True when the row is too narrow for its control to sit beside the text. Switches are small and always stay beside it.</summary>
    public bool IsStacked => (bool)GetValue(IsStackedProperty);
    public bool ShowDivider { get => (bool)GetValue(ShowDividerProperty); set => SetValue(ShowDividerProperty, value); }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (sizeInfo.WidthChanged) SetValue(IsStackedKey, Content is not null and not ToggleButton && ActualWidth < StackBelowWidth);
    }

    // The whole row is the click target for a switch, so clicking the label flips it.
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!e.Handled && Content is ToggleButton { IsEnabled: true, IsMouseOver: false } toggle)
        {
            toggle.IsChecked = toggle.IsChecked != true;
            e.Handled = true;
        }
    }
}

/// <summary>A rounded card that stacks rows; the first row never draws a top divider.</summary>
public sealed class SettingsCard : StackPanel
{
    public SettingsCard() => Loaded += (_, _) =>
    {
        var first = true;
        foreach (var row in Children.OfType<SettingRow>())
        {
            row.ShowDivider = !first;
            first = false;
        }
    };
}
