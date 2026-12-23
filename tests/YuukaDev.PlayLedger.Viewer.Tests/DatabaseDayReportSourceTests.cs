using System.IO;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Sessions;
using YuukaDev.PlayLedger.Core.Storage;
using YuukaDev.PlayLedger.Viewer.Day;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class DatabaseDayReportSourceTests
{
    private static readonly DateOnly Day = new(2026, 12, 22);
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 23, 0, 0, TimeSpan.Zero);

    private static DatabaseDayReportSource Source(string path, List<string> logs) =>
        new(path, TimeZoneInfo.Utc, TimeSpan.FromSeconds(90), logs.Add);

    // データベースがまだないときは，「ない」と返す
    [Fact]
    public void Load_NoDatabase_IsNoDatabase()
    {
        using var folder = new TempFolder();
        Assert.IsType<DayLoadResult.NoDatabase>(Source(folder.File("playledger.db"), []).Load(Day, Now));
    }

    // セッションのあるデータベースは，その日の集計を付けて返す
    [Fact]
    public void Load_DatabaseWithASession_IsLoadedWithTheReport()
    {
        using var folder = new TempFolder();
        using (var db = PlayLedgerDatabase.Open(folder.File("playledger.db")))
        {
            var game = new GameRepository(db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, Now);
            var sessions = new SessionRepository(db);
            sessions.Close(sessions.Insert(game.Id, Now.AddHours(-2), Now.AddHours(-2), SessionOrigin.Recorded).Id, Now.AddHours(-1));
        }

        var loaded = Assert.IsType<DayLoadResult.Loaded>(Source(folder.File("playledger.db"), []).Load(Day, Now));
        Assert.Equal(TimeSpan.FromHours(1), loaded.Report.Total);
    }

    // 版の違うデータベースは，読まずに「版が違う」と返し，ログに残す
    [Fact]
    public void Load_OtherSchemaVersion_IsVersionMismatchAndLogsIt()
    {
        using var folder = new TempFolder();
        using (var db = PlayLedgerDatabase.Open(folder.File("playledger.db")))
        {
            using var command = db.Connection.CreateCommand();
            command.CommandText = "PRAGMA user_version=2";
            command.ExecuteNonQuery();
        }

        var logs = new List<string>();
        Assert.IsType<DayLoadResult.VersionMismatch>(Source(folder.File("playledger.db"), logs).Load(Day, Now));
        Assert.StartsWith("error day:", Assert.Single(logs));
    }

    // データベースではないファイル．落ちずに，失敗として返す
    [Fact]
    public void Load_FileThatIsNotADatabase_IsFailedAndLogsIt()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("playledger.db"), new string('x', 4096));
        var logs = new List<string>();
        Assert.IsType<DayLoadResult.Failed>(Source(folder.File("playledger.db"), logs).Load(Day, Now));
        Assert.StartsWith("error day:", Assert.Single(logs));
    }

    // 読んだあと，データベースを握り続けない（記録係の入れ替えや，ファイルの差し替えを邪魔しない）
    [Fact]
    public void Load_AfterReturning_DoesNotKeepTheFileOpen()
    {
        using var folder = new TempFolder();
        PlayLedgerDatabase.Open(folder.File("playledger.db")).Dispose();
        Source(folder.File("playledger.db"), []).Load(Day, Now);
        File.Delete(folder.File("playledger.db"));   // 握っていれば，ここで例外になる
        Assert.False(File.Exists(folder.File("playledger.db")));
    }
}
