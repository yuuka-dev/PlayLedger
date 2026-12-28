namespace YuukaDev.PlayLedger.Core.Tests;

public class PeriodReportReaderTests
{
    private static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(90);

    private static readonly TimeZoneInfo Plus9 = TimeZoneInfo.CreateCustomTimeZone("test+9", TimeSpan.FromHours(9), "test+9", "test+9");

    /// <summary>2026-12-21（月）〜 12-27（日）．</summary>
    private static readonly Period Week = Period.Containing(PeriodUnit.Week, new DateOnly(2026, 12, 23));

    // 日の区切りと，記録のいちばん古い日は，渡したタイムゾーンで決まる．数える日は，いちばん古い日から今日まで
    [Fact]
    public void Read_ZoneAheadOfUtc_UsesTheLocalDays()
    {
        using var t = TestDb.Create();
        var game = new GameRepository(t.Db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, T("10:00:00"));
        var sessions = new SessionRepository(t.Db);
        sessions.Close(sessions.Insert(game.Id, T("16:00:00"), T("16:00:00"), SessionOrigin.Recorded).Id, T("17:00:00"));   // 現地（UTC+9）では 12-23 の 01:00〜02:00

        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        var week = Period.Containing(PeriodUnit.Week, new DateOnly(2026, 12, 23));
        var report = PeriodReportReader.Read(reader, week, Plus9, T("23:00:00").AddDays(4), StalledAfter, seriesCount: 7);       // いまは，現地の 12-27 08:00

        Assert.Equal(TimeSpan.Zero, report.Days[1].Total);              // 12-22 には出ない
        Assert.Equal(TimeSpan.FromHours(1), report.Days[2].Total);      // 12-23
        Assert.Equal(new DateOnly(2026, 12, 27), report.Today);
        Assert.Equal(5, report.CountedDays);                            // 12-23 〜 12-27
    }

    // 読み取り専用の接続から，期間の合計と行が取れる．期間の前から続くものも，期間の最後の日のものも読む
    [Fact]
    public void Read_ThroughAReadOnlyConnection_ReturnsThePeriod()
    {
        using var t = TestDb.Create();
        var games = new GameRepository(t.Db);
        var a = games.GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, T("09:00:00"));
        var b = games.GetOrCreate(new GameKey(GameKind.Steam, "2"), "B", null, T("09:00:00"));
        var sessions = new SessionRepository(t.Db);

        // 始まりから終わりまでの，終わったセッションを 1 つ入れる
        void Add(long gameId, DateTimeOffset start, DateTimeOffset end) =>
            sessions.Close(sessions.Insert(gameId, start, start, SessionOrigin.Recorded).Id, end);

        Add(a.Id, T("23:00:00").AddDays(-2), T("00:30:00").AddDays(-1));    // 12-20 23:00 〜 12-21 00:30
        Add(b.Id, T("22:00:00").AddDays(5), T("23:00:00").AddDays(5));      // 12-27 22:00 〜 23:00

        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        var report = PeriodReportReader.Read(reader, Week, TimeZoneInfo.Utc, T("23:00:00").AddDays(5), StalledAfter, seriesCount: 7);

        Assert.Equal(Week, report.Period);
        Assert.Equal(TimeSpan.FromMinutes(90), report.Total);
        Assert.Equal(["B", "A"], report.Games.Select(row => row.Game.DisplayName));
        Assert.Equal(TimeSpan.FromMinutes(30), report.Days[0].Total);
        Assert.Equal(TimeSpan.FromHours(1), report.Days[6].Total);
        Assert.Equal(1, report.Launches);                                  // A は期間の前に始まった
    }

    // セッションがなければ，数える日はなく，1 日あたりもない．日の列は 7 個のまま
    [Fact]
    public void Read_NoSessions_HasNoCountedDays()
    {
        using var t = TestDb.Create();

        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        var report = PeriodReportReader.Read(reader, Week, TimeZoneInfo.Utc, T("23:00:00"), StalledAfter, seriesCount: 7);

        Assert.Equal(0, report.CountedDays);
        Assert.Null(report.PerDay);
        Assert.Equal(7, report.Days.Count);
    }

    // 期間より前の記録しかなくても，それが記録のいちばん古い日になる．期間の全部の日を数える
    [Fact]
    public void Read_SessionBeforeThePeriod_StillSetsTheFirstRecordedDay()
    {
        using var t = TestDb.Create();
        var game = new GameRepository(t.Db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, T("10:00:00"));
        var sessions = new SessionRepository(t.Db);
        var before = T("10:00:00").AddDays(-8);      // 12-14（前の週）
        sessions.Close(sessions.Insert(game.Id, before, before, SessionOrigin.Recorded).Id, before.AddHours(1));

        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        var report = PeriodReportReader.Read(reader, Week, TimeZoneInfo.Utc, T("23:00:00").AddDays(5), StalledAfter, seriesCount: 7);

        Assert.Equal(7, report.CountedDays);
        Assert.Equal(TimeSpan.Zero, report.PerDay);
        Assert.Empty(report.Games);
    }

    // 記録係が書いている最中（確定前）のセッションは，まだ出さない（記録のいちばん古い日にもしない）．確定すれば，同じ読み手にも見える
    [Fact]
    public void Read_WhileWriterHasAnUncommittedSession_ShowsOnlyCommittedOnes()
    {
        using var t = TestDb.Create();
        var game = new GameRepository(t.Db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, T("10:00:00"));
        using var write = t.Db.Connection.BeginTransaction(deferred: false);
        new SessionRepository(t.Db).Insert(game.Id, T("10:00:00"), T("10:00:00"), SessionOrigin.Recorded);

        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        var report = PeriodReportReader.Read(reader, Week, TimeZoneInfo.Utc, T("10:00:30"), StalledAfter, seriesCount: 7);

        Assert.Empty(report.Games);
        Assert.Equal((0, 0), (report.Launches, report.CountedDays));

        write.Commit();
        var afterCommit = PeriodReportReader.Read(reader, Week, TimeZoneInfo.Utc, T("10:00:30"), StalledAfter, seriesCount: 7);

        Assert.Equal(TimeSpan.FromSeconds(30), afterCommit.Total);
        Assert.Equal((1, 1), (afterCommit.Launches, afterCommit.CountedDays));
    }

    // 色を持つゲームの数は，そのまま集計に渡る
    [Fact]
    public void Read_SeriesCount_IsPassedToTheBuilder()
    {
        using var t = TestDb.Create();
        var games = new GameRepository(t.Db);
        var sessions = new SessionRepository(t.Db);
        foreach (var (name, minutes) in new[] { ("A", 30), ("B", 20), ("C", 10) })
        {
            var game = games.GetOrCreate(new GameKey(GameKind.Steam, name), name, null, T("09:00:00"));
            sessions.Close(sessions.Insert(game.Id, T("10:00:00"), T("10:00:00"), SessionOrigin.Recorded).Id, T("10:00:00").AddMinutes(minutes));
        }

        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        var report = PeriodReportReader.Read(reader, Week, TimeZoneInfo.Utc, T("23:00:00"), StalledAfter, seriesCount: 2);

        int?[] expected = [0, 1, null];
        Assert.Equal(expected, report.Games.Select(row => row.SeriesIndex));
    }
}
