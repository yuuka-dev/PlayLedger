namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>テスト用のウィンドウタイトルの取得元．</summary>
public sealed class FakeTitles : IWindowTitleSource
{
    private readonly Dictionary<int, IReadOnlyList<string>> _titles = [];

    /// <summary>ここに入れた pid は「読めなかった」（null）を返す．</summary>
    public HashSet<int> Unreadable { get; } = [];

    public void Set(int pid, params string[] titles) => _titles[pid] = titles;

    public IReadOnlyList<string>? GetTitles(int pid) =>
        Unreadable.Contains(pid) ? null : _titles.TryGetValue(pid, out var titles) ? titles : [];
}

/// <summary>テスト用の，全スレッドが止まっているプロセスの調べ役．</summary>
public sealed class FakeSuspensionProbe : ISuspensionProbe
{
    /// <summary>ここに入れた pid を，全スレッドが止まっているものとして返す．</summary>
    public HashSet<int> Stopped { get; } = [];

    /// <summary>呼ばれるたびに，渡された pid（小さい順）を足す．</summary>
    public List<int[]> Calls { get; } = [];

    /// <summary>例外を入れておくと，呼ぶたびに投げる．</summary>
    public Exception? Error { get; set; }

    public IReadOnlySet<int> FullySuspended(IReadOnlyCollection<int> pids)
    {
        Calls.Add([.. pids.Order()]);
        if (Error is { } error)
        {
            throw error;
        }

        // 本物と同じく，渡した中で止まっているものだけを返す．
        return pids.Where(Stopped.Contains).ToHashSet();
    }
}

/// <summary>テスト用のプロセス一覧の取得元．</summary>
public sealed class FakeProcesses : IProcessSource
{
    private IReadOnlyList<ProcessInfo> _snapshot = [];

    /// <summary>例外を入れておくと，次の <see cref="Snapshot"/> で 1 回だけ投げる．</summary>
    public Exception? ThrowOnce { get; set; }

    public void Set(params ProcessInfo[] processes) => _snapshot = processes;

    public IReadOnlyList<ProcessInfo> Snapshot()
    {
        if (ThrowOnce is { } e)
        {
            ThrowOnce = null;
            throw e;
        }

        return _snapshot;
    }
}
