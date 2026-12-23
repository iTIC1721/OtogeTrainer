using OtogeTrainer.App.Library;
using Xunit;

namespace OtogeTrainer.App.Tests;

/// <summary>영상이 많을 때 목록을 나눠 읽기.</summary>
public sealed class LibraryPagingTests
{
    private const int Total = LibraryViewModel.PageSize * 2 + 50;

    private static Task AddVideosAsync(ShellFixture app) => app.ExecuteSqlAsync(
        $"""
         WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < {Total})
         INSERT INTO videos (fingerprint, path, title, file_size, added_at)
         SELECT '1:' || i, 'D:\rec\' || i || '.mp4', printf('clip %04d', i), 1, '2026-12-01T00:00:00Z' FROM n;
         """);

    [Fact]
    public Task 끝까지_내리면_모든_영상이_한_번씩_나온다() => ShellFixture.RunAsync(async app =>
    {
        await AddVideosAsync(app);
        var library = app.Shell.Library;
        await library.RefreshAsync();

        Assert.Equal(LibraryViewModel.PageSize, library.Videos.Count);
        Assert.Equal($"영상 {Total}", library.ListHeader);   // 펼친 수가 아니라 전체 수
        Assert.True(library.HasMore);

        await library.LoadMoreAsync();
        await library.LoadMoreAsync();
        await library.LoadMoreAsync();   // 더 없으면 아무 일도 없다

        Assert.False(library.HasMore);
        Assert.Equal(Total, library.Videos.Select(v => v.VideoId).Distinct().Count());
        Assert.Equal(Total, library.Videos.Count);
    });

    [Fact]
    public Task 같은_목록을_다시_읽으면_펼친_만큼_유지하고_조건이_바뀌면_처음부터() => ShellFixture.RunAsync(async app =>
    {
        await AddVideosAsync(app);
        var library = app.Shell.Library;
        await library.RefreshAsync();
        await library.LoadMoreAsync();

        await library.RefreshAsync();
        Assert.Equal(LibraryViewModel.PageSize * 2, library.Videos.Count);

        library.SearchText = "clip";
        await ShellFixture.WaitUntil(() => library.Videos.Count == LibraryViewModel.PageSize);
        Assert.Equal($"검색 결과 {Total}", library.ListHeader);
    });

    [Fact]
    public Task 이어_읽는_사이_목록이_바뀌면_섞이지_않는다() => ShellFixture.RunAsync(async app =>
    {
        await AddVideosAsync(app);
        var library = app.Shell.Library;
        await library.RefreshAsync();

        await Task.WhenAll(library.LoadMoreAsync(), library.LoadMoreAsync(), library.RefreshAsync());

        Assert.Equal(library.Videos.Count, library.Videos.Select(v => v.VideoId).Distinct().Count());
    });
}
