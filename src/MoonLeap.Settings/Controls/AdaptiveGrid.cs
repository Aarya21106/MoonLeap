using System.Windows;
using System.Windows.Controls;

namespace MoonLeap.Settings.Controls;

/// <summary>
/// Lays children out in equal-width columns and picks the column count from the width it is given:
/// as many columns as fit at <see cref="MinColumnWidth"/>, up to <see cref="MaxColumns"/>. Every tile in a row gets the row's height.
/// </summary>
public sealed class AdaptiveGrid : Panel
{
    public static readonly DependencyProperty MinColumnWidthProperty = DependencyProperty.Register(nameof(MinColumnWidth), typeof(double), typeof(AdaptiveGrid),
        new FrameworkPropertyMetadata(280d, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(nameof(MaxColumns), typeof(int), typeof(AdaptiveGrid),
        new FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(nameof(Gap), typeof(double), typeof(AdaptiveGrid),
        new FrameworkPropertyMetadata(12d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double MinColumnWidth { get => (double)GetValue(MinColumnWidthProperty); set => SetValue(MinColumnWidthProperty, value); }
    public int MaxColumns { get => (int)GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }
    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }

    private readonly List<double> _rowHeights = [];
    private int _columns = 1;
    private double _columnWidth;

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? MaxColumns * MinColumnWidth + (MaxColumns - 1) * Gap : available.Width;
        _columns = Math.Clamp((int)((width + Gap) / (MinColumnWidth + Gap)), 1, Math.Max(1, MaxColumns));
        _columnWidth = Math.Max(0, (width - Gap * (_columns - 1)) / _columns);
        _rowHeights.Clear();

        var index = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            child.Measure(new Size(_columnWidth, double.PositiveInfinity));
            if (index % _columns == 0) _rowHeights.Add(0);
            _rowHeights[^1] = Math.Max(_rowHeights[^1], child.DesiredSize.Height);
            index++;
        }
        return new Size(width, _rowHeights.Sum() + Gap * Math.Max(0, _rowHeights.Count - 1));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var columnWidth = Math.Max(0, (final.Width - Gap * (_columns - 1)) / _columns);
        var index = 0;
        var y = 0d;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            var row = index / _columns;
            var column = index % _columns;
            if (column == 0 && row > 0) y += _rowHeights[row - 1] + Gap;
            child.Arrange(new Rect(column * (columnWidth + Gap), y, columnWidth, _rowHeights[row]));
            index++;
        }
        return final;
    }
}
