using YuukaDev.PlayLedger.Core.DepartureLock;
using static YuukaDev.PlayLedger.Core.Tests.LockEngineFixture;

namespace YuukaDev.PlayLedger.Core.Tests;

public class LockEngineLedgerTests
{
    /// <summary>台帳のプロセスが，実際にはどうなっているか．</summary>
    public enum Reality
    {
        /// <summary>一覧にない．</summary>
        Gone,

        /// <summary>全スレッドが止まっている．</summary>
        Stopped,

        /// <summary>動いている．</summary>
        Running,

        /// <summary>この周期は，全スレッドを調べていない．</summary>
        NotChecked,
    }

    private const string InRound = "11:10:00";
    private const string AfterRound = "12:00:00";

    // 突き合わせの表: 段階 × 実際 × いつ．after が null は「台帳から消える」
    // （1 分の最中の，回の外は，「1 分」の終わりの扱いで決めるので，ここには書かない）
    [Theory]
    [InlineData(LedgerStage.BeforeSuspend, Reality.Gone, InRound, null, 0, null)]
    [InlineData(LedgerStage.BeforeSuspend, Reality.Stopped, InRound, LedgerStage.Suspended, 1, null)]
    [InlineData(LedgerStage.BeforeSuspend, Reality.Running, InRound, LedgerStage.BeforeSuspend, 0, "Suspend")]
    [InlineData(LedgerStage.BeforeSuspend, Reality.NotChecked, InRound, LedgerStage.BeforeSuspend, 0, null)]
    [InlineData(LedgerStage.Suspended, Reality.Gone, InRound, null, 0, null)]
    [InlineData(LedgerStage.Suspended, Reality.Stopped, InRound, LedgerStage.Suspended, 1, null)]
    [InlineData(LedgerStage.Suspended, Reality.Running, InRound, LedgerStage.BeforeSuspend, 1, "Suspend")]
    [InlineData(LedgerStage.Suspended, Reality.NotChecked, InRound, LedgerStage.Suspended, 1, null)]
    // 「1 分」の間は，終わったプロセスの行も残す（ゲームが起こした子を，同じ組の続きにする）
    [InlineData(LedgerStage.MinuteGrace, Reality.Gone, InRound, LedgerStage.MinuteGrace, 0, null)]
    [InlineData(LedgerStage.MinuteGrace, Reality.Stopped, InRound, LedgerStage.MinuteGrace, 0, null)]
    [InlineData(LedgerStage.MinuteGrace, Reality.Running, InRound, LedgerStage.MinuteGrace, 0, null)]
    [InlineData(LedgerStage.MinuteGrace, Reality.NotChecked, InRound, LedgerStage.MinuteGrace, 0, null)]
    [InlineData(LedgerStage.BeforeResume, Reality.Gone, InRound, null, 0, null)]
    [InlineData(LedgerStage.BeforeResume, Reality.Stopped, InRound, LedgerStage.BeforeResume, 2, "Resume 2")]
    // 回の最中に動いているのを見つけたら，台帳から消して，新しく止めるものとして，また止める
    [InlineData(LedgerStage.BeforeResume, Reality.Running, InRound, LedgerStage.BeforeSuspend, 0, "Suspend")]
    [InlineData(LedgerStage.BeforeResume, Reality.NotChecked, InRound, LedgerStage.BeforeResume, 2, null)]
    [InlineData(LedgerStage.BeforeSuspend, Reality.Gone, AfterRound, null, 0, null)]
    [InlineData(LedgerStage.BeforeSuspend, Reality.Stopped, AfterRound, LedgerStage.Suspended, 1, null)]
    [InlineData(LedgerStage.BeforeSuspend, Reality.Running, AfterRound, null, 0, null)]
    [InlineData(LedgerStage.BeforeSuspend, Reality.NotChecked, AfterRound, LedgerStage.BeforeSuspend, 0, null)]
    [InlineData(LedgerStage.Suspended, Reality.Gone, AfterRound, null, 0, null)]
    [InlineData(LedgerStage.Suspended, Reality.Stopped, AfterRound, LedgerStage.Suspended, 1, null)]
    [InlineData(LedgerStage.Suspended, Reality.Running, AfterRound, null, 0, null)]
    [InlineData(LedgerStage.Suspended, Reality.NotChecked, AfterRound, LedgerStage.Suspended, 1, null)]
    [InlineData(LedgerStage.BeforeResume, Reality.Gone, AfterRound, null, 0, null)]
    [InlineData(LedgerStage.BeforeResume, Reality.Stopped, AfterRound, LedgerStage.BeforeResume, 2, "Resume 2")]
    [InlineData(LedgerStage.BeforeResume, Reality.Running, AfterRound, null, 0, null)]
    [InlineData(LedgerStage.BeforeResume, Reality.NotChecked, AfterRound, LedgerStage.BeforeResume, 2, null)]
    public void Reconcile_FollowsTheTable(
        LedgerStage stage, Reality reality, string now, LedgerStage? after, int count, string? operation)
    {
        var before = stage switch
        {
            LedgerStage.Suspended => 1,
            LedgerStage.BeforeResume => 2,
            _ => 0,
        };
        var state = WithLedger(Entry(100, stage, before));
        if (stage == LedgerStage.MinuteGrace)
        {
            state = state with { Rounds = [state.Rounds[0] with { MinutesUsed = 1, MinuteEndsUtc = At("11:10:30") }] };
        }

        var input = reality switch
        {
            Reality.Gone => Listed(now),
            Reality.Stopped => Listed(now, Target(100)) with { FullySuspended = Set(Id(100)) },
            Reality.Running => Listed(now, Target(100)),
            _ => Listed(now, Target(100)) with { FullySuspended = null },
        };

        var decision = LockEngine.Decide(state, input);

        LedgerEntry[] ledger = after is { } expected ? [Entry(100, expected, count)] : [];
        AssertSet(decision.State.Ledger, ledger);
        LockOperation[] operations = operation switch
        {
            "Suspend" => [SuspendOf(100)],
            "Resume 2" => [ResumeOf(100, 2)],
            _ => [],
        };
        AssertSet(decision.Operations, operations);
    }

    // プロセスがもうなければ，どの段階でも，台帳から消すだけ（「1 分」が続いている間の「1 分の最中」は除く．表を参照）
    [Theory]
    [InlineData(LedgerStage.BeforeSuspend)]
    [InlineData(LedgerStage.Suspended)]
    [InlineData(LedgerStage.MinuteGrace)]
    [InlineData(LedgerStage.BeforeResume)]
    public void ProcessGone_IsRemoved(LedgerStage stage)
    {
        var decision = LockEngine.Decide(WithLedger(Entry(100, stage, 1)), Listed(InRound));

        Assert.Empty(decision.State.Ledger);
        Assert.Empty(decision.Operations);
    }

    // PID が使い回されて，開始の時刻が違うプロセスがいても，台帳の分はもうないものとする．新しいほうには触らない
    [Fact]
    public void PidReusedByAnotherProcess_IsRemoved_AndTheNewProcessIsNotTouched()
    {
        var input = Listed(InRound) with { Alive = Set(Id(100, "11:05:00")) };

        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.Suspended, 1)), input);

        Assert.Empty(decision.State.Ledger);
        Assert.Empty(decision.Operations);
    }

    // 「止める前」で全部止まっていれば，自分が止めたとみなす
    [Fact]
    public void BeforeSuspend_FoundSuspended_BecomesSuspended()
    {
        var input = Listed(InRound, Target(100)) with { FullySuspended = Set(Id(100)) };

        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.BeforeSuspend, 0)), input);

        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.Suspended, 1));
        Assert.Empty(decision.Operations);
    }

    // 「止める前」で動いていて，回の最中なら，止める
    [Fact]
    public void BeforeSuspend_Running_InRound_IsSuspended()
    {
        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.BeforeSuspend, 0)), Listed(InRound, Target(100)));

        AssertSet(decision.Operations, SuspendOf(100));
        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.BeforeSuspend, 0));
    }

    // 「止める前」で動いていて，回の外なら，台帳から消す
    [Fact]
    public void BeforeSuspend_Running_OutsideRound_IsRemoved()
    {
        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.BeforeSuspend, 0)), Listed(AfterRound, Target(100)));

        Assert.Empty(decision.State.Ledger);
        Assert.Empty(decision.Operations);
    }

    // ほかから戻されたら，回の最中は止め直し，回数を足す
    [Fact]
    public void Suspended_Running_InRound_IsSuspendedAgain_AndCountGrows()
    {
        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.Suspended, 1)), Listed(InRound, Target(100)));
        var applied = LockEngine.Apply(decision.State, Results(decision.Operations), At(InRound));

        AssertSet(decision.Operations, SuspendOf(100));
        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.BeforeSuspend, 1));
        AssertSet(applied.State.Ledger, Entry(100, LedgerStage.Suspended, 2));
    }

    // 回の外で動いていれば，ほかから戻されたものとして，台帳から消す
    [Fact]
    public void Suspended_Running_OutsideRound_IsRemoved()
    {
        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.Suspended, 1)), Listed(AfterRound, Target(100)));

        Assert.Empty(decision.State.Ledger);
        Assert.Empty(decision.Operations);
    }

    // 回数が上限に達したプロセスは，止め直さない（台帳には残す）
    [Fact]
    public void Suspended_Running_AtMaxCount_IsNotSuspendedAgain()
    {
        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.Suspended, 16)), Listed(InRound, Target(100)));

        Assert.Empty(decision.Operations);
        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.Suspended, 16));
    }

    // 上限の 1 つ手前は，まだ止め直す
    [Fact]
    public void Suspended_Running_JustBelowMaxCount_IsSuspendedAgain()
    {
        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.Suspended, 15)), Listed(InRound, Target(100)));

        AssertSet(decision.Operations, SuspendOf(100));
    }

    // 止めたままなら，何も変えない
    [Fact]
    public void Suspended_StillSuspended_IsLeftAlone()
    {
        var state = WithLedger(Entry(100, LedgerStage.Suspended, 1));

        var decision = LockEngine.Decide(state, Listed(InRound, Target(100)) with { FullySuspended = Set(Id(100)) });

        Assert.Same(state, decision.State);
        Assert.Empty(decision.Operations);
    }

    // 「戻す前」で止まったままなら，もう一度，同じ回数だけ戻す
    [Fact]
    public void BeforeResume_StillSuspended_IsResumedAgain()
    {
        var input = Listed(InRound, Target(100)) with { FullySuspended = Set(Id(100)) };

        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.BeforeResume, 2)), input);

        AssertSet(decision.Operations, ResumeOf(100, 2));
        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.BeforeResume, 2));
    }

    // 「戻す前」で動いていれば，戻し終わったものとして消す
    [Fact]
    public void BeforeResume_Running_IsRemoved()
    {
        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.BeforeResume, 2)), Listed(AfterRound, Target(100)));

        Assert.Empty(decision.State.Ledger);
        Assert.Empty(decision.Operations);
    }

    // 全スレッドを調べなかった周期は，段階を変えない
    [Fact]
    public void NoThreadCheckThisTick_LeavesStagesAlone()
    {
        var state = WithLedger(
            Entry(100, LedgerStage.BeforeSuspend, 0),
            Entry(101, LedgerStage.Suspended, 1),
            Entry(102, LedgerStage.BeforeResume, 2));
        var input = Listed(InRound, Target(100), Target(101), Target(102)) with { FullySuspended = null };

        var decision = LockEngine.Decide(state, input);

        Assert.Same(state, decision.State);
        Assert.Empty(decision.Operations);
    }

    // 生きているのに一覧の分類にないプロセスは，台帳に残す（止めたものは戻せるようにする）
    [Fact]
    public void AliveButNoLongerATarget_IsKept()
    {
        var input = Listed(InRound) with { Alive = Set(Id(100)), FullySuspended = Set(Id(100)) };

        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.Suspended, 1)), input);

        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.Suspended, 1));
        Assert.Empty(decision.Operations);
    }

    // 「止める」でないゲームは，戻されても止め直さない（止める権限で開くのは，止めると決めたプロセスだけ）
    [Theory]
    [InlineData(TargetVerdict.Untouched)]
    [InlineData(TargetVerdict.MarkPending)]
    [InlineData(TargetVerdict.MarkFailed)]
    public void Suspended_Running_InRound_NotAStopTarget_IsNotSuspendedAgain(TargetVerdict verdict)
    {
        var state = WithLedger(Entry(100, LedgerStage.Suspended, 1));

        var decision = LockEngine.Decide(state, Listed(InRound, Target(100, verdict: verdict)));

        Assert.Empty(decision.Operations);
        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.Suspended, 1));
    }

    // 生きていても分類になくなったプロセスは，戻されても止め直さない
    [Fact]
    public void Suspended_Running_InRound_NotListedAsGame_IsNotSuspendedAgain()
    {
        var input = Listed(InRound) with { Alive = Set(Id(100)) };

        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.Suspended, 1)), input);

        Assert.Empty(decision.Operations);
        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.Suspended, 1));
    }

    // 調べが済んで「止める」と分かれば，残しておいた分を止め直す
    [Fact]
    public void Suspended_Running_MarkPending_IsSuspendedOnceClean()
    {
        var state = WithLedger(Entry(100, LedgerStage.Suspended, 1));
        var pending = LockEngine.Decide(state, Listed(InRound, Target(100, verdict: TargetVerdict.MarkPending)));

        var clean = LockEngine.Decide(pending.State, Listed("11:10:01", Target(100)));

        AssertSet(clean.Operations, SuspendOf(100));
    }

    // この回は触らないことにした組は，戻されても止め直さない
    [Fact]
    public void Suspended_Running_InRound_HandedOffGroup_IsNotSuspendedAgain()
    {
        var state = WithLedger(Entry(100, LedgerStage.Suspended, 1));
        state = state with { Rounds = [state.Rounds[0] with { HandsOff = [new(Foo, HandsOffReason.ScanFailed)] }] };

        var decision = LockEngine.Decide(state, Listed(InRound, Target(100)));

        Assert.Empty(decision.Operations);
    }

    // 台帳の組に印が見つかったら，組ごと戻して，この回は触らない．知らせは 1 回
    [Fact]
    public void GroupTurnsAntiCheat_IsResumed_AndHandsOff()
    {
        var state = WithLedger(
            Entry(100, LedgerStage.Suspended, 1),
            Entry(101, LedgerStage.Suspended, 2),
            Entry(200, LedgerStage.Suspended, 1, "Bar"));
        var input = Listed(
            InRound,
            Target(100, verdict: TargetVerdict.AntiCheat),
            Target(101, verdict: TargetVerdict.AntiCheat),
            Target(200, "Bar")) with { FullySuspended = Set(Id(100), Id(101), Id(200)) };

        var decision = LockEngine.Decide(state, input);
        var applied = LockEngine.Apply(decision.State, Results(decision.Operations), At(InRound));
        var next = LockEngine.Decide(applied.State, input with { NowUtc = At("11:10:01"), FullySuspended = Set(Id(200)) });

        AssertSet(decision.Operations, ResumeOf(100, 1), ResumeOf(101, 2));
        AssertSet(
            decision.State.Ledger,
            Entry(100, LedgerStage.BeforeResume, 1),
            Entry(101, LedgerStage.BeforeResume, 2),
            Entry(200, LedgerStage.Suspended, 1, "Bar"));
        Assert.Equal(new HandsOffGroup(Foo, HandsOffReason.AntiCheat), Assert.Single(Assert.Single(decision.State.Rounds).HandsOff));
        Assert.Equal(new LockNotice.Skipped("Foo", HandsOffReason.AntiCheat), Assert.Single(decision.Notices));
        Assert.Equal(new StoppedGame(Bar, "Bar"), Assert.Single(decision.View.Games));
        AssertSet(applied.State.Ledger, Entry(200, LedgerStage.Suspended, 1, "Bar"));
        Assert.Empty(next.Operations);
        Assert.Empty(next.Notices);
    }

    // 止める前に落ちて実際には動いていた組に印が見つかったら，止めずに台帳から消す
    [Fact]
    public void GroupTurnsAntiCheat_NotYetSuspended_IsRemoved_WithoutSuspend()
    {
        var input = Listed(InRound, Target(100, verdict: TargetVerdict.AntiCheat));

        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.BeforeSuspend, 0)), input);

        Assert.Empty(decision.Operations);
        Assert.Empty(decision.State.Ledger);
    }

    // 回が終わっても，止めたゲームは止めたまま．ダイアログは「再開する」になる
    [Fact]
    public void AfterRoundEnd_StaysSuspended_AndViewIsEnded()
    {
        var input = Listed(AfterRound, Target(100)) with { FullySuspended = Set(Id(100)) };

        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.Suspended, 1)), input);

        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.Suspended, 1));
        Assert.Empty(decision.Operations);
        Assert.Equal(DialogMode.Ended, decision.View.Mode);
        Assert.Equal(new StoppedGame(Foo, "Foo", CanResume: true), Assert.Single(decision.View.Games));
    }
}
