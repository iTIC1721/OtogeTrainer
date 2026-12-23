using System.IO;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using OtogeTrainer.App.Library;
using OtogeTrainer.App.Player;
using OtogeTrainer.App.Settings;
using OtogeTrainer.Data;
using OtogeTrainer.Input;

namespace OtogeTrainer.App.Tests;

/// <summary>창 없이 조립한 앱. 엔진만 가짜이고 DB · 설정 파일은 임시 폴더의 진짜다.</summary>
internal sealed class ShellFixture
{
    private readonly string _dir;

    private ShellFixture(string dir)
    {
        _dir = dir;
        Paths = new AppPaths(dir);
        Database = new LibraryDatabase(Paths.DatabasePath);
        Videos = new SqliteVideoLibrary(Database);
        var keys = new PlaybackKeyMap();
        var presets = new OffsetPresetList();
        Shell = new ShellViewModel(
            new LibraryViewModel(Videos, Paths), new PlayerViewModel(Engine, Videos, Paths, keys, presets),
            Videos, keys, presets, new SettingsStore(Paths.SettingsPath));
    }

    public AppPaths Paths { get; }
    public LibraryDatabase Database { get; }
    public SqliteVideoLibrary Videos { get; }
    public FakeMediaEngine Engine { get; } = new();
    public ShellViewModel Shell { get; }

    public string MakeVideo(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, Guid.NewGuid().ToByteArray());
        return path;
    }

    public async Task ExecuteSqlAsync(string sql)
    {
        await using var conn = await Database.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>재생 위치 저장만 실패하게 한다. 디스크가 꽉 찼거나 DB 가 잠긴 상황을 흉내 낸다.</summary>
    public Task BreakPositionSavingAsync() => ExecuteSqlAsync(
        "CREATE TRIGGER broken BEFORE UPDATE OF last_position_ms ON videos BEGIN SELECT RAISE(ABORT, 'disk full'); END;");

    public static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++) await Task.Delay(5);
        if (!condition()) throw new TimeoutException("조건이 2초 안에 만족되지 않았습니다.");
    }

    /// <summary>앱과 같은 조건(STA · Dispatcher)에서 돌린다.</summary>
    public static Task RunAsync(Func<ShellFixture, Task> body)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.InvokeAsync(async () =>
            {
                var dir = Path.Combine(Path.GetTempPath(), "otoge-app-" + Guid.NewGuid().ToString("N"));
                try
                {
                    var app = new ShellFixture(dir);
                    await app.Database.MigrateAsync();
                    await body(app);
                    done.SetResult();
                }
                catch (Exception ex)
                {
                    done.SetException(ex);
                }
                finally
                {
                    SqliteConnection.ClearAllPools();
                    try { Directory.Delete(dir, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                    dispatcher.InvokeShutdown();
                }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }
}
