using YuukaDev.PlayLedger.Core.DepartureLock;
using static YuukaDev.PlayLedger.Core.Tests.LockEngineFixture;

namespace YuukaDev.PlayLedger.Core.Tests;

public class LockEngineCommandTests
{
    /// <summary>台帳の全部が止まっている周期の入力に，命令を付ける．</summary>
    private static LockInput Command(string now, LockCommand command, params LockTarget[] targets) =>
        Listed(now, targets) with
        {
            FullySuspended = Set([.. targets.Select(target => target.Identity)]),
            Commands = [command],
        };

    // 終わったあとの「再開する」は，その組を回数分戻し，戻せたら台帳から消す．ほかの組は残る
    [Fact]
    public void ResumeGame_AfterEnd_ResumesTheGroupByCount_ThenRemovesIt()
    {
        var state = WithLedger(
            Entry(100, LedgerStage.Suspended, 2),
            Entry(101, LedgerStage.Suspended, 1),
            Entry(200, LedgerStage.Suspended, 1, "Bar"));
        var input = Command("12:10:00", new LockCommand.ResumeGame(Foo), Target(100), Target(101), Target(200, "Bar"));

        var decision = LockEngine.Decide(state, input);
        var applied = LockEngine.Apply(decision.State, Results(decision.Operations), At("12:10:00"));

        AssertSet(decision.Operations, ResumeOf(100, 2), ResumeOf(101, 1));
        AssertSet(applied.State.Ledger, Entry(200, LedgerStage.Suspended, 1, "Bar"));
        Assert.Equal(DialogMode.Ended, applied.View.Mode);
        Assert.Equal(new StoppedGame(Bar, "Bar", CanResume: true), Assert.Single(applied.View.Games));
    }

    // 回の最中の「再開する」は，効かない
    [Fact]
    public void ResumeGame_DuringRound_IsIgnored()
    {
        var state = WithLedger(Entry(100, LedgerStage.Suspended, 1));

        var decision = LockEngine.Decide(state, Command("11:10:00", new LockCommand.ResumeGame(Foo), Target(100)));

        Assert.Empty(decision.Operations);
        Assert.Same(state, decision.State);
    }

    // 戻して 1 秒たっても止まったままなら，ほかのアプリも止めていると知らせる．動いていれば知らせない
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResumeGame_StillSuspendedOneSecondLater_NoticesOtherHolder(bool stillSuspended)
    {
        var first = DecideAndApply(
            WithLedger(Entry(100, LedgerStage.Suspended, 1), Entry(101, LedgerStage.Suspended, 1)),
            Command("12:10:00", new LockCommand.ResumeGame(Foo), Target(100), Target(101)));
        var later = Listed("12:10:01", Target(100), Target(101));

        var next = LockEngine.Decide(
            first.State, later with { FullySuspended = stillSuspended ? Set(Id(100), Id(101)) : Set() });

        LockNotice[] expected = stillSuspended ? [new LockNotice.OtherHolder("Foo")] : [];
        AssertSet(next.Notices, expected);
        Assert.Empty(next.State.ResumeChecks);
    }

    // 1 秒たつ前は，まだ確かめない
    [Fact]
    public void ResumeCheck_BeforeOneSecond_IsKept()
    {
        var first = DecideAndApply(
            WithLedger(Entry(100, LedgerStage.Suspended, 1)),
            Command("12:10:00", new LockCommand.ResumeGame(Foo), Target(100)));

        var next = LockEngine.Decide(
            first.State, Listed("12:10:00.9", Target(100)) with { FullySuspended = Set(Id(100)) });

        Assert.Empty(next.Notices);
        Assert.Single(next.State.ResumeChecks);
    }

    // 全スレッドを調べなかった周期は，確かめを持ち越す
    [Fact]
    public void ResumeCheck_WithoutThreadCheck_IsCarriedOver()
    {
        var state = Confirmed() with { ResumeChecks = [new(Id(100), "Foo", At("12:10:01"))] };

        var decision = LockEngine.Decide(state, Listed("12:10:05", Target(100)) with { FullySuspended = null });

        Assert.Single(decision.State.ResumeChecks);
        Assert.Empty(decision.Notices);
    }

    // PC の終了・サインアウトでは，全部を回数分戻す．この周期は，何も止めない
    [Fact]
    public void SessionEnding_ResumesEverythingByCount()
    {
        var state = WithLedger(Entry(100, LedgerStage.Suspended, 2), Entry(200, LedgerStage.Suspended, 1, "Bar"));
        var input = Listed("11:10:00", Target(100), Target(200, "Bar"), Target(300, "Baz")) with
        {
            FullySuspended = Set(Id(100), Id(200)),
            Commands = [new LockCommand.SessionEnding()],
        };

        var decision = LockEngine.Decide(state, input);

        AssertSet(decision.Operations, ResumeOf(100, 2), ResumeOf(200, 1, "Bar"));
        AssertSet(
            decision.State.Ledger,
            Entry(100, LedgerStage.BeforeResume, 2),
            Entry(200, LedgerStage.BeforeResume, 1, "Bar"));
    }

    // 終了が取り消されて回の最中なら，次の周期で止め直す
    [Fact]
    public void SessionEnding_ThenCancelled_InRound_StopsAgain()
    {
        var ended = DecideAndApply(
            WithLedger(Entry(100, LedgerStage.Suspended, 1)),
            Command("11:10:00", new LockCommand.SessionEnding(), Target(100)));

        var next = LockEngine.Decide(ended.State, Listed("11:11:00", Target(100)));

        AssertSet(next.Operations, SuspendOf(100));
    }

    // 台帳を読めなかったときの PC の終了は，止まっている「止める」ゲーム（前の実行が止めた分は，台帳にない）も 1 回ずつ戻す．回は外さない
    [Fact]
    public void SessionEnding_LedgerUnreadable_ResumesEveryFullySuspendedStopTarget_Once()
    {
        var input = Listed("11:10:00", Target(100), Target(101), Target(200, "Bar", TargetVerdict.Untouched)) with
        {
            FullySuspended = Set(Id(100), Id(200)),
            Commands = [new LockCommand.SessionEnding()],
        };

        var decision = LockEngine.Decide(Unreadable(), input);

        AssertSet(decision.Operations, ResumeOf(100, 1));
        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.BeforeResume, 1) with { Holders = [] });
        Assert.False(decision.State.LedgerUnreadable);
        Assert.False(Assert.Single(decision.State.Rounds).Released);
    }

    // 台帳を読めなかったときの PC の終了でも，台帳にあって全部止まっているものは，非常口と同じに 1 回多く戻す
    [Fact]
    public void SessionEnding_LedgerUnreadable_LedgerEntryStillSuspended_ResumesOneMore()
    {
        var decision = LockEngine.Decide(
            Unreadable(Entry(100, LedgerStage.Suspended, 1)), Command("11:10:00", new LockCommand.SessionEnding(), Target(100)));

        AssertSet(decision.Operations, ResumeOf(100, 2));
    }

    // 一覧を取れなかった PC の終了は，台帳の分だけを戻して，印は立てたままにする
    [Fact]
    public void SessionEnding_LedgerUnreadable_WithoutList_ResumesTheLedgerOnly()
    {
        var input = Unlisted("11:10:00") with { Commands = [new LockCommand.SessionEnding()] };

        var decision = LockEngine.Decide(Unreadable(Entry(100, LedgerStage.Suspended, 1)), input);

        AssertSet(decision.Operations, ResumeOf(100, 1));
        Assert.True(decision.State.LedgerUnreadable);
    }

    // 非常口は，全部を戻して，回を外す．依頼の ID は覚える
    [Fact]
    public void Release_DuringRound_ResumesAll_AndMarksReleased()
    {
        var state = WithLedger(Entry(100, LedgerStage.Suspended, 1), Entry(200, LedgerStage.Suspended, 2, "Bar"));
        var input = Command("11:10:00", new LockCommand.Release("r1"), Target(100), Target(200, "Bar"));

        var decision = LockEngine.Decide(state, input);

        AssertSet(decision.Operations, ResumeOf(100, 1), ResumeOf(200, 2, "Bar"));
        Assert.True(Assert.Single(decision.State.Rounds).Released);
        Assert.Equal(["r1"], decision.State.HandledRequests);
    }

    // 始まる前に外せば，その回は止めない
    [Fact]
    public void Release_BeforeStart_MarksReleased_SoTheRoundNeverStops()
    {
        var released = LockEngine.Decide(Confirmed(), Command("10:30:00", new LockCommand.Release("r1")));

        var atStart = LockEngine.Decide(released.State, Listed("11:00:00", Target(100)));

        Assert.True(Assert.Single(released.State.Rounds).Released);
        Assert.Empty(atStart.Operations);
    }

    // 同じ依頼は，二度取り込まない
    [Fact]
    public void Release_SameRequestTwice_IsAppliedOnce()
    {
        var input = Command("11:10:00", new LockCommand.Release("r1"), Target(100));
        var first = DecideAndApply(WithLedger(Entry(100, LedgerStage.Suspended, 1)), input);

        var second = LockEngine.Decide(first.State, Listed("11:10:01", Target(100)) with { Commands = input.Commands });

        Assert.Same(first.State, second.State);
        Assert.Empty(second.Operations);
    }

    // 終わっていない回がなくても，台帳の分は戻す
    [Fact]
    public void Release_WithoutUnfinishedRound_JustResumesAll()
    {
        var decision = LockEngine.Decide(
            WithLedger(Entry(100, LedgerStage.Suspended, 1)),
            Command("12:10:00", new LockCommand.Release("r1"), Target(100)));

        AssertSet(decision.Operations, ResumeOf(100, 1));
        Assert.False(Assert.Single(decision.State.Rounds).Released);
        Assert.Equal(["r1"], decision.State.HandledRequests);
    }

    // 台帳を読めなかったときは，止まっている「止める」ゲームを 1 回ずつ戻して，印を下ろす．下ろしたあとは戻さない
    [Fact]
    public void Release_WhenLedgerWasUnreadable_ResumesEveryFullySuspendedStopTarget_Once()
    {
        var state = Confirmed() with { LedgerUnreadable = true };
        var input = Listed("11:10:00", Target(100), Target(101), Target(200, "Bar", TargetVerdict.Untouched)) with
        {
            FullySuspended = Set(Id(100), Id(200)),
            Commands = [new LockCommand.Release("r1")],
        };

        var decision = LockEngine.Decide(state, input);
        var applied = LockEngine.Apply(decision.State, Results(decision.Operations), At("11:10:00"));
        var again = LockEngine.Decide(
            applied.State, input with { NowUtc = At("11:10:01"), Commands = [new LockCommand.Release("r2")] });

        AssertSet(decision.Operations, ResumeOf(100, 1));
        Assert.False(decision.State.LedgerUnreadable);
        Assert.Empty(applied.State.Ledger);
        Assert.Empty(again.Operations);
    }

    // 一覧や調べがない周期の非常口は，台帳の分だけを戻して，印は立てたままにする
    [Fact]
    public void Release_WhenLedgerWasUnreadable_WithoutThreadCheck_KeepsTheFlag()
    {
        var state = Confirmed() with { LedgerUnreadable = true };
        var input = Listed("11:10:00", Target(100)) with { FullySuspended = null, Commands = [new LockCommand.Release("r1")] };

        var decision = LockEngine.Decide(state, input);

        Assert.Empty(decision.Operations);
        Assert.True(decision.State.LedgerUnreadable);
        Assert.True(Assert.Single(decision.State.Rounds).Released);
    }

    // 印の調べが済んでいないものが止まったまま残っていれば，印を下ろさない．調べが済めば，次の非常口で戻して下ろす
    [Fact]
    public void Release_WhenLedgerWasUnreadable_WithPendingMarks_KeepsTheFlag()
    {
        var state = Confirmed() with { LedgerUnreadable = true };

        var pending = LockEngine.Decide(
            state, Command("11:10:00", new LockCommand.Release("r1"), Target(100, verdict: TargetVerdict.MarkPending)));
        var clean = LockEngine.Decide(pending.State, Command("11:10:01", new LockCommand.Release("r2"), Target(100)));

        Assert.Empty(pending.Operations);
        Assert.True(pending.State.LedgerUnreadable);
        AssertSet(clean.Operations, ResumeOf(100, 1));
        Assert.False(clean.State.LedgerUnreadable);
    }

    // 調べが済んでいないものが動いていれば，戻すものは残っていないので，印を下ろす
    [Fact]
    public void Release_WhenLedgerWasUnreadable_WithPendingButRunning_ClearsTheFlag()
    {
        var state = Confirmed() with { LedgerUnreadable = true };
        var input = Listed("11:10:00", Target(100), Target(200, "Bar", TargetVerdict.MarkPending)) with
        {
            FullySuspended = Set(Id(100)),
            Commands = [new LockCommand.Release("r1")],
        };

        var decision = LockEngine.Decide(state, input);

        AssertSet(decision.Operations, ResumeOf(100, 1));
        Assert.False(decision.State.LedgerUnreadable);
    }

    /// <summary>台帳を読めなかった状態で，<paramref name="ledger"/> だけがある．</summary>
    private static LockState Unreadable(params LedgerEntry[] ledger) => WithLedger(ledger) with { LedgerUnreadable = true };

    // 曜日の回からは触らないが，宣言で選んだゲーム（状態を失う前に，宣言の回が止めたかもしれないもの）
    private static LockTarget DeclaredOnly(int pid, TargetVerdict declared = TargetVerdict.Stop) =>
        Target(pid, verdict: TargetVerdict.Untouched) with { DeclaredVerdict = declared };

    // 全部戻す命令は，台帳を読めなかったとき，曜日の回が触らないゲームでも，宣言で選んだ止まっているものを戻す
    [Fact]
    public void ResumeAll_LedgerUnreadable_UntouchedButDeclaredStop_IsResumed()
    {
        var decision = LockEngine.Decide(
            Unreadable(), Command("11:10:00", new LockCommand.ResumeAll("r1"), DeclaredOnly(100)));

        AssertSet(decision.Operations, ResumeOf(100, 1));
        Assert.False(decision.State.LedgerUnreadable);
    }

    // 非常口も同じ．状態を失って宣言の回がなければ，残す相手はない
    [Fact]
    public void Release_LedgerUnreadable_UntouchedButDeclaredStop_NoDeclaredRound_IsResumed()
    {
        var decision = LockEngine.Decide(
            Unreadable(), Command("11:10:00", new LockCommand.Release("r1"), DeclaredOnly(100)));

        AssertSet(decision.Operations, ResumeOf(100, 1));
        Assert.False(decision.State.LedgerUnreadable);
    }

    // 宣言で選んだほうの印の調べが済んでいない・できないものが止まっていれば，印を下ろさない
    [Theory]
    [InlineData(TargetVerdict.MarkPending)]
    [InlineData(TargetVerdict.MarkFailed)]
    public void Release_LedgerUnreadable_UntouchedButDeclaredMarkUnknown_KeepsTheFlag(TargetVerdict declared)
    {
        var decision = LockEngine.Decide(
            Unreadable(), Command("11:10:00", new LockCommand.Release("r1"), DeclaredOnly(100, declared)));

        Assert.Empty(decision.Operations);
        Assert.True(decision.State.LedgerUnreadable);
    }

    // 台帳を読めなかったときは，台帳にないものも，「戻す前」を書いてから戻す
    [Fact]
    public void Release_LedgerUnreadable_WritesBeforeResumeRow_ThenResumes()
    {
        var decision = LockEngine.Decide(Unreadable(), Command("11:10:00", new LockCommand.Release("r1"), Target(100)));

        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.BeforeResume, 1) with { Holders = [] });
        AssertSet(decision.Operations, ResumeOf(100, 1));
    }

    // 戻せなければ行が残り，次の周期でまた戻す
    [Fact]
    public void Release_LedgerUnreadable_ResumeFailed_IsRetried()
    {
        var first = LockEngine.Decide(Unreadable(), Command("11:10:00", new LockCommand.Release("r1"), Target(100)));
        var failed = LockEngine.Apply(first.State, Results(first.Operations, OperationOutcome.Failed), At("11:10:00"));

        var next = LockEngine.Decide(failed.State, Listed("11:10:01", Target(100)) with { FullySuspended = Set(Id(100)) });

        AssertSet(failed.State.Ledger, Entry(100, LedgerStage.BeforeResume, 1) with { Holders = [] });
        AssertSet(next.Operations, ResumeOf(100, 1));
    }

    // 前の実行が止めたものを重ねて止めていることがあるので，台帳にあって全部止まっているものは 1 回多く戻す
    [Fact]
    public void Release_LedgerUnreadable_LedgerEntryStillSuspended_ResumesOneMore()
    {
        var input = Listed("11:10:00", Target(100), Target(200, "Bar")) with
        {
            FullySuspended = Set(Id(100)),
            Commands = [new LockCommand.Release("r1")],
        };

        var decision = LockEngine.Decide(
            Unreadable(Entry(100, LedgerStage.Suspended, 1), Entry(200, LedgerStage.Suspended, 1, "Bar")), input);

        AssertSet(decision.Operations, ResumeOf(100, 2), ResumeOf(200, 1, "Bar"));
        AssertSet(
            decision.State.Ledger,
            Entry(100, LedgerStage.BeforeResume, 2),
            Entry(200, LedgerStage.BeforeResume, 1, "Bar"));
    }

    // 「止める前」のまま全部止まっていたものは，突き合わせの表のとおり 1 回と数えてから，もう 1 回多く戻す
    [Fact]
    public void Release_LedgerUnreadable_BeforeSuspendEntryStillSuspended_ResumesTwice()
    {
        var decision = LockEngine.Decide(
            Unreadable(Entry(100, LedgerStage.BeforeSuspend, 0)), Command("11:10:00", new LockCommand.Release("r1"), Target(100)));

        AssertSet(decision.Operations, ResumeOf(100, 2));
        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.BeforeResume, 2));
    }

    // 台帳にあっても，印の調べが済んでいないものが止まっていれば，前の実行の分が残りうるので，印を下ろさない
    [Fact]
    public void Release_LedgerUnreadable_RecordedMarkPendingStillSuspended_KeepsTheFlag()
    {
        var decision = LockEngine.Decide(
            Unreadable(Entry(100, LedgerStage.Suspended, 1)),
            Command("11:10:00", new LockCommand.Release("r1"), Target(100, verdict: TargetVerdict.MarkPending)));

        AssertSet(decision.Operations, ResumeOf(100, 1));
        Assert.True(decision.State.LedgerUnreadable);
    }

    // 印を調べられなかったものが止まったまま残っていれば，印を下ろさない
    [Fact]
    public void Release_LedgerUnreadable_WithSuspendedMarkFailed_KeepsTheFlag()
    {
        var decision = LockEngine.Decide(
            Unreadable(), Command("11:10:00", new LockCommand.Release("r1"), Target(100, verdict: TargetVerdict.MarkFailed)));

        Assert.Empty(decision.Operations);
        Assert.Empty(decision.State.Ledger);
        Assert.True(decision.State.LedgerUnreadable);
    }

    // 非常口の周期に，突き合わせが同じプロセスをもう一度戻さない
    [Fact]
    public void Release_DoesNotResumeTheSameProcessTwice()
    {
        var state = WithLedger(Entry(100, LedgerStage.BeforeResume, 2));

        var decision = LockEngine.Decide(state, Command("11:10:00", new LockCommand.Release("r1"), Target(100)));

        AssertSet(decision.Operations, ResumeOf(100, 2));
    }

    // 止める前に落ちて実際には止まっていたプロセスは，非常口でも自分の分を 1 回戻す
    [Fact]
    public void Release_BeforeSuspendEntryFoundSuspended_IsResumed()
    {
        var state = WithLedger(Entry(100, LedgerStage.BeforeSuspend, 0));

        var decision = LockEngine.Decide(state, Command("11:10:00", new LockCommand.Release("r1"), Target(100)));

        AssertSet(decision.Operations, ResumeOf(100, 1));
        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.BeforeResume, 1));
    }

    // 始まる前の回があるときは，「使わない」の依頼は断る（ID は覚える）
    [Fact]
    public void Quit_WithUnfinishedRound_IsRefused()
    {
        var state = WithLedger(Entry(100, LedgerStage.Suspended, 1));

        var decision = LockEngine.Decide(state, Command("10:30:00", new LockCommand.Quit("q1"), Target(100)));

        Assert.False(decision.Exit);
        Assert.Empty(decision.Operations);
        Assert.Equal(["q1"], decision.State.HandledRequests);
    }

    // 終わっていない回がなければ，全部戻して終わる
    [Fact]
    public void Quit_WithoutUnfinishedRound_ResumesAll_AndExits()
    {
        var state = WithLedger(Entry(100, LedgerStage.Suspended, 1));

        var decision = LockEngine.Decide(state, Command("12:10:00", new LockCommand.Quit("q1"), Target(100)));

        Assert.True(decision.Exit);
        AssertSet(decision.Operations, ResumeOf(100, 1));
    }

    // 戻せなかったら，「戻す前」のまま残す
    [Fact]
    public void Apply_ResumeFailed_KeepsTheEntry()
    {
        var state = WithLedger(Entry(100, LedgerStage.BeforeResume, 2));

        var applied = LockEngine.Apply(state, [new(ResumeOf(100, 2), OperationOutcome.Failed)], At("12:10:00"));

        AssertSet(applied.State.Ledger, Entry(100, LedgerStage.BeforeResume, 2));
        Assert.Empty(applied.Operations);
    }

    // もうないプロセスは，戻す前でも台帳から消す
    [Fact]
    public void Apply_ResumeGone_RemovesTheEntry()
    {
        var state = WithLedger(Entry(100, LedgerStage.BeforeResume, 2));

        var applied = LockEngine.Apply(state, [new(ResumeOf(100, 2), OperationOutcome.Gone)], At("12:10:00"));

        Assert.Empty(applied.State.Ledger);
    }

    // 「1 分」の最中の戻しは，台帳に残して，回数を 0 にする
    [Fact]
    public void Apply_ResumeDone_ForMinuteGrace_KeepsTheEntryWithCountZero()
    {
        var state = WithLedger(Entry(100, LedgerStage.MinuteGrace, 2));

        var applied = LockEngine.Apply(state, [new(ResumeOf(100, 2), OperationOutcome.Done)], At("11:10:00"));

        AssertSet(applied.State.Ledger, Entry(100, LedgerStage.MinuteGrace, 0));
    }
}
