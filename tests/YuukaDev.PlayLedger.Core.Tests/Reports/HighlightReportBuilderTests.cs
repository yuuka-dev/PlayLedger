namespace YuukaDev.PlayLedger.Core.Tests;

public class HighlightReportBuilderTests
{
    private static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(90);

    /// <summary>その日の UTC の時刻．</summary>
    private static DateTimeOffset At(int year, int month, int day, string time) =>
        new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero) + TimeSpan.Parse(time, CultureInfo.InvariantCulture);

    private static Game G(long id, string name, long? mergedInto = null) =>
        new(id, new GameKey(GameKind.Steam, id.ToString(CultureInfo.InvariantCulture)), name, null, false, mergedInto, null);

    private static Session Closed(long id, long gameId, DateTimeOffset start, DateTimeOffset end) =>
        new(id, gameId, start, end, end, SessionOrigin.Recorded);

    /// <summary>2026 年のその日の 10:00 から，指定の時間だけ遊んだセッション．</summary>
    private static Session Played(long id, long gameId, int month, int day, int hours = 1) =>
        Closed(id, gameId, At(2026, month, day, "10:00:00"), At(2026, month, day, "10:00:00").AddHours(hours));

    private static DayRange[] Days(DateOnly first, DateOnly last) =>
        [.. Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).Select(offset => DayRange.For(first.AddDays(offset), TimeZoneInfo.Utc))];

    /// <summary>
    /// その年（UTC）を集計する．「いま」は，今日の 23:00．色は 7 つ．
    /// セッションは，ほかの年のものを混ぜてよい（集計には入らず，ゲームごとの最初の始まりにだけ効く）．
    /// </summary>
    private static HighlightReport BuildYear(int year, DateOnly today, IReadOnlyList<Game> games, params Session[] sessions) =>
        HighlightReportBuilder.Build(
            year, Days(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31)), today,
            sessions.Length == 0 ? null : DayRange.DateOf(sessions.Min(session => session.StartUtc), TimeZoneInfo.Utc),
            sessions, games,
            sessions.GroupBy(session => session.GameId).ToDictionary(group => group.Key, group => group.Min(session => session.StartUtc)),
            new DateTimeOffset(today.ToDateTime(new TimeOnly(23, 0)), TimeSpan.Zero), StalledAfter, seriesCount: 7);

    /// <summary>2026 年を集計する．今日は 12-31．</summary>
    private static HighlightReport Build2026(IReadOnlyList<Game> games, params Session[] sessions) =>
        BuildYear(2026, new DateOnly(2026, 12, 31), games, sessions);

    /// <summary>通算（UTC）を集計する．日の列は，最初の記録の日から今日まで．「いま」は，今日の 23:00．</summary>
    private static HighlightReport BuildAll(DateOnly today, IReadOnlyList<Game> games, params Session[] sessions)
    {
        var first = DayRange.DateOf(sessions.Min(session => session.StartUtc), TimeZoneInfo.Utc);
        return HighlightReportBuilder.Build(
            null, Days(first, today), today, first, sessions, games, new Dictionary<long, DateTimeOffset>(),
            new DateTimeOffset(today.ToDateTime(new TimeOnly(23, 0)), TimeSpan.Zero), StalledAfter, seriesCount: 7);
    }

    /// <summary>2026-12-30 から 2027-01-02 まで，毎日 1 時間．</summary>
    private static Session[] AcrossNewYear() =>
    [
        Played(1, 1, 12, 30),
        Played(2, 1, 12, 31),
        Closed(3, 1, At(2027, 1, 1, "10:00:00"), At(2027, 1, 1, "11:00:00")),
        Closed(4, 1, At(2027, 1, 2, "10:00:00"), At(2027, 1, 2, "11:00:00")),
    ];

    // 同じ長さの連続が 2 つあれば，先のもの．日をまたぐセッションは，両方の日に入って，つながる．前の年に遊んだゲームは，新しいゲームではない
    [Fact]
    public void Build_TwoStreaksOfTheSameLength_PicksTheEarlierOne()
    {
        var report = BuildYear(2026, new DateOnly(2026, 12, 31), [G(1, "A"), G(2, "B")],
            Closed(1, 1, At(2025, 6, 1, "10:00:00"), At(2025, 6, 1, "11:00:00")),       // 前の年
            Closed(2, 1, At(2026, 3, 2, "23:00:00"), At(2026, 3, 4, "01:00:00")),       // 3/2 〜 3/4（26 時間）
            Closed(3, 2, At(2026, 3, 10, "10:00:00"), At(2026, 3, 10, "11:00:00")),
            Closed(4, 2, At(2026, 3, 11, "10:00:00"), At(2026, 3, 11, "11:00:00")),
            Closed(5, 2, At(2026, 3, 12, "10:00:00"), At(2026, 3, 12, "11:00:00")));

        Assert.Equal(new Streak(3, new DateOnly(2026, 3, 2), new DateOnly(2026, 3, 4)), report.LongestStreak);
        Assert.Equal([0], report.StreakGames);                                           // A だけ
        Assert.Equal(["A", "B"], report.Games.Select(row => row.Game.DisplayName));
        Assert.Equal((false, true), (report.Games[0].IsNew, report.Games[1].IsNew));
        Assert.Equal(1, report.NewGames);
        Assert.Equal((3, 3), (report.Games[0].LongestStreak, report.Games[1].LongestStreak));
    }

    // セッションがなければ，連続も，ゲームもない
    [Fact]
    public void Build_NoSessions_HasNoStreak()
    {
        var report = Build2026([G(1, "A")]);

        Assert.Null(report.LongestStreak);
        Assert.Empty(report.StreakGames);
        Assert.Empty(report.Games);
        Assert.Equal((TimeSpan.Zero, 0, 0), (report.Total, report.Launches, report.NewGames));
        Assert.Null(report.FirstRecordedDay);
    }

    // 1 日だけなら，1 日の連続
    [Fact]
    public void Build_SingleDay_IsAStreakOfOne()
    {
        var report = Build2026([G(1, "A")], Played(1, 1, 3, 5));

        Assert.Equal(new Streak(1, new DateOnly(2026, 3, 5), new DateOnly(2026, 3, 5)), report.LongestStreak);
        Assert.Equal([0], report.StreakGames);
        Assert.Equal((2026, new DateOnly(2026, 12, 31), new DateOnly(2026, 3, 5)), (report.Year, report.Today, report.FirstRecordedDay));
    }

    // 1 日あくと，連続は切れる
    [Fact]
    public void Build_GapBetweenDays_BreaksTheStreak()
    {
        var report = Build2026([G(1, "A")], Played(1, 1, 3, 1), Played(2, 1, 3, 2), Played(3, 1, 3, 4));

        Assert.Equal(new Streak(2, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 2)), report.LongestStreak);
    }

    // 年の集計では，年の端で連続が切れる
    [Fact]
    public void Build_StreakAcrossNewYear_IsCutAtTheYearEnd()
    {
        var report = BuildYear(2026, new DateOnly(2027, 1, 5), [G(1, "A")], AcrossNewYear());

        Assert.Equal(new Streak(2, new DateOnly(2026, 12, 30), new DateOnly(2026, 12, 31)), report.LongestStreak);
        Assert.Equal(2, Assert.Single(report.Games).LongestStreak);
    }

    // 通算では，年をまたいで数える
    [Fact]
    public void Build_AllTime_CountsTheStreakAcrossYears()
    {
        var report = BuildAll(new DateOnly(2027, 1, 5), [G(1, "A")], AcrossNewYear());

        Assert.Equal(new Streak(4, new DateOnly(2026, 12, 30), new DateOnly(2027, 1, 2)), report.LongestStreak);
        Assert.Equal(4, Assert.Single(report.Games).LongestStreak);
        Assert.Null(report.Year);
    }

    // ゲームごとの連続は，そのゲームを遊んだ日だけで数える
    [Fact]
    public void Build_GameStreak_CountsOnlyThatGame()
    {
        var report = Build2026([G(1, "A"), G(2, "B")],
            Played(1, 1, 3, 1), Played(2, 1, 3, 2), Played(3, 2, 3, 3), Played(4, 1, 3, 4));

        Assert.Equal(4, report.LongestStreak?.Days);
        Assert.Equal(["A", "B"], report.Games.Select(row => row.Game.DisplayName));
        Assert.Equal([2, 1], report.Games.Select(row => row.LongestStreak));
    }

    // 連続の間のゲームは，その期間の時間の多い順（年の順位ではない）．期間の外だけで遊んだゲームは入らない
    [Fact]
    public void Build_StreakGames_AreOrderedByTimeInTheStreak()
    {
        var report = Build2026([G(1, "A"), G(2, "B"), G(3, "C")],
            Played(1, 1, 1, 10, hours: 10),
            Played(2, 3, 5, 1, hours: 4),
            Played(3, 1, 3, 1, hours: 1),
            Played(4, 2, 3, 2, hours: 2),
            Played(5, 2, 3, 3, hours: 1));

        Assert.Equal(["A", "C", "B"], report.Games.Select(row => row.Game.DisplayName));
        Assert.Equal(new Streak(3, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 3)), report.LongestStreak);
        Assert.Equal([2, 0], report.StreakGames);                     // B，A の順
    }

    // 連続の間の時間が同じなら，年の順位が上のほうが先
    [Fact]
    public void Build_StreakGamesWithTheSameTime_KeepTheRankOrder()
    {
        var report = Build2026([G(1, "A"), G(2, "B")],
            Played(1, 1, 3, 1), Played(2, 2, 3, 2), Played(3, 2, 6, 1, hours: 5));

        Assert.Equal(["B", "A"], report.Games.Select(row => row.Game.DisplayName));
        Assert.Equal([0, 1], report.StreakGames);
    }

    // 最初の始まりがその年にあれば新しいゲーム（1 月 1 日の 0:00 ちょうどを含む）．前の年の終わりから続くものは違う
    [Fact]
    public void Build_FirstPlayedThisYear_IsNew()
    {
        var report = Build2026([G(1, "A"), G(2, "B")],
            Closed(1, 1, At(2026, 1, 1, "00:00:00"), At(2026, 1, 1, "02:00:00")),
            Closed(2, 2, At(2025, 12, 31, "23:00:00"), At(2026, 1, 1, "01:00:00")));

        Assert.Equal(["A", "B"], report.Games.Select(row => row.Game.DisplayName));
        Assert.Equal([true, false], report.Games.Select(row => row.IsNew));
        Assert.Equal(1, report.NewGames);
    }

    // 統合元を前の年に遊んでいれば，統合先は新しいゲームではない
    [Fact]
    public void Build_MergedSourcePlayedEarlier_IsNotNew()
    {
        var report = Build2026([G(1, "A"), G(2, "B", mergedInto: 1)],
            Closed(1, 2, At(2025, 6, 1, "10:00:00"), At(2025, 6, 1, "11:00:00")),
            Played(2, 1, 3, 1));

        var row = Assert.Single(report.Games);
        Assert.Equal("A", row.Game.DisplayName);
        Assert.False(row.IsNew);
        Assert.Equal(0, report.NewGames);
    }

    // 統合が輪になっていても，止まらずに集計する
    [Fact]
    public void Build_MergeLoop_DoesNotHang()
    {
        var report = Build2026([G(1, "A", mergedInto: 2), G(2, "B", mergedInto: 1)],
            Played(1, 1, 3, 1, hours: 2), Played(2, 2, 3, 2));

        Assert.Equal(TimeSpan.FromHours(3), report.Total);
        Assert.Equal(2, report.NewGames);
    }

    // 長さ 0 のセッションだけのゲームは，表に出ないので，新しいゲームに数えない
    [Fact]
    public void Build_NewGameWithOnlyAZeroLengthSession_IsNotCounted()
    {
        var report = Build2026([G(1, "A")], Played(1, 1, 3, 1, hours: 0));

        Assert.Empty(report.Games);
        Assert.Equal((0, 1), (report.NewGames, report.Launches));
        Assert.Null(report.LongestStreak);
    }

    // 通算には，新しいゲームがない
    [Fact]
    public void Build_AllTime_HasNoNewGames()
    {
        var report = BuildAll(new DateOnly(2026, 12, 31), [G(1, "A")], Played(1, 1, 3, 1));

        Assert.Null(report.NewGames);
        Assert.False(Assert.Single(report.Games).IsNew);
    }

    // 月の棒の合計は，その月の期間の集計の合計と同じ．12 本を足すと，年の合計になる
    [Fact]
    public void Build_MonthTotals_MatchThePeriodReportOfThatMonth()
    {
        Game[] games = [G(1, "A"), G(2, "B", mergedInto: 1), G(3, "C")];
        Session[] sessions =
        [
            Closed(1, 1, At(2025, 12, 31, "22:00:00"), At(2026, 1, 1, "02:00:00")),     // 年の前から続く
            Closed(2, 2, At(2026, 1, 31, "23:00:00"), At(2026, 2, 1, "02:00:00")),      // 月をまたぐ．統合元
            Closed(3, 3, At(2026, 2, 1, "00:30:00"), At(2026, 2, 1, "01:00:00")),       // 同時に動く
            Closed(4, 3, At(2026, 2, 28, "23:59:00"), At(2026, 3, 1, "00:01:00")),
            Closed(5, 1, At(2026, 3, 15, "10:00:00"), At(2026, 3, 15, "12:30:00")),
            Closed(6, 3, At(2026, 5, 1, "00:00:00"), At(2026, 5, 1, "00:00:00")),       // 長さ 0
        ];
        var today = new DateOnly(2026, 6, 15);

        var report = BuildYear(2026, today, games, sessions);

        foreach (var month in new[] { 1, 2, 3 })
        {
            var period = Period.Containing(PeriodUnit.Month, new DateOnly(2026, month, 1));
            var expected = PeriodReportBuilder.Build(
                period, [.. period.Dates().Select(date => DayRange.For(date, TimeZoneInfo.Utc))], today, new DateOnly(2025, 12, 31),
                sessions, games, At(2026, 6, 15, "23:00:00"), StalledAfter, seriesCount: 7);

            Assert.NotEqual(TimeSpan.Zero, expected.Total);
            Assert.Equal(expected.Total, report.Buckets[month - 1].Total);
        }

        Assert.Equal(report.Total, TimeSpan.FromTicks(report.Buckets.Sum(bucket => bucket.Total.Ticks)));
        Assert.Equal(report.Total, TimeSpan.FromTicks(report.Games.Sum(row => row.Time.Ticks)));
    }

    // 起動は，長さ 0 のセッションも数える（表に出ないゲームの分も）
    [Fact]
    public void Build_Launches_CountZeroLengthSessions()
    {
        var report = Build2026([G(1, "A"), G(2, "B")],
            Played(1, 1, 3, 1), Played(2, 1, 3, 2, hours: 0), Played(3, 2, 3, 3, hours: 0));

        Assert.Equal(3, report.Launches);
        Assert.Equal(2, Assert.Single(report.Games).Launches);
    }

    // 表の割合も，棒の区分の割合も，足すと 100
    [Fact]
    public void Build_Shares_AddUpToOneHundred()
    {
        var report = Build2026([G(1, "A"), G(2, "B"), G(3, "C")], Played(1, 1, 3, 1), Played(2, 2, 3, 2), Played(3, 3, 3, 3));

        Assert.Equal([34, 33, 33], report.Games.Select(row => row.SharePercent));
        Assert.Equal([34, 33, 33], report.Buckets[2].Segments.Select(segment => segment.SharePercent));
    }

    // 今日より先の日は，時間にも起動にも入れない．まだ来ていない月の棒は，合計 0
    [Fact]
    public void Build_DaysAfterToday_AreNotCounted()
    {
        var report = BuildYear(2026, new DateOnly(2026, 6, 15), [G(1, "A")],
            Played(1, 1, 6, 15),
            Closed(2, 1, At(2026, 6, 15, "23:00:00"), At(2026, 6, 16, "01:00:00")),     // 今日の分だけ入る
            Played(3, 1, 6, 20),                                                         // 時計が進んでいたときの記録
            Played(4, 1, 7, 5));

        Assert.Equal(TimeSpan.FromHours(2), report.Total);
        Assert.Equal(2, report.Launches);
        Assert.Equal(TimeSpan.FromHours(2), report.Buckets[5].Total);
        Assert.Equal([false, false, false, false, false, false, true, true, true, true, true, true], report.Buckets.Select(bucket => bucket.IsFuture));
        Assert.All(report.Buckets.Skip(6), bucket => Assert.Equal((TimeSpan.Zero, null, 0), (bucket.Total, bucket.TopGameIndex, bucket.Segments.Count)));
    }

    // 年の集計の棒は，12 か月
    [Fact]
    public void Build_Year_HasTwelveBuckets()
    {
        var report = Build2026([G(1, "A")], Played(1, 1, 3, 1));

        Assert.Equal(Enumerable.Range(1, 12).Select(month => new DateOnly(2026, month, 1)), report.Buckets.Select(bucket => bucket.First));
    }

    // 月の上位 2 本が下から順の区分になり，残りは「その他」
    [Fact]
    public void Build_TopTwoOfTheMonth_AreTheSegmentsFromTheBottom()
    {
        var report = Build2026([G(1, "A"), G(2, "B"), G(3, "C")],
            Played(1, 1, 3, 1, hours: 3), Played(2, 2, 3, 2, hours: 2), Played(3, 3, 3, 3));

        var march = report.Buckets[2];
        Assert.Equal(0, march.TopGameIndex);
        Assert.Equal(
            [new HighlightSegment(0, TimeSpan.FromHours(3), 50), new HighlightSegment(1, TimeSpan.FromHours(2), 33), new HighlightSegment(null, TimeSpan.FromHours(1), 17)],
            march.Segments);
        Assert.Equal([0, 1, null], report.Games.Select(row => row.SeriesIndex));
    }

    // 月の時間が同じなら，年の順位が上のほうを先にする
    [Fact]
    public void Build_SameTimeInTheMonth_PrefersTheHigherRankOfTheYear()
    {
        var report = Build2026([G(1, "A"), G(2, "B"), G(3, "C")],
            Played(1, 1, 4, 1), Played(2, 2, 4, 2), Played(3, 3, 4, 3), Played(4, 3, 5, 1, hours: 5));

        Assert.Equal(["C", "A", "B"], report.Games.Select(row => row.Game.DisplayName));
        var april = report.Buckets[3];
        Assert.Equal(0, april.TopGameIndex);
        Assert.Equal([0, 1, null], april.Segments.Select(segment => segment.GameIndex));
    }

    // 色を持たないゲームが 1 位の月は，1 位はそのゲームのまま，区分は「その他」だけ
    [Fact]
    public void Build_UncoloredTopGame_GoesIntoOther()
    {
        // ゲーム n は n 月にだけ，9 - n 時間遊ぶ（n = 1〜8）．順位はゲームの番号の順
        Game[] games = [.. Enumerable.Range(1, 8).Select(n => G(n, $"Sample Game 0{n}"))];
        Session[] sessions = [.. Enumerable.Range(1, 8).Select(n => Played(n, n, n, 1, hours: 9 - n))];

        var report = Build2026(games, sessions);

        Assert.Equal([0, 1, 2, 3, 4, 5, 6, null], report.Games.Select(row => row.SeriesIndex));
        var august = report.Buckets[7];
        Assert.Equal(7, august.TopGameIndex);
        Assert.Equal([new HighlightSegment(null, TimeSpan.FromHours(1), 100)], august.Segments);
    }

    // 通算の棒は，年ごと．どの年も 1 月 1 日から始まる扱いで，遊んでいない年も 1 本
    [Fact]
    public void Build_AllTime_HasOneBucketPerYear()
    {
        var report = BuildAll(new DateOnly(2026, 12, 27), [G(1, "A")],
            Closed(1, 1, At(2024, 11, 5, "10:00:00"), At(2024, 11, 5, "11:00:00")),
            Played(2, 1, 3, 1, hours: 2));

        Assert.Equal(
            [new DateOnly(2024, 1, 1), new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 1)],
            report.Buckets.Select(bucket => bucket.First));
        Assert.Equal([TimeSpan.FromHours(1), TimeSpan.Zero, TimeSpan.FromHours(2)], report.Buckets.Select(bucket => bucket.Total));
        Assert.Equal([0, null, 0], report.Buckets.Select(bucket => bucket.TopGameIndex));
        Assert.Empty(report.Buckets[1].Segments);
        Assert.All(report.Buckets, bucket => Assert.False(bucket.IsFuture));
    }

    // 通算の日の列が 1 日だけでも，その年の棒が 1 本できる
    [Fact]
    public void Build_AllTimeOfASingleDay_HasOneBucket()
    {
        var report = BuildAll(new DateOnly(2026, 3, 1), [G(1, "A")], Played(1, 1, 3, 1));

        var bucket = Assert.Single(report.Buckets);
        Assert.Equal((new DateOnly(2026, 1, 1), false, TimeSpan.FromHours(1)), (bucket.First, bucket.IsFuture, bucket.Total));
    }
}
