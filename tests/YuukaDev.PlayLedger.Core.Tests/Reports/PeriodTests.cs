namespace YuukaDev.PlayLedger.Core.Tests;

public class PeriodTests
{
    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    // 週は，月曜から日曜．年をまたぐ週も，1 つの週
    [Theory]
    [InlineData("2026-12-21", "2026-12-21", "2026-12-27")]     // 月曜
    [InlineData("2026-12-23", "2026-12-21", "2026-12-27")]     // 水曜
    [InlineData("2026-12-27", "2026-12-21", "2026-12-27")]     // 日曜
    [InlineData("2026-12-28", "2026-12-28", "2027-01-03")]
    [InlineData("2027-01-01", "2026-12-28", "2027-01-03")]     // 年をまたぐ週の，新しい年の側
    public void Containing_Week_IsMondayThroughSunday(string anchor, string first, string last) =>
        Assert.Equal(new Period(PeriodUnit.Week, Day(first), Day(last)), Period.Containing(PeriodUnit.Week, Day(anchor)));

    // 月は，1 日から末日（28，29，30，31 日）
    [Theory]
    [InlineData("2026-02-10", "2026-02-01", "2026-02-28")]
    [InlineData("2028-02-29", "2028-02-01", "2028-02-29")]     // うるう年
    [InlineData("2026-04-30", "2026-04-01", "2026-04-30")]
    [InlineData("2026-12-01", "2026-12-01", "2026-12-31")]
    public void Containing_Month_IsTheFirstThroughTheLastDay(string anchor, string first, string last) =>
        Assert.Equal(new Period(PeriodUnit.Month, Day(first), Day(last)), Period.Containing(PeriodUnit.Month, Day(anchor)));

    // 基準の日を動かす．1 か月動かした先に同じ日がなければ，その月の末日
    [Theory]
    [InlineData(PeriodUnit.Week, "2026-12-23", 1, "2026-12-30")]
    [InlineData(PeriodUnit.Week, "2026-12-23", -1, "2026-12-16")]
    [InlineData(PeriodUnit.Month, "2026-12-15", 1, "2027-01-15")]
    [InlineData(PeriodUnit.Month, "2026-01-31", 1, "2026-02-28")]
    [InlineData(PeriodUnit.Month, "2028-01-31", 1, "2028-02-29")]
    [InlineData(PeriodUnit.Month, "2026-03-31", -1, "2026-02-28")]
    public void Shift_MovesTheAnchorByOneUnit(PeriodUnit unit, string anchor, int steps, string expected) =>
        Assert.Equal(Day(expected), Period.Shift(unit, Day(anchor), steps));

    // 両端の日は期間に入り，その外側の隣の日は入らない
    [Theory]
    [InlineData("2026-12-20", false)]     // 始まりの前の日
    [InlineData("2026-12-21", true)]      // 始まりの日
    [InlineData("2026-12-27", true)]      // 終わりの日
    [InlineData("2026-12-28", false)]     // 終わりの次の日
    public void Contains_BothEnds_AreInside(string date, bool inside)
    {
        var week = Period.Containing(PeriodUnit.Week, Day("2026-12-23"));

        Assert.Equal(inside, week.Contains(Day(date)));
    }

    // 週の日は 7 個．早い順で，始まりから終わりまで
    [Fact]
    public void Dates_Week_HasSevenDaysInOrder()
    {
        var dates = Period.Containing(PeriodUnit.Week, Day("2026-12-30")).Dates();

        Assert.Equal(
            [Day("2026-12-28"), Day("2026-12-29"), Day("2026-12-30"), Day("2026-12-31"), Day("2027-01-01"), Day("2027-01-02"), Day("2027-01-03")],
            dates);
    }

    // 月の日は，その月の日数だけ．早い順で，1 日から末日まで
    [Theory]
    [InlineData("2026-02-10", 28)]
    [InlineData("2028-02-10", 29)]
    [InlineData("2026-04-10", 30)]
    [InlineData("2026-12-10", 31)]
    public void Dates_Month_HasAsManyDaysAsTheMonth(string anchor, int days)
    {
        var month = Period.Containing(PeriodUnit.Month, Day(anchor));

        var dates = month.Dates();

        Assert.Equal(days, dates.Count);
        Assert.Equal(month.First, dates[0]);
        Assert.Equal(month.Last, dates[^1]);
        Assert.Equal(dates.Order(), dates);
        Assert.Equal(days, dates.Distinct().Count());
    }
}
