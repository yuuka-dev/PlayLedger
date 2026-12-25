using YuukaDev.PlayLedger.Core.Detection;

namespace YuukaDev.PlayLedger.Platform.Windows.DepartureLock;

/// <summary>
/// 短い間隔で呼ぶためのプロセスの一覧．前の呼び出しで読んだプロセスは開き直さず，新しく現れた PID だけを開いて読む．
/// 読めなかった PID は，しばらくたってから開き直す．1 つのスレッドから呼ぶ．
/// </summary>
/// <param name="time">読めなかった PID を開き直すまでの時間を測る．</param>
public sealed class IncrementalProcessSource(TimeProvider time) : IProcessSource
{
    /// <summary>読めなかった PID を，もう一度開くまでの時間．</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    /// <summary>読めたプロセス．PID が一覧にある間は，この値を返す．</summary>
    private Dictionary<uint, ProcessInfo> _read = [];

    /// <summary>読めなかった PID と，読めなかった時点（<see cref="TimeProvider.GetTimestamp"/>）．</summary>
    private Dictionary<uint, long> _failed = [];

    /// <inheritdoc />
    public IReadOnlyList<ProcessInfo> Snapshot()
    {
        var processIds = Win32ProcessSource.EnumerateProcessIds();
        if (processIds.Count == 0)
        {
            // 一覧そのものが取れなかった．全部が終わったことにはせず，覚えているものを返す．
            return [.. _read.Values];
        }

        // 覚えは，今回の一覧にある PID だけで作り直す（消えた PID は，ここで外れる）．
        var read = new Dictionary<uint, ProcessInfo>(processIds.Count);
        var failed = new Dictionary<uint, long>();
        var result = new List<ProcessInfo>(processIds.Count);
        var buffer = new char[1024];

        foreach (var processId in processIds)
        {
            if (!_read.TryGetValue(processId, out var info))
            {
                if (_failed.TryGetValue(processId, out var failedAt) && time.GetElapsedTime(failedAt) < RetryDelay)
                {
                    failed[processId] = failedAt;
                    continue;
                }

                info = Win32ProcessSource.Read(processId, ref buffer);
                if (info is null)
                {
                    failed[processId] = time.GetTimestamp();
                    continue;
                }
            }

            read[processId] = info;
            result.Add(info);
        }

        _read = read;
        _failed = failed;
        return result;
    }
}
