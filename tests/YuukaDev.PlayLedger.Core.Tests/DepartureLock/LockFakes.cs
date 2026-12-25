using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>テスト用の，全スレッドが止まっているかの調べ．<see cref="Suspended"/> に入れた PID が，止まっている．</summary>
public sealed class FakeProbe : ISuspensionProbe
{
    public HashSet<int> Suspended { get; } = [];

    /// <summary>調べを頼まれた PID（頼まれた回ごと）．</summary>
    public List<int[]> Asked { get; } = [];

    /// <summary>例外を入れておくと，次の調べで 1 回だけ投げる．</summary>
    public Exception? ThrowOnce { get; set; }

    public IReadOnlySet<int> FullySuspended(IReadOnlyCollection<int> pids)
    {
        if (ThrowOnce is { } e)
        {
            ThrowOnce = null;
            throw e;
        }

        Asked.Add([.. pids]);
        return pids.Where(Suspended.Contains).ToHashSet();
    }
}

/// <summary>
/// テスト用の，プロセスの操作役．呼ばれた操作を覚えて，できた止める・戻すは <see cref="FakeProbe"/> に反映する．
/// </summary>
public sealed class FakeController(FakeProbe probe) : IProcessController
{
    /// <summary>呼ばれた操作（呼ばれた順）．"suspend 1"，"resume 1 x1"，"terminate 1" の形．</summary>
    public List<string> Calls { get; } = [];

    /// <summary>PID ごとの結果．入れていなければ「できた」．</summary>
    public Dictionary<int, OperationOutcome> Outcomes { get; } = [];

    /// <summary>例外を入れておくと，次の操作で 1 回だけ投げる．</summary>
    public Exception? ThrowOnce { get; set; }

    /// <summary>止める操作の直前に呼ぶ（止める前に，何が書いてあるかを見るため）．</summary>
    public Action<ProcessIdentity>? OnSuspend { get; set; }

    /// <summary>戻す操作の直前に呼ぶ（操作の最中に起きることを作るため）．</summary>
    public Action<ProcessIdentity>? OnResume { get; set; }

    public OperationOutcome Suspend(ProcessIdentity process)
    {
        OnSuspend?.Invoke(process);
        return Operate($"suspend {process.Pid}", process.Pid, () => probe.Suspended.Add(process.Pid));
    }

    public OperationOutcome Resume(ProcessIdentity process, int count)
    {
        OnResume?.Invoke(process);
        return Operate($"resume {process.Pid} x{count}", process.Pid, () => probe.Suspended.Remove(process.Pid));
    }

    public OperationOutcome Terminate(ProcessIdentity process) =>
        Operate($"terminate {process.Pid}", process.Pid, () => probe.Suspended.Remove(process.Pid));

    private OperationOutcome Operate(string call, int pid, Action done)
    {
        if (ThrowOnce is { } e)
        {
            ThrowOnce = null;
            throw e;
        }

        Calls.Add(call);
        var outcome = Outcomes.GetValueOrDefault(pid, OperationOutcome.Done);
        if (outcome == OperationOutcome.Done)
        {
            done();
        }

        return outcome;
    }
}

/// <summary>テスト用の，排他の全画面の調べ．</summary>
public sealed class FakeFullscreen : IFullscreenProbe
{
    public bool Exclusive { get; set; }

    /// <summary>調べを頼まれた回数．</summary>
    public int Calls { get; private set; }

    public bool IsExclusiveFullscreen()
    {
        Calls++;
        return Exclusive;
    }
}

/// <summary>テスト用の，アンチチートの印の調べ．入れていない根は「印はない」と返す．</summary>
public sealed class FakeMarks : IAntiCheatMarkSource
{
    private readonly Dictionary<string, MarkState> _states = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>調べを頼まれた根（頼まれた順）．</summary>
    public List<string> Checked { get; } = [];

    public void Set(string rootPath, MarkState state) => _states[rootPath] = state;

    public MarkState Check(string rootPath)
    {
        Checked.Add(rootPath);
        return _states.TryGetValue(rootPath, out var state) ? state : MarkState.Clean;
    }
}
