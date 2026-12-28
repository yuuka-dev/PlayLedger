using System.Globalization;

namespace YuukaDev.PlayLedger.Core.Localization;

/// <summary>
/// 時間・日付・割合を，選んだ言語の書き方で文字にする．
/// 差し込みと日時の書式には，つねに <see cref="CultureInfo.InvariantCulture"/> を使う
/// （<c>ja-kansai</c> などは .NET のカルチャ名ではないので，カルチャに頼らない）．
/// 言語で変わる部分（単位，日付の並び，曜日）は文言のファイルから引き，言語で変わらない部分（<c>h:mm</c> など）はここに書く．
/// </summary>
public sealed class DisplayFormat(Localizer text)
{
    /// <summary>
    /// 「4 時間 9 分」．1 時間に満たなければ「9 分」．秒は切り捨てる．
    /// 24 時間以上も日にはせず，「25 時間 0 分」と書く．負の値は 0 として扱う．
    /// </summary>
    public string DurationLong(TimeSpan value)
    {
        var (hours, minutes, _) = Split(value);
        return hours == 0
            ? Format("format.duration.minutes", minutes)
            : Format("format.duration.hours_minutes", hours, minutes);
    }

    /// <summary>「2:40」（h:mm）．秒は切り捨てる．24 時間以上は「25:00」．負の値は 0 として扱う．</summary>
    public string DurationShort(TimeSpan value)
    {
        var (hours, minutes, _) = Split(value);
        return string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}");
    }

    /// <summary>「1:29:22」（h:mm:ss）．24 時間以上は「24:00:00」．負の値は 0 として扱う．</summary>
    public string DurationExact(TimeSpan value)
    {
        var (hours, minutes, seconds) = Split(value);
        return string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}:{seconds:00}");
    }

    /// <summary>曜日つきの日付．「2026-12-23（水）」．英語は「Wed, Dec 23, 2026」．</summary>
    public string Date(DateOnly date) =>
        Format("format.date", date, text[WeekdayKey(date.DayOfWeek)]);

    /// <summary>週の期間．「2026-12-21（月）〜 12-27（日）」．年をまたぐ週は，後ろにも年を付ける．</summary>
    public string WeekRange(DateOnly first, DateOnly last) =>
        Format(
            first.Year == last.Year ? "format.week_range" : "format.week_range_across_years",
            first,
            text[WeekdayKey(first.DayOfWeek)],
            last,
            text[WeekdayKey(last.DayOfWeek)]);

    /// <summary>月．「2026 年 12 月」．英語は「December 2026」．</summary>
    public string Month(DateOnly dayInTheMonth) => Format("format.month", dayInTheMonth);

    /// <summary>棒の下の月．「12月」．英語は「Dec」．</summary>
    public string MonthShort(DateOnly dayInTheMonth) => Format("format.month_short", dayInTheMonth);

    /// <summary>年．「2026」．どの言語でも同じなので，文言のファイルには置かない．</summary>
    public string Year(int year) => year.ToString(CultureInfo.InvariantCulture);

    /// <summary>曜日つきの日付の，始まりと終わり．「2026-03-02（月）〜 2026-03-24（火）」．</summary>
    public string DateRange(DateOnly first, DateOnly last) =>
        Format(
            "format.date_range",
            first,
            text[WeekdayKey(first.DayOfWeek)],
            last,
            text[WeekdayKey(last.DayOfWeek)]);

    /// <summary>月と日だけの，始まりと終わり．「3/2〜3/24」．<paramref name="withYear"/> が真なら「2025/12/30〜2026/1/3」．</summary>
    public string DateRangeShort(DateOnly first, DateOnly last, bool withYear) =>
        Format(withYear ? "format.date_range_short_with_year" : "format.date_range_short", first, last);

    /// <summary>曜日つきの，日の数字．「21（月）」．英語は「Mon 21」．</summary>
    public string DayWithWeekday(DateOnly date) =>
        Format("format.day_with_weekday", date, text[WeekdayKey(date.DayOfWeek)]);

    /// <summary>日の数字．「21」．どの言語でも同じなので，文言のファイルには置かない．</summary>
    public string DayNumber(DateOnly date) => date.Day.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// 時刻を，秒まで，指定したタイムゾーンの時刻で書く（「12:05:40」）．
    /// 見ている日とは別の日の時刻には，日付を付ける（「12-22 23:50:10」）．
    /// 何日にあたるかは，指定したタイムゾーンに読み替えた時刻の日付（時計に出る日付）で見る．
    /// </summary>
    /// <param name="instant">書く時刻．</param>
    /// <param name="zone">時刻を読み替えるタイムゾーン．</param>
    /// <param name="shownDay">いま見ている日．この日の時刻には，日付を付けない．</param>
    public string Time(DateTimeOffset instant, TimeZoneInfo zone, DateOnly shownDay)
    {
        var local = TimeZoneInfo.ConvertTime(instant, zone);
        return DateOnly.FromDateTime(local.DateTime) == shownDay
            ? local.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
            : Format("format.time_other_day", local);
    }

    /// <summary>「64%」．どの言語でも同じ書き方なので，文言のファイルには置かない．</summary>
    public string Percent(int value) => string.Create(CultureInfo.InvariantCulture, $"{value}%");

    /// <summary>桁の区切りを入れた数．「1,204」．どの言語でも同じなので，文言のファイルには置かない．</summary>
    public string Count(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>
    /// 秒に満たない端を切り捨てて，時・分・秒に分ける．時は 24 で繰り上げない（25 時間は 25 のまま）．
    /// 負の値は 0 とする．
    /// </summary>
    private static (long Hours, long Minutes, long Seconds) Split(TimeSpan value)
    {
        var ticks = Math.Max(0, value.Ticks);
        return (ticks / TimeSpan.TicksPerHour, ticks / TimeSpan.TicksPerMinute % 60, ticks / TimeSpan.TicksPerSecond % 60);
    }

    /// <summary>文言のキーを引き，値を差し込む．</summary>
    private string Format(string key, params object[] values) =>
        string.Format(CultureInfo.InvariantCulture, text[key], values);

    /// <summary>曜日の文言のキー（日曜が 0，土曜が 6）．</summary>
    private static string WeekdayKey(DayOfWeek day) =>
        string.Create(CultureInfo.InvariantCulture, $"format.weekday.{(int)day}");
}
