using System.IO;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Core.Sessions;
using YuukaDev.PlayLedger.Core.Storage;
using YuukaDev.PlayLedger.Viewer.Highlights;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class DatabaseHighlightReportSourceTests
{
    private static DatabaseHighlightReportSource Source(
        string path, List<string> logs, TimeZoneInfo? zone = null, TimeSpan? stalledAfter = null,
        int seriesCount = ViewerDefaults.SeriesCount) =>
        new(path, zone ?? TimeZoneInfo.Utc, stalledAfter ?? TestData.StalledAfter, seriesCount, logs.Add);

    /// <summary>UTC の日時．</summary>
    private static DateTimeOffset Utc(int year, int month, int day, int hour) => new(year, month, day, hour, 0, 0, TimeSpan.Zero);

    /// <summary>ゲーム（Steam）の，終わったセッションを 1 つ足す（ゲームは，なければ作る）．</summary>
    private static void AddClosedSession(PlayLedgerDatabase db, string key, string name, DateTimeOffset start, DateTimeOffset end)
    {
        var game = new GameRepository(db).GetOrCreate(new GameKey(GameKind.Steam, key), name, null, start);
        var sessions = new SessionRepository(db);
        sessions.Close(sessions.Insert(game.Id, start, start, SessionOrigin.Recorded).Id, end);
    }

    /// <summary>2025 年に A が 1 時間，2026 年に A が 1 時間と B が 2 時間のデータベースを作る．</summary>
    private static void CreateTwoYears(string path)
    {
        using var db = PlayLedgerDatabase.Open(path);
        AddClosedSession(db, "1", "A", Utc(2025, 6, 1, 10), Utc(2025, 6, 1, 11));
        AddClosedSession(db, "1", "A", TestData.At("10:00:00"), TestData.At("11:00:00"));
        AddClosedSession(db, "2", "B", TestData.At("14:00:00"), TestData.At("16:00:00"));
    }

    // データベースがまだないときは，「ない」と返す（ファイルは作らず，ログにも書かない）
    [Fact]
    public void Load_NoDatabase_IsNoDatabase()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        var logs = new List<string>();

        Assert.IsType<HighlightLoadResult.NoDatabase>(Source(path, logs).Load(2026, TestData.Now));

        Assert.False(File.Exists(path));
        Assert.Empty(logs);
    }

    // 年を渡すと，その年だけの集計を付けて返す（新しいゲームは，その年に初めて遊んだ B だけ）
    [Fact]
    public void Load_WithSessions_ReturnsTheReportOfTheYear()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        CreateTwoYears(path);

        var loaded = Assert.IsType<HighlightLoadResult.Loaded>(Source(path, []).Load(2026, TestData.Now));

        Assert.Equal(LoadKind.Loaded, loaded.Kind);
        Assert.Equal(2026, loaded.Report.Year);
        Assert.Equal(TimeSpan.FromHours(3), loaded.Report.Total);
        Assert.Equal(1, loaded.Report.NewGames);
        Assert.Equal(new DateOnly(2025, 6, 1), loaded.Report.FirstRecordedDay);
        Assert.Equal(12, loaded.Report.Buckets.Count);
    }

    // 年が null なら，通算（いちばん古い日から今日まで）の集計を返す．棒は年ごとで，新しいゲームはない
    [Fact]
    public void Load_AllTime_ReturnsTheReportOfAllTime()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        CreateTwoYears(path);

        var loaded = Assert.IsType<HighlightLoadResult.Loaded>(Source(path, []).Load(null, TestData.Now));

        Assert.Null(loaded.Report.Year);
        Assert.Equal(TimeSpan.FromHours(4), loaded.Report.Total);
        Assert.Null(loaded.Report.NewGames);
        Assert.Equal([new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 1)], loaded.Report.Buckets.Select(bucket => bucket.First));
    }

    // 年の境目と「今日」は，読み元に渡したタイムゾーンで決まる．UTC+9 では，12-31 16:00Z（現地では 1-1 01:00）に始まったセッションは，翌年に入る
    // （タイムゾーンを渡し忘れる・捨てると，前の年に入ってしまう）
    [Fact]
    public void Load_PassesTheZone()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        using (var db = PlayLedgerDatabase.Open(path))
        {
            AddClosedSession(db, "1", "A", Utc(2026, 12, 31, 16), Utc(2026, 12, 31, 17));
        }

        var source = Source(path, [], TestData.Plus9);
        var now = Utc(2026, 12, 31, 20);
        var next = Assert.IsType<HighlightLoadResult.Loaded>(source.Load(2027, now));
        var previous = Assert.IsType<HighlightLoadResult.Loaded>(source.Load(2026, now));

        Assert.Equal(TimeSpan.FromHours(1), next.Report.Total);
        Assert.Equal(TimeSpan.Zero, previous.Report.Total);
        Assert.Equal(new DateOnly(2027, 1, 1), next.Report.Today);
    }

    // 開いたままで，確認が 90 秒より古いセッションは，最後の確認までの長さになる．
    // 途切れとみなす間隔は，読み元に渡した値（長くすれば，同じセッションを記録中として，いままで数える）
    [Fact]
    public void Load_PassesTheStalledAfter()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        using (var db = PlayLedgerDatabase.Open(path))
        {
            var game = new GameRepository(db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, TestData.At("10:00:00"));
            new SessionRepository(db).Insert(game.Id, TestData.At("10:00:00"), TestData.At("11:00:00"), SessionOrigin.Recorded);
        }

        var stalled = Assert.IsType<HighlightLoadResult.Loaded>(Source(path, []).Load(2026, TestData.Now));
        var running = Assert.IsType<HighlightLoadResult.Loaded>(
            Source(path, [], stalledAfter: TimeSpan.FromDays(1)).Load(2026, TestData.Now));

        Assert.Equal(TimeSpan.FromHours(1), stalled.Report.Total);
        Assert.Equal(TimeSpan.FromHours(13), running.Report.Total);
    }

    // 色を持つゲームの数の上限は，読み元に渡した値で決まる．2 を渡すと，順位の 3 本目は色を持たない
    // （C は 12 月の 1 位なので，上限が足りれば色を持つ）
    [Fact]
    public void Load_PassesTheSeriesCount()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        using (var db = PlayLedgerDatabase.Open(path))
        {
            AddClosedSession(db, "1", "A", Utc(2026, 11, 1, 10), Utc(2026, 11, 1, 13));
            AddClosedSession(db, "2", "B", Utc(2026, 11, 1, 14), Utc(2026, 11, 1, 16));
            AddClosedSession(db, "3", "C", TestData.At("17:00:00"), TestData.At("18:00:00"));
        }

        var two = Assert.IsType<HighlightLoadResult.Loaded>(Source(path, [], seriesCount: 2).Load(2026, TestData.Now));
        var all = Assert.IsType<HighlightLoadResult.Loaded>(Source(path, []).Load(2026, TestData.Now));

        Assert.Equal(
            new (string, int?)[] { ("A", 0), ("B", 1), ("C", null) },
            two.Report.Games.Select(row => (row.Game.DisplayName, row.SeriesIndex)));
        Assert.Equal(2, all.Report.Games[2].SeriesIndex);
    }

    // 版の違うデータベースは，読まずに「版が違う」と返し，ログに残す（行の頭は「highlight」）
    [Fact]
    public void Load_VersionMismatch_IsVersionMismatch()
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

        Assert.IsType<HighlightLoadResult.VersionMismatch>(Source(path, logs).Load(2026, TestData.Now));

        Assert.StartsWith("error highlight: ", Assert.Single(logs));
    }

    // データベースではないファイル．落ちずに「読めなかった」と返し，ログに残す
    [Fact]
    public void Load_BrokenFile_IsFailed()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        File.WriteAllText(path, new string('x', 4096));
        var logs = new List<string>();

        Assert.IsType<HighlightLoadResult.Failed>(Source(path, logs).Load(2026, TestData.Now));

        Assert.StartsWith("error highlight: ", Assert.Single(logs));
    }

    // 同じ内容の失敗が続く間は，ログに 1 回だけ書く
    [Fact]
    public void Load_SameFailureTwice_LogsOnce()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        File.WriteAllText(path, new string('x', 4096));
        var logs = new List<string>();
        var source = Source(path, logs);

        Assert.IsType<HighlightLoadResult.Failed>(source.Load(2026, TestData.Now));
        Assert.IsType<HighlightLoadResult.Failed>(source.Load(null, TestData.Now));

        Assert.Single(logs);
    }

    // 読めない状態のあと，読めるようになったら，そのことを 1 回だけ書く
    [Fact]
    public void Load_AfterAFailure_LogsReadableAgain()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        File.WriteAllText(path, new string('x', 4096));
        var logs = new List<string>();
        var source = Source(path, logs);
        Assert.IsType<HighlightLoadResult.Failed>(source.Load(2026, TestData.Now));

        File.Delete(path);
        PlayLedgerDatabase.Open(path).Dispose();
        Assert.IsType<HighlightLoadResult.Loaded>(source.Load(2026, TestData.Now));
        Assert.IsType<HighlightLoadResult.Loaded>(source.Load(2026, TestData.Now));

        Assert.Equal(2, logs.Count);
        Assert.Equal("highlight: readable again", logs[1]);
    }

    // 読んだあと，データベースを握り続けない（記録係の入れ替えや，ファイルの差し替えを邪魔しない）
    [Fact]
    public void Load_AfterReturning_DoesNotKeepTheFileOpen()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        CreateTwoYears(path);

        Assert.IsType<HighlightLoadResult.Loaded>(Source(path, []).Load(2026, TestData.Now));

        File.Delete(path);   // 握っていれば，ここで例外になる
        Assert.False(File.Exists(path));
    }

    // テストの作り物の集計（TestData.HighlightReportOf）は，同じ記録を読み元から読んだものと同じになる
    // （範囲の決め方と，最初の始まりの作り方が食い違うと，作り物を使う画面のテストが，本物と違う数字で通る）
    [Theory]
    [InlineData(2025)]
    [InlineData(2026)]
    [InlineData(2027)]
    [InlineData(null)]
    public void HighlightReportOf_TwoYears_MatchesTheReadReport(int? year)
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        CreateTwoYears(path);

        var read = Assert.IsType<HighlightLoadResult.Loaded>(Source(path, []).Load(year, TestData.Now)).Report;
        var fake = TestData.HighlightReportOf(
            year, TestData.Now, ViewerDefaults.SeriesCount,
            TestData.Closed(1, 1, Utc(2025, 6, 1, 10), Utc(2025, 6, 1, 11)),
            TestData.Closed(2, 1, TestData.At("10:00:00"), TestData.At("11:00:00")),
            TestData.Closed(3, 2, TestData.At("14:00:00"), TestData.At("16:00:00")));

        AssertSameReport(read, fake);
    }

    // 記録がないとき，いちばん古い日が今日より先のときは，通算は今日の 1 日だけ（作り物も，読み元と同じ）
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HighlightReportOf_AllTimeWithoutPastRecords_MatchesTheReadReport(bool hasFutureRecord)
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        Session[] sessions = hasFutureRecord ? [TestData.Closed(1, 1, Utc(2027, 3, 1, 10), Utc(2027, 3, 1, 11))] : [];
        using (var db = PlayLedgerDatabase.Open(path))
        {
            foreach (var session in sessions)
            {
                AddClosedSession(db, "1", "A", session.StartUtc, session.LastSeenUtc);
            }
        }

        var read = Assert.IsType<HighlightLoadResult.Loaded>(Source(path, []).Load(null, TestData.Now)).Report;
        var fake = TestData.HighlightReportOf(null, TestData.Now, ViewerDefaults.SeriesCount, sessions);

        Assert.Equal(new DateOnly(2026, 1, 1), Assert.Single(read.Buckets).First);
        AssertSameReport(read, fake);
    }

    /// <summary>2 つの集計の，画面に出る値が同じことを確かめる（ゲームの情報は，名前だけを比べる）．</summary>
    private static void AssertSameReport(HighlightReport expected, HighlightReport actual)
    {
        Assert.Equal(
            (expected.Year, expected.Today, expected.FirstRecordedDay, expected.Total, expected.NewGames, expected.Launches, expected.LongestStreak),
            (actual.Year, actual.Today, actual.FirstRecordedDay, actual.Total, actual.NewGames, actual.Launches, actual.LongestStreak));
        Assert.Equal(expected.StreakGames, actual.StreakGames);
        Assert.Equal(
            expected.Games.Select(row => (row.Game.DisplayName, row.Time, row.SharePercent, row.Launches, row.LongestStreak, row.IsNew, row.SeriesIndex)),
            actual.Games.Select(row => (row.Game.DisplayName, row.Time, row.SharePercent, row.Launches, row.LongestStreak, row.IsNew, row.SeriesIndex)));
        Assert.Equal(
            expected.Buckets.Select(bucket => (bucket.First, bucket.IsFuture, bucket.Total, bucket.TopGameIndex)),
            actual.Buckets.Select(bucket => (bucket.First, bucket.IsFuture, bucket.Total, bucket.TopGameIndex)));
        Assert.Equal(expected.Buckets.SelectMany(bucket => bucket.Segments), actual.Buckets.SelectMany(bucket => bucket.Segments));
    }
}
