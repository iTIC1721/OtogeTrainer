using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using OtogeTrainer.App.Library;
using OtogeTrainer.App.Player;
using OtogeTrainer.App.Settings;
using OtogeTrainer.Data;
using OtogeTrainer.Playback;

namespace OtogeTrainer.App;

public partial class App : Application
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    private MpvMediaEngine? _engine;
    private AppPaths? _paths;

    /// <summary>
    /// 실행 인자
    /// <list type="bullet">
    /// <item><c>&lt;영상 경로&gt;</c> — 바로 연다 ("연결 프로그램으로 열기")</item>
    /// <item><c>--data &lt;폴더&gt;</c> — 데이터 위치를 바꾼다 (기본 %APPDATA%\OtogeTrainer)</item>
    /// <item><c>--smoketest player|library</c> — 종단 자동 검증. 데이터는 임시 폴더를 쓴다 (<see cref="SmokeTest"/>)</item>
    /// </list>
    /// </summary>
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args;
        var smokeTest = args.Contains("--smoketest");
        if (smokeTest) AttachConsole(-1);

        // 자동 검증이 사용자의 실제 라이브러리를 건드리면 안 된다.
        var dataDir = ArgValue(args, "--data")
                      ?? (smokeTest ? Path.Combine(Path.GetTempPath(), "otoge-smoke-" + Guid.NewGuid().ToString("N")) : null);
        _paths = dataDir is null ? AppPaths.Default() : new AppPaths(dataDir);

        DispatcherUnhandledException += (_, ex) =>
        {
            LogCrash(ex.Exception);
            ex.Handled = true;
            if (smokeTest) return;   // 대화상자가 자동 검증을 멈춰 세우지 않도록. 크래시 로그로 판정한다.
            MessageBox.Show(
                $"예상하지 못한 오류가 발생했습니다.\n\n{ex.Exception.Message}\n\n로그: {_paths.LogDirectory}",
                "OtogeTrainer", MessageBoxButton.OK, MessageBoxImage.Error);
        };

        var db = new LibraryDatabase(_paths.DatabasePath);
        try
        {
            await db.MigrateAsync();
        }
        catch (Exception ex)
        {
            LogCrash(ex);
            MessageBox.Show(ex.Message, "OtogeTrainer — 라이브러리를 열 수 없습니다",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var settingsStore = new SettingsStore(_paths.SettingsPath);
        var loadedSettings = settingsStore.Load(out var settingsError);
        var keyMap = loadedSettings.KeyMap;

        var library = new SqliteVideoLibrary(db);
        var surface = new VideoSurfaceHost();
        // 자동 검증은 사용자가 PC 를 쓰는 중에도 돌 수 있어야 하므로 소리를 내지 않는다
        _engine = new MpvMediaEngine(surface, silent: smokeTest && !SmokeTest.UsesRealInput(args));

        var player = new PlayerViewModel(_engine, library, _paths, keyMap, loadedSettings.OffsetPresets);
        player.RestoreAudio(loadedSettings.Volume, loadedSettings.Muted);
        var shell = new ShellViewModel(
            new LibraryViewModel(library, _paths, sort: loadedSettings.LibrarySort, layout: loadedSettings.LibraryLayout), player, library, keyMap, loadedSettings.OffsetPresets, settingsStore);
        if (settingsError is not null) shell.Notice = settingsError;
        var window = new MainWindow(shell, surface);
        MainWindow = window;
        window.Show();

        if (smokeTest)
        {
            var code = await SmokeTest.RunAsync(window, shell, _paths, args);
            Shutdown(code);
            return;
        }

        if (args.FirstOrDefault(a => !a.StartsWith("--") && AppPaths.IsVideoFile(a) && File.Exists(a)) is { } file)
            await shell.OpenPathAsync(file);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _engine?.Dispose();
        base.OnExit(e);
    }

    private static string? ArgValue(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private void LogCrash(Exception ex)
    {
        try
        {
            if (_paths is null) return;
            var file = Path.Combine(_paths.LogDirectory, $"crash-{DateTime.Now:yyyyMMdd}.log");
            File.AppendAllText(file, $"[{DateTime.Now:O}] {ex}\n\n", Encoding.UTF8);
        }
        catch (IOException)
        {
            // 로그를 못 남겨도 원래 오류 보고를 가리지 않는다
        }
    }
}
