namespace YuukaDev.PlayLedger.Core.Tests;

public class PeriodReportBuilderTests
{
    private static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(90);

    /// <summary>2026-12-21（月）〜 12-27（日）．</summary>
    private static readonly Period Week = Period.Containing(PeriodUnit.Week, new DateOnly(2026, 12, 22));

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

    /// <summary>週（UTC）を集計する．「いま」は，今日の 23:00．</summary>
    private static PeriodReport Build(DateOnly today, DateOnly? firstRecordedDay, int seriesCount, IReadOnlyList<Game> games, params Session[] sessions) =>
        PeriodReportBuilder.Build(
            Week, [.. Week.Dates().Select(date => DayRange.For(date, TimeZoneInfo.Utc))], today, firstRecordedDay,
            sessions, games, new DateTimeOffset(today.ToDateTime(new TimeOnly(23, 0)), TimeSpan.Zero), StalledAfter, seriesCount);

    /// <summary>今日は 12-27，記録のいちばん古い日は 12-01，色は 7 つ．</summary>
    private static PeriodReport Build(IReadOnlyList<Game> games, params Session[] sessions) => Build(Dec(27), Dec(1), 7, games, sessions);

    // 日をまたぐセッションは，両方の日に，その日に入る分が入る．起動は，始まった日に 1 回
    [Fact]
    public void Build_SessionAcrossMidnight_CountsOnBothDays()
    {
        var report = Build([G(1, "A")], Closed(1, 1, At(22, "23:00:00"), At(23, "01:30:00")));

        Assert.Equal(TimeSpan.FromHours(1), report.Days[1].Total);              // 12-22
        Assert.Equal(TimeSpan.FromMinutes(90), report.Days[2].Total);           // 12-23
        Assert.Equal((1, 0), (report.Days[1].Launches, report.Days[2].Launches));
        Assert.Equal(TimeSpan.FromMinutes(150), report.Total);
        Assert.Equal((2, 1), (report.DaysPlayed, report.Launches));
        Assert.Equal(2, Assert.Single(report.Games).DaysPlayed);
    }

    // 今日より先の日は，記録があっても，集計に入れない（時間にも，起動にも）．その日の列は残る
    [Fact]
    public void Build_DaysAfterToday_AreNotCounted()
    {
        var report = Build(Dec(23), Dec(1), 7, [G(1, "A")],
            Closed(1, 1, At(22, "10:00:00"), At(22, "11:00:00")),
            Closed(2, 1, At(25, "10:00:00"), At(25, "12:00:00")));      // 時計が進んでいたときの記録

        Assert.Equal(TimeSpan.FromHours(1), report.Total);
        Assert.Equal(1, report.Launches);
        Assert.Equal(3, report.CountedDays);                             // 12-21，22，23
        Assert.Equal([false, false, false, true, true, true, true], report.Days.Select(day => day.IsFuture));
        Assert.Equal(TimeSpan.Zero, report.Days[4].Total);
    }

    // 日の集計と合う: 同じ入力で，どの日も，合計・起動・ゲームごとの時間が，1 日ぶんの集計と同じ
    [Fact]
    public void Build_EachDay_MatchesTheDayReport()
    {
        Game[] games = [G(1, "A"), G(2, "B", mergedInto: 1), G(3, "C")];
        Session[] sessions =
        [
            Closed(1, 1, At(20, "22:00:00"), At(21, "02:00:00")),     // 期間の前から続く
            Closed(2, 2, At(22, "23:30:00"), At(23, "00:45:00")),     // 日をまたぐ．統合元
            Closed(3, 3, At(23, "00:10:00"), At(23, "00:40:00")),     // 同時に動く
            Closed(4, 3, At(24, "09:00:00"), At(24, "09:00:00")),     // 長さ 0
            Closed(5, 9, At(24, "10:00:00"), At(24, "11:00:00")),     // 一覧にないゲーム
            Open(6, 3, At(26, "20:00:00"), At(26, "20:30:00")),       // 確認が途切れている
            Open(7, 1, At(27, "22:00:00"), At(27, "22:59:30")),       // 記録中
        ];

        var report = Build(games, sessions);

        foreach (var (day, index) in Week.Dates().Select((date, index) => (DayRange.For(date, TimeZoneInfo.Utc), index)))
        {
            var expected = DayReportBuilder.Build(day, sessions, games, At(27, "23:00:00"), StalledAfter);

            Assert.Equal(expected.Total, report.Days[index].Total);
            Assert.Equal(expected.Launches, report.Days[index].Launches);
            Assert.Equal(expected.Total, report.Days[index].Times.Aggregate(TimeSpan.Zero, (sum, time) => sum + time));
            foreach (var row in expected.Games.Where(played => played.Time > TimeSpan.Zero))
            {
                var position = report.Games.ToList().FindIndex(game => game.Game.Id == row.Game.Id);
                Assert.Equal(row.Time, report.Days[index].Times[position]);
            }
        }

        // 7 日ぶんを足すと，週の合計と起動になる
        Assert.Equal(report.Total, report.Days.Aggregate(TimeSpan.Zero, (sum, counted) => sum + counted.Total));
        Assert.Equal(report.Launches, report.Days.Sum(counted => counted.Launches));
    }

    // 期間の端をまたぐセッションは，期間の中の分だけを数える．起動は，期間の中で始まったときだけ
    [Fact]
    public void Build_SessionAcrossThePeriodEdges_IsCut()
    {
        var fromBefore = Build([G(1, "A")], Closed(1, 1, At(20, "22:00:00"), At(21, "02:00:00")));

        Assert.Equal(TimeSpan.FromHours(2), fromBefore.Total);
        Assert.Equal(TimeSpan.FromHours(2), fromBefore.Days[0].Total);
        Assert.Equal(0, fromBefore.Launches);
        Assert.Equal(0, Assert.Single(fromBefore.Games).Launches);

        var intoAfter = Build([G(1, "A")], Closed(1, 1, At(27, "23:00:00"), At(28, "03:00:00")));

        Assert.Equal(TimeSpan.FromHours(1), intoAfter.Total);
        Assert.Equal(TimeSpan.FromHours(1), intoAfter.Days[6].Total);
        Assert.Equal(1, intoAfter.Launches);
    }

    // 開いたままのセッション: 最後の確認が 90 秒以内（ちょうど 90 秒を含む）なら「いま」まで，より古ければ最後の確認まで
    [Theory]
    [InlineData("22:59:40", "01:00:00")]
    [InlineData("22:58:30", "01:00:00")]     // ちょうど 90 秒
    [InlineData("22:58:29", "00:58:29")]     // 91 秒
    public void Build_OpenSession_RunsToNowOrStopsAtLastSeen(string lastSeen, string time)
    {
        // 今日は 12-27 で，「いま」は 23:00
        var report = Build([G(1, "A")], Open(1, 1, At(27, "22:00:00"), At(27, lastSeen)));

        Assert.Equal(TimeSpan.Parse(time, CultureInfo.InvariantCulture), report.Total);
        Assert.Equal(report.Total, report.Days[6].Total);
    }

    // 統合したゲームは，統合先として数える（時間も，起動も）．統合先が輪になっていても止まる
    [Fact]
    public void Build_MergedGame_IsCountedAsTheTarget()
    {
        var report = Build(
            [G(1, "A", mergedInto: 2), G(2, "B")],
            Closed(1, 1, At(22, "10:00:00"), At(22, "10:10:00")),
            Closed(2, 2, At(23, "10:00:00"), At(23, "10:20:00")));

        var row = Assert.Single(report.Games);
        Assert.Equal("B", row.Game.DisplayName);
        Assert.Equal(TimeSpan.FromMinutes(30), row.Time);
        Assert.Equal((2, 2), (row.Launches, row.DaysPlayed));

        // 輪（A → B → A）でも返る．たどり方は，日の集計と同じ（A のセッションは B に数える）
        var cycle = Build(
            [G(1, "A", mergedInto: 2), G(2, "B", mergedInto: 1)],
            Closed(1, 1, At(22, "10:00:00"), At(22, "10:10:00")));

        Assert.Equal("B", Assert.Single(cycle.Games).Game.DisplayName);
    }

    // 同じ時間に動いたゲームは，別々に数える（合計は実時間を超える）
    [Fact]
    public void Build_ConcurrentGames_AreCountedSeparately()
    {
        var report = Build(
            [G(1, "A"), G(2, "B")],
            Closed(1, 1, At(22, "10:00:00"), At(22, "11:00:00")),
            Closed(2, 2, At(22, "10:00:00"), At(22, "11:00:00")));

        Assert.Equal(TimeSpan.FromHours(2), report.Total);
        Assert.Equal(TimeSpan.FromHours(2), report.Days[1].Total);
        Assert.Equal([50, 50], report.Games.Select(row => row.SharePercent));
        Assert.Equal((2, 1), (report.Launches, report.DaysPlayed));
    }

    // 長さ 0 のセッション（時計が戻ったときなど）は，起動には数えるが，ゲームの行は作らない
    [Theory]
    [InlineData("10:00:00")]     // 終わりが始まりと同じ
    [InlineData("09:59:00")]     // 終わりが始まりより前（時計が戻った）
    public void Build_ZeroLengthSession_CountsAsALaunchButHasNoRow(string end)
    {
        var report = Build([G(1, "A")], Closed(1, 1, At(22, "10:00:00"), At(22, end)));

        Assert.Equal(1, report.Launches);
        Assert.Equal(1, report.Days[1].Launches);
        Assert.Empty(report.Games);
        Assert.Equal(TimeSpan.Zero, report.Total);
        Assert.Equal(0, report.DaysPlayed);
        Assert.All(report.Days, day => Assert.Empty(day.Times));
    }

    // 一覧にないゲームのセッションは捨てる（時間にも，起動にも入れない）
    [Fact]
    public void Build_UnknownGame_IsDropped()
    {
        var report = Build([G(1, "A")], Closed(1, 7, At(22, "10:00:00"), At(22, "11:00:00")));

        Assert.Equal((TimeSpan.Zero, 0), (report.Total, report.Launches));
        Assert.Empty(report.Games);
    }

    // 順位は，時間の多い順．同じなら早く始まったほう，それも同じなら ID の小さいほうが上
    [Fact]
    public void Build_Ranking_OrdersByTimeThenFirstStartThenId()
    {
        Game[] games = [G(1, "A"), G(2, "B"), G(3, "C"), G(4, "D")];
        Session[] sessions =
        [
            Closed(1, 4, At(25, "10:00:00"), At(25, "12:00:00")),     // D は 2 時間（始まりはいちばん遅い）
            Closed(2, 2, At(22, "08:00:00"), At(22, "09:00:00")),     // B は 1 時間．A と C より早く始まる
            Closed(3, 3, At(23, "10:00:00"), At(23, "11:00:00")),     // C と A は，同じ時刻から 1 時間
            Closed(4, 1, At(23, "10:00:00"), At(23, "11:00:00")),
        ];

        // 渡す順が変わっても，順位は変わらない
        foreach (var input in new[] { sessions, [.. Enumerable.Reverse(sessions)] })
        {
            var report = Build(games, input);

            Assert.Equal(["D", "B", "A", "C"], report.Games.Select(row => row.Game.DisplayName));
        }
    }

    // 「早く始まった」は，期間の中で長さのある部分の始まりで見る
    [Fact]
    public void Build_Ranking_UsesTheFirstStartInsideThePeriod()
    {
        // B は期間の前から続いているが，期間の中では A と同じ 0:00 から → ID の順で A が上
        var cut = Build(
            [G(1, "A"), G(2, "B")],
            Closed(1, 2, At(20, "20:00:00"), At(21, "01:00:00")),
            Closed(2, 1, At(21, "00:00:00"), At(21, "01:00:00")));

        Assert.Equal(["A", "B"], cut.Games.Select(row => row.Game.DisplayName));

        // A の 5:00 の記録は長さ 0．長さのある部分は 12:00 からなので，10:00 からの B が上
        var zero = Build(
            [G(1, "A"), G(2, "B")],
            Closed(1, 1, At(21, "05:00:00"), At(21, "05:00:00")),
            Closed(2, 1, At(21, "12:00:00"), At(21, "13:00:00")),
            Closed(3, 2, At(21, "10:00:00"), At(21, "11:00:00")));

        Assert.Equal(["B", "A"], zero.Games.Select(row => row.Game.DisplayName));
        Assert.Equal([1, 2], zero.Games.Select(row => row.Launches));     // 長さ 0 も，ゲームの起動には数える
    }

    // 割り切れない割合は，足して 100 になるように配る（日の集計と同じ配り方）
    [Fact]
    public void Build_Shares_AddUpTo100()
    {
        var report = Build(
            [G(1, "A"), G(2, "B"), G(3, "C")],
            Closed(1, 1, At(22, "10:00:00"), At(22, "11:00:00")),
            Closed(2, 2, At(22, "11:00:00"), At(22, "12:00:00")),
            Closed(3, 3, At(22, "12:00:00"), At(22, "13:00:00")));

        Assert.Equal([34, 33, 33], report.Games.Select(row => row.SharePercent));
    }

    // 色を持つのは，順位の上から seriesCount 本まで
    [Fact]
    public void Build_SeriesIndex_GoesToTheTopGamesOnly()
    {
        // count 本のゲーム．i 番目は (10 - i) 分遊ぶので，番号の順が順位になる
        PeriodReport BuildRanked(int count, int seriesCount) => Build(
            Dec(27), Dec(1), seriesCount,
            [.. Enumerable.Range(1, count).Select(i => G(i, $"G{i}"))],
            [.. Enumerable.Range(1, count).Select(i => Closed(i, i, At(22, "10:00:00"), At(22, "10:00:00").AddMinutes(10 - i)))]);

        int?[] ofThree = [0, 1, null];
        Assert.Equal(ofThree, BuildRanked(3, 2).Games.Select(row => row.SeriesIndex));

        int?[] ofNine = [0, 1, 2, 3, 4, 5, 6, null, null];
        Assert.Equal(ofNine, BuildRanked(9, 7).Games.Select(row => row.SeriesIndex));
    }

    // 遊んだ日は，ゲームごとに数える．全体は，どれかを遊んだ日の数（同じ日を 2 回数えない）
    [Fact]
    public void Build_DaysPlayed_CountsDaysPerGameAndOverall()
    {
        var report = Build(
            [G(1, "A"), G(2, "B")],
            Closed(1, 1, At(22, "10:00:00"), At(22, "11:00:00")),
            Closed(2, 1, At(22, "20:00:00"), At(22, "21:00:00")),     // 同じ日に 2 回
            Closed(3, 1, At(23, "10:00:00"), At(23, "11:00:00")),
            Closed(4, 2, At(23, "12:00:00"), At(23, "12:30:00")),     // A と同じ日
            Closed(5, 2, At(25, "10:00:00"), At(25, "10:30:00")));    // 別の日

        Assert.Equal([2, 2], report.Games.Select(row => row.DaysPlayed));
        Assert.Equal(3, report.DaysPlayed);
    }

    // 数える日は，期間の日のうち，記録のいちばん古い日から今日まで．数える日がなければ，1 日あたりはない
    [Theory]
    [InlineData(23, 25, 3)]
    [InlineData(null, 27, 0)]      // 記録がない
    [InlineData(28, 27, 0)]        // 記録のいちばん古い日が，期間のあと
    [InlineData(1, 27, 7)]         // 期間の前から記録がある
    [InlineData(27, 27, 1)]        // 記録を始めた日が今日
    [InlineData(26, 25, 0)]        // 記録を始めた日が，今日より先（時計が進んでいた）
    [InlineData(1, 20, 0)]         // 期間の全部が，今日より先
    public void Build_CountedDays_RunFromTheFirstRecordedDayToToday(int? firstRecordedDay, int today, int counted)
    {
        var first = firstRecordedDay is { } day ? Dec(day) : (DateOnly?)null;

        var report = Build(Dec(today), first, 7, [G(1, "A")]);

        Assert.Equal(counted, report.CountedDays);
        Assert.Equal(counted == 0 ? (TimeSpan?)null : TimeSpan.Zero, report.PerDay);
    }

    // 1 日あたりは，秒に満たない端を切り捨てる（四捨五入しない）
    [Theory]
    [InlineData(10, 3)]
    [InlineData(11, 3)]     // 3.66… 秒
    public void Build_PerDay_DropsTheFractionOfASecond(int seconds, int perDay)
    {
        var start = At(24, "10:00:00");

        var report = Build(Dec(25), Dec(23), 7, [G(1, "A")], Closed(1, 1, start, start.AddSeconds(seconds)));

        Assert.Equal(3, report.CountedDays);
        Assert.Equal(TimeSpan.FromSeconds(perDay), report.PerDay);
    }

    // 日ごとの時間の並びは，順位の並びと同じ．どの日も（今日より先の日も），長さはゲームの数
    [Fact]
    public void Build_Times_HaveTheSameOrderAndLengthAsGames()
    {
        var report = Build(Dec(24), Dec(1), 7, [G(1, "A"), G(2, "B")],
            Closed(1, 1, At(22, "10:00:00"), At(22, "11:00:00")),
            Closed(2, 2, At(23, "10:00:00"), At(23, "13:00:00")),
            Closed(3, 1, At(24, "23:00:00"), At(26, "01:00:00")));     // 今日を越える分は，数えない

        Assert.Equal((Week, Dec(24)), (report.Period, report.Today));
        Assert.Equal(Week.Dates(), report.Days.Select(day => day.Date));
        Assert.Equal(["B", "A"], report.Games.Select(row => row.Game.DisplayName));
        Assert.Equal(TimeSpan.FromHours(5), report.Total);
        Assert.All(report.Days, day => Assert.Equal(2, day.Times.Count));
        Assert.Equal([TimeSpan.Zero, TimeSpan.FromHours(1)], report.Days[1].Times);
        Assert.Equal([TimeSpan.FromHours(3), TimeSpan.Zero], report.Days[2].Times);
        Assert.Equal([TimeSpan.Zero, TimeSpan.FromHours(1)], report.Days[3].Times);
        Assert.All(report.Days.Skip(4), day =>
        {
            Assert.Equal((TimeSpan.Zero, 0), (day.Total, day.Launches));
            Assert.All(day.Times, time => Assert.Equal(TimeSpan.Zero, time));
        });
    }

    // 夏時間の切り替えがある日は，23 時間や 25 時間．その日の区間いっぱいのセッションは，その長さになる
    [Theory]
    [InlineData(3, 8, 23)]      // 2026-03-02〜03-08 の週の日曜
    [InlineData(11, 1, 25)]     // 2026-10-26〜11-01 の週の日曜
    public void Build_DayWithDaylightSavingChange_UsesTheLengthOfThatDay(int month, int day, int hours)
    {
        var sunday = new DateOnly(2026, month, day);
        var week = Period.Containing(PeriodUnit.Week, sunday);
        DayRange[] days = [.. week.Dates().Select(date => DayRange.For(date, TestZones.Minus8WithDst))];
        var whole = days[^1];

        var report = PeriodReportBuilder.Build(
            week, days, sunday, week.First, [Closed(1, 1, whole.StartUtc, whole.EndUtc)], [G(1, "A")],
            whole.EndUtc, StalledAfter, seriesCount: 7);

        Assert.Equal(TimeSpan.FromHours(hours), report.Days[^1].Total);
        Assert.Equal(TimeSpan.FromHours(hours), report.Total);
        Assert.All(report.Days.SkipLast(1), other => Assert.Equal(TimeSpan.Zero, other.Total));
    }
}
