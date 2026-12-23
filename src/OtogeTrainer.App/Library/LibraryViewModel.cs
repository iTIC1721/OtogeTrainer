using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OtogeTrainer.Core.Library;
using OtogeTrainer.Core.Playback;

namespace OtogeTrainer.App.Library;

/// <summary>
/// 라이브러리(홈) 화면. 디렉토리를 오가며 영상을 찾고, 검색 · 태그 · 정렬로 좁힌다.
/// (FR-102 · FR-104 · FR-106 · FR-107 · D-10)
/// <para>
/// 검색 · 태그 필터가 없으면 <b>지금 디렉토리 바로 안</b>의 디렉토리와 영상을, 있으면
/// <b>지금 디렉토리와 그 아래 전체</b>에서 찾은 영상을 보여 준다.
/// </para>
/// </summary>
public sealed partial class LibraryViewModel : ObservableObject
{
    /// <summary>처음 켰을 때의 정렬. 그 뒤로는 마지막에 고른 것을 따른다. (D-13)</summary>
    public const VideoSort DefaultSort = VideoSort.RecentlyAdded;

    /// <summary>한 번에 읽는 카드 수. 나머지는 목록을 내리면 이어서 읽는다.</summary>
    public const int PageSize = 200;

    /// <summary>검색어를 치는 동안 매 글자 조회하지 않도록 기다리는 시간.</summary>
    public static readonly TimeSpan SearchDebounce = TimeSpan.FromMilliseconds(250);

    private readonly IVideoLibrary _library;
    private readonly AppPaths _paths;
    private readonly TimeProvider _clock;
    private readonly LibraryScanner _scanner;

    private CancellationTokenSource? _searchDelay;
    private Task? _scanTask;
    private bool _rescanRequested;
    private int _refreshGeneration;
    private VideoQuery? _shownQuery;   // 지금 목록을 만든 조건. 이어 읽을 때 쓴다
    private bool _loadingMore;
    private bool _suppressSearchRefresh;
    private bool _suppressDirectoryRefresh;

    public LibraryViewModel(IVideoLibrary library, AppPaths paths, TimeProvider? clock = null,
        VideoSort sort = DefaultSort, LibraryLayout layout = LibraryLayout.Large)
    {
        _library = library;
        _paths = paths;
        _clock = clock ?? TimeProvider.System;
        _scanner = new LibraryScanner(library, _clock);

        Sorts =
        [
            new SortOption(VideoSort.RecentlyAdded, "최근 추가"),
            new SortOption(VideoSort.RecentlyPlayed, "최근 재생"),
            new SortOption(VideoSort.Title, "제목"),
            new SortOption(VideoSort.MostPlayed, "많이 재생"),
        ];
        Layouts =
        [
            new LayoutOption(LibraryLayout.Large, "큰 카드", "view-large"),
            new LayoutOption(LibraryLayout.Small, "작은 카드", "view-small"),
            new LayoutOption(LibraryLayout.List, "목록", "view-list"),
        ];

        _sort = sort;
        _layout = layout;
        MarkSelectedOptions();
    }

    public ObservableCollection<VideoCardItem> Videos { get; } = [];
    public ObservableCollection<DirectoryCardItem> Directories { get; } = [];
    public ObservableCollection<BreadcrumbItem> Breadcrumbs { get; } = [];

    /// <summary>지금 보고 있는 디렉토리. null 이면 최상위.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoUp))]
    private long? _currentDirectoryId;

    /// <summary>디렉토리 안인데 아무것도 없다.</summary>
    [ObservableProperty] private bool _isDirectoryEmpty;

    public bool CanGoUp => CurrentDirectoryId is not null;

    /// <summary>마지막으로 읽은 디렉토리 구조.</summary>
    public DirectoryTree Tree { get; private set; } = new([]);
    public ObservableCollection<TagChip> Tags { get; } = [];
    public IReadOnlyList<SortOption> Sorts { get; }
    public IReadOnlyList<LayoutOption> Layouts { get; }

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private string? _selectedTag;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortLabel))]
    private VideoSort _sort;

    /// <summary>보기 방식. 같은 목록을 다르게 그릴 뿐이라 다시 읽지 않는다. (D-13)</summary>
    [ObservableProperty] private LibraryLayout _layout;

    public string SortLabel => Sorts.First(s => s.Sort == Sort).Label;

    /// <summary>목록 보기의 마지막 칸 이름. 정렬 기준이 되는 값을 보여 준다.</summary>
    [ObservableProperty] private string _sortColumnHeader = "";

    /// <summary>라이브러리에 영상이 하나도 없다 — 첫 실행 안내를 띄운다.</summary>
    [ObservableProperty] private bool _isEmpty = true;

    /// <summary>영상은 있지만 검색 · 필터 결과가 없다.</summary>
    [ObservableProperty] private bool _hasNoResults;

    /// <summary>
    /// 맨 위에 크게 보여 주는 마지막에 본 영상. 최상위에서 검색 · 필터 없이 볼 때만 있다.
    /// 어느 디렉토리에 있든 나오므로, 찾아 들어가지 않고 바로 이어서 볼 수 있다. (D-12)
    /// </summary>
    [ObservableProperty] private VideoCardItem? _hero;

    /// <summary>큰 영상의 색. 디렉토리나 검색으로 큰 영상이 사라져도 색은 그대로 둔다.</summary>
    [ObservableProperty] private ArtPalette _heroPalette = ArtPalette.Default;

    [ObservableProperty] private string _listHeader = "";
    [ObservableProperty] private string? _scanStatus;
    [ObservableProperty] private bool _isScanning;

    /// <summary>마지막 스캔에서 아직 쓰는 중이라 올리지 않은 파일 수. 셸이 보고 잠시 뒤 다시 읽는다.</summary>
    public int PendingFiles { get; private set; }
    [ObservableProperty] private int _folderCount;

    public bool IsFiltered => !string.IsNullOrWhiteSpace(SearchText) || SelectedTag is not null;

    /// <summary>셸이 연결한다. 파일 경로를 받아 플레이어로 연다.</summary>
    public Func<string, Task>? OpenPath { get; set; }

    /// <summary>셸이 연결한다. 알림 배너에 메시지를 띄운다.</summary>
    public Action<string>? Notify { get; set; }

    /// <summary>셸이 연결한다. 태그 편집 창을 띄우고, 저장하면 새 태그 목록을 돌려준다.</summary>
    public Func<VideoCardItem, IReadOnlyList<string>, IReadOnlyList<string>?>? EditTagsDialog { get; set; }

    /// <summary>셸이 연결한다. 폴더 관리 창을 띄운다.</summary>
    public Action? FoldersDialog { get; set; }

    /// <summary>셸이 연결한다. (제목, 안내, 처음 값, 검사) → 입력한 이름 또는 취소 시 null.</summary>
    public Func<string, string, string, Func<string, string?>, string?>? PromptName { get; set; }

    /// <summary>셸이 연결한다. (확인 질문, 실행 버튼 이름) → 예/아니오. 질문의 첫 문단이 제목이 된다.</summary>
    public Func<string, string, bool>? Confirm { get; set; }

    /// <summary>셸이 연결한다. (제목, 안내, 지금 위치, 고를 수 없는 디렉토리) → 고른 곳. 취소면 null.</summary>
    public Func<string, string, long?, IReadOnlySet<long>?, DirectoryPick?>? PickDirectory { get; set; }

    // ── 여러 영상 선택 (D-11) ────────────────────────────────────────────────
    //
    // 선택은 카드가 아니라 id 로 기억한다. 목록을 다시 읽으면 카드는 새로 만들어지고,
    // "모두 선택" 은 아직 펼치지 않은 영상까지 포함하기 때문이다.

    private readonly HashSet<long> _selection = [];
    private long? _selectionAnchor;

    public int SelectedCount => _selection.Count;
    public bool HasSelection => _selection.Count > 0;
    public string SelectionText => $"{SelectedCount}개 선택";

    /// <summary>한 장을 고르거나 뺀다. (Ctrl+클릭 · 카드의 체크)</summary>
    public void ToggleSelection(VideoCardItem item)
    {
        if (!_selection.Remove(item.VideoId)) _selection.Add(item.VideoId);
        _selectionAnchor = item.VideoId;
        OnSelectionChanged();
    }

    /// <summary>마지막으로 고른 카드부터 이 카드까지 더한다. (Shift+클릭)</summary>
    public void SelectRangeTo(VideoCardItem item)
    {
        var to = Videos.IndexOf(item);
        var anchor = Videos.FirstOrDefault(v => v.VideoId == _selectionAnchor);
        var from = anchor is null ? to : Videos.IndexOf(anchor);
        for (var i = Math.Min(from, to); i >= 0 && i <= Math.Max(from, to); i++) _selection.Add(Videos[i].VideoId);
        if (anchor is null) _selectionAnchor = item.VideoId;
        OnSelectionChanged();
    }

    /// <summary>지금 조건의 영상 모두. 아직 펼치지 않은 것도 들어간다. (Ctrl+A)</summary>
    [RelayCommand]
    private async Task SelectAll()
    {
        if (_shownQuery is not { } query) return;
        var generation = _refreshGeneration;
        var items = await _library.QueryAsync(query with { Limit = int.MaxValue, Offset = 0 });
        if (generation != _refreshGeneration) return;   // 그사이 목록이 바뀌었다
        _selection.UnionWith(items.Select(i => i.Video.Id));
        OnSelectionChanged();
    }

    [RelayCommand]
    public void ClearSelection()
    {
        _selectionAnchor = null;
        if (_selection.Count == 0) return;
        _selection.Clear();
        OnSelectionChanged();
    }

    private void OnSelectionChanged()
    {
        foreach (var card in Videos) card.IsSelected = _selection.Contains(card.VideoId);
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionText));
    }

    /// <summary>이 카드를 옮길 때 함께 옮길 영상. 고른 카드면 선택 전체, 아니면 그 한 편.</summary>
    private IReadOnlyCollection<long> MoveSetOf(VideoCardItem item) => item.IsSelected ? _selection.ToList() : [item.VideoId];

    /// <summary>이 카드(고른 카드면 선택 전체)를 여기로 옮기면 달라지는 것이 있는가. 검색 결과는 여러 곳에서 온다.</summary>
    public bool CanMoveTo(VideoCardItem item, long? directoryId)
        => item.IsSelected ? IsFiltered || directoryId != CurrentDirectoryId : item.DirectoryId != directoryId;

    // ── 목록 ─────────────────────────────────────────────────────────────────

    public async Task RefreshAsync()
    {
        var generation = ++_refreshGeneration;

        var entries = await _library.GetDirectoriesAsync();
        var tree = new DirectoryTree(entries.Select(e => e.Directory));
        if (!tree.Contains(CurrentDirectoryId))
        {
            // 보고 있던 디렉토리가 지워졌다 (다른 경로로). 최상위로
            _suppressDirectoryRefresh = true;   // 여기서 바로 이어서 읽으므로 변경 알림의 조회는 건너뛴다
            CurrentDirectoryId = null;
            _suppressDirectoryRefresh = false;
        }

        var filtered = IsFiltered;
        var query = new VideoQuery(SearchText, SelectedTag, Sort, PageSize,
            new DirectoryFilter(CurrentDirectoryId, IncludeSubdirectories: filtered));
        // 같은 목록을 다시 읽는 것이면(영상을 보고 돌아온 경우 등) 이미 펼친 만큼 읽어 스크롤 위치를 지킨다
        var limit = query == _shownQuery ? Math.Max(PageSize, Videos.Count) : PageSize;
        var items = await _library.QueryAsync(query with { Limit = limit });
        var total = await _library.CountAsync(query);
        var folders = await _library.GetFoldersAsync();
        var tags = await _library.GetTagsAsync();
        var last = filtered || CurrentDirectoryId is not null
            ? null
            : (await _library.QueryAsync(new VideoQuery(Sort: VideoSort.RecentlyPlayed, Limit: 1))).FirstOrDefault();
        var anyVideo = items.Count > 0 || (await _library.QueryAsync(new VideoQuery(Limit: 1))).Count > 0;
        if (generation != _refreshGeneration) return;   // 그사이 검색어가 또 바뀌었다

        // 디렉토리나 검색 조건이 바뀌면 고른 것을 푼다. 보이지 않는 영상이 함께 옮겨지면 안 된다
        if (_shownQuery is { } shown && shown with { Sort = query.Sort } != query) ClearSelection();

        Tree = tree;
        ShowHero(last);
        _shownQuery = query;
        SortColumnHeader = query.Sort switch
        {
            VideoSort.RecentlyAdded => "추가한 날",
            VideoSort.MostPlayed => "재생 횟수",
            _ => "마지막 재생",
        };
        Videos.Clear();
        AddCards(items, filtered);

        Directories.Clear();
        if (!filtered)
        {
            var direct = entries.ToDictionary(e => e.Directory.Id, e => e.VideoCount);
            foreach (var dir in tree.Children(CurrentDirectoryId))
            {
                var subtree = tree.SelfAndDescendants(dir.Id);
                Directories.Add(new DirectoryCardItem(
                    dir.Id, dir.Name, subtree.Sum(id => direct.GetValueOrDefault(id)), tree.Children(dir.Id).Count));
            }
        }

        Breadcrumbs.Clear();
        Breadcrumbs.Add(new BreadcrumbItem(null, "라이브러리", CurrentDirectoryId is null));
        foreach (var dir in tree.PathTo(CurrentDirectoryId))
            Breadcrumbs.Add(new BreadcrumbItem(dir.Id, dir.Name, dir.Id == CurrentDirectoryId));

        // 선택한 태그가 더는 어떤 영상에도 없으면 필터를 푼다
        if (SelectedTag is { } selected && !tags.Any(t => string.Equals(t.Name, selected, StringComparison.OrdinalIgnoreCase)))
        {
            SelectedTag = null;
            return;   // OnSelectedTagChanged 가 다시 조회한다
        }

        Tags.Clear();
        foreach (var tag in tags)
        {
            Tags.Add(new TagChip(tag.Name, tag.Count)
            {
                IsSelected = string.Equals(tag.Name, SelectedTag, StringComparison.OrdinalIgnoreCase),
            });
        }

        FolderCount = folders.Count;
        IsEmpty = !anyVideo && tree.All.Count == 0;
        HasNoResults = !IsEmpty && filtered && Videos.Count == 0;
        IsDirectoryEmpty = !IsEmpty && !filtered && Videos.Count == 0 && Directories.Count == 0;
        ListHeader = filtered
            ? CurrentDirectoryId is null ? $"검색 결과 {total}" : $"검색 결과 {total} · 이 디렉토리와 그 아래"
            : Directories.Count > 0 ? $"디렉토리 {Directories.Count} · 영상 {total}" : $"영상 {total}";
        HasMore = Videos.Count < total;
        OnPropertyChanged(nameof(IsFiltered));
    }

    private void ShowHero(LibraryItem? last)
    {
        if (last?.Video.LastPlayedAt is null || !File.Exists(last.Video.Path))
        {
            Hero = null;
            return;
        }

        var thumbnail = _paths.ThumbnailFor(last.Video.Fingerprint);
        HeroPalette = ArtPalette.FromFile(thumbnail);
        Hero = new VideoCardItem(last, thumbnail, _clock.GetUtcNow(), thumbnailWidth: 1280);
    }

    private void AddCards(IEnumerable<LibraryItem> items, bool filtered)
    {
        var now = _clock.GetUtcNow();
        foreach (var item in items)
        {
            // 검색 결과는 여러 디렉토리에서 오므로 어디 있는지 적어 준다
            var location = filtered && item.Video.DirectoryId != CurrentDirectoryId ? Tree.DisplayPath(item.Video.DirectoryId) : "";
            Videos.Add(new VideoCardItem(item, _paths.ThumbnailFor(item.Video.Fingerprint), now, location, sort: _shownQuery?.Sort ?? Sort)
            {
                IsSelected = _selection.Contains(item.Video.Id),
            });
        }
    }

    /// <summary>아직 펼치지 않은 영상이 남아 있다.</summary>
    [ObservableProperty] private bool _hasMore;

    /// <summary>다음 묶음을 이어서 읽는다. 목록을 끝 가까이 내리면 화면이 부른다.</summary>
    public async Task LoadMoreAsync()
    {
        if (!HasMore || _loadingMore || _shownQuery is not { } query) return;

        _loadingMore = true;
        try
        {
            var generation = _refreshGeneration;
            var items = await _library.QueryAsync(query with { Offset = Videos.Count });
            if (generation != _refreshGeneration) return;   // 그사이 목록이 바뀌었다

            // 스캔이 도는 중이면 순서가 밀려 이미 있는 영상이 다시 올 수 있다
            var shown = Videos.Select(v => v.VideoId).ToHashSet();
            AddCards(items.Where(i => !shown.Contains(i.Video.Id)), query.Directory is { IncludeSubdirectories: true });
            HasMore = items.Count == query.Limit;
        }
        finally
        {
            _loadingMore = false;
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        _searchDelay?.Cancel();
        if (_suppressSearchRefresh) return;
        var cts = _searchDelay = new CancellationTokenSource();
        _ = DebouncedRefreshAsync(cts.Token);
    }

    private async Task DebouncedRefreshAsync(CancellationToken ct)
    {
        try { await Task.Delay(SearchDebounce, ct); }
        catch (TaskCanceledException) { return; }
        await RefreshAsync();
    }

    partial void OnSelectedTagChanged(string? value) => _ = RefreshAsync();

    partial void OnCurrentDirectoryIdChanged(long? value)
    {
        if (!_suppressDirectoryRefresh) _ = RefreshAsync();
    }

    partial void OnSortChanged(VideoSort value)
    {
        MarkSelectedOptions();
        _ = RefreshAsync();
    }

    partial void OnLayoutChanged(LibraryLayout value) => MarkSelectedOptions();

    private void MarkSelectedOptions()
    {
        foreach (var option in Sorts) option.IsSelected = option.Sort == Sort;
        foreach (var option in Layouts) option.IsSelected = option.Layout == Layout;
    }

    [RelayCommand]
    private void SelectSort(SortOption option) => Sort = option.Sort;

    [RelayCommand]
    private void SelectLayout(LayoutOption option) => Layout = option.Layout;

    /// <summary>태그 칩: 누르면 그 태그로 거르고, 다시 누르면 푼다.</summary>
    [RelayCommand]
    private void ToggleTag(TagChip chip)
        => SelectedTag = string.Equals(SelectedTag, chip.Name, StringComparison.OrdinalIgnoreCase) ? null : chip.Name;

    [RelayCommand]
    private void ClearFilters()
    {
        _suppressSearchRefresh = true;   // 아래에서 바로 조회하므로 디바운스 조회는 건너뛴다
        SearchText = "";
        _suppressSearchRefresh = false;
        if (SelectedTag is null) _ = RefreshAsync();
        else SelectedTag = null;
    }

    [RelayCommand]
    private async Task OpenVideo(VideoCardItem item)
    {
        if (item.IsMissing)
        {
            // 다시 찾기(FR-105)는 아직. 지금은 무엇이 문제인지만 알린다.
            Notify?.Invoke($"파일을 찾을 수 없습니다 — 옮겨졌거나 삭제됐습니다.\n{item.Path}");
            return;
        }

        if (OpenPath is not null) await OpenPath(item.Path);
    }

    [RelayCommand]
    private async Task EditTags(VideoCardItem item)
    {
        if (EditTagsDialog?.Invoke(item, Tags.Select(t => t.Name).ToList()) is not { } tags) return;
        await SetTagsAsync(item, tags);
    }

    /// <summary>태그를 저장하고 목록을 다시 읽는다. 대화상자 없이 부를 수 있게 따로 둔다.</summary>
    public async Task SetTagsAsync(VideoCardItem item, IEnumerable<string> tags)
    {
        await _library.SetVideoTagsAsync(item.VideoId, tags);
        await RefreshAsync();
    }

    // ── 디렉토리 (D-10) ──────────────────────────────────────────────────────

    [RelayCommand]
    private void OpenDirectory(DirectoryCardItem item) => CurrentDirectoryId = item.Id;

    [RelayCommand]
    private void NavigateTo(BreadcrumbItem item) => CurrentDirectoryId = item.Id;

    /// <summary>한 단계 위로. 최상위면 아무 일도 없다. (Backspace)</summary>
    [RelayCommand]
    public void GoUp()
    {
        if (CurrentDirectoryId is { } id) CurrentDirectoryId = Tree.Find(id)?.ParentId;
    }

    /// <summary>이 이름을 이 곳에 쓸 수 있는가. 문제가 있으면 안내 문구.</summary>
    public string? ValidateDirectoryName(long? parentId, string name, long? exceptId = null)
    {
        string normalized;
        try { normalized = DirectoryRules.NormalizeName(name); }
        catch (LibraryRuleException ex) { return ex.Message; }

        return Tree.Children(parentId).Any(d => d.Id != exceptId && string.Equals(d.Name, normalized, StringComparison.OrdinalIgnoreCase))
            ? $"이 곳에 이미 '{normalized}' 이(가) 있습니다."
            : null;
    }

    [RelayCommand]
    private async Task CreateDirectory()
    {
        var parent = CurrentDirectoryId;
        var initial = DirectoryRules.UniqueName(DirectoryRules.DefaultNewName, Tree.Children(parent).Select(d => d.Name));
        var name = PromptName?.Invoke(
            "새 디렉토리", $"{Tree.DisplayPath(parent)} 안에 만듭니다. 실제 파일이나 폴더는 만들지 않습니다.",
            initial, n => ValidateDirectoryName(parent, n));
        if (name is not null) await CreateDirectoryAsync(name);
    }

    public Task<bool> CreateDirectoryAsync(string name)
        => RunRuleAsync(() => _library.CreateDirectoryAsync(CurrentDirectoryId, name));

    [RelayCommand]
    private async Task RenameDirectory(DirectoryCardItem item)
    {
        var parent = Tree.Find(item.Id)?.ParentId;
        var name = PromptName?.Invoke("이름 바꾸기", $"'{item.Name}' 의 새 이름", item.Name,
            n => ValidateDirectoryName(parent, n, exceptId: item.Id));
        if (name is not null) await RenameDirectoryAsync(item, name);
    }

    public Task<bool> RenameDirectoryAsync(DirectoryCardItem item, string name)
        => RunRuleAsync(() => _library.RenameDirectoryAsync(item.Id, name));

    [RelayCommand]
    private async Task DeleteDirectory(DirectoryCardItem item)
    {
        var parentPath = Tree.DisplayPath(Tree.Find(item.Id)?.ParentId);
        var ok = Confirm?.Invoke(
            $"'{item.Name}' 디렉토리를 삭제할까요?\n\n" +
            $"안에 있는 영상 {item.VideoCount}개와 하위 디렉토리는 '{parentPath}' 로 올라갑니다.\n" +
            "영상 기록과 실제 파일은 지워지지 않습니다.", "디렉토리 삭제") ?? true;
        if (ok) await DeleteDirectoryAsync(item);
    }

    public Task<bool> DeleteDirectoryAsync(DirectoryCardItem item)
        => RunRuleAsync(() => _library.DeleteDirectoryAsync(item.Id));

    [RelayCommand]
    private async Task MoveDirectoryTo(DirectoryCardItem item)
    {
        var pick = PickDirectory?.Invoke(
            "디렉토리 옮기기", $"'{item.Name}' 을(를) 어디로 옮길까요? 안의 영상과 디렉토리가 함께 옮겨집니다.",
            Tree.Find(item.Id)?.ParentId, Tree.SelfAndDescendants(item.Id));
        if (pick is not null) await MoveDirectoryAsync(item.Id, pick.DirectoryId);
    }

    public Task<bool> MoveDirectoryAsync(long directoryId, long? newParentId)
        => RunRuleAsync(() => _library.MoveDirectoryAsync(directoryId, newParentId));

    [RelayCommand]
    private async Task MoveVideoTo(VideoCardItem item)
    {
        var ids = MoveSetOf(item);
        await PickAndMoveAsync(ids, ids.Count > 1 ? $"고른 영상 {ids.Count}개를" : $"'{item.Title}' 을(를)", item.DirectoryId);
    }

    /// <summary>고른 영상을 한꺼번에 옮긴다. (선택 막대의 버튼)</summary>
    [RelayCommand]
    private Task MoveSelection()
        => HasSelection ? PickAndMoveAsync(_selection.ToList(), $"고른 영상 {SelectedCount}개를", CurrentDirectoryId) : Task.CompletedTask;

    private async Task PickAndMoveAsync(IReadOnlyCollection<long> ids, string what, long? current)
    {
        var pick = PickDirectory?.Invoke(
            "디렉토리로 이동", $"{what} 어디로 옮길까요? 실제 파일 위치는 바뀌지 않습니다.", current, null);
        if (pick is not null) await MoveVideosAsync(ids, pick.DirectoryId);
    }

    public Task<bool> MoveVideoAsync(long videoId, long? directoryId) => MoveVideosAsync([videoId], directoryId);

    /// <summary>끌어다 놓기. 고른 카드를 끌었으면 선택 전체가 간다.</summary>
    public Task<bool> MoveCardAsync(VideoCardItem item, long? directoryId) => MoveVideosAsync(MoveSetOf(item), directoryId);

    private Task<bool> MoveVideosAsync(IReadOnlyCollection<long> ids, long? directoryId)
        => RunRuleAsync(async () =>
        {
            await _library.MoveVideosAsync(ids, directoryId);
            if (ids.Any(_selection.Contains)) ClearSelection();   // 옮기고 나면 끝난 선택이다
        });

    // ── 목록에서 제거 (FR-108) ───────────────────────────────────────────────

    [RelayCommand]
    private async Task RemoveVideo(VideoCardItem item)
    {
        var ok = Confirm?.Invoke(
            $"'{item.Title}' 을(를) 목록에서 제거할까요?\n\n" +
            "실제 파일은 지우지 않습니다. 이 영상의 북마크 · 오프셋 · 태그 기록은 함께 지워집니다.\n" +
            "녹화 폴더 안의 파일이어도 다시 올라오지 않습니다. 파일을 직접 열면 다시 목록에 들어옵니다.", "목록에서 제거") ?? true;
        if (ok) await RemoveVideosAsync([item.VideoId]);
    }

    /// <summary>디렉토리와 그 아래 모든 영상을 목록에서 제거한다. 디렉토리 자체는 남긴다.</summary>
    [RelayCommand]
    private async Task RemoveDirectoryVideos(DirectoryCardItem item)
    {
        var ids = await VideoIdsInAsync(item.Id);
        if (ids.Count == 0)
        {
            Notify?.Invoke($"'{item.Name}' 안에는 영상이 없습니다.");
            return;
        }

        var ok = Confirm?.Invoke(
            $"'{item.Name}' 과(와) 그 아래 디렉토리에 있는 영상 {ids.Count}개를 모두 목록에서 제거할까요?\n\n" +
            "디렉토리는 남습니다. 실제 파일은 지우지 않습니다. 영상들의 북마크 · 오프셋 · 태그 기록은 함께 지워집니다.\n" +
            "녹화 폴더 안의 파일이어도 다시 올라오지 않습니다.", "모두 제거") ?? true;
        if (ok) await RemoveVideosAsync(ids);
    }

    /// <summary>디렉토리와 그 아래의 모든 영상 id.</summary>
    public async Task<IReadOnlyList<long>> VideoIdsInAsync(long directoryId)
        => (await _library.QueryAsync(new VideoQuery(Limit: int.MaxValue, Directory: new DirectoryFilter(directoryId, true))))
            .Select(i => i.Video.Id).ToList();

    public async Task<int> RemoveVideosAsync(IReadOnlyCollection<long> videoIds)
    {
        var removed = await _library.RemoveVideosAsync(videoIds);
        _selection.ExceptWith(videoIds);
        OnSelectionChanged();
        await RefreshAsync();
        Notify?.Invoke(
            $"영상 {removed}개를 목록에서 제거했습니다 (파일은 그대로). " +
            "되돌리려면 녹화 폴더 창의 [모두 다시 포함] — 기록은 새로 시작합니다.");
        return removed;
    }

    /// <summary>규칙 위반은 알림 배너로 보여 주고 false. 성공하면 목록을 다시 읽는다.</summary>
    private async Task<bool> RunRuleAsync(Func<Task> action)
    {
        try
        {
            await action();
            await RefreshAsync();
            return true;
        }
        catch (LibraryRuleException ex)
        {
            Notify?.Invoke(ex.Message);
            await RefreshAsync();
            return false;
        }
    }

    // ── 폴더 · 스캔 (FR-104) ─────────────────────────────────────────────────

    [RelayCommand]
    private async Task ManageFolders()
    {
        FoldersDialog?.Invoke();
        await RefreshAsync();       // 폴더를 해제해 빠진 영상을 반영
        await ScanFoldersAsync();   // 새로 추가한 폴더를 읽는다
    }

    /// <summary>
    /// 등록된 폴더를 모두 훑는다. 이미 도는 중이면 끝난 뒤 한 번 더 돈다.
    /// 아는 파일은 건너뛰므로 두 번째부터는 금방 끝난다.
    /// </summary>
    public Task ScanFoldersAsync()
    {
        if (_scanTask is { IsCompleted: false })
        {
            _rescanRequested = true;
            return _scanTask;
        }

        return _scanTask = RunScanLoopAsync();
    }

    private async Task RunScanLoopAsync()
    {
        IsScanning = true;
        try
        {
            do
            {
                _rescanRequested = false;
                await ScanOnceAsync();
            } while (_rescanRequested);
        }
        finally
        {
            IsScanning = false;
        }
    }

    private async Task ScanOnceAsync()
    {
        var folders = await _library.GetFoldersAsync();
        if (folders.Count == 0)
        {
            PendingFiles = 0;
            ScanStatus = null;
            return;
        }

        int registered = 0, failed = 0, pending = 0;
        var missing = new List<string>();
        var lastRefresh = _clock.GetUtcNow();

        foreach (var folder in folders)
        {
            // Progress<T> 는 만든 스레드(UI)로 보고를 돌려보낸다
            // 앱으로 돌아올 때마다 읽으므로, 새로 올릴 것이 없으면 조용히 지나간다
            var progress = new Progress<ScanProgress>(p =>
            {
                if (p.Registered > 0) ScanStatus = $"폴더 읽는 중… {Path.GetFileName(p.FolderPath)} · 영상 {p.Found}";
            });

            // 지문 계산과 SQLite 는 동기 IO 가 섞여 있어 UI 스레드에서 돌리면 화면이 멈춘다
            var result = await Task.Run(() => _scanner.ScanAsync(folder, progress));

            registered += result.Registered;
            failed += result.Failed;
            pending += result.Pending;
            if (result.FolderMissing) missing.Add(folder.Path);

            // 큰 폴더는 다 끝날 때까지 기다리지 않고 중간중간 목록에 올린다
            if (result.Registered > 0 && _clock.GetUtcNow() - lastRefresh > TimeSpan.FromSeconds(1))
            {
                await RefreshAsync();
                lastRefresh = _clock.GetUtcNow();
            }
        }

        var parts = new List<string>();
        if (registered > 0) parts.Add($"새 영상 {registered}개");
        if (pending > 0) parts.Add($"아직 저장 중인 영상 {pending}개 (끝나면 올립니다)");
        if (failed > 0) parts.Add($"읽지 못한 파일 {failed}개");
        if (missing.Count > 0) parts.Add($"찾을 수 없는 폴더 {missing.Count}개 ({string.Join(", ", missing)})");
        ScanStatus = parts.Count == 0 ? null : "폴더 확인 — " + string.Join(" · ", parts);
        PendingFiles = pending;

        // 달라진 것이 없으면 목록을 다시 만들지 않는다 — 돌아올 때마다 카드가 새로 그려지면 끌기 · 메뉴가 끊긴다
        if (registered > 0) await RefreshAsync();
    }
}

/// <summary>고른 곳. <c>DirectoryId</c> 가 null 이면 최상위.</summary>
public sealed record DirectoryPick(long? DirectoryId);

/// <param name="VideoCount">이 디렉토리와 그 아래 모든 영상 수.</param>
public sealed record DirectoryCardItem(long Id, string Name, int VideoCount, int SubdirectoryCount)
{
    public string CountText => SubdirectoryCount > 0 ? $"영상 {VideoCount} · 디렉토리 {SubdirectoryCount}" : $"영상 {VideoCount}";
}

/// <param name="Id">null 이면 최상위(라이브러리).</param>
public sealed record BreadcrumbItem(long? Id, string Name, bool IsCurrent);

public sealed partial class SortOption(VideoSort sort, string label) : ObservableObject
{
    public VideoSort Sort { get; } = sort;
    public string Label { get; } = label;
    [ObservableProperty] private bool _isSelected;
}

/// <summary>라이브러리의 보기 방식. 설정 파일에 이름으로 저장하므로 이름을 바꾸지 않는다. (D-13)</summary>
public enum LibraryLayout { Large, Small, List }

public sealed partial class LayoutOption(LibraryLayout layout, string label, string icon) : ObservableObject
{
    public LibraryLayout Layout { get; } = layout;
    public string Label { get; } = label;
    public string Icon { get; } = icon;
    [ObservableProperty] private bool _isSelected;
}

public sealed partial class TagChip(string name, int count) : ObservableObject
{
    public string Name { get; } = name;
    public int Count { get; } = count;
    public string Text => $"{Name}  {Count}";
    [ObservableProperty] private bool _isSelected;
}

/// <summary>목록 카드 한 장. (UI-BLUEPRINT §3)</summary>
public sealed partial class VideoCardItem : ObservableObject
{
    public VideoCardItem(LibraryItem source, string thumbnailPath, DateTimeOffset now, string locationText = "", int thumbnailWidth = 480,
        VideoSort sort = VideoSort.RecentlyPlayed)
    {
        var v = source.Video;
        VideoId = v.Id;
        DirectoryId = v.DirectoryId;
        LocationText = locationText;
        Path = v.Path;
        Title = v.Title;
        TagList = source.Tags;
        IsMissing = !File.Exists(v.Path);

        DurationText = v.DurationMs is { } d ? Timecode.FormatShort(TimeSpan.FromMilliseconds(d)) : "";
        Progress = v.Progress;
        PositionText = v.LastPlayedAt is null ? "" : Timecode.FormatShort(TimeSpan.FromMilliseconds(v.LastPositionMs))
                       + (DurationText.Length > 0 ? $" / {DurationText}" : "");
        LastPlayedText = v.LastPlayedAt is { } at ? Relative(now - at, at) : "재생 전";
        BookmarkCountText = source.BookmarkCount > 0 ? $"{source.BookmarkCount}" : "";
        BookmarkText = source.BookmarkCount > 0 ? $"북마크 {source.BookmarkCount}" : "";
        OffsetText = v.AvOffsetMs is { } ms and not 0 ? $"{ms:+0;-0} ms" : "";
        SpeedText = v.LastSpeed is { } s && Math.Abs(s - 1.0) > 0.001 ? $"{s:0.00}×" : "";
        TagsText = string.Join("  ", source.Tags.Select(t => "#" + t));
        MetaText = IsMissing
            ? "파일을 찾을 수 없음 — 옮겨졌거나 삭제됨"
            : string.Join(" · ", new[] { LastPlayedText, BookmarkText, SpeedText, OffsetText }.Where(t => t.Length > 0));
        SortText = IsMissing ? "파일 없음" : sort switch
        {
            VideoSort.RecentlyAdded => DateText(v.AddedAt),
            VideoSort.MostPlayed => $"{v.PlayCount}회",
            _ => LastPlayedText,
        };
        Thumbnail = IsMissing ? null : LoadThumbnail(thumbnailPath, thumbnailWidth);
    }

    /// <summary>여러 개 옮기기로 골랐는가.</summary>
    [ObservableProperty] private bool _isSelected;

    public long VideoId { get; }
    public long? DirectoryId { get; }

    /// <summary>검색 결과에서만: 이 영상이 있는 디렉토리 경로.</summary>
    public string LocationText { get; }
    public string Path { get; }
    public string Title { get; }
    public IReadOnlyList<string> TagList { get; }
    public bool IsMissing { get; }
    public string DurationText { get; }
    public double Progress { get; }

    /// <summary>지난번에 멈춘 곳과 길이. <c>1:34 / 3:13</c></summary>
    public string PositionText { get; }

    /// <summary>카드 아래 한 줄: 언제 봤는지 · 북마크 · 배속 · 오프셋.</summary>
    public string MetaText { get; }
    public string LastPlayedText { get; }
    public string BookmarkText { get; }

    /// <summary>목록 보기의 북마크 칸. 없으면 비운다.</summary>
    public string BookmarkCountText { get; }

    /// <summary>목록 보기의 마지막 칸: 정렬 기준이 되는 값.</summary>
    public string SortText { get; }
    public string OffsetText { get; }
    public string SpeedText { get; }
    public string TagsText { get; }
    public ImageSource? Thumbnail { get; }
    public bool HasThumbnail => Thumbnail is not null;

    private static string Relative(TimeSpan ago, DateTimeOffset at) => ago switch
    {
        { TotalMinutes: < 1 } => "방금",
        { TotalHours: < 1 } => $"{(int)ago.TotalMinutes}분 전",
        { TotalDays: < 1 } => $"{(int)ago.TotalHours}시간 전",
        { TotalDays: < 7 } => $"{(int)ago.TotalDays}일 전",
        _ => DateText(at),
    };

    private static string DateText(DateTimeOffset at) => at.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// 썸네일은 플레이어를 떠날 때마다 같은 이름으로 덮어쓴다. 그래서
    /// <c>OnLoad</c>(파일을 잡고 있지 않음)와 <c>IgnoreImageCache</c>(URI 가 같아도 새로 읽음)가 둘 다 필요하다.
    /// </summary>
    private static BitmapImage? LoadThumbnail(string path, int width)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.DecodePixelWidth = width;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;   // 깨진 썸네일은 없는 셈 친다
        }
    }
}
