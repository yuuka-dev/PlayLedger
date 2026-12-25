using YuukaDev.PlayLedger.Core.Detection;

namespace YuukaDev.PlayLedger.Platform.Windows.DepartureLock;

/// <summary>
/// 短い間隔で呼ぶためのプロセスの一覧．ふだんは，前の呼び出しになかった PID だけを開いて読み，ほかは覚えている値を返す．
/// PID は使い回されるので，<see cref="RefreshInterval"/> ごとに，一覧の全部を開き直して読み直す（読めなかった PID も，このときに開き直す）．
/// 読み直しで読めなくなった PID は，一覧にある間，前に読めた値を返し続ける．
/// 1 つのスレッドから呼ぶ．
/// </summary>
public sealed class IncrementalProcessSource : IProcessSource
{
    /// <summary>一覧の全部を読み直す間隔．使い回された PID は，長くてもこの時間で，新しいプロセスとして見える．</summary>
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _time;
    private readonly Func<IReadOnlyList<int>?> _listPids;
    private readonly Func<int, ProcessInfo?> _readProcess;

    /// <summary>読めたプロセス．PID が一覧にある間は覚えていて，読み直しで読めたら置き換える．</summary>
    private Dictionary<int, ProcessInfo> _known = [];

    /// <summary>読めなかった PID．次の読み直しまで，開きに行かない．</summary>
    private HashSet<int> _unreadable = [];

    /// <summary>最後に読み直した時点（<see cref="TimeProvider.GetTimestamp"/>）．まだなら null．</summary>
    private long? _refreshedAt;

    /// <param name="time">読み直しの間隔を測る．</param>
    public IncrementalProcessSource(TimeProvider time)
        : this(time, ListProcessIds, ReadProcess)
    {
    }

    /// <summary>一覧と読み方を差し替えて作る（テスト用）．</summary>
    /// <param name="time">時間を測る．</param>
    /// <param name="listPids">動いているプロセスの PID．取れなければ null．</param>
    /// <param name="read">1 つのプロセスを読む．読めなければ null．</param>
    internal IncrementalProcessSource(TimeProvider time, Func<IReadOnlyList<int>?> listPids, Func<int, ProcessInfo?> read)
    {
        _time = time;
        _listPids = listPids;
        _readProcess = read;
    }

    /// <inheritdoc />
    public IReadOnlyList<ProcessInfo> Snapshot()
    {
        var processIds = _listPids();
        if (processIds is null)
        {
            // 一覧そのものが取れなかった．全部が終わったことにはせず，覚えているものを返す．
            return [.. _known.Values];
        }

        var refresh = _refreshedAt is not { } refreshedAt || _time.GetElapsedTime(refreshedAt) >= RefreshInterval;
        if (refresh)
        {
            // 読み直しの番．一覧の全部を開き直す（読めなかった PID も）．
            _refreshedAt = _time.GetTimestamp();
            _unreadable.Clear();
        }

        // 覚えは，今回の一覧にある PID だけで作り直す（消えた PID は，ここで外れる）．
        var known = new Dictionary<int, ProcessInfo>(processIds.Count);
        var unreadable = new HashSet<int>();
        var result = new List<ProcessInfo>(processIds.Count);

        foreach (var processId in processIds)
        {
            var info = _known.GetValueOrDefault(processId);
            if (refresh || (info is null && !_unreadable.Contains(processId)))
            {
                // 読み直しで読めなくなっていても，前に読めた値を残す．一時的な失敗で，止めたプロセスが
                // 「もうない」と見えると，台帳から消えて戻せなくなるため．
                info = _readProcess(processId) ?? info;
            }

            if (info is null)
            {
                unreadable.Add(processId);
                continue;
            }

            known[processId] = info;
            result.Add(info);
        }

        _known = known;
        _unreadable = unreadable;
        return result;
    }

    private static IReadOnlyList<int>? ListProcessIds()
    {
        var ids = Win32ProcessSource.EnumerateProcessIds();

        // 動いているプロセスが 1 つもないことはないので，空は「取れなかった」．
        return ids.Count == 0 ? null : [.. ids.Select(id => (int)id)];
    }

    private static ProcessInfo? ReadProcess(int processId)
    {
        var buffer = new char[1024];
        return Win32ProcessSource.Read((uint)processId, ref buffer);
    }
}
