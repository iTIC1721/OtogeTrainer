using System.IO;
using OtogeTrainer.App.Library;
using OtogeTrainer.App.Settings;
using OtogeTrainer.Core.Library;
using Xunit;

namespace OtogeTrainer.App.Tests;

/// <summary>정렬 드롭다운과 보기 방식. (D-13)</summary>
public sealed class LibraryLayoutTests
{
    [Fact]
    public Task 처음에는_최근_추가_순_큰_카드() => ShellFixture.RunAsync(app =>
    {
        var library = app.Shell.Library;
        Assert.Equal(VideoSort.RecentlyAdded, library.Sort);
        Assert.Equal("최근 추가", library.SortLabel);
        Assert.Equal(LibraryLayout.Large, library.Layout);
        Assert.Equal(VideoSort.RecentlyAdded, library.Sorts.Single(s => s.IsSelected).Sort);
        Assert.Equal(LibraryLayout.Large, library.Layouts.Single(l => l.IsSelected).Layout);
        return Task.CompletedTask;
    });

    [Fact]
    public Task 고른_정렬과_보기_방식은_바로_닫아도_저장되고_다시_켜면_복원된다() => ShellFixture.RunAsync(async app =>
    {
        var library = app.Shell.Library;
        library.SelectSortCommand.Execute(library.Sorts.Single(s => s.Sort == VideoSort.MostPlayed));
        library.SelectLayoutCommand.Execute(library.Layouts.Single(l => l.Layout == LibraryLayout.List));
        await app.Shell.ShutdownAsync();

        var saved = new SettingsStore(app.Paths.SettingsPath).Load(out var error);
        Assert.Null(error);
        var restored = new LibraryViewModel(app.Videos, app.Paths, sort: saved.LibrarySort, layout: saved.LibraryLayout);
        Assert.Equal("많이 재생", restored.SortLabel);
        Assert.Equal(VideoSort.MostPlayed, restored.Sorts.Single(s => s.IsSelected).Sort);
        Assert.Equal(LibraryLayout.List, restored.Layouts.Single(l => l.IsSelected).Layout);
    });

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "library": { "sort": "Nope", "layout": "99" } }""")]
    public Task 설정에_없거나_모르는_값이면_기본값(string json) => ShellFixture.RunAsync(app =>
    {
        File.WriteAllText(app.Paths.SettingsPath, json);
        var loaded = new SettingsStore(app.Paths.SettingsPath).Load(out var error);
        Assert.Null(error);
        Assert.Equal(VideoSort.RecentlyAdded, loaded.LibrarySort);
        Assert.Equal(LibraryLayout.Large, loaded.LibraryLayout);
        return Task.CompletedTask;
    });

    [Fact]
    public Task 목록의_마지막_칸은_정렬_기준을_보여_준다() => ShellFixture.RunAsync(async app =>
    {
        var library = app.Shell.Library;
        await app.Shell.OpenPathAsync(app.MakeVideo("a.mp4"));
        await app.Shell.BackToLibraryAsync();
        Assert.Equal("추가한 날", library.SortColumnHeader);
        Assert.Equal(DateTime.Now.ToString("yyyy-MM-dd"), library.Videos.Single().SortText);

        library.Sort = VideoSort.MostPlayed;
        await library.RefreshAsync();
        Assert.Equal("재생 횟수", library.SortColumnHeader);
        Assert.Equal("1회", library.Videos.Single().SortText);

        library.Sort = VideoSort.RecentlyPlayed;
        await library.RefreshAsync();
        Assert.Equal("마지막 재생", library.SortColumnHeader);
        Assert.Equal("방금", library.Videos.Single().SortText);
    });
}
