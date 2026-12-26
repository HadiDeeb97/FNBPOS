using System.Windows;
using System.Windows.Controls;

namespace UniPos.Desktop.Infrastructure;

/// <summary>Cards of one size in rows, as many beside each other as fit, made wider together so they fill the width.</summary>
public sealed class CardPanel : Panel
{
    public double MinItemWidth { get; set; } = 150;
    public double ItemHeight { get; set; } = 150;
    public double Gap { get; set; } = 10;

    private (int Columns, double Width) Fit(double available)
    {
        if (double.IsInfinity(available)) return (Math.Max(1, InternalChildren.Count), MinItemWidth);
        var columns = Math.Max(1, (int)((available + Gap) / (MinItemWidth + Gap)));
        return (columns, Math.Max(0, (available - (columns - 1) * Gap) / columns));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (columns, width) = Fit(availableSize.Width);
        foreach (UIElement child in InternalChildren) child.Measure(new Size(width, ItemHeight));
        var rows = (InternalChildren.Count + columns - 1) / columns;
        return new Size(columns * width + (columns - 1) * Gap, Math.Max(0, rows * (ItemHeight + Gap) - Gap));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (columns, width) = Fit(finalSize.Width);
        for (var i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(new Rect(i % columns * (width + Gap), i / columns * (ItemHeight + Gap), width, ItemHeight));
        return finalSize;
    }
}
