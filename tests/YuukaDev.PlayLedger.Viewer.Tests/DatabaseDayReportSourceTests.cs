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

    private static DatabaseDayReportSource Source(string path, List<string> logs, TimeZoneInfo? zone = null) =>
        new(path, zone ?? TimeZoneInfo.Utc, TimeSpan.FromSeconds(90), logs.Add);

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

    // 日の区切りは，読み元に渡したタイムゾーンの 0:00．UTC+9 では，12-22 16:00Z（現地では 12-23 01:00）に始まったセッションは，12-23 にだけ出て，12-22 には出ない
    // （タイムゾーンを渡し忘れる・捨てると，12-22 に出てしまう）
    [Fact]
    public void Load_ZoneAheadOfUtc_PutsTheSessionOnTheLocalDayOnly()
    {
        using var folder = new TempFolder();
        using (var db = PlayLedgerDatabase.Open(folder.File("playledger.db")))
        {
            var game = new GameRepository(db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, Now);
            var sessions = new SessionRepository(db);
            var session = sessions.Insert(game.Id, TestData.At("16:00:00"), TestData.At("16:00:00"), SessionOrigin.Recorded);
            sessions.Close(session.Id, TestData.At("17:00:00"));
        }

        var source = Source(folder.File("playledger.db"), [], TestData.Plus9);
        var onThe22nd = Assert.IsType<DayLoadResult.Loaded>(source.Load(Day, Now));
        var onThe23rd = Assert.IsType<DayLoadResult.Loaded>(source.Load(Day.AddDays(1), Now));

        Assert.Empty(onThe22nd.Report.Sessions);
        Assert.Equal(TimeSpan.FromHours(1), onThe23rd.Report.Total);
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

    // データの中の値が範囲外（終了の時刻が，日時に直せない大きさ）でも，例外にせず「読めなかった」と返し，ログに例外の型と内容を 1 行残す．
    // 同じ内容が続く間は，1 回だけ（手で直した記録や，--database で指した確認用のデータで，画面が終わってしまわないようにする）
    [Fact]
    public void Load_SessionWithAnOutOfRangeValue_IsFailedAndLogsTheExceptionOnce()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        using (var db = PlayLedgerDatabase.Open(path))
        {
            var game = new GameRepository(db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, Now);

            // 開始は範囲内（その日に重なるので読まれる）で，終了が long の最大値の行．
            using var command = db.Connection.CreateCommand();
            command.CommandText = "INSERT INTO sessions(game_id, start_utc_ms, end_utc_ms, last_seen_utc_ms) VALUES($game, $start, 9223372036854775807, $start)";
            command.Parameters.AddWithValue("$game", game.Id);
            command.Parameters.AddWithValue("$start", Now.AddHours(-1).ToUnixTimeMilliseconds());
            command.ExecuteNonQuery();
        }

        var logs = new List<string>();
        var source = Source(path, logs);

        Assert.IsType<DayLoadResult.Failed>(source.Load(Day, Now));
        Assert.IsType<DayLoadResult.Failed>(source.Load(Day, Now));

        var line = Assert.Single(logs);
        Assert.StartsWith("error day: ", line);
        Assert.Contains(nameof(ArgumentOutOfRangeException), line);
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

    /// <summary>データベースではないファイルに差し替える（読むと，同じ内容の失敗になる）．</summary>
    private static void ReplaceWithANonDatabase(string path)
    {
        File.Delete(path);
        File.WriteAllText(path, new string('x', 4096));
    }

    /// <summary>ふつうに読めるデータベースに差し替える．</summary>
    private static void ReplaceWithAReadableDatabase(string path)
    {
        File.Delete(path);
        PlayLedgerDatabase.Open(path).Dispose();
    }

    /// <summary>版の違うデータベースに差し替える（読むと，ここまでとは別の内容の失敗になる）．</summary>
    private static void ReplaceWithAnotherSchemaVersion(string path)
    {
        File.Delete(path);
        using var db = PlayLedgerDatabase.Open(path);
        using var command = db.Connection.CreateCommand();
        command.CommandText = "PRAGMA user_version=2";
        command.ExecuteNonQuery();
    }

    // 読めない状態が続く間は，同じ内容のログを最初の 1 回だけ書く．読めるようになったら「day: readable again」を 1 回．
    // 読めている間は書かない．また読めなくなったら，同じ内容でも，もう 1 回書く（画面を開いたままでも，ログが 5 秒ごとに増えない）
    [Fact]
    public void Load_SameFailureRepeatedThenRecoveredThenFailedAgain_LogsOncePerChange()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        var logs = new List<string>();
        var source = Source(path, logs);

        ReplaceWithANonDatabase(path);
        for (var i = 0; i < 3; i++)
        {
            Assert.IsType<DayLoadResult.Failed>(source.Load(Day, Now));
        }

        Assert.StartsWith("error day:", Assert.Single(logs));

        ReplaceWithAReadableDatabase(path);
        for (var i = 0; i < 2; i++)
        {
            Assert.IsType<DayLoadResult.Loaded>(source.Load(Day, Now));
        }

        Assert.Equal(2, logs.Count);
        Assert.Equal("day: readable again", logs[1]);

        ReplaceWithANonDatabase(path);
        Assert.IsType<DayLoadResult.Failed>(source.Load(Day, Now));
        Assert.Equal(3, logs.Count);
        Assert.StartsWith("error day:", logs[2]);
        Assert.Equal(logs[0], logs[2]);
    }

    // 続いていた失敗の内容が変わったら（別の種類の失敗になったら），また 1 回書く．その同じ内容が続く間は書かない
    [Fact]
    public void Load_FailureChangesToAnotherContent_LogsTheNewOneOnce()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        var logs = new List<string>();
        var source = Source(path, logs);

        ReplaceWithANonDatabase(path);
        Assert.IsType<DayLoadResult.Failed>(source.Load(Day, Now));
        Assert.IsType<DayLoadResult.Failed>(source.Load(Day, Now));
        Assert.Single(logs);

        ReplaceWithAnotherSchemaVersion(path);
        for (var i = 0; i < 3; i++)
        {
            Assert.IsType<DayLoadResult.VersionMismatch>(source.Load(Day, Now));
        }

        Assert.Equal(2, logs.Count);
        Assert.All(logs, line => Assert.StartsWith("error day:", line));
        Assert.NotEqual(logs[0], logs[1]);
    }

    // 失敗したことがなければ，読めても「readable again」は書かない（データベースがまだない間も，何も書かない）
    [Fact]
    public void Load_NeverFailed_LogsNothing()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        var logs = new List<string>();
        var source = Source(path, logs);

        Assert.IsType<DayLoadResult.NoDatabase>(source.Load(Day, Now));
        ReplaceWithAReadableDatabase(path);
        Assert.IsType<DayLoadResult.Loaded>(source.Load(Day, Now));
        Assert.IsType<DayLoadResult.Loaded>(source.Load(Day, Now));

        Assert.Empty(logs);
    }
}
