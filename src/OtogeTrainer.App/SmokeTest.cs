using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OtogeTrainer.App.Player;
using OtogeTrainer.Core.Playback;

namespace OtogeTrainer.App;

/// <summary>
/// 종단 자동 검증. 실제 창 · 실제 엔진 · 임시 DB 로 사용자 시나리오를 처음부터 끝까지 돈다.
/// <para><c>OtogeTrainer.exe --smoketest player|library [--real-input] [영상]</c></para>
/// <para>
/// 보통은 <c>tools/smoketest.ps1</c> 로 돌린다. 두 묶음을 <b>화면에 보이지 않는 데스크톱</b>에서 동시에
/// 돌리므로 PC 를 쓰는 중에도 방해하지 않는다. <c>--real-input</c> 은 실제 커서를 움직이고 클릭하므로
/// 화면을 비우고 돌려야 한다.
/// </para>
/// <para>
/// 단위 테스트는 각 층을 따로 본다. 여기서는 층 사이의 배선 — "저장한 게 정말 다시 열 때
/// 복원되는가", "영상을 클릭한 뒤에도 ESC 가 먹는가" — 를 본다. M0 에서 결함은 전부 이
/// 틈에서 나왔다.
/// </para>
/// </summary>
internal sealed partial class SmokeTest(MainWindow window, ShellViewModel shell, AppPaths paths, string clip, bool realInput, string logPath)
{
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const int WM_XBUTTONDOWN = 0x020B;
    private const int WM_XBUTTONUP = 0x020C;

    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_NOACTIVATE = 3;

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint { public int X, Y; }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint point);

    // 떠 있는 컨트롤 창의 "활성화되지 않음" 은 PostMessage 로는 확인할 수 없다(WM_MOUSEACTIVATE 가 안 생김).
    // 실제 마우스 입력으로 누른다.
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;

    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(CursorPoint point);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr hwnd, out int processId);

    /// <summary>
    /// 실제 마우스로 누른다. <b>그 지점의 창이 이 앱이 아니면 누르지 않고 false</b> —
    /// 다른 프로그램(게임 등)이 앞에 있을 때 그 프로그램을 클릭하면 안 된다.
    /// </summary>
    private static async Task<bool> RealClick(FrameworkElement element, double xRatio = 0.5)
    {
        var p = element.PointToScreen(new Point(element.ActualWidth * xRatio, element.ActualHeight / 2));
        GetWindowThreadProcessId(WindowFromPoint(new CursorPoint { X = (int)p.X, Y = (int)p.Y }), out var owner);
        if (owner != Environment.ProcessId) return false;

        SetCursorPos((int)p.X, (int)p.Y);
        await Task.Delay(60);
        mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
        await Task.Delay(40);
        mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
        await Task.Delay(250);
        return true;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private readonly PlayerViewModel player = shell.Player;
    private readonly IMediaEngine engine = shell.Player.Engine;
    private int _failures;

    /// <summary>실제 커서 · 클릭을 쓰는가. 아니면(기본) 소리도 내지 않는다.</summary>
    public static bool UsesRealInput(string[] args) => args.Contains("--real-input");

    public static async Task<int> RunAsync(MainWindow window, ShellViewModel shell, AppPaths paths, string[] args)
    {
        var i = Array.IndexOf(args, "--smoketest");
        var suite = i + 1 < args.Length ? args[i + 1] : "";
        var logPath = Path.Combine(AppContext.BaseDirectory, $"smoketest-{suite}.log");
        File.Delete(logPath);

        var clip = args.Skip(i + 2).FirstOrDefault(a => !a.StartsWith("--") && File.Exists(a)) ?? FindAsset("frametest_60_cfr.mp4");
        if (clip is null)
        {
            File.WriteAllText(logPath, "검증 클립이 없습니다. bash tools/make-test-clips.sh 를 먼저 실행하세요.\n", Encoding.UTF8);
            return 2;
        }

        var test = new SmokeTest(window, shell, paths, clip, UsesRealInput(args), logPath);
        Func<Task>? body = suite switch
        {
            "player" => test.PlayerSuiteAsync,
            "library" => test.LibrarySuiteAsync,
            _ => null,
        };
        if (body is null)
        {
            Console.WriteLine("--smoketest 뒤에 player 또는 library 를 적으세요.");
            return 2;
        }
        return await test.RunSuiteAsync(suite, body);
    }

    private async Task<int> RunSuiteAsync(string suite, Func<Task> body)
    {
        Emit($"═══ 종단 검증 [{suite}]  {DateTime.Now:yyyy-MM-dd HH:mm:ss}  {(realInput ? "실제 입력" : "입력 흉내")}");
        try
        {
            await WaitUntil(() => window.IsLoaded);
            await body();
            await ClosingAsync();
        }
        catch (Exception ex)
        {
            _failures++;
            Emit($"예외: {ex}");
        }

        Emit("");
        Emit(_failures == 0 ? $"═══ [{suite}] 전체 통과" : $"═══ [{suite}] 실패 {_failures}건");
        return _failures == 0 ? 0 : 1;
    }

    /// <summary>라이브러리 화면에서 창 닫기.</summary>
    private async Task ClosingAsync()
    {
        if (shell.IsPlayerScreen) await shell.BackToLibraryAsync();

        // ── 10. 창 닫기 ─────────────────────────────────────────────────
        // 라이브러리 화면에서 닫으면 저장할 것이 없어 종료 저장이 동기로 끝난다. 그 경로에서
        // Closing 도중 Close() 를 다시 불러 예외가 났었다(수동 사용 중 발견).
        Emit("");
        Emit("10. 창 닫기");
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;   // 닫혀도 검증은 계속
        var crashLog = Path.Combine(paths.LogDirectory, $"crash-{DateTime.Now:yyyyMMdd}.log");
        var crashBefore = File.Exists(crashLog) ? new FileInfo(crashLog).Length : 0;

        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Close();
        await WaitUntil(() => closed, 3000);
        await Task.Delay(300);

        var crashAfter = File.Exists(crashLog) ? new FileInfo(crashLog).Length : 0;
        Check(closed && window.TestShutdownSaved, "라이브러리 화면에서 창이 닫힘");
        Check(crashAfter == crashBefore, "닫는 중 예외 없음",
              crashAfter == crashBefore ? "" : File.ReadAllLines(crashLog).FirstOrDefault(l => l.Contains("Exception")) ?? "");
    }

    // ── 보조 ─────────────────────────────────────────────────────────────────

    /// <summary>한 줄씩 바로 파일에 쓴다. 도중에 멈춰도 어디까지 갔는지 남는다.</summary>
    private void Emit(string line)
    {
        Console.WriteLine(line);
        File.AppendAllText(logPath, line + Environment.NewLine, Encoding.UTF8);
    }

    private void Check(bool ok, string label, string detail = "")
    {
        if (!ok) _failures++;
        Emit($"  {(ok ? "✓" : "✗")} {label,-46} {detail}");
    }

    private static async Task<bool> WaitUntil(Func<bool> condition, int timeoutMs = 4000)
    {
        for (var waited = 0; waited < timeoutMs; waited += 25)
        {
            if (condition()) return true;
            await Task.Delay(25);
        }
        return condition();
    }

    private async Task SeekAndSettle(double seconds)
    {
        engine.SeekAbsolute(TimeSpan.FromSeconds(seconds));
        await WaitUntil(() => Math.Abs(engine.Position.TotalSeconds - seconds) < 0.001);
        await Task.Delay(120);
    }

    private async Task Press(Key key)
    {
        var source = PresentationSource.FromVisual(window)!;
        foreach (var evt in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.PreviewKeyUpEvent })
        {
            window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = evt });
            await Task.Delay(40);
        }
        await Task.Delay(120);
    }

    /// <summary>
    /// 커서를 움직이지 않고 타임라인에 마우스 이벤트를 일으킨다. 이벤트는 실제와 같은 경로(터널링 · 클래스
    /// 처리기)로 돌고, WPF 가 실제 커서에서 읽는 좌표만 정해 준 값으로 바뀐다.
    /// 보이지 않는 데스크톱에서는 마우스 캡처를 얻을 수 없어, 캡처는 <c>--real-input</c> 에서만 검증된다.
    /// </summary>
    private void RaiseTimelineMouse(int msg, FrameworkElement target, double xRatio)
    {
        window.TimelinePointer = relativeTo => target.TranslatePoint(
            new Point(target.ActualWidth * xRatio, target.ActualHeight / 2), (UIElement)relativeTo);

        var track = (Track)window.Timeline.Template.FindName("PART_Track", window.Timeline);
        track.RaiseEvent(msg switch
        {
            WM_MOUSEMOVE => new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
                { RoutedEvent = Mouse.PreviewMouseMoveEvent },
            WM_LBUTTONDOWN => new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseDownEvent },
            WM_LBUTTONUP => new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseUpEvent },
            _ => throw new ArgumentOutOfRangeException(nameof(msg)),
        });
    }

    /// <summary>창을 클릭하기 직전에 Windows 가 묻는 것과 같은 질문을 한다: 활성화해도 되는가.</summary>
    private static bool AsksNotToActivate(Window target)
        => SendMessage(new WindowInteropHelper(target).Handle, WM_MOUSEACTIVATE, IntPtr.Zero, IntPtr.Zero) == MA_NOACTIVATE;

    /// <summary>버튼을 누른다. 누름 이벤트(포커스를 가져가려 하는 단계)를 먼저 일으킨 뒤 클릭한다.</summary>
    private static async Task PressButton(ButtonBase button)
    {
        button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Mouse.MouseDownEvent });
        button.ReleaseMouseCapture();
        var peer = UIElementAutomationPeer.CreatePeerForElement(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        await Task.Delay(250);
    }

    /// <summary>
    /// 창의 WPF 부분을 PNG 로 남긴다. 배치가 깨졌는지 눈으로 보기 위한 것.
    /// 영상 영역은 네이티브 창이라 찍히지 않고 검게 나온다.
    /// </summary>
    private static void Capture(Window window, string fileName)
    {
        // 창 내용(Content)이 아니라 창 템플릿의 최상위를 찍는다. 내용에 Margin 이 있으면
        // 그만큼 밀려서 오른쪽 · 아래가 잘려 찍힌다.
        if (VisualTreeHelper.GetChildrenCount(window) == 0
            || VisualTreeHelper.GetChild(window, 0) is not FrameworkElement root) return;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bitmap = new RenderTargetBitmap(
            (int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        // 창 배경은 창 자신에 칠해져 있어 내용만 찍으면 투명(=흰색)으로 나온다. 배경을 먼저 깐다.
        var backdrop = new DrawingVisual();
        using (var dc = backdrop.RenderOpen())
            dc.DrawRectangle(window.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        bitmap.Render(backdrop);
        bitmap.Render(root);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(AppContext.BaseDirectory, fileName));
        encoder.Save(stream);
    }

    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);

    /// <summary>
    /// 화면에 합성된 이 창만(다른 창은 찍히지 않는다) PNG 로 남기고, 제목 줄에서 거의 흰 픽셀의 비율을 돌려준다.
    /// 보이지 않는 데스크톱에는 합성된 그림이 없어 <c>-RealInput</c> 에서만 쓸 수 있다.
    /// </summary>
    private double CaptureOnScreen(string fileName)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var dpi = VisualTreeHelper.GetDpi(window);
        var (width, height) = ((int)(window.ActualWidth * dpi.DpiScaleX), (int)(window.ActualHeight * dpi.DpiScaleY));
        var screen = GetDC(IntPtr.Zero);
        var dc = CreateCompatibleDC(screen);
        var handle = CreateCompatibleBitmap(screen, width, height);
        var previous = SelectObject(dc, handle);
        BitmapSource image;
        try
        {
            PrintWindow(hwnd, dc, 2);   // PW_RENDERFULLCONTENT
            SelectObject(dc, previous);
            image = new FormatConvertedBitmap(
                Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()),
                PixelFormats.Bgr32, null, 0);
        }
        finally
        {
            DeleteObject(handle);
            DeleteDC(dc);
            _ = ReleaseDC(IntPtr.Zero, screen);
        }

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using (var stream = File.Create(Path.Combine(AppContext.BaseDirectory, fileName))) encoder.Save(stream);

        var inset = (int)(12 * dpi.DpiScaleX);
        var bar = new Int32Rect(inset, inset, width - 2 * inset, (int)(24 * dpi.DpiScaleY));
        var pixels = new byte[bar.Width * bar.Height * 4];
        image.CopyPixels(bar, pixels, bar.Width * 4, 0);
        var white = 0;
        for (var i = 0; i < pixels.Length; i += 4)
            if (pixels[i] > 200 && pixels[i + 1] > 200 && pixels[i + 2] > 200) white++;
        return white * 4.0 / pixels.Length;
    }

    /// <summary>창 크기를 바꾼 뒤에도 제목 줄이 어둡게 그려져 있는지 진짜 화면에서 본다.</summary>
    private void CheckTitleBarOnScreen(string when, string fileName)
    {
        if (!realInput) return;
        var white = CaptureOnScreen(fileName);
        Check(white < 0.15, $"진짜 화면의 제목 줄: {when}", $"흰 픽셀 {white:P1}");
    }

    /// <summary>조절 창(Popup)처럼 창이 아닌 요소를 PNG 로 남긴다.</summary>
    private static void CaptureElement(FrameworkElement element, string fileName)
    {
        var dpi = VisualTreeHelper.GetDpi(element);
        var bitmap = new RenderTargetBitmap(
            (int)(element.ActualWidth * dpi.DpiScaleX), (int)(element.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(AppContext.BaseDirectory, fileName));
        encoder.Save(stream);
    }

    private static string? FindAsset(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "tests", "assets", fileName);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }
}
