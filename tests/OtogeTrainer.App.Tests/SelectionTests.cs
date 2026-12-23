using OtogeTrainer.App.Library;
using OtogeTrainer.Core.Library;
using Xunit;

namespace OtogeTrainer.App.Tests;

/// <summary>영상 여러 개를 골라 한꺼번에 옮기기. (D-11)</summary>
public sealed class SelectionTests
{
    private const int Total = LibraryViewModel.PageSize + 20;

    private static async Task<(LibraryViewModel Library, long Target)> ArrangeAsync(ShellFixture app)
    {
        await app.ExecuteSqlAsync(
            $"""
             WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < {Total})
             INSERT INTO videos (fingerprint, path, title, file_size, added_at)
             SELECT '1:' || i, 'D:\rec\' || i || '.mp4', printf('clip %04d', i), 1, '2026-12-01T00:00:00Z' FROM n;
             """);
        var library = app.Shell.Library;
        await library.RefreshAsync();
        await library.CreateDirectoryAsync("IIDX");
        return (library, library.Directories.Single().Id);
    }

    private static async Task<int> CountInAsync(ShellFixture app, long directory)
        => await app.Videos.CountAsync(new VideoQuery(Directory: new DirectoryFilter(directory, false)));

    [Fact]
    public Task 고른_카드를_옮기면_선택_전체가_가고_안_고른_카드는_혼자_간다() => ShellFixture.RunAsync(async app =>
    {
        var (library, target) = await ArrangeAsync(app);
        library.ToggleSelection(library.Videos[1]);
        library.SelectRangeTo(library.Videos[4]);   // 1..4
        library.ToggleSelection(library.Videos[2]);
        Assert.Equal(3, library.SelectedCount);

        await library.MoveCardAsync(library.Videos[10], target);
        Assert.Equal(1, await CountInAsync(app, target));
        Assert.Equal(3, library.SelectedCount);     // 목록을 다시 읽어도 선택은 남는다
        Assert.Equal(3, library.Videos.Count(v => v.IsSelected));

        await library.MoveCardAsync(library.Videos.First(v => v.IsSelected), target);
        Assert.Equal(4, await CountInAsync(app, target));
        Assert.False(library.HasSelection);
    });

    [Fact]
    public Task 모두_선택은_아직_펼치지_않은_영상까지_옮긴다() => ShellFixture.RunAsync(async app =>
    {
        var (library, target) = await ArrangeAsync(app);
        Assert.Equal(LibraryViewModel.PageSize, library.Videos.Count);

        await library.SelectAllCommand.ExecuteAsync(null);
        Assert.Equal(Total, library.SelectedCount);
        await library.LoadMoreAsync();
        Assert.All(library.Videos, v => Assert.True(v.IsSelected));

        library.PickDirectory = (_, _, _, _) => new DirectoryPick(target);
        await library.MoveSelectionCommand.ExecuteAsync(null);

        Assert.Equal(Total, await CountInAsync(app, target));
        Assert.Empty(library.Videos);
    });

    [Fact]
    public Task 디렉토리를_옮겨_다니거나_검색하면_선택이_풀리고_정렬로는_안_풀린다() => ShellFixture.RunAsync(async app =>
    {
        var (library, target) = await ArrangeAsync(app);
        library.ToggleSelection(library.Videos[0]);
        library.Sort = VideoSort.Title;
        await library.RefreshAsync();
        Assert.Equal(1, library.SelectedCount);

        library.CurrentDirectoryId = target;
        await ShellFixture.WaitUntil(() => !library.HasSelection);

        library.CurrentDirectoryId = null;
        await ShellFixture.WaitUntil(() => library.Videos.Count > 0);
        library.ToggleSelection(library.Videos[0]);
        library.SearchText = "clip";
        await ShellFixture.WaitUntil(() => !library.HasSelection);
    });

    [Fact]
    public Task 옮기기를_취소하면_선택이_남는다() => ShellFixture.RunAsync(async app =>
    {
        var (library, _) = await ArrangeAsync(app);
        library.ToggleSelection(library.Videos[0]);
        library.PickDirectory = (_, _, _, _) => null;

        await library.MoveSelectionCommand.ExecuteAsync(null);

        Assert.Equal(1, library.SelectedCount);
    });
}
