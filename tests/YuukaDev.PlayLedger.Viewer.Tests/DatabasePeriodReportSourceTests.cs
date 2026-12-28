using System.IO;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Core.Sessions;
using YuukaDev.PlayLedger.Core.Storage;
using YuukaDev.PlayLedger.Viewer.Periods;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class DatabasePeriodReportSourceTests
{
    // 基準の日 2026-12-22 は火曜．この日を含む週は，12-21（月）から 12-27（日）
    private static readonly Period Week = Period.Containing(PeriodUnit.Week, TestData.Dec22);

    /// <summary>合図を待つ時間の上限（合図が来なくてもテストが止まり続けない）．</summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    private static DatabasePeriodReportSource Source(
        string path, List<string> logs, TimeZoneInfo? zone = null, int seriesCount = ViewerDefaults.SeriesCount) =>
        new(path, zone ?? TimeZoneInfo.Utc, TestData.StalledAfter, seriesCount, logs.Add);

    /// <summary>ゲーム（Steam）を 1 本と，その終わったセッションを 1 つ足す．</summary>
    private static void AddClosedSession(PlayLedgerDatabase db, string key, string name, DateTimeOffset start, DateTimeOffset end)
    {
        var game = new GameRepository(db).GetOrCreate(new GameKey(GameKind.Steam, key), name, null, start);
        var sessions = new SessionRepository(db);
        sessions.Close(sessions.Insert(game.Id, start, start, SessionOrigin.Recorded).Id, end);
    }

    // データベースがまだないときは，「ない」と返す（ファイルは作らず，ログにも書かない）
    [Fact]
    public void Load_NoDatabase_IsNoDatabase()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        var logs = new List<string>();

        Assert.IsType<PeriodLoadResult.NoDatabase>(Source(path, logs).Load(Week, TestData.Now));

        Assert.False(File.Exists(path));
        Assert.Empty(logs);
    }

    // セッションのあるデータベースは，その期間の集計を付けて返す
    [Fact]
    public void Load_DatabaseWithASession_IsLoadedWithTheReport()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        using (var db = PlayLedgerDatabase.Open(path))
        {
            AddClosedSession(db, "1", "A", TestData.At("10:00:00"), TestData.At("11:00:00"));
        }

        var loaded = Assert.IsType<PeriodLoadResult.Loaded>(Source(path, []).Load(Week, TestData.Now));

        Assert.Equal(Week, loaded.Report.Period);
        Assert.Equal(TimeSpan.FromHours(1), loaded.Report.Total);
    }

    // 日の区切りと「今日」は，読み元に渡したタイムゾーンで決まる．UTC+9 では，12-22 16:00Z（現地では 12-23 01:00）に始まったセッションは，12-23 の列に出る
    // （タイムゾーンを渡し忘れる・捨てると，12-22 の列に出てしまう）
    [Fact]
    public void Load_ZoneAheadOfUtc_PutsTheSessionOnTheLocalDay()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        using (var db = PlayLedgerDatabase.Open(path))
        {
            AddClosedSession(db, "1", "A", TestData.At("16:00:00"), TestData.At("17:00:00"));
        }

        var loaded = Assert.IsType<PeriodLoadResult.Loaded>(Source(path, [], TestData.Plus9).Load(Week, TestData.Now));

        var totalsByDay = loaded.Report.Days.ToDictionary(day => day.Date, day => day.Total);
        Assert.Equal(TimeSpan.Zero, totalsByDay[TestData.Dec22]);
        Assert.Equal(TimeSpan.FromHours(1), totalsByDay[TestData.Dec22.AddDays(1)]);
        Assert.Equal(TestData.Dec22.AddDays(1), loaded.Report.Today);
    }

    // 色を持つゲームの数の上限は，読み元に渡した値で決まる．2 を渡すと，順位の 3 本目は色を持たない
    [Fact]
    public void Load_SeriesCount_IsPassedThrough()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        using (var db = PlayLedgerDatabase.Open(path))
        {
            // 順位が名前の順になるように，遊んだ長さを 3 時間，2 時間，1 時間にする
            AddClosedSession(db, "1", "A", TestData.At("10:00:00"), TestData.At("13:00:00"));
            AddClosedSession(db, "2", "B", TestData.At("14:00:00"), TestData.At("16:00:00"));
            AddClosedSession(db, "3", "C", TestData.At("17:00:00"), TestData.At("18:00:00"));
        }

        var loaded = Assert.IsType<PeriodLoadResult.Loaded>(Source(path, [], seriesCount: 2).Load(Week, TestData.Now));

        Assert.Equal(
            new (string, int?)[] { ("A", 0), ("B", 1), ("C", null) },
            loaded.Report.Games.Select(row => (row.Game.DisplayName, row.SeriesIndex)));
    }

    // 版の違うデータベースは，読まずに「版が違う」と返し，ログに残す（行の頭は，日の読み元の「day」ではなく「period」）
    [Fact]
    public void Load_OtherSchemaVersion_IsVersionMismatchAndLogsIt()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        using (var db = PlayLedgerDatabase.Open(path))
        {
            using var command = db.Connection.CreateCommand();
            command.CommandText = "PRAGMA user_version=2";
            command.ExecuteNonQuery();
        }

        var logs = new List<string>();

        Assert.IsType<PeriodLoadResult.VersionMismatch>(Source(path, logs).Load(Week, TestData.Now));

        Assert.StartsWith("error period:", Assert.Single(logs));
    }

    // データベースではないファイル．落ちずに「読めなかった」と返し，同じ内容が続く間は，ログに 1 回だけ書く
    [Fact]
    public void Load_FileThatIsNotADatabase_IsFailedAndLogsItOnce()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        File.WriteAllText(path, new string('x', 4096));
        var logs = new List<string>();
        var source = Source(path, logs);

        Assert.IsType<PeriodLoadResult.Failed>(source.Load(Week, TestData.Now));
        Assert.IsType<PeriodLoadResult.Failed>(source.Load(Week, TestData.Now));

        Assert.StartsWith("error period: ", Assert.Single(logs));
    }

    // 読めない状態のあと，読めるようになったら，そのことを 1 回だけ書く（読めている間は，それ以上書かない）
    [Fact]
    public void Load_FailedThenReadable_LogsReadableAgainOnce()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        File.WriteAllText(path, new string('x', 4096));
        var logs = new List<string>();
        var source = Source(path, logs);
        Assert.IsType<PeriodLoadResult.Failed>(source.Load(Week, TestData.Now));

        File.Delete(path);
        PlayLedgerDatabase.Open(path).Dispose();
        Assert.IsType<PeriodLoadResult.Loaded>(source.Load(Week, TestData.Now));
        Assert.IsType<PeriodLoadResult.Loaded>(source.Load(Week, TestData.Now));

        Assert.Equal(2, logs.Count);
        Assert.Equal("period: readable again", logs[1]);
    }

    // 1 回目の失敗をログに書いている最中に，別のスレッドの読み直しが同じ失敗をしても，2 回目は書かない
    // （画面は，前の読みが終わる前に，次の読みを始めることがある）
    [Fact]
    public async Task Load_SameFailureWhileTheFirstLineIsBeingWritten_LogsItOnce()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        File.WriteAllText(path, new string('x', 4096));
        var cancellation = TestContext.Current.CancellationToken;
        var written = 0;
        using var writing = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var source = new DatabasePeriodReportSource(
            path, TimeZoneInfo.Utc, TestData.StalledAfter, ViewerDefaults.SeriesCount,
            _ =>
            {
                // 最初の 1 回だけ，テストが放すまで書き終えない
                if (Interlocked.Increment(ref written) == 1)
                {
                    writing.Set();
                    release.Wait(WaitLimit, cancellation);
                }
            });

        var first = Task.Run(() => source.Load(Week, TestData.Now), cancellation);
        Assert.True(writing.Wait(WaitLimit, cancellation));
        var second = source.Load(Week, TestData.Now);
        release.Set();

        Assert.IsType<PeriodLoadResult.Failed>(await first);
        Assert.IsType<PeriodLoadResult.Failed>(second);
        Assert.Equal(1, Volatile.Read(ref written));
    }

    // 読んだあと，データベースを握り続けない（記録係の入れ替えや，ファイルの差し替えを邪魔しない）
    [Fact]
    public void Load_AfterReturning_DoesNotKeepTheFileOpen()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        PlayLedgerDatabase.Open(path).Dispose();

        Assert.IsType<PeriodLoadResult.Loaded>(Source(path, []).Load(Week, TestData.Now));

        File.Delete(path);   // 握っていれば，ここで例外になる
        Assert.False(File.Exists(path));
    }
}
