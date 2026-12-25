using YuukaDev.PlayLedger.Core.DepartureLock;
using static YuukaDev.PlayLedger.Core.Tests.LockEngineFixture;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>ロックの間に起動したゲームを終了させる．</summary>
public class LockEngineLaunchTests
{
    private const string Now = "11:10:00";

    /// <summary><see cref="Now"/> の 10 秒前に起動した，という開始の時刻．</summary>
    private const string Fresh = "11:09:50";

    // それまで動いていなかったゲームを，ロックの間に起動したら，終了させて知らせる．台帳には書かない
    [Fact]
    public void FreshProcess_OfGameNotRunning_IsTerminated_AndNoticed()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed(Now, Target(100, start: Fresh)));

        AssertSet(decision.Operations, TerminateOf(100, start: Fresh));
        Assert.Equal(new LockNotice.Terminated("Foo", At("12:00:00")), Assert.Single(decision.Notices));
        Assert.Empty(decision.State.Ledger);
        Assert.Equal(DialogMode.None, decision.View.Mode);
    }

    // 同じ組の新しいプロセスは，全部終了させて，知らせは 1 つ
    [Fact]
    public void FreshProcesses_OfOneNewGroup_AreAllTerminated_WithOneNotice()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed(Now, Target(100, start: Fresh), Target(101, start: "11:09:55")));

        AssertSet(decision.Operations, TerminateOf(100, start: Fresh), TerminateOf(101, start: "11:09:55"));
        Assert.Single(decision.Notices);
    }

    // 止めているゲームに増えたプロセスは，そのゲームの一部として止める
    [Fact]
    public void FreshProcess_OfStoppedGame_IsSuspended()
    {
        var input = Listed(Now, Target(100), Target(101, start: Fresh)) with { FullySuspended = Set(Id(100)) };

        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.Suspended, 1)), input);

        AssertSet(decision.Operations, SuspendOf(101, start: Fresh));
        Assert.Empty(decision.Notices);
    }

    // 台帳にある組は，台帳のプロセスが一覧の分類になくても，動いていたゲームとして止める
    [Fact]
    public void FreshProcess_OfGameInTheLedger_IsSuspended_EvenIfTheEntryIsNotListed()
    {
        var input = Listed(Now, Target(101, start: Fresh)) with { Alive = Set(Id(100), Id(101, Fresh)) };

        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.Suspended, 1)), input);

        AssertSet(decision.Operations, SuspendOf(101, start: Fresh));
    }

    // 前から動いているプロセスがある組に増えたプロセスも，止める
    [Fact]
    public void FreshProcess_OfGameWithAnOlderProcess_IsSuspended()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed(Now, Target(100), Target(101, start: Fresh)));

        AssertSet(decision.Operations, SuspendOf(100), SuspendOf(101, start: Fresh));
    }

    // AI 用のエミュレータ（触らない）が動いていても，ロックの間に起動した同じエミュレータは終了させる
    [Fact]
    public void FreshEmulator_WhileExemptInstanceRuns_IsTerminated()
    {
        var group = new GameKey(GameKind.Emulator, @"E:\Emu\pcsx2-qt.exe");
        LockTarget Instance(int pid, string start, TargetVerdict verdict) =>
            new(new ProcessInfo(pid, group.Value, At(start)), group, "PCSX2", verdict);

        var decision = LockEngine.Decide(
            Confirmed(), Listed(Now, Instance(7, "10:00:00", TargetVerdict.Untouched), Instance(8, Fresh, TargetVerdict.Stop)));

        AssertSet(decision.Operations, new LockOperation.Terminate(Id(8, Fresh), group, "PCSX2"));
    }

    // 作られて 30 秒を超えていれば，終了させずに止める（30 秒ちょうどは，終了させる）
    [Fact]
    public void ProcessOlderThan30Seconds_IsSuspended()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed(Now, Target(100, start: "11:09:29")));

        AssertSet(decision.Operations, SuspendOf(100, start: "11:09:29"));
    }

    [Fact]
    public void ProcessExactly30SecondsOld_IsTerminated()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed(Now, Target(100, start: "11:09:30")));

        AssertSet(decision.Operations, TerminateOf(100, start: "11:09:30"));
    }

    // 回の始まりより前に起動したものは，終了させない（始まりの時刻ちょうどは，回の間の起動）
    [Fact]
    public void ProcessStartedBeforeTheRound_IsSuspended()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed("11:00:05", Target(100, start: "10:59:55")));

        AssertSet(decision.Operations, SuspendOf(100, start: "10:59:55"));
    }

    [Fact]
    public void ProcessStartedAtTheRoundStart_IsTerminated()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed("11:00:05", Target(100, start: "11:00:00")));

        AssertSet(decision.Operations, TerminateOf(100, start: "11:00:00"));
    }

    // アンチチートの印があるゲームは，起動しても終了させない
    [Fact]
    public void Fresh_AntiCheat_IsNotTerminated()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed(Now, Target(100, verdict: TargetVerdict.AntiCheat, start: Fresh)));

        Assert.Empty(decision.Operations);
        Assert.Equal(new LockNotice.Skipped("Foo", HandsOffReason.AntiCheat), Assert.Single(decision.Notices));
    }

    [Fact]
    public void Fresh_MarkFailed_IsNotTerminated()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed(Now, Target(100, verdict: TargetVerdict.MarkFailed, start: Fresh)));

        Assert.Empty(decision.Operations);
        Assert.Equal(new LockNotice.Skipped("Foo", HandsOffReason.ScanFailed), Assert.Single(decision.Notices));
    }

    // 触らないゲームは，起動しても終了させない
    [Fact]
    public void Fresh_Untouched_IsNotTerminated()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed(Now, Target(100, verdict: TargetVerdict.Untouched, start: Fresh)));

        Assert.Empty(decision.Operations);
        Assert.Empty(decision.Notices);
    }

    // 印の調べが済むまでは終了させない．済んで「止める」になった周期が，まだ 30 秒以内なら終了させる
    [Fact]
    public void Fresh_MarkPending_IsNotTerminated_UntilClean()
    {
        var pending = LockEngine.Decide(
            Confirmed(), Listed(Now, Target(100, verdict: TargetVerdict.MarkPending, start: Fresh)));
        var clean = LockEngine.Decide(pending.State, Listed("11:10:05", Target(100, start: Fresh)));

        Assert.Empty(pending.Operations);
        AssertSet(clean.Operations, TerminateOf(100, start: Fresh));
    }

    // 排他の全画面でも，起動したゲームは終了させる．待つ扱いにはしない
    [Fact]
    public void Fresh_DuringExclusiveFullscreen_IsStillTerminated()
    {
        var input = Listed(Now, Target(100, start: Fresh)) with { ExclusiveFullscreen = true };

        var decision = LockEngine.Decide(Confirmed(), input);

        AssertSet(decision.Operations, TerminateOf(100, start: Fresh));
        Assert.Equal(FullscreenWait.None, decision.View.Fullscreen);
    }

    // 終了させられなかったゲームは，この回は触らない
    [Fact]
    public void Apply_TerminateFailed_HandsOffTheGroup()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed(Now, Target(100, start: Fresh)));

        var applied = LockEngine.Apply(decision.State, Results(decision.Operations, OperationOutcome.Failed), At(Now));
        var next = LockEngine.Decide(applied.State, Listed("11:10:05", Target(100, start: Fresh)));

        AssertSet(decision.Operations, TerminateOf(100, start: Fresh));
        Assert.Equal(new HandsOffGroup(Foo, HandsOffReason.OpenFailed), Assert.Single(Assert.Single(applied.State.Rounds).HandsOff));
        Assert.Equal(new LockNotice.Skipped("Foo", HandsOffReason.OpenFailed), Assert.Single(applied.Notices));
        Assert.Empty(applied.Operations);
        Assert.Empty(next.Operations);
    }

    // 終了させた（もう終わっていた）プロセスは，一覧に残っていても何もしない．動いているゲームにも数えない
    [Theory]
    [InlineData(OperationOutcome.Done)]
    [InlineData(OperationOutcome.Gone)]
    public void Apply_TerminateDone_ProcessStillListed_IsIgnored_AndDoesNotCountAsRunning(OperationOutcome outcome)
    {
        var decision = LockEngine.Decide(Confirmed(), Listed(Now, Target(100, start: Fresh)));
        var applied = LockEngine.Apply(decision.State, Results(decision.Operations, outcome), At(Now));

        // 残ったほうは 30 秒を超えているので，数えていれば，新しいほうは止める扱いになる．
        var next = LockEngine.Decide(
            applied.State, Listed("11:10:30", Target(100, start: Fresh), Target(101, start: "11:10:25")));

        Assert.Equal(Id(100, Fresh), Assert.Single(Assert.Single(applied.State.Rounds).Dead));
        AssertSet(next.Operations, TerminateOf(101, start: "11:10:25"));
    }
}
