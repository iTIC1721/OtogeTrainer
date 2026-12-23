using System.IO;
using System.Windows.Input;
using System.Windows.Media;
using OtogeTrainer.Input;
using Xunit;

namespace OtogeTrainer.App.Tests;

/// <summary>"무대" 디자인(D-12)의 화면 로직: 영상에서 뽑는 색 · 맨 위의 큰 영상 · 재생 중 키 안내.</summary>
public sealed class StageDesignTests
{
    private static byte[] Pixels(params (Color Color, int Count)[] parts)
        => parts.SelectMany(p => Enumerable.Repeat(new[] { p.Color.B, p.Color.G, p.Color.R, (byte)255 }, p.Count).SelectMany(x => x)).ToArray();

    [Fact]
    public void 대부분_검은_화면이어도_선명한_색을_고른다()
    {
        var accent = ArtPalette.FromPixels(Pixels((Colors.Black, 900), (Color.FromRgb(220, 20, 40), 100))).Accent;
        Assert.True(accent.R > 200 && accent.R > accent.G + 60 && accent.R > accent.B + 40, accent.ToString());
    }

    [Fact]
    public void 색이_없는_영상은_기본색()
        => Assert.Equal(ArtPalette.Default, ArtPalette.FromPixels(Pixels((Colors.Black, 500), (Colors.Gray, 500))));

    [Fact]
    public void 어떤_색이_나와도_강조색_위의_어두운_글자가_읽힌다()
    {
        static double Luminance(Color c)
        {
            static double L(byte v) => v / 255.0 <= 0.04045 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
            return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
        }

        var background = Luminance(Color.FromRgb(0x0B, 0x0B, 0x0D));
        foreach (var color in new[] { Colors.Red, Colors.Lime, Colors.Blue, Colors.Yellow, Colors.Magenta, Colors.Cyan, Colors.Orange })
        {
            var accent = ArtPalette.FromPixels(Pixels((color, 10))).Accent;
            Assert.True((Luminance(accent) + 0.05) / (background + 0.05) >= 4.5, $"{color} → {accent}");
        }
    }

    [Fact]
    public Task 작은_아이콘은_잘리지_않고_줄어든다() => ShellFixture.RunAsync(_ =>
    {
        var icon = new OtogeTrainer.App.Controls.Icon { Kind = "play", Width = 14, Height = 14 };
        icon.Measure(new System.Windows.Size(100, 100));
        icon.Arrange(new System.Windows.Rect(0, 0, 14, 14));
        Assert.Equal(14, icon.ActualWidth);
        return Task.CompletedTask;
    });

    [Fact]
    public Task 큰_영상은_디렉토리_안에_있어도_나오고_검색하거나_들어가면_사라진다() => ShellFixture.RunAsync(async app =>
    {
        var library = app.Shell.Library;
        await library.RefreshAsync();
        Assert.Null(library.Hero);

        await app.Shell.OpenPathAsync(app.MakeVideo("older.mp4"));
        await app.Shell.OpenPathAsync(app.MakeVideo("latest.mp4"));
        await app.Shell.BackToLibraryAsync();
        Assert.Equal("latest", library.Hero?.Title);

        await library.CreateDirectoryAsync("게임");
        var directory = library.Directories.Single().Id;
        await library.MoveVideoAsync(library.Hero!.VideoId, directory);
        Assert.Equal("latest", library.Hero?.Title);
        Assert.DoesNotContain(library.Videos, v => v.Title == "latest");

        library.CurrentDirectoryId = directory;
        await ShellFixture.WaitUntil(() => library.Hero is null);
        library.CurrentDirectoryId = null;
        await ShellFixture.WaitUntil(() => library.Hero is not null);
        library.SearchText = "older";
        await ShellFixture.WaitUntil(() => library.Hero is null);
    });

    [Fact]
    public Task 파일이_없어진_영상은_크게_띄우지_않는다() => ShellFixture.RunAsync(async app =>
    {
        var path = app.MakeVideo("gone.mp4");
        await app.Shell.OpenPathAsync(path);
        await app.Shell.BackToLibraryAsync();
        File.Delete(path);
        await app.Shell.Library.RefreshAsync();
        Assert.Null(app.Shell.Library.Hero);
        Assert.True(app.Shell.Library.Videos.Single().IsMissing);
    });

    [Fact]
    public Task 키_안내는_지정한_키를_따르고_해제한_동작은_빠진다() => ShellFixture.RunAsync(async app =>
    {
        var player = app.Shell.Player;
        await app.Shell.OpenPathAsync(app.MakeVideo("a.mp4"));
        Assert.Equal("Space", player.KeyHints.Single().Keys.Single());

        player.TogglePlay();
        Assert.True(player.KeyHints[0] is { IsPrimary: true, Label: "일시정지" });
        Assert.Equal("F5", player.KeyHints[1].Keys.Single());

        app.Shell.KeyMap.Unbind(PlaybackAction.TogglePlay);
        Assert.DoesNotContain(player.KeyHints, h => h.Label == "재생 · 정지");
    });
}
