using System.Windows;
using System.Windows.Controls;

namespace MoonLeap.Settings.Controls;

/// <summary>Window-wide layout state that templates react to. Set once on the window; every element below inherits it.</summary>
public static class Responsive
{
    /// <summary>True while the window is narrow: the sidebar shrinks to icons and pages use tighter margins.</summary>
    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.RegisterAttached("IsCompact", typeof(bool), typeof(Responsive),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetIsCompact(DependencyObject element) => (bool)element.GetValue(IsCompactProperty);
    public static void SetIsCompact(DependencyObject element, bool value) => element.SetValue(IsCompactProperty, value);
}

/// <summary>A card with an icon, a title, a short line of text and optional extra content (such as example phrases) underneath.</summary>
public sealed class InfoTile : ContentControl
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(string), typeof(InfoTile));
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(InfoTile));
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(nameof(Description), typeof(string), typeof(InfoTile));
    public static readonly DependencyProperty IsAccentProperty = DependencyProperty.Register(nameof(IsAccent), typeof(bool), typeof(InfoTile));

    static InfoTile() => DefaultStyleKeyProperty.OverrideMetadata(typeof(InfoTile), new FrameworkPropertyMetadata(typeof(InfoTile)));

    /// <summary>A Segoe Fluent Icons glyph.</summary>
    public string? Icon { get => (string?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public string? Title { get => (string?)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Description { get => (string?)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    /// <summary>Tints the icon with the accent colour.</summary>
    public bool IsAccent { get => (bool)GetValue(IsAccentProperty); set => SetValue(IsAccentProperty, value); }
}

/// <summary>A switch drawn as a whole card: icon, title, one line of text and an example. Clicking anywhere on it flips it.</summary>
public sealed class ToggleCard : CheckBox
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(string), typeof(ToggleCard));
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(ToggleCard));
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(nameof(Description), typeof(string), typeof(ToggleCard));
    public static readonly DependencyProperty ExampleProperty = DependencyProperty.Register(nameof(Example), typeof(string), typeof(ToggleCard));

    static ToggleCard() => DefaultStyleKeyProperty.OverrideMetadata(typeof(ToggleCard), new FrameworkPropertyMetadata(typeof(ToggleCard)));

    /// <summary>A Segoe Fluent Icons glyph.</summary>
    public string? Icon { get => (string?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public string? Title { get => (string?)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Description { get => (string?)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    /// <summary>A phrase the user can say, shown as a chip.</summary>
    public string? Example { get => (string?)GetValue(ExampleProperty); set => SetValue(ExampleProperty, value); }
}
