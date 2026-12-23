namespace YuukaDev.PlayLedger.Core.Tests;

public class DayRangeTests
{
    private static DateTimeOffset Utc(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);

    private static readonly TimeZoneInfo Plus9 = TimeZoneInfo.CreateCustomTimeZone("test+9", TimeSpan.FromHours(9), "test+9", "test+9");

    /// <summary>3 月の第 2 日曜の 2:00 に 1 時間進み，11 月の第 1 日曜の 2:00 に戻る（基準は UTC-8）．2026 年は 3/8 と 11/1．</summary>
    private static readonly TimeZoneInfo Minus8WithDst = TimeZoneInfo.CreateCustomTimeZone(
        "test-8", TimeSpan.FromHours(-8), "test-8", "test-8", "test-8-dst",
        [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday))]);

    /// <summary>11/4 の 0:00 に 1 時間進み（0 時台がない），2/18 の 1:00 に戻る（0 時台が 2 回ある）．基準は UTC-3．</summary>
    private static readonly TimeZoneInfo Minus3ChangingAtMidnight = TimeZoneInfo.CreateCustomTimeZone(
        "test-3", TimeSpan.FromHours(-3), "test-3", "test-3", "test-3-dst",
        [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 11, 4),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0), 2, 18))]);

    /// <summary>11/3 の 23:30 に 1 時間進み（11/3 の 23:30 から 11/4 の 0:30 までがない．11/4 の 0:00 はその途中），2/18 の 1:00 に戻る．基準は UTC-3．</summary>
    private static readonly TimeZoneInfo Minus3WithGapAcrossMidnight = TimeZoneInfo.CreateCustomTimeZone(
        "test-3-gap", TimeSpan.FromHours(-3), "test-3-gap", "test-3-gap", "test-3-gap-dst",
        [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 23, 30, 0), 11, 3),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0), 2, 18))]);

    [Fact]
    public void For_ZoneWithoutDaylightSaving_Is24HoursFromLocalMidnight()
    {
        var range = DayRange.For(new DateOnly(2026, 12, 22), Plus9);
        Assert.Equal(Utc("2026-12-21T15:00:00Z"), range.StartUtc);
        Assert.Equal(Utc("2026-12-22T15:00:00Z"), range.EndUtc);
        Assert.Equal(new DateOnly(2026, 12, 22), range.Date);
    }

    // 夏時間に入る日は 23 時間，明ける日は 25 時間
    [Theory]
    [InlineData(2026, 3, 8, 23)]
    [InlineData(2026, 11, 1, 25)]
    [InlineData(2026, 6, 1, 24)]
    public void For_DayWithDaylightSavingChange_HasThatManyHours(int year, int month, int day, int hours)
    {
        var range = DayRange.For(new DateOnly(year, month, day), Minus8WithDst);
        Assert.Equal(TimeSpan.FromHours(hours), range.EndUtc - range.StartUtc);
    }

    // 0:00 が存在しない日は，その日で最初に存在する時刻（1:00）から始める．前の日は，同じ瞬間で終わる
    [Fact]
    public void For_DayWhoseMidnightDoesNotExist_StartsAtTheFirstExistingTime()
    {
        var range = DayRange.For(new DateOnly(2026, 11, 4), Minus3ChangingAtMidnight);
        Assert.Equal(Utc("2026-11-04T03:00:00Z"), range.StartUtc);
        Assert.Equal(range.StartUtc, DayRange.For(new DateOnly(2026, 11, 3), Minus3ChangingAtMidnight).EndUtc);
    }

    // 0:00 が，存在しない時間帯の途中にある日（23:30 に 1 時間進む地域）は，その日で最初に存在する時刻（0:30）から始める
    [Fact]
    public void For_DayWhoseMidnightIsInsideAGap_StartsAtTheFirstExistingTime()
    {
        var range = DayRange.For(new DateOnly(2026, 11, 4), Minus3WithGapAcrossMidnight);
        Assert.Equal(Utc("2026-11-04T02:30:00Z"), range.StartUtc);
        Assert.Equal(range.StartUtc, DayRange.For(new DateOnly(2026, 11, 3), Minus3WithGapAcrossMidnight).EndUtc);

        // 区間の始まりの 1 瞬前までは前の日，始まりからは，その日として数える
        Assert.Equal(new DateOnly(2026, 11, 3), DayRange.DateOf(range.StartUtc.AddTicks(-1), Minus3WithGapAcrossMidnight));
        Assert.Equal(new DateOnly(2026, 11, 4), DayRange.DateOf(range.StartUtc, Minus3WithGapAcrossMidnight));
    }

    // 0 時台が 2 回ある日は，早いほうの 0:00 から始める
    [Fact]
    public void For_DayWhoseMidnightHappensTwice_StartsAtTheEarlierOne()
    {
        var range = DayRange.For(new DateOnly(2026, 2, 18), Minus3ChangingAtMidnight);
        Assert.Equal(Utc("2026-02-18T02:00:00Z"), range.StartUtc);
        Assert.Equal(TimeSpan.FromHours(25), range.EndUtc - range.StartUtc);
    }

    [Theory]
    [InlineData("2026-12-21T14:59:59Z", 2026, 12, 21)]
    [InlineData("2026-12-21T15:00:00Z", 2026, 12, 22)]
    public void DateOf_ReturnsTheLocalDate(string instant, int year, int month, int day) =>
        Assert.Equal(new DateOnly(year, month, day), DayRange.DateOf(Utc(instant), Plus9));

    [Fact]
    public void Fraction_IsThePositionInsideTheDay_ClampedToTheEnds()
    {
        var range = DayRange.For(new DateOnly(2026, 12, 22), TimeZoneInfo.Utc);
        Assert.Equal(0.25, range.Fraction(Utc("2026-12-22T06:00:00Z")), 6);
        Assert.Equal(0.0, range.Fraction(Utc("2026-12-21T23:00:00Z")), 6);
        Assert.Equal(1.0, range.Fraction(Utc("2026-12-23T05:00:00Z")), 6);
    }

    // 長さが 0 の区間（Fraction の説明に書いてある動き）．始まり以前は 0，それより後は 1．0 で割らない
    [Fact]
    public void Fraction_ZeroLengthRange_IsZeroUpToTheStartAndOneAfterIt()
    {
        var t = Utc("2026-12-22T06:00:00Z");
        var range = new DayRange(new DateOnly(2026, 12, 22), t, t);

        Assert.Equal(0.0, range.Fraction(t.AddHours(-1)), 6);
        Assert.Equal(0.0, range.Fraction(t.AddTicks(-1)), 6);
        Assert.Equal(0.0, range.Fraction(t), 6);
        Assert.Equal(1.0, range.Fraction(t.AddTicks(1)), 6);
        Assert.Equal(1.0, range.Fraction(t.AddHours(1)), 6);
    }
}
