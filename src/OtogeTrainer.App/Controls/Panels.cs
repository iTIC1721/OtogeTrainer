using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OtogeTrainer.App.Controls;

/// <summary>너비에 맞춰 열 수를 정하고, 남는 폭은 카드에 고르게 나눠 준다. 오른쪽이 비지 않는다.</summary>
public sealed class AdaptiveGrid : Panel
{
    public double MinItemWidth { get; set; } = 260;
    public double ColumnGap { get; set; } = 16;
    public double RowGap { get; set; } = 16;

    private (int Columns, double Width) Layout(double available)
    {
        var columns = Math.Max(1, (int)((available + ColumnGap) / (MinItemWidth + ColumnGap)));
        return (columns, Math.Max(0, Math.Floor((available - ColumnGap * (columns - 1)) / columns)));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var available = double.IsInfinity(availableSize.Width) ? MinItemWidth * 4 : availableSize.Width;
        var (columns, width) = Layout(available);
        double total = 0, row = 0;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            if (i > 0 && i % columns == 0)
            {
                total += row + RowGap;
                row = 0;
            }
            InternalChildren[i].Measure(new Size(width, double.PositiveInfinity));
            row = Math.Max(row, InternalChildren[i].DesiredSize.Height);
        }
        return new Size(available, total + row);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (columns, width) = Layout(finalSize.Width);
        double y = 0;
        for (var start = 0; start < InternalChildren.Count; start += columns)
        {
            var end = Math.Min(start + columns, InternalChildren.Count);
            double row = 0;
            for (var i = start; i < end; i++) row = Math.Max(row, InternalChildren[i].DesiredSize.Height);
            for (var i = start; i < end; i++)
                InternalChildren[i].Arrange(new Rect((i - start) * (width + ColumnGap), y, width, row));
            y += row + RowGap;
        }
        return finalSize;
    }
}

/// <summary>오른쪽으로 붙여 한 줄로 놓는다. 자리가 모자라면 <b>뒤쪽부터 통째로 숨긴다</b> — 글자가 잘리지 않는다.</summary>
public sealed class FitPanel : Panel
{
    public double Gap { get; set; } = 16;

    private int _shown;

    protected override Size MeasureOverride(Size availableSize)
    {
        double used = 0, height = 0;
        var full = false;
        _shown = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            var next = used + (_shown > 0 ? Gap : 0) + child.DesiredSize.Width;
            if (full || next > availableSize.Width)
            {
                full = true;
                continue;
            }
            used = next;
            height = Math.Max(height, child.DesiredSize.Height);
            _shown++;
        }
        return new Size(used, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double used = 0;
        for (var i = 0; i < _shown; i++) used += InternalChildren[i].DesiredSize.Width + (i > 0 ? Gap : 0);

        var x = finalSize.Width - used;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            if (i >= _shown)
            {
                child.Arrange(new Rect(0, 0, 0, 0));
                continue;
            }
            child.Arrange(new Rect(x, 0, child.DesiredSize.Width, finalSize.Height));
            x += child.DesiredSize.Width + Gap;
        }
        return finalSize;
    }
}

/// <summary>너비에 맞춰 16:9 높이를 정하고 모서리를 둥글게 자른다. (썸네일)</summary>
public sealed class ThumbnailBox : Decorator
{
    private const double Ratio = 16.0 / 9;

    public double Radius { get; set; } = 12;

    protected override Size MeasureOverride(Size constraint)
    {
        var size = new Size(constraint.Width, Math.Round(constraint.Width / Ratio));
        Child?.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        Child?.Arrange(new Rect(arrangeSize));
        Clip = new RectangleGeometry(new Rect(arrangeSize), Radius, Radius);
        return arrangeSize;
    }
}
