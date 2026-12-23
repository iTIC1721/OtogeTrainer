using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using OtogeTrainer.App.Settings;
using Xunit;

// SqliteConnection.ClearAllPools 가 프로세스 전체에 걸리므로 차례로 돌린다
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace OtogeTrainer.App.Tests;

public sealed class ShellViewModelTests
{
    [Fact]
    public Task 로딩_중에_다른_영상을_열면_새_영상이_열린다() => ShellFixture.RunAsync(async app =>
    {
        var (first, second) = (app.MakeVideo("a.mp4"), app.MakeVideo("b.mp4"));
        app.Engine.HoldLoads = true;

        var openFirst = app.Shell.OpenPathAsync(first);
        await ShellFixture.WaitUntil(() => app.Engine.Loaded.Count == 1);
        var openSecond = app.Shell.OpenPathAsync(second);
        await ShellFixture.WaitUntil(() => app.Engine.Loaded.Count == 2);
        await openFirst;
        app.Engine.CompleteLoad();
        await openSecond;

        Assert.True(app.Shell.IsPlayerScreen);
        Assert.True(app.Shell.Player.HasVideo);
        Assert.Equal(second, app.Shell.Player.Current?.Path);
        Assert.Null(app.Shell.Notice);
        // 밀려난 첫 영상의 기록이 "열리지 않는 파일" 로 지워지면 안 된다
        Assert.Equal(2, (await app.Videos.QueryAsync(new())).Count);
        // 아직 뜨지도 않은 영상의 썸네일로 이전 화면을 저장하면 안 된다
        Assert.Empty(app.Engine.SavedFrames);
    });

    [Fact]
    public Task 열리지_않는_파일은_라이브러리로_돌아가고_기록을_남기지_않는다() => ShellFixture.RunAsync(async app =>
    {
        app.Engine.HoldLoads = true;
        var open = app.Shell.OpenPathAsync(app.MakeVideo("bad.mp4"));
        await ShellFixture.WaitUntil(() => app.Engine.Loaded.Count == 1);
        app.Engine.FailLoad();
        await open;

        Assert.True(app.Shell.IsLibraryScreen);
        Assert.Equal("열 수 없는 파일", app.Shell.Notice);
        Assert.Empty(await app.Videos.QueryAsync(new()));
    });

    [Fact]
    public Task 전체화면에서_열리지_않는_파일을_열면_전체화면도_풀린다() => ShellFixture.RunAsync(async app =>
    {
        await app.Shell.OpenPathAsync(app.MakeVideo("a.mp4"));
        app.Shell.IsFullscreen = true;

        app.Engine.HoldLoads = true;
        var open = app.Shell.OpenPathAsync(app.MakeVideo("bad.mp4"));
        await ShellFixture.WaitUntil(() => app.Engine.Loaded.Count == 2);
        app.Engine.FailLoad();
        await open;

        Assert.True(app.Shell.IsLibraryScreen);
        Assert.False(app.Shell.IsFullscreen);
    });

    [Fact]
    public Task 읽기_권한이_없는_파일은_안내만_하고_화면을_바꾸지_않는다() => ShellFixture.RunAsync(async app =>
    {
        var path = app.MakeVideo("denied.mp4");
        var file = new FileInfo(path);
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData, AccessControlType.Deny);
        var security = file.GetAccessControl();
        security.AddAccessRule(deny);
        file.SetAccessControl(security);
        try
        {
            await app.Shell.OpenPathAsync(path);
        }
        finally
        {
            security.RemoveAccessRule(deny);
            file.SetAccessControl(security);
        }

        Assert.True(app.Shell.IsLibraryScreen);
        Assert.Contains("권한", app.Shell.Notice);
        Assert.Empty(app.Engine.Loaded);
    });

    [Fact]
    public Task 설정의_프리셋에_null_이_있어도_나머지를_읽는다() => ShellFixture.RunAsync(app =>
    {
        File.WriteAllText(app.Paths.SettingsPath, """{"offsetPresets":[null,{"name":"캡처보드","offsetMs":33}],"audio":{"volume":40}}""");

        var loaded = new SettingsStore(app.Paths.SettingsPath).Load(out var error);

        Assert.Null(error);
        Assert.Equal(40, loaded.Volume);
        Assert.Equal(("캡처보드", 33), (loaded.OffsetPresets.Items.Single().Name, loaded.OffsetPresets.Items.Single().OffsetMs));
        return Task.CompletedTask;
    });

    [Fact]
    public Task 저장에_실패해도_종료를_막지_않는다() => ShellFixture.RunAsync(async app =>
    {
        await app.Shell.OpenPathAsync(app.MakeVideo("a.mp4"));
        await app.BreakPositionSavingAsync();

        await app.Shell.ShutdownAsync();   // 예외가 나오면 창이 닫히지 않는다
    });

    [Fact]
    public Task 저장에_실패해도_라이브러리로_돌아가고_알린다() => ShellFixture.RunAsync(async app =>
    {
        await app.Shell.OpenPathAsync(app.MakeVideo("a.mp4"));
        await app.BreakPositionSavingAsync();

        await app.Shell.BackToLibraryAsync();

        Assert.True(app.Shell.IsLibraryScreen);
        Assert.Contains("저장하지 못했습니다", app.Shell.Notice);
    });

    [Fact]
    public Task 이전_영상_저장에_실패해도_다음_영상은_열린다() => ShellFixture.RunAsync(async app =>
    {
        await app.Shell.OpenPathAsync(app.MakeVideo("a.mp4"));
        await app.BreakPositionSavingAsync();
        var next = app.MakeVideo("b.mp4");

        await app.Shell.OpenPathAsync(next);

        Assert.Equal(next, app.Shell.Player.Current?.Path);
        Assert.True(app.Shell.Player.HasVideo);
        Assert.Contains("저장하지 못했습니다", app.Shell.Notice);
    });

    [Fact]
    public Task 재생_화면에서_북마크_저장에_실패하면_매번_알린다() => ShellFixture.RunAsync(async app =>
    {
        await app.Shell.OpenPathAsync(app.MakeVideo("a.mp4"));
        await app.ExecuteSqlAsync("CREATE TRIGGER broken BEFORE INSERT ON bookmarks BEGIN SELECT RAISE(ABORT, 'disk full'); END;");

        app.Shell.Player.SaveSlot(1);
        await ShellFixture.WaitUntil(() => app.Shell.Notice is not null);
        Assert.Contains("저장하지 못했습니다", app.Shell.Notice);

        app.Shell.Notice = null;
        app.Shell.Player.SaveSlot(2);
        await ShellFixture.WaitUntil(() => app.Shell.Notice is not null);
    });

    [Fact]
    public Task 위치_저장_실패는_이어지는_동안_한_번만_알린다() => ShellFixture.RunAsync(async app =>
    {
        await app.Shell.OpenPathAsync(app.MakeVideo("a.mp4"));
        await app.BreakPositionSavingAsync();

        app.Shell.Player.SetSpeed(0.5);
        await ShellFixture.WaitUntil(() => app.Shell.Notice is not null);

        app.Shell.Notice = null;
        app.Shell.Player.SetSpeed(0.75);
        await Task.Delay(200);
        Assert.Null(app.Shell.Notice);

        await app.ExecuteSqlAsync("DROP TRIGGER broken;");
        app.Shell.Player.SetSpeed(1.0);
        await Task.Delay(200);
        await app.BreakPositionSavingAsync();
        app.Shell.Player.SetSpeed(0.5);   // 성공한 뒤 다시 실패하면 다시 알린다
        await ShellFixture.WaitUntil(() => app.Shell.Notice is not null);
    });
}
