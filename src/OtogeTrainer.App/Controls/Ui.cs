using System.Windows;
using System.Windows.Media;

namespace OtogeTrainer.App.Controls;

/// <summary>버튼 템플릿 하나로 여러 모양을 내기 위한 붙임 속성.</summary>
public static class Ui
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached(
        "Radius", typeof(CornerRadius), typeof(Ui), new FrameworkPropertyMetadata(new CornerRadius(10)));

    public static CornerRadius GetRadius(DependencyObject o) => (CornerRadius)o.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject o, CornerRadius value) => o.SetValue(RadiusProperty, value);

    /// <summary>마우스를 올리면 배경 위에 덧칠할 색.</summary>
    public static readonly DependencyProperty HoverProperty = DependencyProperty.RegisterAttached(
        "Hover", typeof(Brush), typeof(Ui), new FrameworkPropertyMetadata(null));

    public static Brush? GetHover(DependencyObject o) => (Brush?)o.GetValue(HoverProperty);
    public static void SetHover(DependencyObject o, Brush? value) => o.SetValue(HoverProperty, value);
}
