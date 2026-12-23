using System.ComponentModel;
using System.Windows;
using System.Windows.Media;

namespace OtogeTrainer.App.Player;

/// <summary>타임라인 위의 북마크 눈금. 누를 수 없고, 누르면 아래의 타임라인이 받는다.</summary>
public sealed class BookmarkTicks : FrameworkElement
{
    /// <summary>타임라인 손잡이 폭. 손잡이 중심과 눈금이 같은 자리에 오도록 양 끝을 이만큼 비운다.</summary>
    private const double ThumbWidth = 4;

    public BookmarkTicks()
    {
        IsHitTestVisible = false;
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is PlayerViewModel old) Watch(old, false);
            if (e.NewValue is PlayerViewModel vm) Watch(vm, true);
            InvalidateVisual();
        };
    }

    private void Watch(PlayerViewModel vm, bool on)
    {
        foreach (var source in vm.Slots.Cast<INotifyPropertyChanged>().Append(vm))
        {
            if (on) source.PropertyChanged += OnSourceChanged;
            else source.PropertyChanged -= OnSourceChanged;
        }
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BookmarkSlotViewModel.PositionMs) or nameof(PlayerViewModel.TimelineMaximum))
            InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (DataContext is not PlayerViewModel vm) return;
        foreach (var slot in vm.Slots)
        {
            if (slot.PositionMs is not { } ms) continue;
            var ratio = Math.Clamp(ms / 1000.0 / vm.TimelineMaximum, 0, 1);
            var x = ThumbWidth / 2 + ratio * (ActualWidth - ThumbWidth);
            dc.DrawRectangle(Brushes.White, null, new Rect(x - 1.5, 0, 3, 5));
        }
    }
}
