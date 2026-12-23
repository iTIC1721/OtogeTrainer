using Microsoft.Data.Sqlite;
using Xunit;

namespace OtogeTrainer.Data.Tests;

/// <summary>스키마를 올리기 전 자동 백업.</summary>
public sealed class BackupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "otoge-bak-" + Guid.NewGuid().ToString("N"));
    private readonly LibraryDatabase _db;

    public BackupTests() => _db = new LibraryDatabase(Path.Combine(_dir, "library.db"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch { /* 임시 폴더 */ }
    }

    private string[] Backups() => Directory.GetFiles(_dir, "*.bak*").Select(p => Path.GetFileName(p)!).ToArray();

    /// <summary>옛 버전 앱이 만든 DB. 영상 한 편이 들어 있다.</summary>
    private async Task CreateOldAsync(int version)
    {
        await using var conn = await _db.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode = WAL;"
            + string.Concat(Migrations.All.Where(m => m.Version <= version).Select(m => m.Sql))
            + $"PRAGMA user_version = {version};"
            + "INSERT INTO videos (fingerprint, path, title, file_size, added_at) VALUES ('1:a', 'D:\\a.mp4', '옛 영상', 1, '2026-09-16T00:00:00Z');";
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task 옛_DB를_올리면_올리기_전_사본이_남는다()
    {
        await CreateOldAsync(4);

        await _db.MigrateAsync();

        Assert.Equal(LibraryDatabase.LatestVersion, await _db.GetVersionAsync());
        Assert.Equal(["library.db.v4.bak"], Backups());

        var backup = new LibraryDatabase(_db.BackupPathFor(4));
        Assert.Equal(4, await backup.GetVersionAsync());
        await using var conn = await backup.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT title FROM videos;";
        Assert.Equal("옛 영상", await cmd.ExecuteScalarAsync());
    }

    [Fact]
    public async Task 새_DB나_이미_최신인_DB는_백업하지_않는다()
    {
        await _db.MigrateAsync();
        await _db.MigrateAsync();

        Assert.Empty(Backups());
    }

    [Fact]
    public async Task 백업하지_못하면_스키마를_올리지_않는다()
    {
        await CreateOldAsync(4);
        Directory.CreateDirectory(_db.BackupPathFor(4));   // 같은 이름의 폴더가 있어 파일을 놓을 수 없다

        await Assert.ThrowsAnyAsync<Exception>(() => _db.MigrateAsync());

        Assert.Equal(4, await _db.GetVersionAsync());
    }
}
