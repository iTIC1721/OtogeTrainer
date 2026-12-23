using System.IO;
using Xunit;

namespace OtogeTrainer.App.Tests;

/// <summary>앱으로 돌아왔을 때 새 녹화 찾기. (FR-104)</summary>
public sealed class RescanTests
{
    private static async Task<string> StartWithFolderAsync(ShellFixture app)
    {
        var rec = Path.Combine(app.Paths.DataDirectory, "rec");
        Directory.CreateDirectory(rec);
        await app.Videos.AddFolderAsync(rec);
        await app.Shell.StartAsync();
        await app.Shell.Library.ScanFoldersAsync();
        return rec;
    }

    [Fact]
    public Task 앱으로_돌아오면_새_녹화가_올라온다() => ShellFixture.RunAsync(async app =>
    {
        await StartWithFolderAsync(app);
        app.Shell.OnAppDeactivated();
        app.MakeVideo(Path.Combine("rec", "new.mp4"));

        app.Shell.OnAppActivated();

        await ShellFixture.WaitUntil(() => app.Shell.Library.Videos.Count == 1);
    });

    [Fact]
    public Task 새_녹화가_없으면_목록을_다시_만들지_않는다() => ShellFixture.RunAsync(async app =>
    {
        await StartWithFolderAsync(app);
        app.MakeVideo(Path.Combine("rec", "a.mp4"));
        await app.Shell.Library.ScanFoldersAsync();
        var card = app.Shell.Library.Videos.Single();

        app.Shell.OnAppActivated();
        await app.Shell.Library.ScanFoldersAsync();

        Assert.Same(card, app.Shell.Library.Videos.Single());
    });

    [Fact]
    public Task 플레이어에서는_찾지_않고_라이브러리로_돌아갈_때_찾는다() => ShellFixture.RunAsync(async app =>
    {
        await StartWithFolderAsync(app);
        await app.Shell.OpenPathAsync(app.MakeVideo("a.mp4"));
        app.MakeVideo(Path.Combine("rec", "new.mp4"));

        app.Shell.OnAppActivated();
        Assert.False(app.Shell.Library.IsScanning);

        await app.Shell.BackToLibraryAsync();
        await ShellFixture.WaitUntil(() => app.Shell.Library.Videos.Count == 2);
    });
}
