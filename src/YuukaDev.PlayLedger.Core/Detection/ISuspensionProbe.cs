namespace YuukaDev.PlayLedger.Core.Detection;

/// <summary>全スレッドが止まっているプロセスを調べる窓口（Windows 側が実装する）．</summary>
public interface ISuspensionProbe
{
    /// <summary>
    /// 渡した PID のうち，スレッドが 1 本以上あって，全スレッドが「待ち・一時停止」のものを返す．プロセスは開かない．
    /// </summary>
    IReadOnlySet<int> FullySuspended(IReadOnlyCollection<int> pids);
}
