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
}
