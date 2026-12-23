using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using OtogeTrainer.App.Player;
using OtogeTrainer.Input;
using OtogeTrainer.Playback;

namespace OtogeTrainer.App;

public partial class MainWindow : Window
{
    private readonly ShellViewModel _shell;
    private readonly VideoSurfaceHost _surface;
    private readonly WindowInputGuard _guard;
    private bool _shutdownSaved;

    // 전체화면 들어가기 직전의 창 모양. 나올 때 되돌린다.
    private WindowState _restoreState;
    private WindowStyle _restoreStyle;
    private ResizeMode _restoreResize;

    // 전체화면에서 영상 위에 떠 있는 바. 아래가 조작부, 위가 제목 줄. 처음 전체화면에 들어갈 때 만든다.
    private FloatingControlsWindow? _floating;
    private FloatingControlsWindow? _floatingTop;
    private bool _controlsFloating;

    public MainWindow(ShellViewModel shell, VideoSurfaceHost surface)
    {
        InitializeComponent();
        WindowTheme.UseDark(this);
        WindowChrome.SetWindowChrome(this, CreateChrome());
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        DataContext = _shell = shell;
        _surface = surface;
        PlayerView.AttachSurface(surface);

        // ── 재생 중 단축키 차단 (SPEC §6 / M0-6 에서 검증한 가드 그대로) ──────────
        _guard = new WindowInputGuard(this, isPlaying: () => _shell.IsPlaying, playbackKeysActive: () => _shell.IsPlayerScreen);
        _guard.EscapePressed += () => _shell.Player.Pause();
        _guard.IdleEscapePressed += () => { if (_shell.IsLibraryScreen) _shell.Library.ClearSelection(); };
        _guard.ShortcutHandler = _shell.HandleShortcut;
        _guard.KeyMap = _shell.KeyMap;                                          // D-8
        _guard.PlaybackActionHandler = _shell.HandlePlaybackAction;

        // 재생 상태나 화면이 바뀌면 포커스 억제를 다시 계산한다.
        _shell.Player.PropertyChanged += OnStateChanged;
        _shell.PropertyChanged += OnStateChanged;
        _shell.Library.PropertyChanged += OnStateChanged;

        // ── 영상 위 마우스는 아무 동작도 하지 않는다 (D-8). ────────────────────────
        // 마우스를 쓰는 리듬게임을 따라 치다가 영상을 건드려도 재생이 흔들리면 안 된다.
        // 다만 영상을 클릭한 뒤에도 키보드 포커스는 이 창에 남아야 한다 — 놓치면 ESC 도,
        // 재생 중 동작 키도 먹지 않는다.
        surface.PointerPressed += (_, _) => Keyboard.Focus(this);

        Deactivated += (_, _) =>
        {
            _shell.Player.Pause();                                                // FR-507
            PlayerView.ClosePopups();                                             // Popup 은 다른 프로그램 위에도 남는다
        };

        // Popup 은 창을 따라 움직이지 않는다
        LocationChanged += (_, _) => PlayerView.ClosePopups();
        SizeChanged += (_, _) => PlayerView.ClosePopups();
        SizeChanged += (_, _) => FitContent();
        Root.SizeChanged += (_, _) => FitContent();   // 템플릿 여백은 창 크기와 따로 바뀐다
        StateChanged += (_, _) => FitContent();

        // 창이 아니라 앱 단위로 본다 — 앱 안의 대화상자를 닫을 때마다 폴더를 다시 읽지 않게
        Application.Current.Activated += (_, _) => _shell.OnAppActivated();
        Application.Current.Deactivated += (_, _) => _shell.OnAppDeactivated();

        DragOver += OnDragOver;
        Drop += OnDrop;
        Closing += OnClosing;
        Loaded += async (_, _) =>
        {
            ApplyGuard();
            await _shell.StartAsync();
        };
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlayerViewModel.IsPlaying) or nameof(ShellViewModel.Screen))
        {
            ApplyGuard();
            if (_shell.IsPlaying || !_shell.IsPlayerScreen) PlayerView.ClosePopups();
            UpdateFloatingControls();
        }

        if (e.PropertyName is nameof(PlayerViewModel.Palette) or nameof(Library.LibraryViewModel.HeroPalette) or nameof(ShellViewModel.Screen))
            ApplyPalette();

        if (e.PropertyName == nameof(ShellViewModel.IsFullscreen))
        {
            ApplyFullscreen(_shell.IsFullscreen);
            UpdateFloatingControls();
        }
    }

    /// <summary>강조색을 지금 보는 영상의 색으로. 재생 화면은 그 영상, 라이브러리는 맨 위의 큰 영상을 따른다. (D-12)</summary>
    private void ApplyPalette()
    {
        var palette = _shell.IsPlayerScreen ? _shell.Player.Palette : _shell.Library.HeroPalette;
        foreach (var (key, color) in new[] { ("Accent", palette.Accent), ("Tint", palette.Tint) })
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            Application.Current.Resources[key] = brush;
        }
    }

    // ── 직접 그리는 제목 줄 ──────────────────────────────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public int Flags; }

    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

    /// <summary>
    /// 위쪽 제목 줄만 없애고 좌우 · 아래의 창 테두리는 Windows 것을 그대로 둔다.
    /// ★ 테두리까지 없애면 크기 조절 자리가 창 안쪽으로 들어온다. 그 자리는 영상(네이티브 창)이 덮고 있어
    /// 잡히지 않고, 잡히게 만들면 영상 위 마우스가 창을 움직이게 된다 (D-8 위반).
    /// </summary>
    private static WindowChrome CreateChrome() => new()
    {
        CaptionHeight = 44,
        CornerRadius = default,
        GlassFrameThickness = new Thickness(0, 0, 0, 1),
        NonClientFrameEdges = NonClientFrameEdges.Left | NonClientFrameEdges.Right | NonClientFrameEdges.Bottom,
        UseAeroCaptionButtons = false,
    };

    /// <summary>
    /// 내용을 Windows 가 실제로 내준 안쪽 영역에 맞춘다.
    /// <para>
    /// <see cref="WindowChrome"/> 은 남겨 둔 테두리만큼 템플릿에 음수 여백을 넣어, 내용이 안쪽 영역보다
    /// 사방으로 커지고 왼쪽 위로 밀린다. 또 최대화한 창은 화면 밖으로 몇 픽셀씩 나간다.
    /// </para>
    /// </summary>
    private void FitContent()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || WindowState == WindowState.Minimized || !GetClientRect(hwnd, out var client)) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        // Root 에 주어진 자리(창 기준). 템플릿 여백 때문에 (0, 0) 에서 시작하지 않는다
        if (VisualTreeHelper.GetParent(Root) is not Visual parent) return;
        var slot = parent.TransformToAncestor(this).TransformBounds(LayoutInformation.GetLayoutSlot(Root));
        var margin = new Thickness(
            -slot.Left, -slot.Top,
            slot.Right - client.Right / dpi.DpiScaleX,
            slot.Bottom - client.Bottom / dpi.DpiScaleY);

        var origin = new NativePoint();
        var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (WindowState == WindowState.Maximized && WindowStyle != WindowStyle.None
            && ClientToScreen(hwnd, ref origin) && GetMonitorInfoW(MonitorFromWindow(hwnd, 2), ref monitor))
        {
            margin.Left += Math.Max(0, monitor.Work.Left - origin.X) / dpi.DpiScaleX;
            margin.Top += Math.Max(0, monitor.Work.Top - origin.Y) / dpi.DpiScaleY;
            margin.Right += Math.Max(0, origin.X + client.Right - monitor.Work.Right) / dpi.DpiScaleX;
            margin.Bottom += Math.Max(0, origin.Y + client.Bottom - monitor.Work.Bottom) / dpi.DpiScaleY;
        }
        Root.Margin = margin;
    }

    /// <summary>
    /// 전체화면에서는 컨트롤을 영상 위에 반투명으로 띄우고, <b>재생 중에는 숨긴다</b>.
    /// 일시정지하면(ESC) 다시 나타난다. 창 모드에서는 원래대로 영상 아래에 붙는다.
    /// </summary>
    private void UpdateFloatingControls()
    {
        var fullscreen = _shell.IsFullscreen && _shell.IsPlayerScreen;
        if (fullscreen && !_controlsFloating)
        {
            if (_floating is null) CreateFloatingWindows();
            _floating!.SetControls(PlayerView.DetachControls(), _shell.Player);
            _controlsFloating = true;
        }
        else if (!fullscreen && _controlsFloating)
        {
            _floating!.Hide();
            _floatingTop!.Hide();
            _floating.ClearControls();
            PlayerView.AttachControls();
            _controlsFloating = false;
            return;
        }

        if (_floating is null || _floatingTop is null || !fullscreen) return;

        if (_shell.Player.IsPlaying)
        {
            _floating.Hide();
            _floatingTop.Hide();
        }
        else
        {
            if (!_floating.IsVisible) _floating.Show();
            if (!_floatingTop.IsVisible) _floatingTop.Show();
            // 최대화 직후에는 창 크기가 아직 확정되지 않았다. 배치가 끝난 뒤 자리를 잡는다
            Dispatcher.BeginInvoke(PlaceFloatingControls, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void CreateFloatingWindows()
    {
        _floating = new FloatingControlsWindow(this);
        _floatingTop = new FloatingControlsWindow(this);
        _floatingTop.SetControls(new System.Windows.Controls.Border
        {
            Height = 88,
            Padding = new Thickness(20, 16, 20, 40),
            Background = new LinearGradientBrush(Color.FromArgb(0xD0, 0, 0, 0), Colors.Transparent, 90),
            Child = new PlayerTopBar(),
        }, _shell.Player);

        foreach (var window in new[] { _floating, _floatingTop }) window.SizeChanged += (_, _) => PlaceFloatingControls();
        SizeChanged += (_, _) => PlaceFloatingControls();
        LocationChanged += (_, _) => PlaceFloatingControls();
    }

    private void PlaceFloatingControls()
    {
        if (_floating is not { IsVisible: true } || PresentationSource.FromVisual(Root) is not { CompositionTarget: { } target })
            return;

        var fromDevice = target.TransformFromDevice;
        var topLeft = fromDevice.Transform(Root.PointToScreen(new Point(0, 0)));
        var bottomRight = fromDevice.Transform(Root.PointToScreen(new Point(Root.ActualWidth, Root.ActualHeight)));
        var area = new Rect(topLeft, bottomRight);
        _floating.Place(area, atTop: false);
        _floatingTop!.Place(area, atTop: true);
    }

    /// <summary>
    /// 테두리 없는 최대화로 작업 표시줄까지 덮는다. (FR-207)
    /// <para>
    /// 이미 최대화된 창에서 테두리만 없애면 작업 표시줄을 덮지 않는다 — WPF 는 최대화할 때의
    /// 창 스타일로 크기를 정하기 때문. 그래서 한 번 Normal 로 돌렸다가 다시 최대화한다.
    /// </para>
    /// </summary>
    private void ApplyFullscreen(bool on)
    {
        var isOn = WindowStyle == WindowStyle.None && WindowState == WindowState.Maximized;
        if (on == isOn) return;

        if (on)
        {
            _restoreState = WindowState;
            _restoreStyle = WindowStyle;
            _restoreResize = ResizeMode;

            WindowState = WindowState.Normal;
            WindowChrome.SetWindowChrome(this, null);
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = _restoreStyle;
            ResizeMode = _restoreResize;
            WindowState = WindowState.Normal;          // 최대화 크기를 새 스타일로 다시 계산하게
            WindowChrome.SetWindowChrome(this, CreateChrome());
            WindowState = _restoreState;
        }

        FitContent();

        // 창 모양이 바뀌어도 키 입력은 계속 이 창이 받아야 한다
        Keyboard.Focus(this);
    }

    private void ApplyGuard()
    {
        if (IsLoaded) _guard.ApplyFocusSuppression(Root);
    }

    // ── 드래그 & 드롭 (FR-101) ───────────────────────────────────────────────

    private static string? FirstVideo(DragEventArgs e)
        => e.Data.GetData(DataFormats.FileDrop) is string[] files ? files.FirstOrDefault(AppPaths.IsVideoFile) : null;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = FirstVideo(e) is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (FirstVideo(e) is { } path)
        {
            Activate();
            await _shell.OpenPathAsync(path);
        }
    }

    // ── 종료 ─────────────────────────────────────────────────────────────────

    /// <summary>창을 닫기 전에 위치와 썸네일을 남긴다. 저장이 끝난 뒤 다시 닫는다.</summary>
    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_shutdownSaved) return;
        e.Cancel = true;

        try { await _shell.ShutdownAsync(); }
        catch (Exception) { /* 무엇이 실패하든 창은 닫혀야 한다. 여기서 새면 닫기가 취소된 채로 남는다 */ }

        _shutdownSaved = true;

        // Closing 이벤트가 끝난 뒤에 다시 닫는다. 라이브러리 화면에서는 저장할 게 없어
        // ShutdownAsync 가 동기로 끝나므로, 여기서 곧바로 Close() 를 부르면 아직 Closing
        // 처리 도중이라 "닫는 중에는 Close 를 호출할 수 없습니다" 예외가 난다.
        _ = Dispatcher.BeginInvoke(Close);
    }

    internal bool TestShutdownSaved => _shutdownSaved;

    // ── 자동 검증용 (--smoketest) ────────────────────────────────────────────

    internal VideoSurfaceHost Surface => _surface;

    internal System.Windows.Controls.Slider Timeline => PlayerView.TimelineSlider;

    internal FloatingControlsWindow? FloatingControls => _floating;

    internal FloatingControlsWindow? FloatingTitle => _floatingTop;

    /// <summary>Windows 가 실제로 내준 안쪽 크기(DIP). 배치가 이보다 크면 오른쪽 · 아래가 잘린다.</summary>
    internal Size ClientSize
    {
        get
        {
            GetClientRect(new WindowInteropHelper(this).Handle, out var rect);
            var dpi = VisualTreeHelper.GetDpi(this);
            return new Size(rect.Right / dpi.DpiScaleX, rect.Bottom / dpi.DpiScaleY);
        }
    }

    internal Size ContentSize => Root.RenderSize;

    /// <summary>안쪽 영역에서 내용이 시작하는 곳. (0, 0) 이어야 한다.</summary>
    internal Point ContentOrigin => Root.TransformToAncestor(this).Transform(new Point(0, 0));

    internal PlayerView PlayerScreen => PlayerView;

    internal Func<IInputElement, Point>? TimelinePointer { set => PlayerView.TestPointer = value; }

    internal System.Windows.Controls.ScrollViewer LibraryList => LibraryView.List;

    internal System.Windows.Controls.Slider VolumeSlider => PlayerView.VolumeSliderControl;

    internal FrameworkElement ControlsPanel => PlayerView.Controls;
}
