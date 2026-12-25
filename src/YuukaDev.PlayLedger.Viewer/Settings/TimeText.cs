using System.Globalization;
using System.Text;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>画面に打った時刻と日付を読む（日本語入力の全角のままでも読めるようにする）．</summary>
internal static class TimeText
{
    private static readonly string[] TimeFormats = ["H:mm", "HH:mm"];
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "yyyy/M/d"];

    /// <summary>
    /// 時刻を読む．全角は半角にそろえて（NFKC），前後の空白を落としてから読む．空は「なし」（true で，<paramref name="time"/> は null）．
    /// </summary>
    /// <param name="input">打った文字．</param>
    /// <param name="time">読めた時刻．空と，読めなかったときは null．</param>
    /// <returns>読めたら true．</returns>
    public static bool TryParseTime(string input, out TimeOnly? time)
    {
        time = null;
        var text = Normalize(input);
        if (text.Length == 0)
        {
            return true;
        }

        // TryParseExact は "24:00" を 0:00 として受け付けるので，外す．
        if (text.StartsWith("24", StringComparison.Ordinal)
            || !TimeOnly.TryParseExact(text, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        time = parsed;
        return true;
    }

    /// <summary>日付を読む．全角は半角にそろえて（NFKC），前後の空白を落としてから読む．空は読めない．</summary>
    /// <param name="input">打った文字．</param>
    /// <param name="date">読めた日付．</param>
    /// <returns>読めたら true．</returns>
    public static bool TryParseDate(string input, out DateOnly date) =>
        DateOnly.TryParseExact(Normalize(input), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static string Normalize(string input) => input.Normalize(NormalizationForm.FormKC).Trim();
}
