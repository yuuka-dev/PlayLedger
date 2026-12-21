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
