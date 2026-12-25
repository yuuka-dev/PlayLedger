using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Platform.Windows.DepartureLock;

namespace YuukaDev.PlayLedger.Platform.Windows.Tests.DepartureLock;

/// <summary>
/// 本物のプロセスを止める・戻す・終了させるテスト．相手は，テストが自分で起こした試験用のプロセスだけ．
/// 環境変数 <c>PLAYLEDGER_REAL_PROCESS</c> が <c>1</c> でなければ，全部飛ばす．
/// </summary>
public class RealProcessTests
{
    /// <summary>状態が変わるのを待つ上限．</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    /// <summary>状態を見る間隔．</summary>
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);

    /// <summary>「変わらないまま」を確かめる前に待つ時間．</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(300);

    private readonly Win32ProcessController _controller = new();
    private readonly ThreadStateProbe _probe = new();

    // 止めると全スレッドが一時停止になり，戻すと動く
    [Fact]
    public void Suspend_ThenProbe_SeesFullySuspended_ThenResume_Runs()
    {
        RealProcess.Require();
        using var target = RealProcess.Start();

        Assert.Equal(OperationOutcome.Done, _controller.Suspend(target.Identity));
        Assert.True(Within(() => IsSuspended(target)));

        Assert.Equal(OperationOutcome.Done, _controller.Resume(target.Identity, 1));
        Assert.True(Within(() => !IsSuspended(target)));
    }

    // 止めた回数だけ戻さないと，動かない（回数は Windows が数える）
    [Fact]
    public void SuspendTwice_ResumeOnce_StaysSuspended_ThenResumeOnceMore_Runs()
    {
        RealProcess.Require();
        using var target = RealProcess.Start();

        Assert.Equal(OperationOutcome.Done, _controller.Suspend(target.Identity));
        Assert.Equal(OperationOutcome.Done, _controller.Suspend(target.Identity));
        Assert.True(Within(() => IsSuspended(target)));

        Assert.Equal(OperationOutcome.Done, _controller.Resume(target.Identity, 1));
        Thread.Sleep(Settle);
        Assert.True(IsSuspended(target));

        Assert.Equal(OperationOutcome.Done, _controller.Resume(target.Identity, 1));
        Assert.True(Within(() => !IsSuspended(target)));
    }

    // 台帳の回数の分は，1 回の呼び出しで戻せる
    [Fact]
    public void Resume_WithCount2_UndoesTwoSuspends()
    {
        RealProcess.Require();
        using var target = RealProcess.Start();

        Assert.Equal(OperationOutcome.Done, _controller.Suspend(target.Identity));
        Assert.Equal(OperationOutcome.Done, _controller.Suspend(target.Identity));
        Assert.True(Within(() => IsSuspended(target)));

        Assert.Equal(OperationOutcome.Done, _controller.Resume(target.Identity, 2));
        Assert.True(Within(() => !IsSuspended(target)));
    }

    // PID が使い回されていたら（作成時刻が違う），何もしない
    [Fact]
    public void Suspend_WrongStartTime_IsGone_AndDoesNotSuspend()
    {
        RealProcess.Require();
        using var target = RealProcess.Start();

        Assert.Equal(OperationOutcome.Gone, _controller.Suspend(Reused(target)));
        Thread.Sleep(Settle);
        Assert.False(IsSuspended(target));
    }

    // 作成時刻が合うプロセスだけを終了させる
    [Fact]
    public void Terminate_EndsTheProcess()
    {
        RealProcess.Require();
        using var target = RealProcess.Start();

        Assert.Equal(OperationOutcome.Gone, _controller.Terminate(Reused(target)));
        Thread.Sleep(Settle);
        Assert.False(target.HasExited);

        Assert.Equal(OperationOutcome.Done, _controller.Terminate(target.Identity));
        Assert.True(target.WaitForExit());
    }

    // もう終わっているプロセスは「もうない」
    [Fact]
    public void Terminate_AlreadyExited_IsGone()
    {
        RealProcess.Require();
        using var target = RealProcess.Start();
        target.Kill();

        Assert.Equal(OperationOutcome.Gone, _controller.Terminate(target.Identity));
    }

    // ない PID は「もうない」
    [Fact]
    public void Suspend_UnknownPid_IsGone()
    {
        RealProcess.Require();

        // PID は，こんなに大きな値にならない（この PID のプロセスはない）．
        var unknown = new ProcessIdentity(int.MaxValue - 7, DateTimeOffset.UtcNow);

        Assert.Equal(OperationOutcome.Gone, _controller.Suspend(unknown));
    }

    // 周期ごとの一覧は，現れたプロセスを足し，終わったプロセスを忘れる
    [Fact]
    public void IncrementalSource_SeesNewProcess_AndForgetsExited()
    {
        RealProcess.Require();
        var source = new IncrementalProcessSource(TimeProvider.System);
        source.Snapshot();

        int pid;
        using (var target = RealProcess.Start())
        {
            pid = target.Identity.Pid;
            var seen = source.Snapshot().Single(p => p.Pid == pid);

            // 開始時刻は，Win32ProcessSource と同じ値（target の値は，そこから取っている）．
            Assert.Equal(target.Identity.StartUtc, seen.StartUtc);
        }

        Assert.True(Within(() => source.Snapshot().All(p => p.Pid != pid)));
    }

    /// <summary>同じ PID の，作成時刻が違うプロセス（PID の使い回しに当たる）．</summary>
    private static ProcessIdentity Reused(RealProcess target) =>
        target.Identity with { StartUtc = target.Identity.StartUtc.AddSeconds(1) };

    private static bool Within(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + (long)Limit.TotalMilliseconds;
        while (!condition())
        {
            if (Environment.TickCount64 >= deadline)
            {
                return false;
            }

            Thread.Sleep(Step);
        }

        return true;
    }

    private bool IsSuspended(RealProcess target) => _probe.FullySuspended([target.Identity.Pid]).Contains(target.Identity.Pid);
}
