using System.Globalization;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Core.Sessions;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 画面のテストが共有する，セッション・ゲーム・1 日ぶんと期間と年間ハイライトの集計の作り物．
/// 基準の日は 2026-12-22（UTC で数える）．1 日ぶんの集計の「いま」は，その日の 23:00:00 で，確認が <see cref="StalledAfter"/> より古ければ途切れ．
/// （同じ作り物を 2 つのファイルに写すと，片方だけ直したときに基準の日が食い違うので，1 か所に置く．）
/// </summary>
public static class TestData
{
    /// <summary>基準の日．</summary>
    public static readonly DateOnly Dec22 = new(2026, 12, 22);

    /// <summary>基準の日の，集計の「いま」（23:00:00，UTC）．時計を使うテストも，これから始める．</summary>
    public static readonly DateTimeOffset Now = At("23:00:00");

    /// <summary>開いたままのセッションの最後の確認が，これより古ければ途切れ．</summary>
    public static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(90);

    /// <summary>
    /// UTC+9 のタイムゾーン（日本時間と同じ．夏時間なし）．日の区切りと時刻の表示が，UTC とずれる場合の確認に使う
    /// （UTC だけで確かめると，タイムゾーンを捨てる壊れ方が見えない）．
    /// </summary>
    public static readonly TimeZoneInfo Plus9 = TimeZoneInfo.CreateCustomTimeZone("test+9", TimeSpan.FromHours(9), "test+9", "test+9");

    /// <summary>基準の日の UTC の時刻．</summary>
    /// <param name="time">その日の 0:00:00 からの経過（「19:02:11」）．</param>
    public static DateTimeOffset At(string time) =>
        new DateTimeOffset(Dec22.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) + TimeSpan.Parse(time, CultureInfo.InvariantCulture);

    /// <summary>終わったセッション．</summary>
    public static Session Closed(long id, long gameId, DateTimeOffset start, DateTimeOffset end) =>
        new(id, gameId, start, end, end, SessionOrigin.Recorded);

    /// <summary>開いたままのセッション．</summary>
    public static Session Open(long id, long gameId, DateTimeOffset start, DateTimeOffset lastSeen) =>
        new(id, gameId, start, null, lastSeen, SessionOrigin.Recorded);

    /// <summary>Steam のゲーム．</summary>
    public static Game Steam(long id, string name) =>
        new(id, new GameKey(GameKind.Steam, id.ToString(CultureInfo.InvariantCulture)), name, null, false, null, null);

    /// <summary>基準の日の集計（UTC，いまは <see cref="Now"/>）．</summary>
    public static DayReport ReportOf(IReadOnlyList<Game> games, params Session[] sessions) =>
        DayReportBuilder.Build(DayRange.For(Dec22, TimeZoneInfo.Utc), sessions, games, Now, StalledAfter);

    /// <summary>期間の集計（UTC）．ゲームは，1（A）から 9（I）の 9 本（どれも Steam）．記録のいちばん古い日は 2026-12-01．</summary>
    public static PeriodReport PeriodReportOf(Period period, DateTimeOffset nowUtc, int seriesCount, params Session[] sessions)
    {
        var days = period.Dates().Select(date => DayRange.For(date, TimeZoneInfo.Utc)).ToArray();
        return PeriodReportBuilder.Build(
            period, days, DayRange.DateOf(nowUtc, TimeZoneInfo.Utc), new DateOnly(2026, 12, 1),
            sessions, NineGames(), nowUtc, StalledAfter, seriesCount);
    }

    /// <summary>
    /// 年（通算は null）の集計（UTC）．ゲームは，1（A）から 9（I）の 9 本（どれも Steam）．
    /// 記録のいちばん古い日と，ゲームごとの最初の始まりは，渡したセッションから作る．
    /// 範囲の決め方と，最初の始まりの作り方は，読む入口（<see cref="HighlightReportReader.Read"/>）と同じ．
    /// </summary>
    public static HighlightReport HighlightReportOf(int? year, DateTimeOffset nowUtc, int seriesCount, params Session[] sessions)
    {
        var today = DayRange.DateOf(nowUtc, TimeZoneInfo.Utc);
        DateOnly? firstRecordedDay = sessions.Length == 0
            ? null
            : DayRange.DateOf(sessions.Min(session => session.StartUtc), TimeZoneInfo.Utc);

        // 年の集計は，その年の全部の日．通算は，記録のいちばん古い日から今日まで（記録がないか，今日より先なら，今日だけ）．
        var (first, last) = year is { } value
            ? (new DateOnly(value, 1, 1), new DateOnly(value, 12, 31))
            : (firstRecordedDay is { } day && day < today ? day : today, today);
        var days = Enumerable.Range(0, last.DayNumber - first.DayNumber + 1)
            .Select(offset => DayRange.For(first.AddDays(offset), TimeZoneInfo.Utc))
            .ToArray();

        // ゲームごとの最初の始まりは，読む入口と同じで，年の集計のときだけ渡す．
        var firstStartByGame = year is null
            ? new Dictionary<long, DateTimeOffset>()
            : sessions.GroupBy(session => session.GameId)
                .ToDictionary(group => group.Key, group => group.Min(session => session.StartUtc));

        return HighlightReportBuilder.Build(
            year, days, today, firstRecordedDay, sessions, NineGames(), firstStartByGame, nowUtc, StalledAfter, seriesCount);
    }

    /// <summary>1（A）から 9（I）の 9 本のゲーム．</summary>
    private static Game[] NineGames() =>
        Enumerable.Range(1, 9).Select(id => Steam(id, ((char)('A' + id - 1)).ToString())).ToArray();

    /// <summary>設計書の見本と同じ数字（ゲーム 1（A）が 2:40，ゲーム 2（B）が 1:29．Core の <c>Build_TwoGamesOnTheDay_…</c> と同じ）．</summary>
    public static DayReport TwoGames() => ReportOf(
        [Steam(1, "A"), Steam(2, "B")],
        Closed(1, 1, At("19:02:11"), At("21:42:30")),
        Closed(2, 2, At("12:05:40"), At("13:35:02")));
}
