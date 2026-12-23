using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using OtogeTrainer.App.Library;
using OtogeTrainer.App.Player;
using OtogeTrainer.App.Settings;
using OtogeTrainer.Core.Library;
using OtogeTrainer.Input;

namespace OtogeTrainer.App;

public enum Screen { Library, Player }

/// <summary>화면 전환과 "파일 → 플레이어" 흐름을 묶는다.</summary>
public sealed partial class ShellViewModel : ObservableObject
{
    private readonly IVideoLibrary _library;
    private readonly SettingsStore _settings;
    private readonly System.Windows.Threading.DispatcherTimer _audioSaveDelay;

    private readonly System.Windows.Threading.DispatcherTimer _pendingRescan;
    private bool _started;
    private bool _appActive = true;

    public static readonly TimeSpan AudioSaveDelay = TimeSpan.FromMilliseconds(400);

    /// <summary>아직 쓰는 중인 녹화 파일이 있을 때 다시 확인하는 간격.</summary>
    public static readonly TimeSpan PendingRescanDelay = TimeSpan.FromSeconds(10);

    public ShellViewModel(
        LibraryViewModel library, PlayerViewModel player, IVideoLibrary videoLibrary,
        PlaybackKeyMap keyMap, OffsetPresetList offsetPresets, SettingsStore settings)
    {
        OffsetPresets = offsetPresets;
        Library = library;
        Player = player;
        _library = videoLibrary;
        KeyMap = keyMap;
        _settings = settings;

        // 설정 창에서 키를 바꾸면 즉시 저장한다.
        KeyMap.Changed += (_, _) => SaveSettings();

        // 볼륨은 슬라이더를 끄는 동안 계속 바뀌므로 멈춘 뒤 한 번만 쓴다.
        _audioSaveDelay = new System.Windows.Threading.DispatcherTimer { Interval = AudioSaveDelay };
        _audioSaveDelay.Tick += (_, _) => SaveSettings();
        Player.AudioSettingsChanged += (_, _) => SaveSettingsSoon();
        OffsetPresets.Changed += (_, _) => SaveSettingsSoon();   // 이름을 치는 동안 매 글자 쓰지 않게

        Library.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LibraryViewModel.Sort) or nameof(LibraryViewModel.Layout)) SaveSettingsSoon();
        };

        // 녹화를 막 끝내고 돌아오면 파일이 아직 마무리되는 중일 수 있다. 라이브러리를 보고 있는 동안 다시 확인한다.
        _pendingRescan = new System.Windows.Threading.DispatcherTimer { Interval = PendingRescanDelay };
        _pendingRescan.Tick += (_, _) =>
        {
            _pendingRescan.Stop();
            RescanIfWatching();
        };
        Library.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(LibraryViewModel.IsScanning) || Library.IsScanning) return;
            _pendingRescan.Stop();
            if (Library.PendingFiles > 0) _pendingRescan.Start();
        };

        Player.Notify = message => Notice = message;
        Library.OpenPath = OpenPathAsync;
        Library.Notify = message => Notice = message;
        Library.EditTagsDialog = (item, existing) =>
        {
            var window = new TagEditorWindow(item.Title, item.TagList, existing) { Owner = System.Windows.Application.Current.MainWindow };
            return window.ShowDialog() == true ? window.Result : null;
        };
        Library.FoldersDialog = () =>
        {
            var window = new FoldersWindow(new FoldersViewModel(_library)) { Owner = System.Windows.Application.Current.MainWindow };
            window.ShowDialog();
        };
        Library.PromptName = (title, message, initial, validate) =>
        {
            var window = new NamePromptWindow(title, message, initial, validate) { Owner = System.Windows.Application.Current.MainWindow };
            return window.ShowDialog() == true ? window.Result : null;
        };
        Library.Confirm = (message, okText) => ConfirmWindow.Ask(System.Windows.Application.Current.MainWindow, message, okText);
        Library.PickDirectory = (title, message, current, excluded) =>
        {
            var window = new DirectoryPickerWindow(title, message, Library.Tree, current, excluded)
            {
                Owner = System.Windows.Application.Current.MainWindow,
            };
            return window.ShowDialog() == true ? new DirectoryPick(window.SelectedDirectoryId) : null;
        };
        Player.BackRequested += async (_, _) => await BackToLibraryAsync();
    }

    public LibraryViewModel Library { get; }
    public PlayerViewModel Player { get; }

    /// <summary>재생 중 동작 키 배치. 입력 가드 · 플레이어 · 설정 창이 같은 객체를 본다. (D-8)</summary>
    public PlaybackKeyMap KeyMap { get; }

    /// <summary>오프셋 프리셋. 설정 창 · 플레이어가 같은 객체를 본다. (D-9)</summary>
    public OffsetPresetList OffsetPresets { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLibraryScreen), nameof(IsPlayerScreen))]
    private Screen _screen = Screen.Library;

    /// <summary>화면 상단 알림 배너. 오류와 안내를 겸한다.</summary>
    [ObservableProperty] private string? _notice;

    /// <summary>
    /// 전체화면. 플레이어 화면에서만 의미가 있고, 라이브러리로 돌아가면 풀린다. (FR-207)
    /// 창 모양은 MainWindow 가 이 값을 보고 바꾼다.
    /// </summary>
    [ObservableProperty] private bool _isFullscreen;

    public bool IsLibraryScreen => Screen == Screen.Library;
    public bool IsPlayerScreen => Screen == Screen.Player;

    /// <summary>입력 가드가 묻는다: 지금 키를 막아야 하는가. (FR-501)</summary>
    public bool IsPlaying => IsPlayerScreen && Player.IsPlaying;

    /// <summary>앱 시작. 목록을 먼저 보여 주고, 등록된 폴더는 뒤에서 읽는다. (FR-104)</summary>
    public async Task StartAsync()
    {
        await Library.RefreshAsync();
        _started = true;
        _ = Library.ScanFoldersAsync();
    }

    /// <summary>
    /// 다른 프로그램(게임 · 녹화 프로그램)에 갔다가 돌아왔다. 그사이 생긴 녹화를 찾는다. (FR-104)
    /// 플레이어를 보는 중이면 라이브러리로 돌아갈 때 찾는다.
    /// </summary>
    public void OnAppActivated()
    {
        _appActive = true;
        RescanIfWatching();
    }

    public void OnAppDeactivated() => _appActive = false;

    private void RescanIfWatching()
    {
        if (_started && _appActive && IsLibraryScreen) _ = Library.ScanFoldersAsync();
    }

    /// <summary>파일 경로 → 지문 → 라이브러리 등록/조회 → 플레이어. (FR-101 / FR-103)</summary>
    public async Task OpenPathAsync(string path)
    {
        Notice = null;

        if (!File.Exists(path))
        {
            Notice = $"파일을 찾을 수 없습니다.\n{path}";
            return;
        }

        try
        {
            // 지문은 파일 앞뒤 2MB 만 읽으므로 수 GB 파일에서도 즉시 끝난다.
            var (fingerprint, size) = await Core.Library.FileFingerprint.ComputeAsync(path);
            // 녹화 폴더 안의 파일을 직접 열었다면, 처음 등록될 때 그 폴더의 디렉토리로 (D-10)
            var owner = FolderRules.FindOwner(await _library.GetFoldersAsync(), path);
            var record = await _library.OpenOrRegisterAsync(path, fingerprint, size, owner?.TargetDirectoryId);

            // 이전 영상을 저장하지 못했어도 새 영상은 연다
            if (IsPlayerScreen) Notice = await Player.CloseAsync();
            Screen = Screen.Player;

            if (await Player.OpenAsync(record) is { } error)
            {
                // 열기에 실패하면 검은 화면에 두지 않고 라이브러리로 돌려보낸다.
                IsFullscreen = false;
                Screen = Screen.Library;
                Notice = error;

                // 방금 처음 등록된, 열리지도 않는 파일은 목록에 남기지 않는다. 등록 폴더 안의 파일은
                // 어차피 스캔이 다시 올리므로 그대로 두고 카드에서 보이게 한다.
                var inFolder = (await _library.GetFoldersAsync()).Any(f => FolderRules.Contains(f.Path, path));
                if (record is { LastPlayedAt: null, AvOffsetMs: null } && !inFolder)
                    await _library.RemoveAsync(record.Id);

                await Library.RefreshAsync();
            }
        }
        catch (IOException ex)
        {
            Notice = $"파일을 읽을 수 없습니다: {ex.Message}";
        }
        catch (UnauthorizedAccessException)
        {
            Notice = $"파일을 읽을 권한이 없습니다.\n{path}";
        }
    }

    [RelayCommand]
    public async Task BackToLibraryAsync()
    {
        if (!IsPlayerScreen) return;
        var saveError = await Player.CloseAsync();
        if (saveError is not null) Notice = saveError;
        IsFullscreen = false;
        Screen = Screen.Library;
        await Library.RefreshAsync();
        RescanIfWatching();   // 영상을 보는 사이 생긴 녹화
    }

    [RelayCommand]
    private async Task OpenFileDialog()
    {
        var dialog = new OpenFileDialog { Title = "영상 열기", Filter = AppPaths.OpenFileFilter };
        if (dialog.ShowDialog() == true) await OpenPathAsync(dialog.FileName);
    }

    [RelayCommand]
    private void DismissNotice() => Notice = null;

    [RelayCommand]
    private void OpenSettings()
    {
        var window = new SettingsWindow(new SettingsViewModel(KeyMap, OffsetPresets)) { Owner = System.Windows.Application.Current.MainWindow };
        window.ShowDialog();
    }

    /// <summary>재생 중 동작 키. 플레이어 화면에서만 의미가 있다.</summary>
    public void HandlePlaybackAction(PlaybackAction action, bool isRepeat)
    {
        if (!IsPlayerScreen) return;

        if (action == PlaybackAction.ToggleFullscreen)
        {
            if (!isRepeat) ToggleFullscreen();   // 누르고 있어도 한 번만
            return;
        }

        Player.ExecuteAction(action, isRepeat);
    }

    [RelayCommand]
    private void ToggleFullscreen()
    {
        if (IsPlayerScreen) IsFullscreen = !IsFullscreen;
    }

    /// <summary>입력 가드에서 온 키. 일시정지 상태에서만 도달한다.</summary>
    public bool HandleShortcut(KeyEventContext ctx)
    {
        if (ctx.EffectiveKey == Key.O && ctx.Modifiers == ModifierKeys.Control)
        {
            OpenFileDialogCommand.Execute(null);
            return true;
        }

        // 라이브러리: 한 단계 위로 (탐색기와 같은 키). 검색창에 입력 중이면 가드가 여기까지 보내지 않는다
        if (IsLibraryScreen
            && ((ctx.EffectiveKey == Key.Back && ctx.Modifiers == ModifierKeys.None)
                || (ctx.EffectiveKey == Key.Up && ctx.Modifiers == ModifierKeys.Alt)))
        {
            Library.GoUp();
            return true;
        }

        // 목록의 영상 모두 선택. 검색창에서는 가드가 여기까지 보내지 않으므로 글자 선택 그대로다
        if (IsLibraryScreen && ctx.EffectiveKey == Key.A && ctx.Modifiers == ModifierKeys.Control)
        {
            Library.SelectAllCommand.Execute(null);
            return true;
        }

        return IsPlayerScreen && Player.HandleShortcut(ctx);
    }

    private void SaveSettingsSoon()
    {
        _audioSaveDelay.Stop();
        _audioSaveDelay.Start();
    }

    private void SaveSettings()
    {
        _audioSaveDelay.Stop();
        try { _settings.Save(KeyMap, Player.Volume, Player.IsMuted, OffsetPresets, Library.Sort, Library.Layout); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice = $"설정을 저장하지 못했습니다: {ex.Message}";
        }
    }

    /// <summary>앱 종료 직전. 위치와 썸네일, 아직 쓰지 않은 설정을 남긴다.</summary>
    public Task ShutdownAsync()
    {
        if (_audioSaveDelay.IsEnabled) SaveSettings();
        return IsPlayerScreen ? Player.CloseAsync() : Task.CompletedTask;
    }
}
