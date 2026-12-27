namespace YuukaDev.PlayLedger.Core.Tests;

public class DisplayFormatTests
{
    private static readonly TimeZoneInfo Plus9 = TimeZoneInfo.CreateCustomTimeZone("test+9", TimeSpan.FromHours(9), "test+9", "test+9");
    private static DisplayFormat Format(string language) => new(Localizer.Load(language));
    private static DateTimeOffset Utc(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);
    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    // 長い書き方の時間は，秒を落とす（1 時間に満たなければ分だけ．単位は，言語ごとの書き方）
    [Theory]
    [InlineData("ja", "04:09:41", "4 時間 9 分")]
    [InlineData("ja", "00:09:59", "9 分")]
    [InlineData("ja", "00:00:00", "0 分")]
    [InlineData("ja", "1.01:00:00", "25 時間 0 分")]
    [InlineData("en", "04:09:41", "4 h 9 min")]
    [InlineData("en", "00:09:59", "9 min")]
    [InlineData("ja-kansai", "04:09:41", "4 時間 9 分")]
    [InlineData("ja-inmu", "04:09:41", "4 時間 9 分")]
    [InlineData("ja-menhera", "04:09:41", "4 時間 9 分")]
    public void DurationLong_DropsSeconds(string language, string value, string expected) =>
        Assert.Equal(expected, Format(language).DurationLong(TimeSpan.Parse(value, CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("02:40:19", "2:40")]
    [InlineData("00:05:59", "0:05")]
    [InlineData("1.01:00:00", "25:00")]
    public void DurationShort_IsHoursAndMinutes(string value, string expected) =>
        Assert.Equal(expected, Format("ja").DurationShort(TimeSpan.Parse(value, CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("01:29:22", "1:29:22")]
    [InlineData("00:00:05", "0:00:05")]
    [InlineData("1.00:00:00", "24:00:00")]
    public void DurationExact_KeepsSeconds(string value, string expected) =>
        Assert.Equal(expected, Format("ja").DurationExact(TimeSpan.Parse(value, CultureInfo.InvariantCulture)));

    // 英語のときだけ，日付を英語の形式にする（親 11 章）
    [Theory]
    [InlineData("ja", "2026-12-23（水）")]
    [InlineData("ja-kansai", "2026-12-23（水）")]
    [InlineData("ja-inmu", "2026-12-23（水）")]
    [InlineData("ja-menhera", "2026-12-23（水）")]
    [InlineData("en", "Wed, Dec 23, 2026")]
    public void Date_HasTheWeekday(string language, string expected) =>
        Assert.Equal(expected, Format(language).Date(new DateOnly(2026, 12, 23)));

    // 曜日の文言は，日曜（0）から土曜（6）の番号で引く．上の水曜だけでなく，週の両端がずれていないことを見る
    [Fact]
    public void Date_UsesTheRightWeekdayAtBothEndsOfTheWeek()
    {
        var sunday = new DateOnly(2026, 12, 20);
        var saturday = new DateOnly(2026, 12, 26);

        Assert.Equal("2026-12-20（日）", Format("ja").Date(sunday));
        Assert.Equal("2026-12-26（土）", Format("ja").Date(saturday));
        Assert.Equal("Sun, Dec 20, 2026", Format("en").Date(sunday));
        Assert.Equal("Sat, Dec 26, 2026", Format("en").Date(saturday));
    }

    // 週の期間．同じ年なら，後ろは月日だけ．年をまたぐ週は，後ろにも年を付ける
    [Theory]
    [InlineData("ja", "2026-12-21", "2026-12-27", "2026-12-21（月）〜 12-27（日）")]
    [InlineData("ja", "2026-12-28", "2027-01-03", "2026-12-28（月）〜 2027-01-03（日）")]
    [InlineData("ja-kansai", "2026-12-21", "2026-12-27", "2026-12-21（月）〜 12-27（日）")]
    [InlineData("ja-inmu", "2026-12-21", "2026-12-27", "2026-12-21（月）〜 12-27（日）")]
    [InlineData("ja-menhera", "2026-12-21", "2026-12-27", "2026-12-21（月）〜 12-27（日）")]
    [InlineData("en", "2026-12-21", "2026-12-27", "Mon, Dec 21 – Sun, Dec 27, 2026")]
    [InlineData("en", "2026-12-28", "2027-01-03", "Mon, Dec 28, 2026 – Sun, Jan 3, 2027")]
    public void WeekRange_NamesBothEnds(string language, string first, string last, string expected) =>
        Assert.Equal(expected, Format(language).WeekRange(Day(first), Day(last)));

    // 月．日本語は，月の数字に 0 を付けない
    [Theory]
    [InlineData("ja", "2026-12-05", "2026 年 12 月")]
    [InlineData("ja", "2027-01-31", "2027 年 1 月")]
    [InlineData("ja-kansai", "2026-12-05", "2026 年 12 月")]
    [InlineData("ja-inmu", "2026-12-05", "2026 年 12 月")]
    [InlineData("ja-menhera", "2026-12-05", "2026 年 12 月")]
    [InlineData("en", "2026-12-05", "December 2026")]
    public void Month_NamesTheYearAndTheMonth(string language, string day, string expected) =>
        Assert.Equal(expected, Format(language).Month(Day(day)));

    // 棒の下の日付．日の数字に 0 を付けない
    [Theory]
    [InlineData("ja", "2026-12-21", "21（月）")]
    [InlineData("ja", "2026-12-05", "5（土）")]
    [InlineData("ja-kansai", "2026-12-21", "21（月）")]
    [InlineData("ja-inmu", "2026-12-21", "21（月）")]
    [InlineData("ja-menhera", "2026-12-21", "21（月）")]
    [InlineData("en", "2026-12-21", "Mon 21")]
    public void DayWithWeekday_IsTheDayNumberAndTheWeekday(string language, string day, string expected) =>
        Assert.Equal(expected, Format(language).DayWithWeekday(Day(day)));

    // 月の画面の棒の下に出す，日の数字．0 を付けない（どの言語でも同じ書き方）
    [Fact]
    public void DayNumber_IsTheDayOfTheMonth() => Assert.Equal("5", Format("en").DayNumber(Day("2026-12-05")));

    // 見ている日ではない時刻には，日付を付ける
    [Theory]
    [InlineData("ja", "2026-12-22T03:05:40Z", 22, "12:05:40")]
    [InlineData("ja", "2026-12-22T14:50:10Z", 23, "12-22 23:50:10")]
    [InlineData("en", "2026-12-22T14:50:10Z", 23, "Dec 22 23:50:10")]
    public void Time_IsLocal_AndNamesTheDayWhenItIsNotTheShownDay(string language, string instant, int shownDay, string expected) =>
        Assert.Equal(expected, Format(language).Time(Utc(instant), Plus9, new DateOnly(2026, 12, shownDay)));

    [Fact]
    public void Percent_IsTheNumberAndThePercentSign() => Assert.Equal("64%", Format("ja").Percent(64));

    // 負の時間は，ふつうは来ない．来ても「-1 時間 -30 分」のような壊れた文字にはせず，0 として書く
    [Fact]
    public void Durations_NegativeValue_AreWrittenAsZero()
    {
        var format = Format("ja");
        var negative = TimeSpan.FromMinutes(-90);

        Assert.Equal("0 分", format.DurationLong(negative));
        Assert.Equal("0:00", format.DurationShort(negative));
        Assert.Equal("0:00:00", format.DurationExact(negative));
    }
}
