namespace YuukaDev.PlayLedger.Core.Tests;

public class PlayTableTests
{
    private static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(90);

    private static DateOnly Dec(int day) => new(2026, 12, day);

    /// <summary>2026 年 12 月の，その日の UTC の時刻．</summary>
    private static DateTimeOffset At(int day, string time) =>
        new DateTimeOffset(2026, 12, day, 0, 0, 0, TimeSpan.Zero) + TimeSpan.Parse(time, CultureInfo.InvariantCulture);

    private static Game G(long id, string name, long? mergedInto = null) =>
        new(id, new GameKey(GameKind.Steam, id.ToString(CultureInfo.InvariantCulture)), name, null, false, mergedInto, null);

    private static Session Closed(long id, long gameId, DateTimeOffset start, DateTimeOffset end) =>
        new(id, gameId, start, end, end, SessionOrigin.Recorded);

    private static Session Open(long id, long gameId, DateTimeOffset start, DateTimeOffset lastSeen) =>
        new(id, gameId, start, null, lastSeen, SessionOrigin.Recorded);

    private static DayRange[] Days(DateOnly first, DateOnly last, TimeZoneInfo zone) =>
        [.. Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).Select(offset => DayRange.For(first.AddDays(offset), zone))];

    /// <summary>12-21 から 12-27 までの 7 日（UTC）の表．「いま」は，今日の 23:00．</summary>
    private static PlayTable Build(DateOnly today, IReadOnlyList<Game> games, params Session[] sessions) =>
        PlayTable.Build(
            Days(Dec(21), Dec(27), TimeZoneInfo.Utc), today, sessions, games,
            new DateTimeOffset(today.ToDateTime(new TimeOnly(23, 0)), TimeSpan.Zero), StalledAfter);

    /// <summary>12-21 から 12-27 までの 7 日（UTC）の表．今日は 12-27，「いま」は 23:00．</summary>
    private static PlayTable Build(IReadOnlyList<Game> games, params Session[] sessions) => Build(Dec(27), games, sessions);

    // ちょうど日の境目（0:00:00）に始まったセッションは，後の日のもの．時間も起動も，後の日に入る
    [Fact]
    public void Build_SessionStartingExactlyAtADayBoundary_BelongsToTheLaterDay()
    {
        var table = Build([G(1, "A")], Closed(1, 1, At(23, "00:00:00"), At(23, "01:00:00")));

        var game = Assert.Single(table.Games);
        Assert.Equal(TimeSpan.Zero, game.TimesByDay[1]);                  // 12-22
        Assert.Equal(TimeSpan.FromHours(1), game.TimesByDay[2]);          // 12-23
        Assert.Equal([0, 0, 1, 0, 0, 0, 0], table.LaunchesByDay);
    }

    // 3 日にまたがるセッションは，それぞれの日に，その日に入る分が入る．起動は，始まった日に 1 回
    [Fact]
    public void Build_SessionAcrossThreeDays_FillsEachDay()
    {
        var table = Build([G(1, "A")], Closed(1, 1, At(22, "22:00:00"), At(24, "02:00:00")));

        var game = Assert.Single(table.Games);
        Assert.Equal(
            [TimeSpan.Zero, TimeSpan.FromHours(2), TimeSpan.FromHours(24), TimeSpan.FromHours(2), TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero],
            game.TimesByDay);
        Assert.Equal(TimeSpan.FromHours(28), game.Time);
        Assert.Equal(At(22, "22:00:00"), game.FirstStart);
        Assert.Equal([0, 1, 0, 0, 0, 0, 0], table.LaunchesByDay);
        Assert.Equal(1, game.Launches);
    }

    // 最初の日より前に終わるもの，最後の日より後に始まるものは，どこにも入らない
    [Fact]
    public void Build_SessionsOutsideTheDays_AreIgnored()
    {
        var table = Build([G(1, "A")],
            Closed(1, 1, At(19, "10:00:00"), At(20, "11:00:00")),
            Closed(2, 1, At(28, "00:00:00"), At(28, "01:00:00")));

        Assert.Empty(table.Games);
        Assert.Equal([0, 0, 0, 0, 0, 0, 0], table.LaunchesByDay);
    }

    // 最初の日より前に始まったものは，日の中の時間は数えるが，起動には数えない
    [Fact]
    public void Build_SessionStartingBeforeTheDays_CountsTheTimeButNotTheLaunch()
    {
        var table = Build([G(1, "A")], Closed(1, 1, At(20, "22:00:00"), At(21, "02:00:00")));

        var game = Assert.Single(table.Games);
        Assert.Equal(TimeSpan.FromHours(2), game.TimesByDay[0]);
        Assert.Equal(TimeSpan.FromHours(2), game.Time);
        Assert.Equal(0, game.Launches);
        Assert.Equal([0, 0, 0, 0, 0, 0, 0], table.LaunchesByDay);
    }

    // 最初の日の始まりちょうどに始まって，同じ瞬間に終わったものは，表には出ないが，起動には数える
    [Fact]
    public void Build_ZeroLengthSessionOnTheFirstInstant_IsALaunch()
    {
        var table = Build([G(1, "A")], Closed(1, 1, At(21, "00:00:00"), At(21, "00:00:00")));

        Assert.Empty(table.Games);
        Assert.Equal([1, 0, 0, 0, 0, 0, 0], table.LaunchesByDay);
    }

    // 今日より先の日は，時間にも起動にも入れない．今日から先へまたがるものは，今日の分まで
    [Fact]
    public void Build_DaysAfterToday_AreNotCounted()
    {
        var table = Build(Dec(23), [G(1, "A"), G(2, "B")],
            Closed(1, 1, At(25, "10:00:00"), At(25, "12:00:00")),          // 時計が進んでいたときの記録
            Closed(2, 2, At(23, "23:00:00"), At(25, "01:00:00")));         // 今日から，先の日へ

        var game = Assert.Single(table.Games);
        Assert.Equal("B", game.Game.DisplayName);
        Assert.Equal(TimeSpan.FromHours(1), game.Time);
        Assert.Equal(TimeSpan.FromHours(1), game.TimesByDay[2]);
        Assert.Equal(1, game.Launches);
        Assert.Equal([0, 0, 1, 0, 0, 0, 0], table.LaunchesByDay);
    }

    // 開いたままのものは，最後の確認が 90 秒以内（境目を含む）なら「いま」まで，古ければ最後の確認まで
    [Fact]
    public void Build_OpenSession_RunsUntilNowOrLastSeen()
    {
        var table = Build([G(1, "A"), G(2, "B")],
            Open(1, 1, At(27, "22:00:00"), At(27, "22:58:30")),     // ちょうど 90 秒前
            Open(2, 2, At(27, "22:00:00"), At(27, "22:58:29")));    // 91 秒前

        Assert.Equal(["A", "B"], table.Games.Select(game => game.Game.DisplayName));
        Assert.Equal(TimeSpan.FromHours(1), table.Games[0].Time);
        Assert.Equal(TimeSpan.Parse("00:58:29", CultureInfo.InvariantCulture), table.Games[1].Time);
    }

    // 統合したゲームの記録は，統合先のゲームの行に入る
    [Fact]
    public void Build_MergedGame_CountsOnTheTarget()
    {
        var table = Build([G(1, "A"), G(2, "B", mergedInto: 1)],
            Closed(1, 1, At(22, "10:00:00"), At(22, "11:00:00")),
            Closed(2, 2, At(23, "10:00:00"), At(23, "12:00:00")));

        var game = Assert.Single(table.Games);
        Assert.Equal(1, game.Game.Id);
        Assert.Equal(TimeSpan.FromHours(3), game.Time);
        Assert.Equal(2, game.Launches);
    }

    // 一覧にないゲームのセッションは，時間にも起動にも入れない
    [Fact]
    public void Build_SessionOfUnknownGame_IsDropped()
    {
        var table = Build([G(1, "A")], Closed(1, 9, At(22, "10:00:00"), At(22, "11:00:00")));

        Assert.Empty(table.Games);
        Assert.Equal([0, 0, 0, 0, 0, 0, 0], table.LaunchesByDay);
    }

    // 夏時間が始まる日は，23 時間ぶんだけ入る
    [Fact]
    public void Build_ShortDayOfDaylightSaving_UsesItsLength()
    {
        var days = Days(new DateOnly(2026, 3, 7), new DateOnly(2026, 3, 9), TestZones.Minus8WithDst);

        var table = PlayTable.Build(
            days, new DateOnly(2026, 3, 9), [Closed(1, 1, days[0].StartUtc, days[^1].EndUtc)], [G(1, "A")], days[^1].EndUtc, StalledAfter);

        var game = Assert.Single(table.Games);
        Assert.Equal([TimeSpan.FromHours(24), TimeSpan.FromHours(23), TimeSpan.FromHours(24)], game.TimesByDay);
    }

    // 10 年ぶんの日の列でも，どの日の数字も，1 日ぶんの集計と同じになる
    [Fact]
    public void Build_TenYearsOfDays_MatchesTheDayReportOfEachDay()
    {
        var first = new DateOnly(2017, 1, 1);
        var days = Days(first, Dec(27), TimeZoneInfo.Utc);
        var now = At(27, "23:00:00");
        Game[] games = [G(1, "A"), G(2, "B", mergedInto: 1), G(3, "C"), G(4, "Sample Game 01")];
        var origin = new DateTimeOffset(2017, 1, 1, 0, 0, 0, TimeSpan.Zero);

        // 決まった規則で作る．18 日おきに 1 つ．10 個に 1 つは日をまたぎ，4 個に 1 つは別のゲームが同時に動く
        var sessions = new List<Session>();
        for (var i = 0; i < 200; i++)
        {
            var start = origin.AddDays((i * 18) + (i % 7)).AddHours(i * 5 % 24).AddMinutes(i * 13 % 60);
            var length = i % 10 == 0 ? TimeSpan.FromHours(30) : TimeSpan.FromMinutes(i % 9 * 37);
            sessions.Add(Closed(sessions.Count + 1, (i % 4) + 1, start, start + length));
            if (i % 4 == 0)
            {
                sessions.Add(Closed(sessions.Count + 1, 3, start.AddMinutes(10), start.AddMinutes(100)));
            }
        }

        var table = PlayTable.Build(days, Dec(27), sessions, games, now, StalledAfter);

        // 始まりの日と，その次の日（日をまたいだ分が入る日）を，10 個おきに調べる
        int[] indexes =
        [
            .. Enumerable.Range(0, 10)
                .Select(n => DayRange.DateOf(sessions[n * 25].StartUtc, TimeZoneInfo.Utc).DayNumber - first.DayNumber)
                .SelectMany(index => new[] { index, index + 1 })
                .Distinct(),
        ];
        Assert.Equal(20, indexes.Length);
        foreach (var index in indexes)
        {
            var report = DayReportBuilder.Build(days[index], sessions, games, now, StalledAfter);
            var onDay = table.Games.Where(game => game.TimesByDay[index] > TimeSpan.Zero).ToArray();

            Assert.Equal(report.Total, TimeSpan.FromTicks(onDay.Sum(game => game.TimesByDay[index].Ticks)));
            Assert.Equal(report.Launches, table.LaunchesByDay[index]);
            Assert.Equal(
                report.Games.Select(row => (row.Game.Id, row.Time)).OrderBy(row => row.Id),
                onDay.Select(game => (game.Game.Id, game.TimesByDay[index])).OrderBy(row => row.Id));
        }
    }
}
