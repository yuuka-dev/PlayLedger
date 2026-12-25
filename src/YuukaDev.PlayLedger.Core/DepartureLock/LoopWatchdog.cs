namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>
/// 主ループが進んでいるかを見張る．時計は読まず，呼ぶ側が，単調な時計（<c>Environment.TickCount64</c> など）のミリ秒を渡す．
/// 主ループと見張りは，別々のスレッドから呼んでよい．
/// </summary>
/// <param name="limit">主ループが，この時間を超えて進まなければ，止まっているとする．</param>
/// <param name="checkInterval">見張りを呼ぶ間隔．</param>
public sealed class LoopWatchdog(TimeSpan limit, TimeSpan checkInterval)
{
    private readonly Lock _gate = new();
    private long? _beatMs;
    private long? _checkMs;

    /// <summary>主ループが，周期ごとに呼ぶ．</summary>
    public void Beat(long nowMs)
    {
        lock (_gate)
        {
            _beatMs = nowMs;
        }
    }

    /// <summary>
    /// 見張りの側が，間隔ごとに呼ぶ．主ループが上限を超えて進んでいなければ true．
    /// 見張り自身が間隔の 2 倍を超えて呼ばれなかったあと（スリープからの復帰など）は，基準を取り直して false．
    /// </summary>
    public bool IsStuck(long nowMs)
    {
        lock (_gate)
        {
            var resumed = _checkMs is { } checkedMs && nowMs - checkedMs > 2 * (long)checkInterval.TotalMilliseconds;
            _checkMs = nowMs;
            if (resumed || _beatMs is not { } beatMs)
            {
                _beatMs = nowMs;
                return false;
            }

            return nowMs - beatMs > (long)limit.TotalMilliseconds;
        }
    }
}
