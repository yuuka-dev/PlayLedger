using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>日付ごとの上書き．</summary>
/// <param name="Date">設定のタイムゾーンでの日付．</param>
/// <param name="Departure">その日の出発の時刻．null なら，その日は休み．</param>
public sealed record DateOverride(DateOnly Date, TimeOnly? Departure);

/// <summary>出発ロックの設定．</summary>
/// <param name="TimeZoneId">時刻を読むタイムゾーンの ID（保存したときの値）．</param>
/// <param name="Weekly">曜日ごとの出発の時刻．ない曜日は「なし」．</param>
/// <param name="Overrides">日付ごとの上書き．日付は重ならない．</param>
/// <param name="LockMinutes">ロックの長さ（分）．</param>
/// <param name="CutoffMinutes">締め切り．始まりの何分前に，その回を確定するか．</param>
/// <param name="AiGames">AI 用の印があるゲーム．</param>
/// <param name="DefaultDeparture">宣言の窓に，はじめに入れる時刻．なければ null．</param>
/// <param name="DeclaredGames">宣言で止めるゲーム（Steam と監視フォルダだけ）．</param>
/// <param name="DeclaredEmulators">宣言で止めるエミュレータの exe の場所（<c>PathNormalizer.Normalize</c> した形）．</param>
public sealed record LockSettings(
    string TimeZoneId,
    IReadOnlyDictionary<DayOfWeek, TimeOnly> Weekly,
    IReadOnlyList<DateOverride> Overrides,
    int LockMinutes,
    int CutoffMinutes,
    IReadOnlyList<GameKey> AiGames,
    TimeOnly? DefaultDeparture,
    IReadOnlyList<GameKey> DeclaredGames,
    IReadOnlyList<string> DeclaredEmulators)
{
    /// <summary>時刻も上書きも印も宣言の選択もなく，長さと締め切りが既定値の設定．</summary>
    public static LockSettings Empty(string timeZoneId) => new(
        timeZoneId,
        new Dictionary<DayOfWeek, TimeOnly>(),
        [],
        LockDefaults.LockMinutes,
        LockDefaults.CutoffMinutes,
        [],
        null,
        [],
        []);

    /// <summary>ロックの長さ．</summary>
    public TimeSpan LockLength => TimeSpan.FromMinutes(LockMinutes);

    /// <summary>締め切りの長さ．</summary>
    public TimeSpan Cutoff => TimeSpan.FromMinutes(CutoffMinutes);
}

/// <summary>保存されている出発ロックの設定を読んだ結果．</summary>
public abstract record LockSettingsRead
{
    /// <summary>読めた．</summary>
    public sealed record Loaded(LockSettings Settings) : LockSettingsRead;

    /// <summary>まだ保存されていない．</summary>
    public sealed record Missing : LockSettingsRead;

    /// <summary>JSON でない，版が違う，知らない項目がある，値が範囲の外など．</summary>
    public sealed record Broken(string Reason) : LockSettingsRead;
}
