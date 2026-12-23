using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Data.Sqlite;
using OtogeTrainer.Core.Playback;
using OtogeTrainer.Data;

namespace OtogeTrainer.App;

internal sealed partial class SmokeTest
{
    /// <summary>플레이어 묶음 — 열기 · 탐색 · 입력 차단 · 전체화면 · 저장과 복원.</summary>
    private async Task PlayerSuiteAsync()
    {
        // ── 1. 열기 ─────────────────────────────────────────────────────
        Emit("");
        Emit("1. 파일 열기 (FR-101)");
        await shell.OpenPathAsync(clip);
        await WaitUntil(() => player.HasVideo);

        Check(shell.IsPlayerScreen, "플레이어 화면으로 전환");
        Check(player.HasVideo && player.ErrorMessage is null, "영상이 열림", player.ErrorMessage ?? "");
        Check(player.IsPaused, "일시정지 상태로 시작 (FR-103)");
        Check(engine.Position == TimeSpan.Zero, "처음 여는 영상은 0초에서", Timecode.Format(engine.Position));

        // ── 2. 조작 ─────────────────────────────────────────────────────
        Emit("");
        Emit("2. 배속 · 오프셋 · 북마크 (FR-203 / FR-401 / FR-322)");
        player.SetSpeed(0.5);
        player.AdjustOffset(33);
        Check(engine.Speed == 0.5, "배속 0.5 적용", $"{engine.Speed}");
        Check(engine.AudioDelayMs == 33 && player.OffsetText == "+33 ms", "오프셋 +33ms 적용", player.OffsetText);

        await SeekAndSettle(12.0);
        player.SaveSlot(1);
        await SeekAndSettle(30.0);
        player.SaveSlot(3);
        await Task.Delay(200);

        Check(player.Slots[0].PositionMs == 12_000, "슬롯 1 = 12.000s", $"{player.Slots[0].PositionMs}");
        Check(player.Slots[2].PositionMs == 30_000, "슬롯 3 = 30.000s", $"{player.Slots[2].PositionMs}");
        Check(!player.Slots[1].IsSet, "슬롯 2 는 비어 있음");

        // ── 3. 탐색 ─────────────────────────────────────────────────────
        Emit("");
        Emit("3. 점프 · 프레임 스텝 (FR-303 / FR-301)");
        player.Jump(+1);
        await WaitUntil(() => Math.Abs(engine.Position.TotalSeconds - 32.5) < 0.001);
        Check(Math.Abs(engine.Position.TotalSeconds - 32.5) < 0.001, "0.5x 에서 → = +2.5s (D-2)", Timecode.Format(engine.Position));

        async Task<long> StepsDelta(double at, int direction, int count, int gapMs, bool jumpFirst)
        {
            await SeekAndSettle(at);
            await Task.Delay(150);
            if (jumpFirst)
            {
                player.Jump(+1);   // 곧바로(0ms) 스텝을 보낸다 — 시크 중 스텝이 버려지던 경로
                at += JumpRules.Amount(engine.Speed).TotalSeconds;
            }
            var before = (long)Math.Round(at * 60);
            for (var i = 0; i < count; i++) { player.StepFrame(direction); if (gapMs > 0) await Task.Delay(gapMs); }
            await WaitUntil(() => engine.FrameNumber == before + direction * count, 4000);
            await Task.Delay(300);   // 더 움직이지 않는지(과잉 스텝)도 본다
            return (engine.FrameNumber ?? -1) - before;
        }

        var d = await StepsDelta(40.0, +1, 1, 0, jumpFirst: true);
        Check(d == 1, "점프 직후 곧바로 스텝 +1", $"Δ{d:+0;-0;0}");
        d = await StepsDelta(50.0, +1, 5, 0, jumpFirst: false);
        Check(d == 5, "정방향 5연속 (간격 0ms)", $"Δ{d:+0;-0;0}");
        d = await StepsDelta(50.0, -1, 5, 0, jumpFirst: false);
        Check(d == -5, "역방향 5연속 (간격 0ms)", $"Δ{d:+0;-0;0}");
        d = await StepsDelta(50.0, -1, 5, 25, jumpFirst: false);
        Check(d == -5, "역방향 5연속 (간격 25ms, 키를 누르고 있는 속도)", $"Δ{d:+0;-0;0}");
        d = await StepsDelta(50.0, -1, 3, 0, jumpFirst: false) ;
        var back = await StepsDelta(50.0 - 3 / 60.0, +1, 3, 0, jumpFirst: false);
        Check(d == -3 && back == 3, "역방향 3 → 정방향 3 왕복", $"Δ{d:+0;-0;0} / Δ{back:+0;-0;0}");

        // ── 4. 입력 가드 ────────────────────────────────────────────────
        Emit("");
        Emit("4. 재생 중 단축키 차단 (FR-501 / FR-504 / D-3)");
        player.TogglePlay();
        await WaitUntil(() => player.IsPlaying);
        Check(player.IsPlaying, "재생 시작");

        await Press(Key.Space);
        await Press(Key.Left);
        await Press(Key.D1);
        Check(player.IsPlaying, "재생 중 Space · ← · 1 무시");

        await Press(Key.Escape);
        await WaitUntil(() => !player.IsPlaying);
        Check(!player.IsPlaying, "ESC 로 일시정지");

        await Press(Key.Escape);
        Check(!player.IsPlaying && shell.IsPlayerScreen, "일시정지 중 ESC 는 아무 일도 없음 (닫히지 않음)");

        await Press(Key.D3);
        await WaitUntil(() => Math.Abs(engine.Position.TotalSeconds - 30.0) < 0.001);
        Check(Math.Abs(engine.Position.TotalSeconds - 30.0) < 0.001, "일시정지 중 3 → 슬롯 3 으로 이동", Timecode.Format(engine.Position));

        // ── 5. 영상 위 마우스 — 아무 동작도 하지 않는다 (D-8) ──────────
        // 마우스를 쓰는 리듬게임을 따라 치다가 영상을 건드려도 재생이 흔들리면 안 된다.
        // "아무 일도 없었다" 가 메시지 유실 때문이 아님을 보이려고, 표면이 누름을 실제로
        // 받았는지(PointerPressed)도 함께 센다.
        Emit("");
        Emit("5. 영상 위 마우스는 아무 동작도 하지 않음 (D-8)");
        var surface = window.Surface.SurfaceHandle;
        var diag = window.Surface.Diagnose();
        Check(diag.EngineWindows.Count > 0 && diag.EngineWindows.All(w => !w.Enabled), "엔진 창 비활성화됨",
              $"{diag.EngineWindows.Count}개");
        Check(diag.PointerReachesSurface, "영상 중앙 입력이 표면으로 옴");

        var presses = 0;
        window.Surface.PointerPressed += (_, _) => presses++;
        var center = (IntPtr)((50 << 16) | 50);

        async Task Post(int msg, IntPtr wParam, IntPtr lParam)
        {
            PostMessage(surface, msg, wParam, lParam);
            await Task.Delay(60);
        }

        // 일시정지 중 — 클릭 · 휠 · 사이드 버튼 · 우클릭 드래그 · 가운데 클릭
        await SeekAndSettle(40.0);
        var frameBefore = engine.FrameNumber;
        await Post(WM_LBUTTONDOWN, IntPtr.Zero, center);
        await Post(WM_LBUTTONUP, IntPtr.Zero, center);
        await Post(WM_MOUSEWHEEL, (IntPtr)(-120 << 16), center);
        await Post(WM_MOUSEWHEEL, (IntPtr)(120 << 16), center);
        await Post(WM_XBUTTONDOWN, (IntPtr)(1 << 16), center);
        await Post(WM_XBUTTONUP, (IntPtr)(1 << 16), center);
        await Post(WM_RBUTTONDOWN, IntPtr.Zero, center);
        await Post(WM_MOUSEMOVE, IntPtr.Zero, (IntPtr)((50 << 16) | 250));
        await Post(WM_RBUTTONUP, IntPtr.Zero, (IntPtr)((50 << 16) | 250));
        await Post(WM_MBUTTONDOWN, IntPtr.Zero, center);
        await Task.Delay(400);

        Check(presses >= 4, "표면이 마우스 누름을 실제로 받음 (대조)", $"{presses}회");
        Check(!player.IsPlaying, "클릭해도 재생되지 않음");
        Check(Math.Abs(engine.Position.TotalSeconds - 40.0) < 0.001 && engine.FrameNumber == frameBefore,
              "휠 · 사이드 버튼 · 우클릭 드래그로 위치가 바뀌지 않음", $"{Timecode.Format(engine.Position)} f#{engine.FrameNumber}");

        // 재생 중 — 클릭해도 멈추지 않고, 클릭 뒤에도 ESC 가 먹어야 한다
        player.TogglePlay();
        await WaitUntil(() => player.IsPlaying);
        await Post(WM_LBUTTONDOWN, IntPtr.Zero, center);
        await Post(WM_LBUTTONUP, IntPtr.Zero, center);
        await Task.Delay(300);
        Check(player.IsPlaying, "재생 중 클릭해도 멈추지 않음");
        Check(Keyboard.FocusedElement is Window, "클릭 후에도 키보드 포커스가 창에 있음",
              Keyboard.FocusedElement?.GetType().Name ?? "null");
        await Press(Key.Escape);
        await WaitUntil(() => !player.IsPlaying);
        Check(!player.IsPlaying, "클릭 후 ESC 로 일시정지");

        // ── 5-2. 재생 중 동작 키 (기본 F1 ~ F7) ─────────────────────────
        Emit("");
        Emit("5-2. 재생 중 동작 키 (D-8)");

        player.TogglePlay();
        await WaitUntil(() => player.IsPlaying);
        await Press(Key.F5);
        await WaitUntil(() => !player.IsPlaying);
        Check(!player.IsPlaying, "재생 중 F5 → 일시정지");
        await Press(Key.F5);
        await WaitUntil(() => player.IsPlaying);
        Check(player.IsPlaying, "일시정지 중 F5 → 재생");

        var playingAt = engine.Position.TotalSeconds;
        await Press(Key.F1);
        await WaitUntil(() => engine.Position.TotalSeconds < playingAt - 1.5, 2000);
        Check(engine.Position.TotalSeconds < playingAt - 1.5 && player.IsPlaying,
              "재생 중 F1 → 뒤로 점프하고 계속 재생", $"{playingAt:0.00}s → {engine.Position.TotalSeconds:0.00}s");

        var playingFrame = engine.FrameNumber ?? 0;
        await Press(Key.F2);
        await WaitUntil(() => !player.IsPlaying, 2000);
        await Task.Delay(400);
        Check(!player.IsPlaying && engine.FrameNumber < playingFrame + 30,
              "재생 중 F2 → 프레임 뒤로 (일시정지됨)", $"f#{engine.FrameNumber}");

        await SeekAndSettle(40.0);
        await Press(Key.F6);
        await WaitUntil(() => Math.Abs(engine.Position.TotalSeconds - 30.0) < 0.001);
        Check(Math.Abs(engine.Position.TotalSeconds - 30.0) < 0.001, "F6 → 이전 북마크(30s)", Timecode.Format(engine.Position));
        await Press(Key.F6);
        await WaitUntil(() => Math.Abs(engine.Position.TotalSeconds - 12.0) < 0.001);
        Check(Math.Abs(engine.Position.TotalSeconds - 12.0) < 0.001, "F6 → 그 앞 북마크(12s)", Timecode.Format(engine.Position));
        await Press(Key.F7);
        await WaitUntil(() => Math.Abs(engine.Position.TotalSeconds - 30.0) < 0.001);
        Check(Math.Abs(engine.Position.TotalSeconds - 30.0) < 0.001, "F7 → 다음 북마크(30s)", Timecode.Format(engine.Position));

        var f3Before = engine.FrameNumber ?? 0;
        await Press(Key.F3);
        await WaitUntil(() => engine.FrameNumber == f3Before + 1);
        await Press(Key.F4);
        await WaitUntil(() => Math.Abs(engine.Position.TotalSeconds - (30.0 + 1 / 60.0 + 2.5)) < 0.01);
        Check(engine.FrameNumber is not null && Math.Abs(engine.Position.TotalSeconds - (30.0 + 1 / 60.0 + 2.5)) < 0.01,
              "F3 프레임 앞 → F4 앞으로 점프", Timecode.Format(engine.Position));

        // 재생 중 동작 키가 아닌 F키는 여전히 막힌다
        player.TogglePlay();
        await WaitUntil(() => player.IsPlaying);
        await Press(Key.F8);
        await Press(Key.F9);
        Check(player.IsPlaying, "지정되지 않은 F8 · F9 는 재생 중 무시");
        player.Pause();
        await WaitUntil(() => !player.IsPlaying);

        // ── 5-3. 키 바꾸기 · 저장 ───────────────────────────────────────
        Emit("");
        Emit("5-3. 설정에서 키 바꾸기 · 저장");

        // 설정 창의 키 입력 대기를 실제 키 이벤트로 거친다
        var settingsVm = new Settings.SettingsViewModel(shell.KeyMap, shell.OffsetPresets);
        var settingsWindow = new Settings.SettingsWindow(settingsVm) { Owner = window };
        settingsWindow.Show();
        await Task.Delay(300);
        var settingsSource = PresentationSource.FromVisual(settingsWindow)!;

        async Task PressIn(Window target, PresentationSource src, Key key)
        {
            foreach (var evt in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.PreviewKeyUpEvent })
            {
                target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, src, Environment.TickCount, key) { RoutedEvent = evt });
                await Task.Delay(40);
            }
        }

        var toggleRow = settingsVm.Bindings.First(b => b.Action == Input.PlaybackAction.TogglePlay);
        settingsVm.StartCaptureCommand.Execute(toggleRow);
        await PressIn(settingsWindow, settingsSource, Key.Escape);
        Check(!settingsVm.IsCapturing && shell.KeyMap[Input.PlaybackAction.TogglePlay] == Key.F5,
              "입력 대기 중 ESC → 취소, 키 그대로");

        settingsVm.StartCaptureCommand.Execute(toggleRow);
        await PressIn(settingsWindow, settingsSource, Key.P);
        Check(shell.KeyMap[Input.PlaybackAction.TogglePlay] == Key.P && toggleRow.KeyDisplay == "P",
              "입력 대기 중 P → 재생/일시정지 = P", toggleRow.KeyDisplay);
        await Task.Delay(200);
        Capture(settingsWindow, "m1-settings.png");

        settingsVm.StartCaptureCommand.Execute(toggleRow);
        await PressIn(settingsWindow, settingsSource, Key.F1);
        Check(shell.KeyMap[Input.PlaybackAction.TogglePlay] == Key.F1
              && shell.KeyMap[Input.PlaybackAction.JumpBack] == Key.P,
              "이미 쓰던 F1 → 뒤로 점프와 맞바꿈", settingsVm.Notice ?? "");

        settingsWindow.Close();
        await Task.Delay(200);

        player.TogglePlay();
        await WaitUntil(() => player.IsPlaying);
        await Press(Key.F5);
        await Task.Delay(300);
        Check(player.IsPlaying, "옛 키 F5 는 이제 재생 중 무시");
        await Press(Key.F1);
        await WaitUntil(() => !player.IsPlaying);
        Check(!player.IsPlaying, "새 키 F1 로 일시정지");

        var reloaded = new Settings.SettingsStore(paths.SettingsPath).Load(out var settingsError).KeyMap;
        Check(settingsError is null
              && reloaded[Input.PlaybackAction.TogglePlay] == Key.F1
              && reloaded[Input.PlaybackAction.JumpBack] == Key.P,
              "settings.json 에 저장되어 다시 읽힘", settingsError ?? "");

        shell.KeyMap.ResetToDefaults();
        reloaded = new Settings.SettingsStore(paths.SettingsPath).Load(out _).KeyMap;
        Check(reloaded[Input.PlaybackAction.TogglePlay] == Key.F5, "기본값으로 되돌리기도 저장됨");

        await SeekAndSettle(32.5);

        // ── 5-4. 타임라인 클릭 · 드래그 (FR-202) ────────────────────────
        // 창에 실제 마우스 메시지를 보낸다. WPF 의 슬라이더 · 썸 · 마우스 캡처가 전부 실제 경로로 돈다.
        Emit("");
        Emit("5-4. 타임라인 클릭 · 드래그 (FR-202)");
        var mainHwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        var timeline = window.Timeline;
        var duration = engine.Duration!.Value.TotalSeconds;

        IntPtr TimelinePoint(double fraction)
        {
            var dip = timeline.TranslatePoint(new Point(timeline.ActualWidth * fraction, timeline.ActualHeight / 2), window);
            var scale = VisualTreeHelper.GetDpi(window);
            var x = (int)Math.Round(dip.X * scale.DpiScaleX);
            var y = (int)Math.Round(dip.Y * scale.DpiScaleY);
            return (IntPtr)((y << 16) | (x & 0xFFFF));
        }

        // WPF 는 마우스 이동 메시지는 메시지의 좌표를 쓰지만, 버튼 메시지에서는 실제 커서 위치를
        // 읽는다. 메시지만 보내면 사용자의 커서가 있는 곳을 누른 것으로 처리된다(처음 이 테스트가
        // 75% 클릭을 120s 로 판정한 원인). 커서를 실제로 그 자리에 옮긴 뒤 메시지를 보낸다.
        // 클릭 자체는 이 창에만 보내므로 다른 프로그램을 누를 위험은 없다.
        //
        // 실제 입력을 쓰지 않는 기본 모드에서는 커서를 옮기지 않고, 같은 WPF 이벤트를 위치만 정해 일으킨다.
        CursorPoint cursorBefore = default;
        if (realInput) GetCursorPos(out cursorBefore);

        async Task Mouse(int msg, double fraction, bool leftDown)
        {
            if (realInput)
            {
                var screen = timeline.PointToScreen(new Point(timeline.ActualWidth * fraction, timeline.ActualHeight / 2));
                SetCursorPos((int)Math.Round(screen.X), (int)Math.Round(screen.Y));
                PostMessage(mainHwnd, msg, (IntPtr)(leftDown ? 1 : 0), TimelinePoint(fraction));
            }
            else
            {
                RaiseTimelineMouse(msg, timeline, fraction);
            }
            await Task.Delay(80);
        }

        // 썸(현재 위치)에서 먼 곳을 클릭해야 트랙 클릭 경로를 탄다
        await SeekAndSettle(10.0);
        await Task.Delay(200);
        var expectedClick = duration * 0.75;
        await Mouse(WM_MOUSEMOVE, 0.75, false);
        await Mouse(WM_LBUTTONDOWN, 0.75, true);
        await Mouse(WM_LBUTTONUP, 0.75, false);
        await WaitUntil(() => Math.Abs(engine.Position.TotalSeconds - expectedClick) < 3, 2000);
        await Task.Delay(300);
        Check(Math.Abs(engine.Position.TotalSeconds - expectedClick) < 3,
              "일시정지 중 트랙 75% 지점 클릭 → 그 위치로 이동",
              $"기대 ≈{expectedClick:0.0}s · 실제 {engine.Position.TotalSeconds:0.0}s");

        // 트랙 아무 데서나 눌러 끌고 가서 놓기
        await SeekAndSettle(10.0);
        await Task.Delay(200);
        var expectedDrag = duration * 0.5;
        await Mouse(WM_MOUSEMOVE, 0.25, false);
        await Mouse(WM_LBUTTONDOWN, 0.25, true);
        foreach (var f in new[] { 0.3, 0.35, 0.4, 0.45, 0.5 }) await Mouse(WM_MOUSEMOVE, f, true);
        var duringDrag = engine.Position.TotalSeconds;
        await Mouse(WM_LBUTTONUP, 0.5, false);
        await WaitUntil(() => Math.Abs(engine.Position.TotalSeconds - expectedDrag) < 3, 2000);
        await Task.Delay(300);
        Check(Math.Abs(engine.Position.TotalSeconds - expectedDrag) < 3,
              "25% 에서 눌러 50% 까지 끌고 놓기 → 50% 위치",
              $"기대 ≈{expectedDrag:0.0}s · 실제 {engine.Position.TotalSeconds:0.0}s");
        // 누른 곳은 25%(≈30s). 그보다 나아가야 따라온 것이다
        Check(duringDrag > duration * 0.3, "끄는 도중에도 영상이 따라옴", $"드래그 중 {duringDrag:0.0}s");
        Check(!player.IsScrubbing, "놓으면 끌기 상태가 풀림");

        // 재생 중에도
        player.TogglePlay();
        await WaitUntil(() => player.IsPlaying);
        var expectedPlaying = duration * 0.4;
        await Mouse(WM_MOUSEMOVE, 0.4, false);
        await Mouse(WM_LBUTTONDOWN, 0.4, true);
        await Mouse(WM_LBUTTONUP, 0.4, false);
        await Task.Delay(500);
        Check(Math.Abs(engine.Position.TotalSeconds - expectedPlaying) < 3 && player.IsPlaying,
              "재생 중 40% 지점 클릭 → 이동하고 계속 재생",
              $"기대 ≈{expectedPlaying:0.0}s · 실제 {engine.Position.TotalSeconds:0.0}s");
        Check(Keyboard.FocusedElement is Window, "타임라인을 만진 뒤에도 포커스가 창에 있음 (ESC)",
              Keyboard.FocusedElement?.GetType().Name ?? "null");
        await Press(Key.Escape);
        await WaitUntil(() => !player.IsPlaying);
        if (realInput) SetCursorPos(cursorBefore.X, cursorBefore.Y);   // 사용자 커서를 원래 자리로
        window.TimelinePointer = null;
        await SeekAndSettle(32.5);

        // ── 5-5. 전체화면 (FR-207) ──────────────────────────────────────
        Emit("");
        Emit("5-5. 전체화면 (FR-207)");
        var windowedWidth = window.ActualWidth;
        var windowedSurface = window.Surface.ActualWidth;

        shell.ToggleFullscreenCommand.Execute(null);
        await Task.Delay(700);
        var workArea = SystemParameters.PrimaryScreenWidth;
        Check(window.WindowStyle == WindowStyle.None && window.WindowState == WindowState.Maximized,
              "버튼 → 테두리 없는 최대화", $"{window.WindowStyle} · {window.WindowState}");
        Check(window.Surface.ActualWidth > windowedSurface + 20,
              "영상이 커짐", $"{windowedSurface:0} → {window.Surface.ActualWidth:0} (화면 {workArea:0})");
        Check(Keyboard.FocusedElement is Window, "전환 후에도 포커스가 창에 있음",
              Keyboard.FocusedElement?.GetType().Name ?? "null");
        await Task.Delay(300);

        var floating = window.FloatingControls;
        var screenHeight = window.ActualHeight;
        Check(Math.Abs(window.Surface.ActualHeight - screenHeight) < 2 && Math.Abs(window.Surface.ActualWidth - window.ActualWidth) < 2,
              "영상이 화면을 꽉 채움",
              $"영상 {window.Surface.ActualWidth:0}×{window.Surface.ActualHeight:0} · 창 {window.ActualWidth:0}×{screenHeight:0}");
        Check(floating is { IsVisible: true } && Window.GetWindow(window.Timeline) == floating,
              "일시정지 중: 컨트롤이 떠 있는 바로 보임");
        if (floating is not null)
        {
            var barBottom = floating.Top + floating.ActualHeight;
            Check(Math.Abs(barBottom - screenHeight) < 2 && floating.ActualHeight < screenHeight / 3,
                  "바는 화면 아래쪽에 겹쳐 뜸", $"top {floating.Top:0} · 높이 {floating.ActualHeight:0}");
            Capture(floating, "m2-fullscreen-controls.png");

            // 떠 있는 바의 타임라인 25% 지점 클릭
            var track = (System.Windows.Controls.Primitives.Track)window.Timeline.Template.FindName("PART_Track", window.Timeline);
            var thumbHalf = track.Thumb.ActualWidth / 2 / track.ActualWidth;
            var quarter = thumbHalf + 0.25 * (1 - 2 * thumbHalf);
            if (realInput)
            {
                if (!await RealClick(track, quarter))
                    Check(false, "다른 창이 앞을 가려 실제 클릭을 건너뜀 — 화면을 비우고 다시 실행");
            }
            else
            {
                Check(AsksNotToActivate(floating), "바를 누르면 활성화하지 말라고 답함 (WM_MOUSEACTIVATE)");
                RaiseTimelineMouse(WM_LBUTTONDOWN, track, quarter);
                RaiseTimelineMouse(WM_LBUTTONUP, track, quarter);
                window.TimelinePointer = null;
                await Task.Delay(250);
            }
            await WaitUntil(() => Math.Abs(engine.Position.TotalSeconds - 30) < 1);
            Check(Math.Abs(engine.Position.TotalSeconds - 30) < 1, "떠 있는 바의 타임라인 클릭 → 25% 지점",
                  Timecode.Format(engine.Position));
            Check(window.IsActive && Keyboard.FocusedElement == window && !floating.IsActive,
                  "바를 눌러도 주 창이 활성 · 포커스 유지",
                  $"주 창 활성 {window.IsActive} · 포커스 {Keyboard.FocusedElement?.GetType().Name}");

            var playButton = Descendants<System.Windows.Controls.Button>(floating)
                .First(b => ReferenceEquals(b.Command, player.TogglePlayCommand));
            if (!realInput) await PressButton(playButton);
            else if (!await RealClick(playButton))
                Check(false, "다른 창이 앞을 가려 실제 클릭을 건너뜀 — 화면을 비우고 다시 실행");
            await WaitUntil(() => player.IsPlaying);
            await Task.Delay(200);
            Check(player.IsPlaying && !floating.IsVisible, "바의 재생 버튼 → 재생, 바가 사라짐",
                  $"재생 {player.IsPlaying} · 바 {floating.IsVisible}");
            Check(window.IsActive && Keyboard.FocusedElement == window, "재생 후에도 주 창이 키를 받음",
                  Keyboard.FocusedElement?.GetType().Name ?? "null");

            await Press(Key.Escape);
            await WaitUntil(() => !player.IsPlaying && floating.IsVisible);
            Check(!player.IsPlaying && floating.IsVisible, "ESC → 일시정지, 바가 다시 뜸");
        }

        player.TogglePlay();
        await WaitUntil(() => player.IsPlaying);
        await Press(Key.F11);
        await Task.Delay(700);
        Check(!shell.IsFullscreen && window.WindowStyle != WindowStyle.None && player.IsPlaying,
              "재생 중 F11 → 창 모드로, 재생은 계속", $"{window.WindowStyle} · 재생 {player.IsPlaying}");
        Check(Math.Abs(window.ActualWidth - windowedWidth) < 2,
              "창 크기가 원래대로", $"{windowedWidth:0} → {window.ActualWidth:0}");
        Check(Window.GetWindow(window.Timeline) == window && window.Timeline.IsVisible
              && window.FloatingControls is { IsVisible: false },
              "창 모드: 컨트롤이 영상 아래로 돌아옴");
        await Press(Key.F11);
        await Task.Delay(700);
        Check(shell.IsFullscreen && player.IsPlaying && window.FloatingControls is { IsVisible: false },
              "재생 중 F11 → 다시 전체화면 (재생 중이라 바는 안 뜸)");
        await Press(Key.Escape);
        await WaitUntil(() => !player.IsPlaying);
        Check(shell.IsFullscreen && !player.IsPlaying, "ESC 는 일시정지만 (전체화면 유지, D-3)");
        await WaitUntil(() => window.FloatingControls is { IsVisible: true });
        Check(window.FloatingControls is { IsVisible: true }, "일시정지하면 바가 뜸");

        // ── 5-6. 볼륨 · 음소거 (FR-206) ─────────────────────────────────
        Emit("");
        Emit("5-6. 볼륨 · 음소거 (FR-206)");
        Check(engine.Volume == 100 && !engine.IsMuted && player.VolumeIcon == "🔊",
              "기본 100 · 소리 켬", $"{engine.Volume} · 음소거 {engine.IsMuted}");

        window.VolumeSlider.Value = 40;   // 떠 있는 바 안의 슬라이더 (전체화면)
        Check(player.Volume == 40 && engine.Volume == 40 && player.VolumeIcon == "🔉",
              "슬라이더 40 → 엔진 40", $"{engine.Volume}");

        await Press(Key.OemMinus);
        Check(engine.Volume == 35, "일시정지 중 − → 35", $"{engine.Volume}");
        await Press(Key.Add);
        Check(engine.Volume == 40 && Math.Abs(window.VolumeSlider.Value - 40) < 0.01,
              "일시정지 중 숫자패드 + → 40, 슬라이더도 따라옴", $"{engine.Volume} · {window.VolumeSlider.Value}");

        await Press(Key.M);
        Check(engine.IsMuted && player.VolumeIcon == "🔇", "일시정지 중 M → 음소거", $"{engine.IsMuted}");

        player.TogglePlay();
        await WaitUntil(() => player.IsPlaying);
        await Press(Key.M);
        await Press(Key.OemPlus);
        Check(engine.IsMuted && engine.Volume == 40 && player.IsPlaying,
              "재생 중 M · + 는 무시 (D-4)", $"음소거 {engine.IsMuted} · {engine.Volume}");
        await Press(Key.Escape);
        await WaitUntil(() => !player.IsPlaying);

        player.VolumeStep(+1);
        Check(!engine.IsMuted && engine.Volume == 45, "음소거 중 볼륨을 올리면 소리가 켜짐",
              $"음소거 {engine.IsMuted} · {engine.Volume}");

        player.Volume = 60;
        player.ToggleMuteCommand.Execute(null);
        await Task.Delay(ShellViewModel.AudioSaveDelay + TimeSpan.FromMilliseconds(400));
        var savedAudio = new Settings.SettingsStore(paths.SettingsPath).Load(out _);
        Check(savedAudio.Volume == 60 && savedAudio.Muted, "설정 파일에 저장 (60 · 음소거)",
              $"{savedAudio.Volume} · {savedAudio.Muted}");
        await SeekAndSettle(32.5);

        // ── 5-7. 컨트롤 바 위치 고정 ────────────────────────────────────
        // 배속을 바꾸면 점프 단위 글자 수가 달라진다(5s ↔ 2.5s). 그때 버튼이 밀리면
        // 같은 자리를 연타해 배속을 조절할 수 없다 (사용 중 발견).
        Emit("");
        Emit("5-7. 컨트롤 바 위치 고정 (배속 · 재생 상태가 바뀌어도)");
        var bar = window.ControlsPanel;
        var buttons = Descendants<System.Windows.Controls.Button>(bar).ToList();

        Point Spot(System.Windows.Controls.Button b)
        {
            bar.UpdateLayout();
            return b.TransformToAncestor(bar).Transform(new Point(0, 0));
        }

        var speedUp = buttons.First(b => ReferenceEquals(b.Command, player.SpeedStepCommand) && (int)b.CommandParameter! > 0);
        var muteButton = buttons.First(b => ReferenceEquals(b.Command, player.ToggleMuteCommand));
        var presetButton = buttons.First(b => b.Name == "OffsetPresetButton");

        player.SetSpeed(1.0);
        var (speedSpot, muteSpot, presetSpot) = (Spot(speedUp), Spot(muteButton), Spot(presetButton));

        foreach (var speed in new[] { 0.25, 2.0, 4.0, 0.5 })
        {
            player.SetSpeed(speed);
            Check(Spot(speedUp) == speedSpot, $"배속 {speed:0.00}x — 배속 + 버튼 제자리",
                  $"{Spot(speedUp).X:0} / {speedSpot.X:0}");
        }

        player.TogglePlay();
        await WaitUntil(() => player.IsPlaying);
        Check(Spot(muteButton) == muteSpot, "재생 중(버튼 글자가 길어져도) — 음소거 버튼 제자리",
              $"{Spot(muteButton).X:0} / {muteSpot.X:0}");
        await Press(Key.Escape);
        await WaitUntil(() => !player.IsPlaying);

        player.AdjustOffset(-1000);
        Check(Spot(presetButton) == presetSpot, "오프셋 −1000ms — 프리셋 버튼 제자리",
              $"{Spot(presetButton).X:0} / {presetSpot.X:0}");
        player.ResetOffset();
        player.SetSpeed(0.5);
        player.AdjustOffset(33);

        // ── 5-8. 영상 자리 고정 · 배속/오프셋 조절 창 (D-12) ─────────────
        Emit("");
        Emit("5-8. 영상 자리 고정 · 조절 창 (D-12)");
        Check(window.FloatingTitle is { IsVisible: true } title && Math.Abs(title.Top) < 2 && AsksNotToActivate(title),
              "전체화면 일시정지: 제목 줄도 위쪽에 뜨고 활성화되지 않음");
        player.TogglePlay();
        await WaitUntil(() => player.IsPlaying && window.FloatingTitle is { IsVisible: false });
        Check(window.OwnedWindows.Cast<Window>().All(w => !w.IsVisible), "전체화면 재생 중: 영상 위에 뜬 창이 하나도 없음");
        await Press(Key.Escape);
        await WaitUntil(() => !player.IsPlaying);

        await PressButton(presetButton);
        var offsetPopup = window.PlayerScreen.OffsetPopupControl;
        var speedPopup = window.PlayerScreen.SpeedPopupControl;
        Check(offsetPopup.IsOpen, "전체화면: 오프셋 값을 누르면 조절 창이 열림");
        player.TogglePlay();
        await WaitUntil(() => player.IsPlaying);
        Check(!offsetPopup.IsOpen, "재생을 시작하면 조절 창이 닫힘");
        await Press(Key.Escape);
        await WaitUntil(() => !player.IsPlaying);

        await Press(Key.F11);
        await Task.Delay(700);
        Rect VideoArea()
        {
            window.UpdateLayout();
            return window.Surface.TransformToAncestor(window).TransformBounds(new Rect(window.Surface.RenderSize));
        }

        bool FitsClient() => Math.Abs(window.ContentSize.Width - window.ClientSize.Width) < 1.5
                             && Math.Abs(window.ContentSize.Height - window.ClientSize.Height) < 1.5
                             && Math.Abs(window.ContentOrigin.X) < 0.5 && Math.Abs(window.ContentOrigin.Y) < 0.5;
        Check(FitsClient(), "내용이 창 안쪽 크기와 같음 (가장자리가 잘리지 않음)", $"({window.ContentOrigin}) {window.ContentSize} / {window.ClientSize}");
        var videoArea = VideoArea();
        Check(Math.Abs(videoArea.Width / videoArea.Height - 16.0 / 9) < 0.01 && videoArea.Width > window.ActualWidth - 24,
              "기본 창 크기에서 영상이 창 너비를 꽉 채움 (16:9)", $"{videoArea.Width:0}×{videoArea.Height:0} · 창 {window.ActualWidth:0}×{window.ActualHeight:0}");

        var speedValue = buttons.First(b => b.Name == "SpeedValueButton");
        await PressButton(speedValue);
        Check(speedPopup.IsOpen, "창 모드: 배속 값을 누르면 조절 창이 열림");
        await PressButton(presetButton);
        Check(offsetPopup.IsOpen && !speedPopup.IsOpen, "다른 조절 창을 열면 먼저 것은 닫힘");
        await Task.Delay(200);
        CaptureElement((FrameworkElement)offsetPopup.Child, "m3-popup-offset.png");

        player.TogglePlay();
        await WaitUntil(() => player.IsPlaying);
        Check(VideoArea() == videoArea, "재생해도 영상 자리 그대로", $"{VideoArea()}");
        await PressButton(speedValue);
        await Task.Delay(200);
        Check(speedPopup.IsOpen, "창 모드 재생 중에도 조절 창을 열 수 있음");
        var doubled = Descendants<System.Windows.Controls.Button>(speedPopup.Child).First(b => b.CommandParameter is 2.0);
        CaptureElement((FrameworkElement)speedPopup.Child, "m3-popup-speed.png");
        await PressButton(doubled);
        doubled.Focus();
        Check(engine.Speed == 2.0 && player.IsPlaying && window.IsActive && Keyboard.FocusedElement == window,
              "조절 창의 버튼 → 배속 2.0, 재생 · 포커스는 그대로", $"{engine.Speed} · 포커스 {Keyboard.FocusedElement?.GetType().Name}");

        shell.Notice = "검증용 알림 한 줄\n둘째 줄";
        Check(VideoArea() == videoArea, "재생 중 알림이 떠도 영상 자리 그대로");
        Capture(window, "m3-player-notice.png");
        shell.Notice = null;
        await Task.Delay(100);
        Check(player.KeyHints[0].Keys[0] == "ESC" && player.KeyHints.Count == 6, "재생 중 안내: ESC 가 맨 앞, 듣는 키만",
              string.Join(" · ", player.KeyHints.Select(h => string.Join("/", h.Keys))));
        Capture(window, "m3-player-playing.png");
        await Press(Key.Escape);
        await WaitUntil(() => !player.IsPlaying);
        Check(VideoArea() == videoArea && speedPopup.IsOpen, "ESC 는 일시정지만 (조절 창을 닫지 않음, D-3)");
        window.PlayerScreen.ClosePopups();

        // 좁은 창에서도 버튼이 모두 남아 있고 겹치지 않는다
        var (fullWidth, fullHeight) = (window.Width, window.Height);
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        await Task.Delay(300);
        window.UpdateLayout();
        // 북마크 버튼은 전체화면을 오가면 새로 만들어지므로 다시 모은다
        var smallButtons = Descendants<System.Windows.Controls.Button>(bar).ToList();
        var spots = smallButtons.Where(b => b.IsVisible)
            .Select(b => b.TransformToAncestor(bar).TransformBounds(new Rect(b.RenderSize))).OrderBy(r => r.X).ToList();
        Check(spots.Count == buttons.Count && smallButtons.Count == buttons.Count && spots[0].X >= 0 && spots[^1].Right <= bar.ActualWidth
              && spots.Zip(spots.Skip(1)).All(p => p.First.Right <= p.Second.X + 0.5),
              "가장 작은 창: 버튼이 모두 보이고 겹치거나 잘리지 않음", $"{spots.Count}/{buttons.Count}개 · {spots[0].X:0}~{spots[^1].Right:0} / {bar.ActualWidth:0} · 겹침 {string.Join(" ", spots.Zip(spots.Skip(1)).Where(q => q.First.Right > q.Second.X + 0.5).Select(q => $"{q.First}|{q.Second}"))}");
        Capture(window, "m3-player-small.png");
        CheckTitleBarOnScreen("가장 작은 창", "m3-screen-small.png");
        window.WindowState = WindowState.Maximized;
        await Task.Delay(400);
        Check(window.ContentSize.Width <= window.ClientSize.Width + 0.5 && window.ContentSize.Height <= SystemParameters.WorkArea.Height + 0.5
              && window.ContentSize.Width > SystemParameters.WorkArea.Width - 2,
              "최대화: 내용이 작업 영역 안에 꼭 맞음", $"{window.ContentSize} / {SystemParameters.WorkArea.Size}");
        CheckTitleBarOnScreen("최대화", "m3-screen-maximized.png");
        window.WindowState = WindowState.Normal;
        (window.Width, window.Height) = (fullWidth, fullHeight);
        await Task.Delay(300);
        CheckTitleBarOnScreen("작게 줄였다가 되돌린 뒤", "m3-screen-player.png");

        await Press(Key.F11);
        await Task.Delay(700);
        player.SetSpeed(0.5);

        // ── 6. 라이브러리 복귀 ──────────────────────────────────────────
        Emit("");
        Emit("6. 라이브러리 복귀 · 최근 목록 (FR-511 / FR-102)");
        var leftAt = engine.Position;
        await shell.BackToLibraryAsync();

        Check(shell.IsLibraryScreen, "라이브러리 화면으로 전환");
        await Task.Delay(500);
        Check(!shell.IsFullscreen && window.WindowStyle != WindowStyle.None,
              "전체화면에서 복귀하면 창 모드로", $"{window.WindowStyle}");
        var recent = shell.Library.Videos.FirstOrDefault();
        Check(shell.Library.Videos.Count == 1, "목록 1건", $"{shell.Library.Videos.Count}");
        Check(recent?.BookmarkText == "북마크 2", "북마크 2개 표시", recent?.BookmarkText ?? "");
        Check(recent?.OffsetText == "+33 ms", "오프셋 표시", recent?.OffsetText ?? "");
        Check(recent?.SpeedText == "0.50×", "배속 표시", recent?.SpeedText ?? "");
        Check(recent?.HasThumbnail == true, "떠날 때의 프레임이 썸네일로 저장됨");
        Check(shell.Library.Hero?.VideoId == recent?.VideoId && shell.Library.Hero?.PositionText.Contains('/') == true,
              "마지막에 본 영상이 맨 위에 크게 뜸", shell.Library.Hero?.PositionText ?? "");
        await Task.Delay(300);
        Capture(window, "m1-library.png");
        CheckTitleBarOnScreen("라이브러리", "m3-screen-library.png");

        // ── 7. 복원 ─────────────────────────────────────────────────────
        Emit("");
        Emit("7. 다시 열면 복원 (FR-103 / FR-326 / FR-404)");
        await shell.Library.OpenVideoCommand.ExecuteAsync(recent);
        await WaitUntil(() => player.HasVideo);
        await WaitUntil(() => Math.Abs((engine.Position - leftAt).TotalMilliseconds) < 1);

        Check(Math.Abs((engine.Position - leftAt).TotalMilliseconds) < 1, "마지막 위치 복원",
              $"{Timecode.Format(leftAt)} → {Timecode.Format(engine.Position)}");
        Check(engine.Speed == 0.5 && player.Speed == 0.5, "배속 복원");
        Check(engine.AudioDelayMs == 33 && player.OffsetMs == 33, "오프셋 복원");
        Check(engine.Volume == 60 && engine.IsMuted, "볼륨 · 음소거는 다른 영상을 열어도 유지",
              $"{engine.Volume} · 음소거 {engine.IsMuted}");
        Check(player.Slots[0].PositionMs == 12_000 && player.Slots[2].PositionMs == 30_000, "북마크 복원");
        Check(player.IsPaused, "복원 후 일시정지 상태");
        await Task.Delay(300);
        Capture(window, "m1-player.png");

        player.JumpToSlot(1);
        await WaitUntil(() => Math.Abs(engine.Position.TotalSeconds - 12.0) < 0.001);
        Check(Math.Abs(engine.Position.TotalSeconds - 12.0) < 0.001 && engine.FrameNumber == 720,
              "슬롯 1 점프 → 정확히 f#720", $"{Timecode.Format(engine.Position)} f#{engine.FrameNumber}");

        // ── 8. 영속성 ───────────────────────────────────────────────────
        Emit("");
        Emit("8. 앱 재시작에도 남는가 (NFR-08)");
        SqliteConnection.ClearAllPools();
        var reopened = new SqliteVideoLibrary(new LibraryDatabase(paths.DatabasePath));
        var list = await reopened.GetRecentAsync(10);
        var marks = list.Count == 1 ? await reopened.GetBookmarksAsync(list[0].Video.Id) : [];
        Check(list.Count == 1 && list[0].Video.AvOffsetMs == 33 && marks.Count == 2, "새 연결로 읽어도 동일",
              $"영상 {list.Count} · 오프셋 {list.FirstOrDefault()?.Video.AvOffsetMs} · 북마크 {marks.Count}");

        // ── 8-2. 목차 없는 형식 ─────────────────────────────────────────
        // TS 는 키프레임 목차가 없어 시크가 다음 키프레임으로 밀렸었다. 키프레임 간격이 긴 클립으로 본다.
        Emit("");
        Emit("8-2. TS 이동 위치 (FR-306)");
        var ts = FindAsset("longgop_30.ts");
        Check(ts is not null, "검증 클립 있음", ts is null ? "bash tools/make-test-clips.sh 를 다시 실행하세요" : "");
        if (ts is null) return;

        await shell.OpenPathAsync(ts);
        await WaitUntil(() => player.HasVideo);
        // 영상이 소리보다 0.02초 늦게 시작하는 클립이라, 딱 그 시각이 아니라 한 프레임 안에 드는지 본다
        bool Near(double at) => Math.Abs(engine.Position.TotalSeconds - at) < 1 / 30.0;
        foreach (var at in new[] { 20.0, 1.0, 13.0, 8.0 })
        {
            engine.SeekAbsolute(TimeSpan.FromSeconds(at));
            await Task.Delay(100);
            await WaitUntil(() => Near(at));
            await Task.Delay(400);   // 시크 도중의 목표값을 읽은 것이 아닌지, 멈춘 뒤 다시 본다
            Check(Near(at), $"{at:0}초로 이동", Timecode.Format(engine.Position));
        }
        player.StepFrame(-1);
        await WaitUntil(() => engine.Position.TotalSeconds < 7.99);
        Check(Near(8 - 1 / 30.0), "한 프레임 뒤로", Timecode.Format(engine.Position));
    }
}
