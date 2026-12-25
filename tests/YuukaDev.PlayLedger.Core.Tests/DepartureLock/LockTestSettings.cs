using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>出発ロックのテストで共通に使う，たとえの設定．</summary>
internal static class LockTestSettings
{
    /// <summary>
    /// 設定 W: タイムゾーンは日本，水曜の 20:00 に出発，ロック 60 分，締め切り 180 分．上書きと AI 用の印はない．
    /// 2026-12-23（水）の回は，11:00Z に始まり，12:00Z に終わる．締め切りは 08:00Z．
    /// </summary>
    public static LockSettings W() => LockSettings.Empty("Tokyo Standard Time") with
    {
        Weekly = new Dictionary<DayOfWeek, TimeOnly> { [DayOfWeek.Wednesday] = new(20, 0) },
    };

    /// <summary>
    /// 金曜の 23:00 と土曜の 01:00 に出発する設定（ほかは W と同じ）．
    /// 2026-12-25（金）の 22:00（日本時間．土曜の回の締め切り）からは，両方の回が確定する．
    /// </summary>
    public static LockSettings FridayAndSaturday() => LockSettings.Empty("Tokyo Standard Time") with
    {
        Weekly = new Dictionary<DayOfWeek, TimeOnly> { [DayOfWeek.Friday] = new(23, 0), [DayOfWeek.Saturday] = new(1, 0) },
    };
}
