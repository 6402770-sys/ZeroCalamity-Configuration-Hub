using System.Windows;
using System.Windows.Controls;

namespace Zero.ConfigManager.App.Controls;

/// <summary>
/// Equal-width responsive grid: as many columns as fit (at least <see cref="MinItemWidth"/> each, at most
/// <see cref="MaxColumns"/>), balanced across rows, with a short last row stretching its items.
/// </summary>
public class ResponsivePanel : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(
        nameof(MinItemWidth), typeof(double), typeof(ResponsivePanel),
        new FrameworkPropertyMetadata(200d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(
        nameof(MaxColumns), typeof(int), typeof(ResponsivePanel),
        new FrameworkPropertyMetadata(4, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing), typeof(double), typeof(ResponsivePanel),
        new FrameworkPropertyMetadata(12d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double MinItemWidth { get => (double)GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }

    public int MaxColumns { get => (int)GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }

    public double Spacing { get => (double)GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    private (int Columns, int Rows) Layout(double width, int count)
    {
        if (count == 0) return (1, 0);
        var gap = Spacing;
        var columns = double.IsInfinity(width)
            ? MaxColumns
            : (int)Math.Floor((width + gap) / (Math.Max(1, MinItemWidth) + gap));
        columns = Math.Clamp(columns, 1, Math.Max(1, MaxColumns));
        columns = Math.Min(columns, count);
        var rows = (int)Math.Ceiling(count / (double)columns);
        columns = (int)Math.Ceiling(count / (double)rows);
        return (columns, rows);
    }

    private double ItemWidth(double width, int itemsInRow)
        => double.IsInfinity(width) ? MinItemWidth : Math.Max(0, (width - Spacing * (itemsInRow - 1)) / itemsInRow);

    protected override Size MeasureOverride(Size availableSize)
    {
        var items = InternalChildren;
        var (columns, rows) = Layout(availableSize.Width, items.Count);
        double totalHeight = 0, maxRowWidth = 0;
        for (var r = 0; r < rows; r++)
        {
            var start = r * columns;
            var inRow = Math.Min(columns, items.Count - start);
            var w = ItemWidth(availableSize.Width, inRow);
            double rowHeight = 0;
            for (var i = 0; i < inRow; i++)
            {
                var child = items[start + i];
                child.Measure(new Size(w, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            }
            totalHeight += rowHeight + (r > 0 ? Spacing : 0);
            maxRowWidth = Math.Max(maxRowWidth, w * inRow + Spacing * (inRow - 1));
        }
        return new Size(double.IsInfinity(availableSize.Width) ? maxRowWidth : availableSize.Width, totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var items = InternalChildren;
        var (columns, rows) = Layout(finalSize.Width, items.Count);
        double y = 0;
        for (var r = 0; r < rows; r++)
        {
            var start = r * columns;
            var inRow = Math.Min(columns, items.Count - start);
            var w = ItemWidth(finalSize.Width, inRow);
            double rowHeight = 0;
            for (var i = 0; i < inRow; i++) rowHeight = Math.Max(rowHeight, items[start + i].DesiredSize.Height);
            for (var i = 0; i < inRow; i++)
                items[start + i].Arrange(new Rect(i * (w + Spacing), y, w, rowHeight));
            y += rowHeight + Spacing;
        }
        return finalSize;
    }
}
