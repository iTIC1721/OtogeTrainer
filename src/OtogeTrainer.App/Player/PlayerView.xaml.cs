using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using OtogeTrainer.App.Settings;
using OtogeTrainer.Playback;

namespace OtogeTrainer.App.Player;

public partial class PlayerView : UserControl
{
    public PlayerView()
    {
        InitializeComponent();

        // ★ XAML 이벤트 속성(PreviewMouseLeftButtonDown="…")으로 걸면 트랙 클릭을 받지 못한다.
        //   Slider 는 IsMoveToPointEnabled 일 때 자기 클래스 처리기에서 트랙 클릭을 "처리됨" 으로
        //   표시하는데, 클래스 처리기는 인스턴스 처리기보다 먼저 돈다. 그래서 스크럽 시작이 불리지
        //   않았고, 슬라이더 값만 잠깐 바뀌었다가 30Hz 갱신이 원래 위치로 되돌려 버렸다.
        //   handledEventsToo 로 걸어야 한다.
        Timeline.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnTimelineDown), handledEventsToo: true);
        Timeline.AddHandler(PreviewMouseMoveEvent, new MouseEventHandler(OnTimelineMove), handledEventsToo: true);
        Timeline.AddHandler(PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnTimelineUp), handledEventsToo: true);
        Timeline.AddHandler(LostMouseCaptureEvent, new MouseEventHandler(OnTimelineCaptureLost), handledEventsToo: true);

        foreach (var (popup, panel) in new[] { (SpeedPopup, SpeedPanel), (OffsetPopup, OffsetPanel) })
        {
            popup.CustomPopupPlacementCallback = PlacePopup;
            // 조절 창의 버튼을 눌러도 키보드 포커스는 주 창에 남는다. 옮겨 가면 ESC 가 듣지 않는다
            panel.PreviewGotKeyboardFocus += (_, e) => e.Handled = true;
        }

        ControlsPanel.SizeChanged += (_, _) => ApplyDensity();
    }

    private PlayerViewModel? ViewModel => DataContext as PlayerViewModel;

    /// <summary>
    /// 영상 표면은 앱 수명 동안 하나만 만든다. 화면을 오갈 때마다 mpv 를 새로 띄우지 않기 위해서다.
    /// </summary>
    public void AttachSurface(VideoSurfaceHost surface) => VideoFrame.Child = surface;

    internal Slider TimelineSlider => Timeline;

    internal Slider VolumeSliderControl => VolumeSlider;

    /// <summary>자동 검증용. 있으면 실제 커서 대신 이 위치를 쓴다 (커서를 움직이지 않고 검증하기 위해).</summary>
    internal Func<IInputElement, Point>? TestPointer { get; set; }

    // ── 배속 · 오프셋 세부 조절 ──────────────────────────────────────────────

    internal Popup SpeedPopupControl => SpeedPopup;

    internal Popup OffsetPopupControl => OffsetPopup;

    /// <summary>
    /// 조절 창을 모두 닫는다. 창이 움직이거나 화면이 바뀔 때, 그리고 <b>재생을 시작할 때</b> 부른다 —
    /// 재생하는 영상을 가리면 안 된다. 창 모드에서는 재생 중에 다시 열 수 있다.
    /// </summary>
    public void ClosePopups() => SpeedPopup.IsOpen = OffsetPopup.IsOpen = false;

    private void Toggle(Popup popup)
    {
        var open = !popup.IsOpen;
        ClosePopups();
        popup.IsOpen = open;
    }

    /// <summary>타임라인 바로 위, 오른쪽 정렬. 판정선이 있는 가운데를 가리지 않는다.</summary>
    private CustomPopupPlacement[] PlacePopup(Size popup, Size target, Point offset)
    {
        var scale = Timeline.ActualWidth > 0 ? target.Width / Timeline.ActualWidth : 1;   // 인자는 장치 픽셀로 온다
        var inset = _floating ? 0 : 14;
        return [new CustomPopupPlacement(
            new Point(target.Width - popup.Width - inset * scale, -popup.Height - 10 * scale), PopupPrimaryAxis.None)];
    }

    private void OnSpeedValueClick(object sender, RoutedEventArgs e) => Toggle(SpeedPopup);

    private void OnOffsetValueClick(object sender, RoutedEventArgs e)
    {
        // 조절 창은 포커스를 받지 않으므로 키보드로는 프리셋을 고를 수 없다. 키보드로 눌렀으면 메뉴를 띄운다 (NFR-11)
        if (OffsetPresetButton.IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice)
        {
            ClosePopups();
            ShowPresetMenu();
            return;
        }

        RefreshAddPreset();
        Toggle(OffsetPopup);
    }

    private void OnAddPresetClick(object sender, RoutedEventArgs e)
    {
        ViewModel?.AddCurrentOffsetAsPreset();
        RefreshAddPreset();
    }

    private void RefreshAddPreset()
    {
        if (ViewModel is not { } vm) return;
        AddPresetButton.IsEnabled = vm.OffsetPresets.CanAdd;
        AddPresetText.Text = AddPresetLabel(vm);
    }

    private static string AddPresetLabel(PlayerViewModel vm) => vm.OffsetPresets.CanAdd
        ? "지금 값을 프리셋으로 추가"
        : $"프리셋은 {OffsetPresetList.MaxCount}개까지입니다 (설정에서 정리)";

    private void ShowPresetMenu()
    {
        if (ViewModel is not { } vm) return;

        var menu = new ContextMenu { PlacementTarget = OffsetPresetButton, Placement = PlacementMode.Top };
        foreach (var preset in vm.OffsetPresets.Items)
        {
            menu.Items.Add(new MenuItem
            {
                Header = $"{preset.Name}    {preset.OffsetText}",
                IsChecked = vm.HasVideo && preset.OffsetMs == vm.OffsetMs,
                Command = vm.ApplyOffsetPresetCommand,
                CommandParameter = preset,
            });
        }
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());

        var add = new MenuItem { Header = AddPresetLabel(vm), IsEnabled = vm.OffsetPresets.CanAdd };
        add.Click += (_, _) => vm.AddCurrentOffsetAsPreset();
        menu.Items.Add(add);
        menu.IsOpen = true;
    }

    // ── 좁은 창 ──────────────────────────────────────────────────────────────

    /// <summary>이보다 좁으면 글자를 덜고 간격을 줄인다. 버튼은 하나도 빼지 않는다 (재생 중에는 버튼이 유일한 길이다).</summary>
    private const double CompactWidth = 1130;

    private void ApplyDensity()
    {
        var compact = ControlsPanel.ActualWidth < CompactWidth;
        JumpBackText.Visibility = JumpForwardText.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        JumpBackButton.Width = JumpForwardButton.Width = compact ? 40 : 72;
        PlayButton.Margin = new Thickness(compact ? 2 : 6, 0, compact ? 2 : 6, 0);
        PositionLabel.Margin = new Thickness(compact ? 6 : 14, 0, 0, 0);
        PositionLabel.FontSize = compact ? 16 : 18;
        PositionLabel.MinWidth = compact ? 88 : 98;
        FrameColumn.Width = compact ? 64 : 78;
        SpeedValueButton.Width = compact ? 60 : 66;
        OffsetPresetButton.Width = compact ? 80 : 88;
        SlotList.Margin = new Thickness(compact ? 4 : 10, 0, 0, 0);
        VolumeSlider.Width = compact ? 48 : 76;
        VolumeSlider.Margin = new Thickness(0, 0, compact ? 0 : 8, 0);
        if (!_floating) ButtonRow.Margin = new Thickness(compact ? 8 : 14, 17, compact ? 8 : 14, 0);
    }

    // ── 전체화면 떠 있는 컨트롤 ──────────────────────────────────────────────

    private bool _floating;

    /// <summary>
    /// 컨트롤 영역을 이 화면에서 떼어 낸다. 전체화면에서 영상 위에 띄우기 위해서다.
    /// 요소 자체를 옮기므로 바인딩 · 타임라인 처리기 · 북마크 메뉴가 그대로 따라간다.
    /// </summary>
    public Border DetachControls()
    {
        LayoutRoot.Children.Remove(ControlsPanel);
        SetFloating(true);
        return ControlsPanel;
    }

    /// <summary>떼어 냈던 컨트롤 영역을 원래 자리(하단)로 되돌린다. 띄운 쪽에서 먼저 놓아야 한다.</summary>
    public void AttachControls()
    {
        SetFloating(false);
        Grid.SetRow(ControlsPanel, 2);
        LayoutRoot.Children.Add(ControlsPanel);
    }

    private void SetFloating(bool floating)
    {
        ClosePopups();
        _floating = floating;
        ControlsPanel.Height = floating ? 170 : 76;
        ControlsPanel.Background = (Brush)FindResource(floating ? "FloatingShade" : "Bg0");
        TimelineRow.Margin = floating ? new Thickness(28, 72, 28, 0) : default;
        ButtonRow.Margin = floating ? new Thickness(24, 98, 24, 0) : new Thickness(14, 17, 14, 0);
        ApplyDensity();
        FloatingNote.Visibility = floating ? Visibility.Visible : Visibility.Collapsed;
    }

    internal Border Controls => ControlsPanel;

    // ── 타임라인 (FR-202) ────────────────────────────────────────────────────
    //
    // 트랙이든 썸이든 누른 곳으로 바로 이동하고, 누른 채 끌면 따라간다. 드래그는 슬라이더가
    // 마우스를 직접 잡아서 처리한다 — WPF 기본 동작으로는 썸을 잡았을 때만 끌 수 있고,
    // 트랙을 눌러 이동한 뒤에는 끌기가 이어지지 않는다.

    private void OnTimelineDown(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel is not { HasVideo: true } vm) return;

        vm.BeginScrub(ValueAt(e));
        Timeline.CaptureMouse();
        e.Handled = true;   // 썸의 자체 드래그가 따로 시작되지 않게
    }

    private void OnTimelineMove(object sender, MouseEventArgs e)
    {
        if (ViewModel is not { IsScrubbing: true } vm) return;
        vm.UpdateScrub(ValueAt(e));
    }

    private void OnTimelineUp(object sender, MouseButtonEventArgs e)
    {
        // 캡처 여부가 아니라 스크럽 상태로 판단한다. 캡처를 얻지 못했더라도 떼면 반드시 끝나야 한다 —
        // 끝나지 않으면 타임라인이 재생 위치를 따라가지 않는다.
        if (ViewModel is not { IsScrubbing: true } vm) return;
        vm.EndScrub(ValueAt(e));
        Timeline.ReleaseMouseCapture();          // → LostMouseCapture 가 뒤따른다 (이미 끝났으므로 무동작)
        e.Handled = true;
    }

    /// <summary>창 밖으로 끌고 나가 캡처를 잃는 등, 뗌 없이 끝난 경우.</summary>
    private void OnTimelineCaptureLost(object sender, MouseEventArgs e)
    {
        if (ViewModel is { IsScrubbing: true } vm) vm.EndScrub(vm.TimelinePosition);
    }

    /// <summary>
    /// 마우스 위치의 타임라인 값(초). 트랙 폭에서 직접 비율을 계산한다.
    /// <para>
    /// ★ <c>Track.ValueFromPoint</c> 를 쓰면 안 된다. 그 메서드는 절대 위치가 아니라
    /// "썸의 현재 중심에서 떨어진 거리" 로 계산하는데, 썸 중심은 <b>마지막 레이아웃 시점</b>의 위치다.
    /// 재생 중에는 값이 30Hz 로 바뀌어 썸 위치가 한 박자 늦으므로 오차가 생기고, 누름 직후
    /// 캡처로 생기는 이동 이벤트에서 한 번 더 누적된다. 재생 중 40% 를 눌렀는데 20% 로 간
    /// 원인이었다(일시정지 중에는 값이 멈춰 있어 드러나지 않았다).
    /// </para>
    /// </summary>
    private double ValueAt(MouseEventArgs e)
    {
        if (Timeline.Template.FindName("PART_Track", Timeline) is not Track track || track.ActualWidth <= 0)
            return Timeline.Value;

        // 썸 반지름만큼은 양 끝에서 비워 둔다 — 썸 중심이 최소 · 최대 값에 닿는 지점
        var thumb = track.Thumb?.ActualWidth ?? 0;
        var usable = track.ActualWidth - thumb;
        var x = (TestPointer?.Invoke(track) ?? e.GetPosition(track)).X - thumb / 2;
        var ratio = usable > 0 ? Math.Clamp(x / usable, 0, 1) : 0;

        return Timeline.Minimum + ratio * (Timeline.Maximum - Timeline.Minimum);
    }
}

/// <summary>두 수가 같은가. 지금 배속과 같은 프리셋을 표시한다.</summary>
public sealed class SameNumberConverter : IMultiValueConverter
{
    /// <summary>XAML 트리거에서 비교할 값. <c>Tag</c> 는 object 라 문자열 "True" 와는 같지 않다.</summary>
    public static readonly object True = true;

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
        => values is [double a, double b] && Math.Abs(a - b) < 0.001;

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
