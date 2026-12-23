using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OtogeTrainer.Core.Library;
using OtogeTrainer.Core.Playback;
using OtogeTrainer.App.Settings;
using OtogeTrainer.Input;

namespace OtogeTrainer.App.Player;

/// <summary>
/// 플레이어 화면. 엔진 상태를 30Hz 로 읽어 표시하고, 영상별 상태를 라이브러리에 저장한다.
/// <para>
/// 저장 시점: 북마크·오프셋은 변경 즉시(NFR-08). 위치·배속은 일시정지할 때, 화면을 떠날 때,
/// 재생 중 5초마다.
/// </para>
/// </summary>
public sealed partial class PlayerViewModel : ObservableObject
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(33);
    private static readonly TimeSpan PersistInterval = TimeSpan.FromSeconds(5);

    private readonly IMediaEngine _engine;
    private readonly IVideoLibrary _library;
    private readonly AppPaths _paths;
    private readonly TimeProvider _clock;
    private readonly DispatcherTimer _tick;
    private readonly PlaybackKeyMap _keyMap;

    private DateTimeOffset _lastPersist;
    private DateTimeOffset _lastScrubSeek;
    private long _openGeneration;

    /// <summary>
    /// 드래그 중 미리보기 시크 간격. 매 마우스 이동마다 시크하면 긴 GOP 영상에서 밀린다.
    /// mpv 는 대기 중인 절대 시크를 최신 것으로 덮어쓰므로 밀려도 쌓이지는 않는다.
    /// </summary>
    private static readonly TimeSpan ScrubSeekInterval = TimeSpan.FromMilliseconds(80);

    public PlayerViewModel(
        IMediaEngine engine, IVideoLibrary library, AppPaths paths, PlaybackKeyMap keyMap, OffsetPresetList offsetPresets,
        TimeProvider? clock = null)
    {
        OffsetPresets = offsetPresets;
        _engine = engine;
        _library = library;
        _paths = paths;
        _keyMap = keyMap;
        _clock = clock ?? TimeProvider.System;
        _keyMap.Changed += (_, _) => OnPropertyChanged(nameof(KeyHints));

        for (var slot = 1; slot <= BookmarkSlots.Count; slot++)
            Slots.Add(new BookmarkSlotViewModel(slot));

        _tick = new DispatcherTimer(DispatcherPriority.Render) { Interval = TickInterval };
        _tick.Tick += (_, _) => Refresh();
    }

    // ── 상태 ─────────────────────────────────────────────────────────────────

    [ObservableProperty] private VideoRecord? _current;
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isPaused = true;
    [ObservableProperty] private string _positionText = "00:00.000";
    [ObservableProperty] private string _durationText = "00:00.000";
    [ObservableProperty] private string _frameText = "f -";
    [ObservableProperty] private double _timelineMaximum = 1;
    [ObservableProperty] private bool _isScrubbing;
    [ObservableProperty] private string? _errorMessage;

    /// <summary>이 영상의 화면 색. 지난번에 남긴 썸네일에서 뽑는다 — 처음 여는 영상은 기본색. (D-12)</summary>
    [ObservableProperty] private ArtPalette _palette = ArtPalette.Default;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpeedText), nameof(JumpText))]
    private double _speed = SpeedRules.Default;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffsetText), nameof(OffsetFramesText))]
    private int _offsetMs;

    private double _timelinePosition;

    /// <summary>타임라인 위치(초). 드래그 중에는 엔진 위치로 덮어쓰지 않는다.</summary>
    public double TimelinePosition
    {
        get => _timelinePosition;
        set
        {
            if (!SetProperty(ref _timelinePosition, value)) return;
            if (IsScrubbing) PositionText = FormatTime(TimeSpan.FromSeconds(value));
        }
    }

    private string FormatTime(TimeSpan value) => Timecode.FormatWithin(value, TimeSpan.FromSeconds(TimelineMaximum));

    public ObservableCollection<BookmarkSlotViewModel> Slots { get; } = [];

    public IReadOnlyList<double> SpeedPresets => SpeedRules.Presets;

    public string SpeedText => $"{Speed:0.00}×";

    /// <summary>현재 배속에서 한 번 점프할 때 실제로 넘어가는 길이. 버튼 라벨에 쓴다. (UI-BLUEPRINT §4)</summary>
    public string JumpText => $"{JumpRules.Amount(Speed).TotalSeconds:0.##}s";

    public string OffsetText => OffsetMs switch
    {
        0 => "0 ms",
        > 0 => $"+{OffsetMs} ms",
        _ => $"{OffsetMs} ms",
    };

    /// <summary>FR-406 — 프레임 수 병기.</summary>
    public string OffsetFramesText => _engine.FrameRate is { } fps && OffsetMs != 0
        ? $"약 {OffsetRules.ToFrames(OffsetMs, fps):+0.0;-0.0}프레임"
        : "";

    public bool HasVideo => Current is not null && !IsLoading;

    /// <summary>재생 중이라 앱 단축키가 막혀 있는가. 배지 표시용. (FR-505)</summary>
    public bool IsPlaying => HasVideo && !IsPaused;

    /// <summary>셸이 연결한다. 알림 배너에 메시지를 띄운다.</summary>
    public Action<string>? Notify { get; set; }

    /// <summary>화면을 떠나 라이브러리로 돌아가길 원한다. (Alt+← / ◀ 라이브러리, FR-511)</summary>
    public event EventHandler? BackRequested;

    partial void OnIsPausedChanged(bool value) => OnPlayStateChanged();

    partial void OnCurrentChanged(VideoRecord? oldValue, VideoRecord? newValue)
    {
        // 저장할 때마다 같은 영상의 새 레코드로 바뀐다. 그때마다 안내를 다시 그릴 필요는 없다
        if (oldValue?.Id != newValue?.Id) OnPlayStateChanged();
    }

    partial void OnIsLoadingChanged(bool value) => OnPlayStateChanged();

    private void OnPlayStateChanged()
    {
        OnPropertyChanged(nameof(HasVideo));
        OnPropertyChanged(nameof(IsPlaying));
        OnPropertyChanged(nameof(KeyHints));
    }

    // ── 열기 / 닫기 ──────────────────────────────────────────────────────────

    /// <summary>
    /// 영상을 열고 마지막 상태를 복원한다. (FR-103)
    /// <para>
    /// 엔진은 일시정지 상태로 파일을 연다. 그 상태에서 배속·오프셋·위치를 먼저 적용하므로
    /// 첫 프레임이 이미 복원된 위치에서 보이고, 소리도 새지 않는다.
    /// </para>
    /// </summary>
    /// <returns>
    /// 이 영상을 열지 못한 이유. 열렸거나, 여는 사이 다른 영상을 열어 밀려났으면 null.
    /// 밀려난 요청은 화면 상태를 건드리지 않는다 — 이미 새 영상의 것이다.
    /// </returns>
    public async Task<string?> OpenAsync(VideoRecord record)
    {
        var generation = ++_openGeneration;

        ErrorMessage = null;
        IsLoading = true;
        Current = record;
        Title = record.Title;
        Palette = ArtPalette.FromFile(_paths.ThumbnailFor(record.Fingerprint));
        IsPaused = true;

        try
        {
            await ReloadBookmarksAsync(record.Id);

            await _engine.LoadAsync(record.Path);
            if (generation != _openGeneration) return null;   // 그사이 다른 영상을 열었다

            _engine.Speed = record.LastSpeed ?? SpeedRules.Default;
            ApplyAudio();
            _engine.AudioDelayMs = record.AvOffsetMs ?? 0;

            var duration = _engine.Duration;
            var resume = TimeSpan.FromMilliseconds(record.LastPositionMs);

            // 끝에서 멈췄던 영상은 처음부터. 끝 위치로 복원하면 재생을 눌러도 아무 일도 없다.
            if (duration is { } d && resume >= d - TimeSpan.FromSeconds(1)) resume = TimeSpan.Zero;
            if (resume > TimeSpan.Zero) _engine.SeekAbsolute(resume);

            _engine.IsPaused = true;
            Speed = _engine.Speed;
            OffsetMs = _engine.AudioDelayMs;
            TimelineMaximum = Math.Max(1, duration?.TotalSeconds ?? 1);
            DurationText = FormatTime(duration ?? TimeSpan.Zero);
            OnPropertyChanged(nameof(OffsetFramesText));

            if (duration is { } known)
                await _library.UpdateMediaInfoAsync(record.Id, (long)known.TotalMilliseconds, _engine.FrameRate);
            await _library.MarkPlayedAsync(record.Id, _clock.GetUtcNow());

            _lastPersist = _clock.GetUtcNow();
            _tick.Start();
            return null;
        }
        catch (Exception ex)
        {
            if (generation != _openGeneration) return null;

            Current = null;
            ErrorMessage = ex is DllNotFoundException
                ? "재생 엔진(libmpv-2.dll)을 찾을 수 없습니다. 앱과 같은 폴더에 있어야 합니다."
                : ex.Message;
            return ErrorMessage;
        }
        finally
        {
            if (generation == _openGeneration) IsLoading = false;
        }
    }

    /// <summary>
    /// 화면을 떠난다. 일시정지하고 상태와 썸네일을 남긴다.
    /// <para>저장에 실패해도 예외를 던지지 않는다 — 화면 전환이나 앱 종료가 막히면 안 된다.</para>
    /// </summary>
    /// <returns>저장하지 못했다면 그 안내. 성공하면 null.</returns>
    public async Task<string?> CloseAsync()
    {
        if (Current is not { } video) return null;

        _engine.IsPaused = true;
        IsPaused = true;
        _tick.Stop();

        // 아직 여는 중이면 엔진에는 이전 영상이 떠 있다. 위치도 화면도 이 영상의 것이 아니다.
        if (IsLoading) return null;

        try
        {
            await SaveStateAsync();

            // 떠나는 순간의 프레임을 썸네일로 쓴다. 최근 목록에서 "어디까지 봤는지" 가 보인다. (FR-102)
            await _engine.SaveFrameAsync(_paths.ThumbnailFor(video.Fingerprint));
            return null;
        }
        catch (Exception ex)
        {
            return SaveFailed(ex);
        }
    }

    private static string SaveFailed(Exception ex) => $"저장하지 못했습니다: {ex.Message}";

    private async Task SaveStateAsync()
    {
        if (Current is not { } video || IsLoading) return;

        var position = (long)_engine.Position.TotalMilliseconds;
        await _library.SavePlaybackStateAsync(video.Id, position, _engine.Speed);
        Current = video with { LastPositionMs = position, LastSpeed = _engine.Speed };
        _lastPersist = _clock.GetUtcNow();
    }

    private async Task ReloadBookmarksAsync(long videoId)
    {
        var marks = await _library.GetBookmarksAsync(videoId);
        foreach (var slot in Slots)
            slot.Set(marks.FirstOrDefault(m => m.Slot == slot.Slot));
    }

    // ── 주기 갱신 ────────────────────────────────────────────────────────────

    private void Refresh()
    {
        if (!HasVideo) return;

        var paused = _engine.IsPaused;
        var wasPlaying = !IsPaused;
        IsPaused = paused;

        var position = _engine.Position;
        if (!IsScrubbing)
        {
            _timelinePosition = position.TotalSeconds;
            OnPropertyChanged(nameof(TimelinePosition));
            PositionText = FormatTime(position);
        }

        FrameText = _engine.FrameNumber is { } f ? $"f {f}" : "f ~";
        foreach (var slot in Slots) slot.UpdateCurrent(position);

        // 일시정지로 바뀐 순간(엔진이 끝에 도달한 경우 포함), 타임라인으로 옮긴 직후,
        // 재생 중 주기적으로 저장한다.
        var now = _clock.GetUtcNow();
        if ((wasPlaying && paused) || _persistAfterSeek || (!paused && now - _lastPersist >= PersistInterval))
        {
            _persistAfterSeek = false;
            PersistState();
        }
    }

    // ── 재생 제어 ────────────────────────────────────────────────────────────

    [RelayCommand]
    public void TogglePlay()
    {
        if (!HasVideo) return;
        _engine.IsPaused = !_engine.IsPaused;
        Refresh();
    }

    /// <summary>ESC · 창 비활성화. 이미 멈춰 있으면 아무 일도 하지 않는다. (FR-504 / D-3)</summary>
    public void Pause()
    {
        if (!HasVideo || _engine.IsPaused) return;
        _engine.IsPaused = true;
        Refresh();
    }

    [RelayCommand]
    public void StepFrame(int direction)
    {
        if (!HasVideo) return;
        _engine.StepFrame(direction);
    }

    /// <summary>5초 × 배속 점프. (FR-303 / D-2)</summary>
    [RelayCommand]
    public void Jump(int direction)
    {
        if (!HasVideo) return;
        _engine.SeekRelative(JumpRules.Amount(_engine.Speed) * Math.Sign(direction));
    }

    /// <summary>
    /// 타임라인을 눌렀다. 누른 곳으로 곧바로 이동한다. (FR-202)
    /// <para>
    /// 드래그 중에는 엔진 위치로 타임라인을 덮어쓰지 않는다 — 덮어쓰면 끄는 손 밑에서 썸이 튄다.
    /// </para>
    /// </summary>
    public void BeginScrub(double seconds)
    {
        if (!HasVideo) return;
        IsScrubbing = true;
        _lastScrubSeek = DateTimeOffset.MinValue;
        UpdateScrub(seconds);
    }

    /// <summary>
    /// 끄는 중. 표시는 즉시 따라가고, 영상은 <see cref="ScrubSeekInterval"/> 마다 따라온다.
    /// <para>
    /// 초안(UI-BLUEPRINT §4)은 "놓을 때만 시크" 였으나, 끄는 동안 영상이 멈춰 있으면 원하는
    /// 장면을 찾을 수 없어 미리보기 시크를 한다.
    /// </para>
    /// </summary>
    public void UpdateScrub(double seconds)
    {
        if (!IsScrubbing) return;
        TimelinePosition = seconds;

        var now = _clock.GetUtcNow();
        if (now - _lastScrubSeek < ScrubSeekInterval) return;
        _lastScrubSeek = now;
        _engine.SeekAbsolute(TimeSpan.FromSeconds(seconds));
    }

    /// <summary>손을 뗐다. 놓은 위치로 한 번 더 정확히 시크한다 — 마지막 미리보기가 생략됐을 수 있다.</summary>
    public void EndScrub(double seconds)
    {
        if (!IsScrubbing) return;
        TimelinePosition = seconds;
        IsScrubbing = false;
        if (HasVideo) _engine.SeekAbsolute(TimeSpan.FromSeconds(seconds));
        _persistAfterSeek = true;
    }

    private bool _persistAfterSeek;

    // ── 배속 ─────────────────────────────────────────────────────────────────

    [RelayCommand]
    public void SetSpeed(double speed) => ApplySpeed(speed);

    [RelayCommand]
    public void SpeedStep(int direction)
        => ApplySpeed(direction > 0 ? SpeedRules.StepUp(Speed) : SpeedRules.StepDown(Speed));

    public void SpeedPreset(int direction)
        => ApplySpeed(direction > 0 ? SpeedRules.NextPreset(Speed) : SpeedRules.PreviousPreset(Speed));

    private void ApplySpeed(double speed)
    {
        if (!HasVideo) return;
        _engine.Speed = speed;
        Speed = _engine.Speed;
        PersistState();
    }

    // ── 볼륨 · 음소거 (FR-206) ───────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeIcon))]
    private int _volume = VolumeRules.Default;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeIcon))]
    private bool _isMuted;

    private bool _restoringAudio;

    public string VolumeIcon => IsMuted || Volume == 0 ? "🔇" : Volume < 50 ? "🔉" : "🔊";

    /// <summary>사용자가 볼륨이나 음소거를 바꿨다. 셸이 설정 파일에 저장한다.</summary>
    public event EventHandler? AudioSettingsChanged;

    /// <summary>앱 시작 시 저장된 값으로. 저장 이벤트를 내지 않는다.</summary>
    public void RestoreAudio(int volume, bool muted)
    {
        _restoringAudio = true;
        try
        {
            Volume = volume;
            IsMuted = muted;
        }
        finally
        {
            _restoringAudio = false;
        }
        ApplyAudio();
    }

    partial void OnVolumeChanged(int value)
    {
        var clamped = VolumeRules.Clamp(value);
        if (clamped != value)
        {
            Volume = clamped;
            return;
        }

        // 음소거 중에 볼륨을 만지면 소리를 듣고 싶다는 뜻이다
        if (!_restoringAudio && IsMuted && value > 0) IsMuted = false;
        OnAudioChanged();
    }

    partial void OnIsMutedChanged(bool value) => OnAudioChanged();

    private void OnAudioChanged()
    {
        ApplyAudio();
        if (!_restoringAudio) AudioSettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>엔진이 아직 준비 전이면 영상을 열 때(<see cref="OpenAsync"/>) 적용된다.</summary>
    private void ApplyAudio()
    {
        if (!_engine.IsReady) return;
        _engine.Volume = Volume;
        _engine.IsMuted = IsMuted;
    }

    [RelayCommand]
    public void ToggleMute() => IsMuted = !IsMuted;

    [RelayCommand]
    public void VolumeStep(int direction) => Volume = VolumeRules.Clamp(Volume + Math.Sign(direction) * VolumeRules.Step);

    // ── 오프셋 ───────────────────────────────────────────────────────────────

    [RelayCommand]
    public void AdjustOffset(int deltaMs) => ApplyOffset(OffsetMs + deltaMs);

    [RelayCommand]
    public void ResetOffset() => ApplyOffset(0);

    /// <summary>오프셋 프리셋. 메뉴는 PlayerView 가 이 목록으로 만든다. (D-9)</summary>
    public OffsetPresetList OffsetPresets { get; }

    /// <summary>프리셋 값을 이 영상의 오프셋으로 복사한다.</summary>
    [RelayCommand]
    public void ApplyOffsetPreset(OffsetPreset preset) => ApplyOffset(preset.OffsetMs);

    /// <summary>지금 오프셋을 새 프리셋으로. 이름은 설정 창에서 고친다. 꽉 찼으면 null.</summary>
    public OffsetPreset? AddCurrentOffsetAsPreset() => OffsetPresets.Add(null, OffsetMs);

    private void ApplyOffset(int ms)
    {
        if (Current is not { } video || IsLoading) return;
        _engine.AudioDelayMs = ms;
        OffsetMs = _engine.AudioDelayMs;
        Current = video with { AvOffsetMs = OffsetMs };
        var saved = OffsetMs;
        Persist(() => _library.SaveOffsetAsync(video.Id, saved));   // 즉시 저장 (NFR-08)
    }

    // ── 북마크 ───────────────────────────────────────────────────────────────

    /// <summary>슬롯 클릭: 저장돼 있으면 점프, 비어 있으면 현재 위치를 저장한다.</summary>
    [RelayCommand]
    public void ActivateSlot(int slot)
    {
        var item = Slots[slot - 1];
        if (item.IsSet) JumpToSlot(slot);
        else SaveSlot(slot);
    }

    [RelayCommand]
    public void JumpToSlot(int slot)
    {
        if (!HasVideo || Slots[slot - 1].PositionMs is not { } ms) return;
        _engine.SeekAbsolute(TimeSpan.FromMilliseconds(ms));
    }

    /// <summary>
    /// 현재 위치를 저장한다. 요청한 시각이 아니라 엔진이 보고하는 <b>스냅된 실제 위치</b>를
    /// 저장해야 점프했을 때 같은 프레임으로 돌아온다. (M0-FINDINGS §5)
    /// </summary>
    [RelayCommand]
    public void SaveSlot(int slot)
    {
        if (Current is not { } video || !HasVideo) return;
        var ms = (long)Math.Round(_engine.Position.TotalMilliseconds);
        Slots[slot - 1].Set(new Bookmark(slot, ms));
        Persist(() => _library.SetBookmarkAsync(video.Id, slot, ms));
    }

    [RelayCommand]
    public void ClearSlot(int slot)
    {
        if (Current is not { } video) return;
        Slots[slot - 1].Set(null);
        Persist(() => _library.ClearBookmarkAsync(video.Id, slot));
    }

    /// <summary>이전 / 다음 북마크. 슬롯 번호가 아니라 시간 순으로 이동한다.</summary>
    public void NavigateBookmark(int direction)
    {
        if (!HasVideo) return;
        var marks = Slots.Where(s => s.IsSet).Select(s => new Bookmark(s.Slot, s.PositionMs!.Value));
        var now = (long)_engine.Position.TotalMilliseconds;
        var target = direction < 0 ? BookmarkNavigation.Previous(marks, now) : BookmarkNavigation.Next(marks, now);
        if (target is not null) _engine.SeekAbsolute(TimeSpan.FromMilliseconds(target.PositionMs));
    }

    [RelayCommand]
    public void Back() => BackRequested?.Invoke(this, EventArgs.Empty);

    // ── 재생 중 동작 키 (D-8) ────────────────────────────────────────────────

    /// <summary>
    /// 재생 중에도 동작하는 키가 눌렸다. 자동 반복 입력은 연속으로 해도 되는 동작(점프 · 프레임)만 받는다 —
    /// 재생/일시정지를 누르고 있으면 초당 수십 번 토글되기 때문.
    /// </summary>
    public void ExecuteAction(PlaybackAction action, bool isRepeat)
    {
        switch (action)
        {
            case PlaybackAction.TogglePlay when !isRepeat: TogglePlay(); break;
            case PlaybackAction.JumpBack: Jump(-1); break;
            case PlaybackAction.JumpForward: Jump(+1); break;
            case PlaybackAction.FrameBack: StepFrame(-1); break;
            case PlaybackAction.FrameForward: StepFrame(+1); break;
            case PlaybackAction.PreviousBookmark when !isRepeat: NavigateBookmark(-1); break;
            case PlaybackAction.NextBookmark when !isRepeat: NavigateBookmark(+1); break;
        }
    }

    /// <summary>
    /// 제목 줄의 키 안내. 재생 중에는 지금 듣는 키만, 일시정지 중에는 재생하는 키만 보여 준다. (FR-505)
    /// 앞에 있을수록 중요하다 — 창이 좁으면 뒤쪽부터 빠진다.
    /// </summary>
    public IReadOnlyList<KeyHint> KeyHints
    {
        get
        {
            if (IsLoading) return [new KeyHint([], "여는 중…", false)];
            if (!IsPlaying) return HasVideo ? [new KeyHint(["Space"], "재생", false)] : [];

            var hints = new List<KeyHint> { new(["ESC"], "일시정지", true) };
            void Add(string label, params PlaybackAction[] actions)
            {
                var keys = actions.Where(a => _keyMap[a] is not null).Select(a => KeyText.Of(_keyMap[a])).ToList();
                if (keys.Count > 0) hints.Add(new KeyHint(keys, label, false));
            }

            Add("재생 · 정지", PlaybackAction.TogglePlay);
            Add("점프", PlaybackAction.JumpBack, PlaybackAction.JumpForward);
            Add("프레임", PlaybackAction.FrameBack, PlaybackAction.FrameForward);
            Add("북마크", PlaybackAction.PreviousBookmark, PlaybackAction.NextBookmark);
            Add("전체화면", PlaybackAction.ToggleFullscreen);
            return hints;
        }
    }

    // ── 단축키 (일시정지 상태에서만 도달, UI-BLUEPRINT §9) ────────────────────

    public bool HandleShortcut(KeyEventContext ctx)
    {
        var key = ctx.EffectiveKey;
        var ctrl = ctx.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = ctx.Modifiers.HasFlag(ModifierKeys.Shift);
        var alt = ctx.Modifiers.HasFlag(ModifierKeys.Alt);

        if (alt)
        {
            if (key != Key.Left) return false;
            Back();                                               // FR-511
            return true;
        }

        if (SlotFromKey(key) is { } slot)
        {
            if (ctrl) SaveSlot(slot);
            else if (shift) ClearSlot(slot);
            else JumpToSlot(slot);
            return true;
        }

        switch (key)
        {
            case Key.Space when !ctrl && !shift: TogglePlay(); return true;
            case Key.Left when shift: StepFrame(-1); return true;
            case Key.Right when shift: StepFrame(+1); return true;
            case Key.Left: Jump(-1); return true;
            case Key.Right: Jump(+1); return true;
            case Key.OemComma: StepFrame(-1); return true;
            case Key.OemPeriod: StepFrame(+1); return true;
            case Key.Up when ctrl: SpeedPreset(+1); return true;
            case Key.Down when ctrl: SpeedPreset(-1); return true;
            case Key.Up: SpeedStep(+1); return true;
            case Key.Down: SpeedStep(-1); return true;
            case Key.OemOpenBrackets: AdjustOffset(ctrl ? -OffsetRules.FineStepMs : -OffsetRules.StepMs); return true;
            case Key.OemCloseBrackets: AdjustOffset(ctrl ? OffsetRules.FineStepMs : OffsetRules.StepMs); return true;
            case Key.D0 when ctrl && shift: ResetOffset(); return true;
            case Key.M when !ctrl && !shift: ToggleMute(); return true;
            case Key.OemPlus or Key.Add when !ctrl: VolumeStep(+1); return true;
            case Key.OemMinus or Key.Subtract when !ctrl: VolumeStep(-1); return true;
            default: return false;
        }
    }

    private static int? SlotFromKey(Key key) => key switch
    {
        >= Key.D1 and <= Key.D5 => key - Key.D1 + 1,
        >= Key.NumPad1 and <= Key.NumPad5 => key - Key.NumPad1 + 1,
        _ => null,
    };

    // ── 보조 ─────────────────────────────────────────────────────────────────

    /// <summary>북마크 · 오프셋 저장. 화면을 막지 않고, 실패하면 매번 알림 배너로 알린다.</summary>
    private async void Persist(Func<Task> save)
    {
        try
        {
            await save();
        }
        catch (Exception ex)
        {
            Notify?.Invoke(SaveFailed(ex));
        }
    }

    private bool _stateSaveFailing;

    /// <summary>
    /// 위치 · 배속 저장. 재생 중 5초마다 불리므로 실패가 이어지는 동안에는 한 번만 알린다 —
    /// 닫은 배너가 연습 중에 되풀이해 뜨면 안 된다. 한 번 성공하면 다시 알린다.
    /// </summary>
    private async void PersistState()
    {
        try
        {
            await SaveStateAsync();
            _stateSaveFailing = false;
        }
        catch (Exception ex)
        {
            if (_stateSaveFailing) return;
            _stateSaveFailing = true;
            Notify?.Invoke(SaveFailed(ex));
        }
    }

    // ── 자동 검증용 (--smoketest) ────────────────────────────────────────────

    internal IMediaEngine Engine => _engine;
}

public sealed partial class BookmarkSlotViewModel(int slot) : ObservableObject
{
    public int Slot { get; } = slot;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSet), nameof(TimeText), nameof(ToolTipText))]
    private long? _positionMs;

    public bool IsSet => PositionMs is not null;

    /// <summary>지금 재생 위치가 이 북마크인가. 한 프레임 안쪽이면 그렇다고 본다.</summary>
    [ObservableProperty] private bool _isCurrent;

    public void UpdateCurrent(TimeSpan position)
        => IsCurrent = PositionMs is { } ms && Math.Abs(position.TotalMilliseconds - ms) < 12;

    public string TimeText => PositionMs is { } ms ? Timecode.Format(TimeSpan.FromMilliseconds(ms)) : "비어 있음";

    public string ToolTipText => IsSet
        ? $"북마크 {Slot} · {TimeText}\n클릭: 이동 · 우클릭: 현재 위치로 저장/비우기\n단축키: {Slot} 이동 · Ctrl+{Slot} 저장 · Shift+{Slot} 비우기"
        : $"북마크 {Slot} · 비어 있음\n클릭: 현재 위치 저장\n단축키: Ctrl+{Slot}";

    public void Set(Bookmark? bookmark) => PositionMs = bookmark?.PositionMs;
}

/// <param name="Keys">키 이름. 비어 있으면 글자만.</param>
/// <param name="IsPrimary">가장 눈에 띄어야 하는 키 (재생 중 ESC).</param>
public sealed record KeyHint(IReadOnlyList<string> Keys, string Label, bool IsPrimary);
