using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

public class LockScheduleTests
{
    private static readonly DateOnly Wednesday = new(2026, 12, 23);
    private static readonly DateOnly Thursday = new(2026, 12, 24);

    private static DateTimeOffset Utc(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);

    private static LockSettings W() => LockTestSettings.W();

    /// <summary>設定 W に，その日だけの時刻（null なら休み）を 1 つ足したもの．</summary>
    private static LockSettings WithOverride(DateOnly date, TimeOnly? departure) =>
        W() with { Overrides = [new(date, departure)] };

    /// <summary>ニューヨークの時刻で，その日だけの出発を入れた設定．</summary>
    private static LockSettings Eastern(DateOnly date, TimeOnly departure) =>
        WithOverride(date, departure) with { TimeZoneId = "Eastern Standard Time" };

    // 曜日に時刻があれば，その日の回がある（日本の 20:00 は 11:00Z）
    [Fact]
    public void RoundOn_WeekdayWithTime()
    {
        var round = LockSchedule.RoundOn(W(), Wednesday);

        Assert.NotNull(round);
        Assert.Equal(Utc("2026-12-23T11:00:00Z"), round.StartUtc);
        Assert.Equal(Utc("2026-12-23T12:00:00Z"), round.EndUtc);
        Assert.Equal("20261223T1100Z", round.Id);
        Assert.Equal(Wednesday, round.LocalDate);
    }

    // 時刻がない曜日は，回がない
    [Fact]
    public void RoundOn_WeekdayWithoutTime_IsNull()
    {
        Assert.Null(LockSchedule.RoundOn(W(), Thursday));
    }

    // 休みの上書きは，曜日の時刻より先
    [Fact]
    public void RoundOn_OverrideHoliday_IsNull()
    {
        Assert.Null(LockSchedule.RoundOn(WithOverride(Wednesday, null), Wednesday));
    }

    // その日だけの時刻は，曜日の時刻より先
    [Fact]
    public void RoundOn_OverrideTime_WinsOverWeekly()
    {
        var round = LockSchedule.RoundOn(WithOverride(Wednesday, new TimeOnly(18, 0)), Wednesday);

        Assert.Equal(Utc("2026-12-23T09:00:00Z"), round?.StartUtc);
    }

    // 曜日の時刻がない日にも，その日だけの時刻を入れられる
    [Fact]
    public void RoundOn_OverrideTime_OnDayWithoutWeekly()
    {
        var round = LockSchedule.RoundOn(WithOverride(Thursday, new TimeOnly(19, 0)), Thursday);

        Assert.Equal(Utc("2026-12-24T10:00:00Z"), round?.StartUtc);
    }

    // 23:30 の回は，翌日の 0:30 に終わる．日付は始まりの日
    [Fact]
    public void RoundOn_CrossingMidnight_EndsNextDay()
    {
        var round = LockSchedule.RoundOn(WithOverride(Wednesday, new TimeOnly(23, 30)), Wednesday);

        Assert.NotNull(round);
        Assert.Equal(Utc("2026-12-23T14:30:00Z"), round.StartUtc);
        Assert.Equal(Utc("2026-12-23T15:30:00Z"), round.EndUtc);
        Assert.Equal(Wednesday, round.LocalDate);
    }

    // ロックの長さは，設定のとおり
    [Fact]
    public void RoundOn_UsesTheLockLength()
    {
        var round = LockSchedule.RoundOn(W() with { LockMinutes = 90 }, Wednesday);

        Assert.Equal(Utc("2026-12-23T12:30:00Z"), round?.EndUtc);
    }

    // 時刻は，PC ではなく，設定のタイムゾーンで読む
    [Fact]
    public void RoundOn_UsesSettingsTimeZone()
    {
        var round = LockSchedule.RoundOn(W() with { TimeZoneId = "Eastern Standard Time" }, Wednesday);

        Assert.Equal(Utc("2026-12-24T01:00:00Z"), round?.StartUtc);
    }

    // 夏時間で飛ばされる時刻は，あとへ 1 分ずつ送って，最初に在る時刻（3:00）にする
    [Fact]
    public void RoundOn_TimeInSpringGap_MovesToFirstValidTime()
    {
        var date = new DateOnly(2026, 3, 8);

        var round = LockSchedule.RoundOn(Eastern(date, new TimeOnly(2, 30)), date);

        Assert.Equal(Utc("2026-03-08T07:00:00Z"), round?.StartUtc);
    }

    // 夏時間の終わりに 2 回ある時刻は，早いほう
    [Fact]
    public void RoundOn_AmbiguousTime_TakesTheEarlier()
    {
        var date = new DateOnly(2026, 11, 1);

        var round = LockSchedule.RoundOn(Eastern(date, new TimeOnly(1, 30)), date);

        Assert.Equal(Utc("2026-11-01T05:30:00Z"), round?.StartUtc);
    }

    // きのう始まって，まだ終わっていない回も入る
    [Fact]
    public void Upcoming_IncludesRoundThatStartedYesterdayAndStillRuns()
    {
        var settings = W() with
        {
            Weekly = new Dictionary<DayOfWeek, TimeOnly> { [DayOfWeek.Wednesday] = new(23, 30) },
        };

        // 日本の木曜 0:10
        var rounds = LockSchedule.Upcoming(settings, Utc("2026-12-23T15:10:00Z"));

        Assert.Equal("20261223T1430Z", rounds[0].Id);
    }

    // 終わった回は入らない（終わりの時刻ちょうどは，終わり）．始まりの早い順に並ぶ
    [Fact]
    public void Upcoming_SkipsEndedRounds_AndIsOrderedByStart()
    {
        // 日本の水曜 21:00 ちょうど
        var rounds = LockSchedule.Upcoming(W(), Utc("2026-12-23T12:00:00Z"));

        Assert.Equal("20261230T1100Z", rounds[0].Id);
    }

    // 回がいくつもあるときは，始まりの早い順
    [Fact]
    public void Upcoming_SeveralRounds_AreOrderedByStart()
    {
        var settings = W() with
        {
            Overrides = [new(Thursday, new TimeOnly(0, 15)), new(Wednesday, new TimeOnly(23, 30))],
        };

        var rounds = LockSchedule.Upcoming(settings, Utc("2026-12-23T00:00:00Z"));

        Assert.Equal(["20261223T1430Z", "20261223T1515Z", "20261230T1100Z"], rounds.Select(round => round.Id));
    }

    // 見る範囲は，今日から days 日先まで（その日を含む）
    [Theory]
    [InlineData(6, 1)]
    [InlineData(7, 2)]
    public void Upcoming_LooksAheadByTheGivenDays(int days, int expected)
    {
        // 日本の水曜 9:00．7 日先が次の水曜
        var rounds = LockSchedule.Upcoming(W(), Utc("2026-12-23T00:00:00Z"), days);

        Assert.Equal(expected, rounds.Count);
    }

    // 「今日」は，設定のタイムゾーンの日付（UTC ではまだ火曜でも，日本では水曜）
    [Fact]
    public void Upcoming_CountsTodayInTheSettingsTimeZone()
    {
        // 日本の水曜 7:00
        var rounds = LockSchedule.Upcoming(W(), Utc("2026-12-22T22:00:00Z"), days: 0);

        Assert.Equal("20261223T1100Z", Assert.Single(rounds).Id);
    }

    // 回の ID は，始まりの時刻を UTC にして作る
    [Fact]
    public void RoundId_IsMadeFromTheUtcStart()
    {
        var start = new DateTimeOffset(2026, 12, 24, 1, 0, 0, TimeSpan.FromHours(9));

        Assert.Equal("20261223T1600Z", LockSchedule.RoundId(start));
    }
}
