namespace YuukaDev.PlayLedger.Core.Tests;

public class HighlightReportReaderTests
{
    private static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(90);

    private static readonly TimeZoneInfo Plus9 = TimeZoneInfo.CreateCustomTimeZone("test+9", TimeSpan.FromHours(9), "test+9", "test+9");

    /// <summary>UTC の時刻．</summary>
    private static DateTimeOffset At(int year, int month, int day, string time) =>
        new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero) + TimeSpan.Parse(time, CultureInfo.InvariantCulture);

    /// <summary>ゲームを 1 つ足す（鍵は名前）．</summary>
    private static Game AddGame(TestDb t, string name) =>
        new GameRepository(t.Db).GetOrCreate(new GameKey(GameKind.Steam, name), name, null, T("09:00:00"));

    /// <summary>始まりから終わりまでの，終わったセッションを 1 つ入れる．</summary>
    private static void Add(TestDb t, Game game, DateTimeOffset start, DateTimeOffset end)
    {
        var sessions = new SessionRepository(t.Db);
        sessions.Close(sessions.Insert(game.Id, start, start, SessionOrigin.Recorded).Id, end);
    }

    /// <summary>読み取り専用の接続で開いて，集計する．</summary>
    private static HighlightReport Read(TestDb t, int? year, DateTimeOffset nowUtc, TimeZoneInfo? zone = null)
    {
        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        return HighlightReportReader.Read(reader, year, zone ?? TimeZoneInfo.Utc, nowUtc, StalledAfter, seriesCount: 7);
    }

    // 年の集計は，その年の分だけ．記録のいちばん古い日は，その年の外でもよい
    [Fact]
    public void Read_Year_ReturnsTheTotalsOfThatYear()
    {
        using var t = TestDb.Create();
        var game = AddGame(t, "A");
        Add(t, game, At(2025, 12, 20, "10:00:00"), At(2025, 12, 20, "12:00:00"));
        Add(t, game, At(2026, 12, 22, "10:00:00"), At(2026, 12, 22, "11:00:00"));
        Add(t, game, At(2027, 1, 2, "10:00:00"), At(2027, 1, 2, "13:00:00"));

        var report = Read(t, 2026, At(2027, 1, 10, "12:00:00"));

        Assert.Equal(2026, report.Year);
        Assert.Equal(TimeSpan.FromHours(1), report.Total);
        Assert.Equal(1, report.Launches);
        Assert.Equal(new DateOnly(2025, 12, 20), report.FirstRecordedDay);
        Assert.Equal(new DateOnly(2027, 1, 10), report.Today);
        Assert.Equal(12, report.Buckets.Count);
        Assert.Equal(0, report.NewGames);
    }

    // 年の区切りは，渡したタイムゾーンの 0:00．UTC では前の年でも，現地が新しい年なら，新しい年に入る
    [Fact]
    public void Read_ZoneAheadOfUtc_PutsTheNewYearAtLocalMidnight()
    {
        using var t = TestDb.Create();
        Add(t, AddGame(t, "A"), At(2025, 12, 31, "15:30:00"), At(2025, 12, 31, "16:30:00"));     // 現地（UTC+9）では 2026-01-01 00:30〜01:30

        var report = Read(t, 2026, At(2026, 6, 1, "00:00:00"), Plus9);
        var previous = Read(t, 2025, At(2026, 6, 1, "00:00:00"), Plus9);

        Assert.Equal(TimeSpan.FromHours(1), report.Total);
        Assert.Equal(TimeSpan.FromHours(1), report.Buckets[0].Total);
        Assert.Equal(new DateOnly(2026, 1, 1), report.FirstRecordedDay);
        Assert.Equal(1, report.NewGames);
        Assert.Equal(TimeSpan.Zero, previous.Total);
        Assert.Equal(0, previous.Launches);
    }

    // 年をまたぐセッションは，それぞれの年に，その年の分が入る．起動は，始まった年
    [Fact]
    public void Read_SessionAcrossNewYear_IsSplitBetweenTheYears()
    {
        using var t = TestDb.Create();
        Add(t, AddGame(t, "A"), At(2025, 12, 31, "23:00:00"), At(2026, 1, 1, "01:00:00"));

        var before = Read(t, 2025, At(2026, 6, 1, "00:00:00"));
        var after = Read(t, 2026, At(2026, 6, 1, "00:00:00"));

        Assert.Equal((TimeSpan.FromHours(1), 1, 1), (before.Total, before.Launches, before.NewGames));
        Assert.Equal((TimeSpan.FromHours(1), 0, 0), (after.Total, after.Launches, after.NewGames));
    }

    // 通算は，記録のいちばん古い日から今日まで．今日の分も入る
    [Fact]
    public void Read_AllTime_RunsFromTheEarliestDayToToday()
    {
        using var t = TestDb.Create();
        var game = AddGame(t, "A");
        Add(t, game, At(2024, 3, 5, "10:00:00"), At(2024, 3, 5, "11:00:00"));
        Add(t, game, At(2026, 12, 22, "10:00:00"), At(2026, 12, 22, "12:00:00"));

        var report = Read(t, null, At(2026, 12, 22, "23:00:00"));

        Assert.Null(report.Year);
        Assert.Equal(TimeSpan.FromHours(3), report.Total);
        Assert.Equal(new DateOnly(2024, 3, 5), report.FirstRecordedDay);
        Assert.Equal(
            [new DateOnly(2024, 1, 1), new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 1)],
            report.Buckets.Select(bucket => bucket.First));
        Assert.Equal([TimeSpan.FromHours(1), TimeSpan.Zero, TimeSpan.FromHours(2)], report.Buckets.Select(bucket => bucket.Total));
    }

    // ゲームもセッションもなければ，通算は今日の 1 日だけ
    [Fact]
    public void Read_AllTimeWithoutRecords_UsesTodayOnly()
    {
        using var t = TestDb.Create();

        var report = Read(t, null, At(2026, 12, 22, "12:00:00"));

        var bucket = Assert.Single(report.Buckets);
        Assert.Equal((new DateOnly(2026, 1, 1), TimeSpan.Zero), (bucket.First, bucket.Total));
        Assert.Equal(TimeSpan.Zero, report.Total);
        Assert.Null(report.FirstRecordedDay);
        Assert.Null(report.LongestStreak);
        Assert.Empty(report.Games);
    }

    // 記録が全部「いま」より先の日なら，通算は今日の 1 日だけ
    [Fact]
    public void Read_EarliestDayAfterToday_UsesTodayOnly()
    {
        using var t = TestDb.Create();
        Add(t, AddGame(t, "A"), At(2027, 3, 1, "10:00:00"), At(2027, 3, 1, "11:00:00"));

        var report = Read(t, null, At(2026, 12, 22, "12:00:00"));

        var bucket = Assert.Single(report.Buckets);
        Assert.Equal(new DateOnly(2026, 1, 1), bucket.First);
        Assert.Equal((TimeSpan.Zero, 0), (report.Total, report.Launches));
        Assert.Equal(new DateOnly(2027, 3, 1), report.FirstRecordedDay);
    }

    // 記録のない年は，12 本の空の棒
    [Fact]
    public void Read_YearWithoutRecords_IsEmpty()
    {
        using var t = TestDb.Create();
        Add(t, AddGame(t, "A"), At(2026, 3, 1, "10:00:00"), At(2026, 3, 1, "11:00:00"));

        var report = Read(t, 2020, At(2026, 12, 22, "12:00:00"));

        Assert.Equal(12, report.Buckets.Count);
        Assert.Equal((TimeSpan.Zero, 0, 0), (report.Total, report.Launches, report.NewGames));
        Assert.Null(report.LongestStreak);
        Assert.Empty(report.Games);
    }

    // 統合元を前の年に遊んでいれば，統合先は新しいゲームではない
    [Fact]
    public void Read_MergedSourcePlayedInAnEarlierYear_IsNotNew()
    {
        using var t = TestDb.Create();
        var a = AddGame(t, "A");
        var b = AddGame(t, "B");
        Add(t, b, At(2025, 6, 1, "10:00:00"), At(2025, 6, 1, "11:00:00"));
        Add(t, a, At(2026, 3, 1, "10:00:00"), At(2026, 3, 1, "11:00:00"));
        new GameRepository(t.Db).SetMergedInto(b.Id, a.Id);

        var report = Read(t, 2026, At(2026, 12, 22, "12:00:00"));

        var row = Assert.Single(report.Games);
        Assert.Equal("A", row.Game.DisplayName);
        Assert.False(row.IsNew);
        Assert.Equal(0, report.NewGames);
    }

    // 通算には，新しいゲームがない
    [Fact]
    public void Read_AllTime_HasNoNewGames()
    {
        using var t = TestDb.Create();
        Add(t, AddGame(t, "A"), At(2026, 3, 1, "10:00:00"), At(2026, 3, 1, "11:00:00"));

        var report = Read(t, null, At(2026, 12, 22, "12:00:00"));

        Assert.Null(report.NewGames);
        Assert.False(Assert.Single(report.Games).IsNew);
    }

    // 記録係が書いている最中（確定前）のセッションは，まだ出さない（記録のいちばん古い日にも，新しいゲームにもしない）．確定すれば，同じ読み手にも見える
    [Fact]
    public void Read_WhileAnotherConnectionIsWriting_SeesOneSnapshot()
    {
        using var t = TestDb.Create();
        var game = AddGame(t, "A");
        using var write = t.Db.Connection.BeginTransaction(deferred: false);
        new SessionRepository(t.Db).Insert(game.Id, T("10:00:00"), T("10:00:00"), SessionOrigin.Recorded);

        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        var report = HighlightReportReader.Read(reader, 2026, TimeZoneInfo.Utc, T("10:00:30"), StalledAfter, seriesCount: 7);

        Assert.Empty(report.Games);
        Assert.Null(report.FirstRecordedDay);
        Assert.Equal((0, 0), (report.Launches, report.NewGames));

        write.Commit();
        var afterCommit = HighlightReportReader.Read(reader, 2026, TimeZoneInfo.Utc, T("10:00:30"), StalledAfter, seriesCount: 7);

        Assert.Equal(TimeSpan.FromSeconds(30), afterCommit.Total);
        Assert.Equal(new DateOnly(2026, 12, 22), afterCommit.FirstRecordedDay);
        Assert.Equal((1, 1), (afterCommit.Launches, afterCommit.NewGames));
    }

    // 受け付ける年は 1〜9998（9999 年は，12 月 31 日の次の日が作れない）
    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(0)]
    [InlineData(9999)]
    [InlineData(10000)]
    public void Read_YearOutOfRange_Throws(int year)
    {
        using var t = TestDb.Create();

        Assert.Throws<ArgumentOutOfRangeException>(() => Read(t, year, T("12:00:00")));
    }

    // 範囲の両端の年は読める
    [Theory]
    [InlineData(1)]
    [InlineData(9998)]
    public void Read_YearAtTheLimits_IsRead(int year)
    {
        using var t = TestDb.Create();

        var report = Read(t, year, T("12:00:00"));

        Assert.Equal(12, report.Buckets.Count);
    }
}
