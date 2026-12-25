using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.Detection;
using YuukaDev.PlayLedger.Platform.Windows.DepartureLock;

namespace YuukaDev.PlayLedger.Platform.Windows.Tests.DepartureLock;

/// <summary>周期ごとの一覧の，開き直しの決まり．一覧と読み手はにせで，本物のプロセスは開かない．</summary>
public class IncrementalProcessSourceTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new();

    /// <summary>読めるプロセス．ここにない PID は読めない．</summary>
    private readonly Dictionary<int, ProcessInfo> _processes = [];

    /// <summary>読み手が呼ばれた PID．</summary>
    private readonly List<int> _reads = [];

    /// <summary>いま一覧に出る PID．null は，一覧を取れない．</summary>
    private int[]? _pids = [];

    // 読み直しの番でなければ，前の呼び出しになかった PID だけを開く
    [Fact]
    public void Snapshot_OpensOnlyNewPids_BetweenRefreshes()
    {
        Run(100, @"D:\Games\a.exe", T0);
        _pids = [100];
        var source = CreateSource();
        source.Snapshot();
        _reads.Clear();

        var added = Run(200, @"D:\Games\b.exe", T0.AddSeconds(1));
        _pids = [100, 200];
        _time.Advance(TimeSpan.FromSeconds(1));
        var result = source.Snapshot();

        Assert.Equal(new[] { 200 }, _reads);
        Assert.Equal(2, result.Count);
        Assert.Contains(added, result);
    }

    // PID が別のプロセスに使い回されても，5 秒の読み直しで，新しいプロセスとして見える
    [Fact]
    public void Snapshot_PidReusedByAnotherProcess_IsSeenAfterRefresh()
    {
        var old = Run(100, @"D:\Games\a.exe", T0);
        _pids = [100];
        var source = CreateSource();
        Assert.Equal(old, Assert.Single(source.Snapshot()));

        var reused = Run(100, @"E:\Games\b.exe", T0.AddSeconds(2));
        _time.Advance(TimeSpan.FromMilliseconds(4900));
        Assert.Equal(old, Assert.Single(source.Snapshot()));

        _time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(reused, Assert.Single(source.Snapshot()));

        // 読み直したあとは，次の 5 秒まで開き直さない．
        _reads.Clear();
        _time.Advance(TimeSpan.FromSeconds(1));
        source.Snapshot();
        Assert.Empty(_reads);
    }

    // 覚えていたプロセスが，読み直しで読めなくなっても，一覧にある間は前の値を返し続ける
    // （一時的な失敗で，止めたプロセスが「もうない」と見えないように）．別の中身で読めるようになったら，次の読み直しで置き換わる
    [Fact]
    public void Snapshot_PidBecomesUnreadable_KeepsTheRememberedValue()
    {
        var old = Run(100, @"D:\Games\a.exe", T0);
        _pids = [100];
        var source = CreateSource();
        source.Snapshot();

        _processes.Remove(100);
        _time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(old, Assert.Single(source.Snapshot()));
        _time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(old, Assert.Single(source.Snapshot()));

        var reused = Run(100, @"E:\Games\b.exe", T0.AddSeconds(2));
        _time.Advance(TimeSpan.FromMilliseconds(4900));
        Assert.Equal(old, Assert.Single(source.Snapshot()));
        _time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(reused, Assert.Single(source.Snapshot()));
    }

    // 読めなくなった PID も，一覧から消えたら忘れる
    [Fact]
    public void Snapshot_UnreadablePidThatLeavesTheList_IsForgotten()
    {
        Run(100, @"D:\Games\a.exe", T0);
        _pids = [100];
        var source = CreateSource();
        source.Snapshot();
        _processes.Remove(100);
        _time.Advance(TimeSpan.FromSeconds(5));
        source.Snapshot();

        _pids = [];
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(source.Snapshot());

        _pids = [100];
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(source.Snapshot());
    }

    // 一覧から消えた PID は忘れる．同じ PID が戻ったら，新しい PID として読み直す
    [Fact]
    public void Snapshot_ExitedPid_IsForgotten()
    {
        Run(100, @"D:\Games\a.exe", T0);
        _pids = [100];
        var source = CreateSource();
        source.Snapshot();

        _pids = [];
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(source.Snapshot());

        var next = Run(100, @"E:\Games\b.exe", T0.AddSeconds(2));
        _pids = [100];
        _reads.Clear();
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(next, Assert.Single(source.Snapshot()));
        Assert.Equal(new[] { 100 }, _reads);
    }

    // 読めない PID は，次の読み直しまで開きに行かない
    [Fact]
    public void Snapshot_UnreadablePid_IsRetriedAtTheNextRefresh()
    {
        _pids = [100];
        var source = CreateSource();
        Assert.Empty(source.Snapshot());
        _reads.Clear();

        var readable = Run(100, @"D:\Games\a.exe", T0);
        _time.Advance(TimeSpan.FromMilliseconds(4900));
        Assert.Empty(source.Snapshot());
        Assert.Empty(_reads);

        _time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(readable, Assert.Single(source.Snapshot()));
        Assert.Equal(new[] { 100 }, _reads);
    }

    // 一覧を取れないときは，全部が終わったことにせず，覚えているものを返す
    [Fact]
    public void Snapshot_ListingFails_ReturnsTheRememberedList()
    {
        var remembered = Run(100, @"D:\Games\a.exe", T0);
        _pids = [100];
        var source = CreateSource();
        source.Snapshot();
        _reads.Clear();

        _pids = null;
        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal(remembered, Assert.Single(source.Snapshot()));
        Assert.Empty(_reads);
    }

    private IncrementalProcessSource CreateSource() => new(
        _time,
        () => _pids,
        processId =>
        {
            _reads.Add(processId);
            return _processes.GetValueOrDefault(processId);
        });

    /// <summary>その PID で読めるプロセスを決める（同じ PID なら，置き換える）．</summary>
    private ProcessInfo Run(int processId, string exePath, DateTimeOffset startUtc) =>
        _processes[processId] = new ProcessInfo(processId, exePath, startUtc);
}
