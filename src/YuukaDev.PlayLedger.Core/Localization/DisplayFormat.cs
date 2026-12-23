using System.Globalization;
using YuukaDev.PlayLedger.Core.Reports;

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

    /// <summary>
    /// 時刻を，秒まで，指定したタイムゾーンの時刻で書く（「12:05:40」）．
    /// 見ている日とは別の日の時刻には，日付を付ける（「12-22 23:50:10」）．
    /// 何日にあたるかは，<see cref="DayRange.DateOf(DateTimeOffset, TimeZoneInfo)"/> と同じ決めで見る．
    /// </summary>
    /// <param name="instant">書く時刻．</param>
    /// <param name="zone">時刻を読み替えるタイムゾーン．</param>
    /// <param name="shownDay">いま見ている日．この日の時刻には，日付を付けない．</param>
    public string Time(DateTimeOffset instant, TimeZoneInfo zone, DateOnly shownDay)
    {
        var local = TimeZoneInfo.ConvertTime(instant, zone);
        return DayRange.DateOf(instant, zone) == shownDay
            ? local.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
            : Format("format.time_other_day", local);
    }

    /// <summary>「64%」．どの言語でも同じ書き方なので，文言のファイルには置かない．</summary>
    public string Percent(int value) => string.Create(CultureInfo.InvariantCulture, $"{value}%");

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
