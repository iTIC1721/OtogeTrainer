using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace OtogeTrainer.App.Controls;

/// <summary>
/// 20×20 격자에 그린 선 · 면 아이콘. 색은 글자색을 그대로 물려받는다.
/// 이모지와 달리 글꼴에 따라 모양이 바뀌지 않는다.
/// </summary>
public sealed class Icon : FrameworkElement
{
    private const double Grid = 20;

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(Icon), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(Icon), new FrameworkPropertyMetadata(
            Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));

    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    /// <param name="Fill">채울 도형.</param>
    /// <param name="Line">선으로 그릴 도형.</param>
    private sealed record Shape(Geometry? Fill, Geometry? Line, double Thickness);

    private static readonly Dictionary<string, Shape> Shapes = new()
    {
        ["play"] = Of("M5,2.6V17.4C5,18.2 5.9,18.7 6.6,18.3L17.9,10.9C18.5,10.5 18.5,9.5 17.9,9.1L6.6,1.7C5.9,1.3 5,1.8 5,2.6Z"),
        ["pause"] = Of("M4.5,2H7.1Q8.1,2 8.1,3V17Q8.1,18 7.1,18H4.5Q3.5,18 3.5,17V3Q3.5,2 4.5,2Z M12.9,2H15.5Q16.5,2 16.5,3V17Q16.5,18 15.5,18H12.9Q11.9,18 11.9,17V3Q11.9,2 12.9,2Z"),
        ["back"] = Of(null, "M12.5,4L6.5,10L12.5,16", 2),
        ["up"] = Of(null, "M4,12.5L10,6.5L16,12.5", 2),
        ["down"] = Of(null, "M4,7L10,13L16,7", 2.4),
        ["sort"] = Of(null, "M6,4V16M3,13L6,16L9,13M11.5,5H17M11.5,10H15.5M11.5,15H14", 1.7),
        ["view-large"] = Of("M3.5,3H16.5Q17.5,3 17.5,4V11Q17.5,12 16.5,12H3.5Q2.5,12 2.5,11V4Q2.5,3 3.5,3Z", "M3.3,15.8H12", 1.8),
        ["view-small"] = Of("M3.5,3H8V8.5H3.5Q2.5,8.5 2.5,7.5V4Q2.5,3 3.5,3Z M12,3H16.5Q17.5,3 17.5,4V7.5Q17.5,8.5 16.5,8.5H12Z M2.5,11.5H8V17H3.5Q2.5,17 2.5,16Z M12,11.5H17.5V16Q17.5,17 16.5,17H12Z"),
        ["view-list"] = Of("M2.5,3.5H6.5V6.5H2.5Z M2.5,8.5H6.5V11.5H2.5Z M2.5,13.5H6.5V16.5H2.5Z", "M9.8,5H17M9.8,10H17M9.8,15H17", 1.7),
        ["jump-back"] = Of("M10,4.5L4,10L10,15.5Z M17,4.5L11,10L17,15.5Z"),
        ["jump-forward"] = Of("M10,4.5L16,10L10,15.5Z M3,4.5L9,10L3,15.5Z"),
        ["frame-back"] = Of("M12,4.5L5.5,10L12,15.5Z M14.5,4.5H16.5V15.5H14.5Z"),
        ["frame-forward"] = Of("M8,4.5L14.5,10L8,15.5Z M3.5,4.5H5.5V15.5H3.5Z"),
        ["minus"] = Of(null, "M5,10H15", 1.8),
        ["plus"] = Of(null, "M10,5V15M5,10H15", 1.8),
        ["volume"] = Of("M3,7.5H6L10.5,4V16L6,12.5H3Z", "M13,7.2A4,4 0 0 1 13,12.8M15.3,5A7,7 0 0 1 15.3,15", 1.6),
        ["volume-low"] = Of("M3,7.5H6L10.5,4V16L6,12.5H3Z", "M13,7.2A4,4 0 0 1 13,12.8", 1.6),
        ["mute"] = Of("M3,7.5H6L10.5,4V16L6,12.5H3Z", "M13,8L17,12M17,8L13,12", 1.6),
        ["fullscreen"] = Of(null, "M3.5,7.5V3.5H7.5M12.5,3.5H16.5V7.5M16.5,12.5V16.5H12.5M7.5,16.5H3.5V12.5", 1.8),
        ["windowed"] = Of(null, "M7.5,3.5V7.5H3.5M16.5,7.5H12.5V3.5M12.5,16.5V12.5H16.5M3.5,12.5H7.5V16.5", 1.8),
        ["folder"] = Of("M2.5,5.5C2.5,4.7 3.1,4 4,4H7.6L9.5,6H16C16.9,6 17.5,6.7 17.5,7.5V14.5C17.5,15.3 16.9,16 16,16H4C3.1,16 2.5,15.3 2.5,14.5Z"),
        ["home"] = Of("M10,2.8L17.5,9.2H15.5V16.5H11.8V12H8.2V16.5H4.5V9.2H2.5Z"),
        ["search"] = Of(null, "M9,14A5,5 0 1 0 9,4A5,5 0 0 0 9,14ZM12.7,12.7L16.5,16.5", 1.8),
        ["settings"] = Of(null, "M3,6H10.3M14.7,6H17M3,14H5.3M9.7,14H17M14.7,6A2.2,2.2 0 1 1 10.3,6A2.2,2.2 0 1 1 14.7,6M9.7,14A2.2,2.2 0 1 1 5.3,14A2.2,2.2 0 1 1 9.7,14", 1.7),
        ["record"] = Of("M12.8,10A2.8,2.8 0 1 1 7.2,10A2.8,2.8 0 1 1 12.8,10Z", "M16.5,10A6.5,6.5 0 1 1 3.5,10A6.5,6.5 0 1 1 16.5,10Z", 1.7),
        ["film"] = Of(null, "M3,4H17V16H3ZM6.5,4V16M13.5,4V16M3,8H6.5M3,12H6.5M13.5,8H17M13.5,12H17", 1.5),
        ["check"] = Of(null, "M4.5,10.5L8.5,14.5L15.5,6", 2.6),
        ["close"] = Of(null, "M5,5L15,15M15,5L5,15", 1.7),
        ["win-min"] = Of(null, "M5,10.5H15", 1.1),
        ["win-max"] = Of(null, "M5.5,5.5H14.5V14.5H5.5Z", 1.1),
        ["win-restore"] = Of(null, "M5.5,7.5H12.5V14.5H5.5ZM7.5,7.5V5.5H14.5V12.5H12.5", 1.1),
        ["win-close"] = Of(null, "M5.5,5.5L14.5,14.5M14.5,5.5L5.5,14.5", 1.1),
    };

    private static Shape Of(string? fill, string? line = null, double thickness = 0)
        => new(fill is null ? null : Geometry.Parse(fill), line is null ? null : Geometry.Parse(line), thickness);

    // 지정한 크기보다 크게 답하면 줄어들지 않고 잘린다
    protected override Size MeasureOverride(Size availableSize)
        => new(Math.Min(availableSize.Width, Grid), Math.Min(availableSize.Height, Grid));

    protected override void OnRender(DrawingContext dc)
    {
        if (!Shapes.TryGetValue(Kind, out var shape)) return;

        var scale = Math.Min(ActualWidth, ActualHeight) / Grid;
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, (ActualWidth - Grid * scale) / 2, (ActualHeight - Grid * scale) / 2));
        if (shape.Fill is not null) dc.DrawGeometry(Foreground, null, shape.Fill);
        if (shape.Line is not null)
        {
            var pen = new Pen(Foreground, shape.Thickness)
            {
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
            };
            dc.DrawGeometry(null, pen, shape.Line);
        }
        dc.Pop();
    }
}
