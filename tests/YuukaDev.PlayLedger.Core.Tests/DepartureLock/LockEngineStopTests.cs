using YuukaDev.PlayLedger.Core.DepartureLock;
using static YuukaDev.PlayLedger.Core.Tests.LockEngineFixture;

namespace YuukaDev.PlayLedger.Core.Tests;

public class LockEngineStopTests
{
    // 始まりの前は，何も止めない
    [Fact]
    public void BeforeStart_DoesNothing()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed("10:59:59", Target(100)));

        Assert.Empty(decision.Operations);
        Assert.Empty(decision.State.Ledger);
        Assert.Equal(DialogMode.None, decision.View.Mode);
    }

    // 始まりには，組の全部のプロセスを台帳に「止める前」と書いて，止める
    [Fact]
    public void AtStart_WritesBeforeSuspend_AndSuspendsEveryProcessOfTheGroup()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed("11:00:00", Target(100), Target(101)));

        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.BeforeSuspend, 0), Entry(101, LedgerStage.BeforeSuspend, 0));
        AssertSet(decision.Operations, SuspendOf(100), SuspendOf(101));
    }

    // 止められたら「止めた」になり，回数が 1 になる．ダイアログに，そのゲームが出る
    [Fact]
    public void Apply_SuspendDone_BecomesSuspended_WithCountOne()
    {
        var applied = DecideAndApply(Confirmed(), Listed("11:00:00", Target(100)));

        AssertSet(applied.State.Ledger, Entry(100, LedgerStage.Suspended, 1));
        Assert.Empty(applied.Operations);
        Assert.Equal(DialogMode.Locked, applied.View.Mode);
        Assert.Equal(new StoppedGame(Foo, "Foo"), Assert.Single(applied.View.Games));
        Assert.Equal(At("12:00:00"), applied.View.RoundEndUtc);
        Assert.Equal(3, applied.View.MinuteUsesLeft);
    }

    // 触らないゲームには，何もしない．知らせもしない
    [Fact]
    public void AtStart_Untouched_IsLeftAlone_WithoutNotice()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed("11:00:00", Target(100, verdict: TargetVerdict.Untouched)));

        Assert.Empty(decision.Operations);
        Assert.Empty(decision.Notices);
        Assert.Empty(decision.State.Ledger);
        Assert.Empty(Assert.Single(decision.State.Rounds).HandsOff);
    }

    // アンチチートの印がある組は，この回は触らないと決めて，1 回だけ知らせる
    [Fact]
    public void AtStart_AntiCheat_NoticeOnce_AndHandsOff()
    {
        var input = Listed("11:00:00", Target(100, verdict: TargetVerdict.AntiCheat));

        var first = LockEngine.Decide(Confirmed(), input);
        var second = LockEngine.Decide(first.State, input with { NowUtc = At("11:00:01") });

        Assert.Equal(new LockNotice.Skipped("Foo", HandsOffReason.AntiCheat), Assert.Single(first.Notices));
        Assert.Empty(second.Notices);
        Assert.Empty(first.Operations);
        Assert.Empty(second.Operations);
        Assert.Equal(new HandsOffGroup(Foo, HandsOffReason.AntiCheat), Assert.Single(Assert.Single(second.State.Rounds).HandsOff));
    }

    // 印を調べられなかった組も同じ．理由は「調べられない」
    [Fact]
    public void AtStart_MarkFailed_NoticeOnce_AndHandsOff()
    {
        var input = Listed("11:00:00", Target(100, verdict: TargetVerdict.MarkFailed));

        var first = LockEngine.Decide(Confirmed(), input);
        var second = LockEngine.Decide(first.State, input with { NowUtc = At("11:00:01") });

        Assert.Equal(new LockNotice.Skipped("Foo", HandsOffReason.ScanFailed), Assert.Single(first.Notices));
        Assert.Empty(second.Notices);
        Assert.Empty(first.Operations);
        Assert.Empty(second.Operations);
    }

    // 調べが済むまで待ち，印がないと分かったら止める
    [Fact]
    public void AtStart_MarkPending_Waits_ThenStopsWhenClean()
    {
        var first = LockEngine.Decide(Confirmed(), Listed("11:00:00", Target(100, verdict: TargetVerdict.MarkPending)));
        var second = LockEngine.Decide(first.State, Listed("11:00:01", Target(100)));

        Assert.Empty(first.Operations);
        Assert.Empty(first.Notices);
        Assert.Empty(first.State.Ledger);
        AssertSet(second.Operations, SuspendOf(100));
    }

    /// <summary>pid 101 が止められず，組ごと戻して，この回は触らないことにした状態（戻しも済んでいる）．</summary>
    private static LockState RolledBack()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed("11:00:00", Target(100), Target(101)));
        var applied = LockEngine.Apply(
            decision.State,
            [new(SuspendOf(100), OperationOutcome.Done), new(SuspendOf(101), OperationOutcome.Failed)],
            At("11:00:00"));
        return LockEngine.Apply(applied.State, Results(applied.Operations), At("11:00:00")).State;
    }

    // 組は，全部か，なしか．1 つでも止められなければ，止めた分を戻して，この回は触らない（失敗が先に並んでいても）
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Apply_OneSuspendFails_RollsBackTheGroup_AndHandsOff(bool failureFirst)
    {
        var decision = LockEngine.Decide(Confirmed(), Listed("11:00:00", Target(100), Target(101)));
        List<OperationResult> results = [new(SuspendOf(100), OperationOutcome.Done), new(SuspendOf(101), OperationOutcome.Failed)];
        if (failureFirst)
        {
            results.Reverse();
        }

        var applied = LockEngine.Apply(decision.State, results, At("11:00:00"));

        AssertSet(applied.Operations, ResumeOf(100, 1));
        AssertSet(applied.State.Ledger, Entry(100, LedgerStage.BeforeResume, 1));
        Assert.Equal(new HandsOffGroup(Foo, HandsOffReason.OpenFailed), Assert.Single(Assert.Single(applied.State.Rounds).HandsOff));
        Assert.Equal(new LockNotice.Skipped("Foo", HandsOffReason.OpenFailed), Assert.Single(applied.Notices));
    }

    // 触らないことにした組は，同じ回の間は，止め直さない
    [Fact]
    public void HandsOffGroup_IsNotStoppedAgain_InTheSameRound()
    {
        var state = RolledBack();

        var next = LockEngine.Decide(state, Listed("11:00:01", Target(100), Target(101)));

        Assert.Empty(state.Ledger);
        Assert.Empty(next.Operations);
        Assert.Empty(next.Notices);
        Assert.Empty(next.State.Ledger);
    }

    // 次の回では，また止める
    [Fact]
    public void HandsOffGroup_IsStoppedAgain_InTheNextRound()
    {
        var state = LockConfirmation.Apply(RolledBack(), LockTestSettings.W(), UntouchedSet.Empty, At("08:00:00").AddDays(7));
        var input = Listed("11:00:00", Target(100)) with { NowUtc = At("11:00:00").AddDays(7) };

        var next = LockEngine.Decide(state, input);

        AssertSet(next.Operations, SuspendOf(100));
    }

    // もう終わっていたプロセスだけを台帳から消し，この回は数えない．残りは止めたまま
    [Fact]
    public void Apply_SuspendGone_DropsOnlyThatProcess()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed("11:00:00", Target(100), Target(101)));

        var applied = LockEngine.Apply(
            decision.State,
            [new(SuspendOf(100), OperationOutcome.Done), new(SuspendOf(101), OperationOutcome.Gone)],
            At("11:00:00"));

        AssertSet(applied.State.Ledger, Entry(100, LedgerStage.Suspended, 1));
        var round = Assert.Single(applied.State.Rounds);
        Assert.Equal(Id(101), Assert.Single(round.Dead));
        Assert.Empty(round.HandsOff);
        Assert.Empty(applied.Operations);
        Assert.Empty(applied.Notices);
    }

    // 終わったと分かったプロセスは，一覧に残っていても止めない
    [Fact]
    public void DeadProcess_StillListed_IsNotStopped()
    {
        var confirmed = Confirmed();
        var state = confirmed with { Rounds = [confirmed.Rounds[0] with { Dead = [Id(100)] }] };

        var decision = LockEngine.Decide(state, Listed("11:00:00", Target(100)));

        Assert.Empty(decision.Operations);
        Assert.Empty(decision.State.Ledger);
    }

    // 排他の全画面の間は止めずに，先にダイアログを出す．外れたら止める
    [Fact]
    public void ExclusiveFullscreen_ShowsTheDialogFirst_ThenStopsWhenCleared()
    {
        var exclusive = Listed("11:00:00", Target(100)) with { ExclusiveFullscreen = true };

        var first = LockEngine.Decide(Confirmed(), exclusive);
        var second = LockEngine.Decide(first.State, exclusive with { NowUtc = At("11:00:00.5") });
        var third = LockEngine.Decide(second.State, Listed("11:00:01", Target(100)));

        Assert.All(new[] { first, second }, decision =>
        {
            Assert.Empty(decision.Operations);
            Assert.Empty(decision.State.Ledger);
            Assert.Equal(DialogMode.Locked, decision.View.Mode);
            Assert.Equal(FullscreenWait.Waiting, decision.View.Fullscreen);
            Assert.Equal(new StoppedGame(Foo, "Foo"), Assert.Single(decision.View.Games));
        });
        AssertSet(third.Operations, SuspendOf(100));
        Assert.Equal(FullscreenWait.None, third.View.Fullscreen);
    }

    // 5 秒たっても排他のままなら，止められないでいる．音は，そのときと，30 秒ごと
    [Fact]
    public void ExclusiveFullscreen_After5Seconds_IsBlocked_AndBeepsEvery30Seconds()
    {
        var state = Confirmed();
        var waits = new List<FullscreenWait>();
        var beeps = new List<string>();

        foreach (var time in new[] { "11:00:00", "11:00:04.5", "11:00:05", "11:00:20", "11:00:35" })
        {
            var decision = LockEngine.Decide(state, Listed(time, Target(100)) with { ExclusiveFullscreen = true });
            state = decision.State;
            waits.Add(decision.View.Fullscreen);
            beeps.AddRange(decision.Notices.OfType<LockNotice.Beep>().Select(_ => time));
            Assert.Empty(decision.Operations);
        }

        Assert.Equal(
            [FullscreenWait.Waiting, FullscreenWait.Waiting, FullscreenWait.Blocked, FullscreenWait.Blocked, FullscreenWait.Blocked],
            waits);
        Assert.Equal(["11:00:05", "11:00:35"], beeps);
    }

    // 排他でなくなった周期があれば，次に排他になったときは，待つ時間を数え直す
    [Fact]
    public void ExclusiveFullscreen_AfterCleared_CountsAgain()
    {
        var exclusive = Listed("11:00:00", Target(100)) with { ExclusiveFullscreen = true };
        var first = LockEngine.Decide(Confirmed(), exclusive);
        var cleared = LockEngine.Decide(first.State, Listed("11:00:10", Target(100)) with { SuspendPaused = true });

        var again = LockEngine.Decide(cleared.State, exclusive with { NowUtc = At("11:00:11") });

        Assert.Equal(FullscreenWait.Waiting, again.View.Fullscreen);
        Assert.Empty(again.Notices);
    }

    // PC の終了の合図のあとは，新しく止めることも，止め直すこともしない．明けたら止める
    [Fact]
    public void SuspendPaused_DoesNotSuspend()
    {
        var state = WithLedger(Entry(100, LedgerStage.Suspended, 1));
        var input = Listed("11:10:00", Target(100), Target(200, "Bar"));

        var paused = LockEngine.Decide(state, input with { SuspendPaused = true });
        var next = LockEngine.Decide(paused.State, input with { NowUtc = At("11:10:01") });

        Assert.Empty(paused.Operations);
        AssertSet(paused.State.Ledger, Entry(100, LedgerStage.Suspended, 1));
        AssertSet(next.Operations, SuspendOf(100), SuspendOf(200, "Bar"));
    }

    // 外した回は，止めない
    [Fact]
    public void ReleasedRound_DoesNotStop()
    {
        var confirmed = Confirmed();
        var state = confirmed with { Rounds = [confirmed.Rounds[0] with { Released = true }] };

        var decision = LockEngine.Decide(state, Listed("11:00:00", Target(100)));

        Assert.Empty(decision.Operations);
        Assert.Empty(decision.State.Ledger);
    }

    // 回の途中で起きたときは，その時点で止める
    [Fact]
    public void MidRound_FirstTick_StopsRunningGames()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed("11:20:00", Target(100)));

        AssertSet(decision.Operations, SuspendOf(100));
    }

    // 一覧を取らなかった周期は，何も止めない
    [Fact]
    public void NoListingThisTick_DoesNotStop()
    {
        var decision = LockEngine.Decide(Confirmed(), Unlisted("11:00:00"));

        Assert.Empty(decision.Operations);
        Assert.Empty(decision.State.Ledger);
    }

    // 渡した状態は書き換えない
    [Fact]
    public void Decide_DoesNotChangeTheGivenState()
    {
        var state = Confirmed();

        var decision = LockEngine.Decide(state, Listed("11:00:00", Target(100), Target(200, "Bar", TargetVerdict.AntiCheat)));

        Assert.NotSame(state, decision.State);
        Assert.Empty(state.Ledger);
        Assert.Empty(Assert.Single(state.Rounds).HandsOff);
    }

    // 変えることがなければ，同じ状態を返す
    [Fact]
    public void NothingToDo_ReturnsTheSameState()
    {
        var state = Confirmed();

        var decision = LockEngine.Decide(state, Listed("11:00:00"));

        Assert.Same(state, decision.State);
    }
}
