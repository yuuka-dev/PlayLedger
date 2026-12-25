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

    // 止めている組に，あとから増えたプロセスが止められなければ，前から止めていた分も戻して，この回は触らない
    [Fact]
    public void Apply_LaterSuspendFails_InAStoppedGroup_RollsBackTheWholeGroup()
    {
        var input = Listed("11:10:00", Target(100), Target(101)) with { FullySuspended = Set(Id(100)) };
        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.Suspended, 1)), input);

        var applied = LockEngine.Apply(decision.State, Results(decision.Operations, OperationOutcome.Failed), At("11:10:00"));

        AssertSet(decision.Operations, SuspendOf(101));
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

    // 排他の全画面の間は，止め直しもしない．待つ扱いにして，外れた周期に止め直す
    [Theory]
    [InlineData(LedgerStage.Suspended, 1)]
    [InlineData(LedgerStage.BeforeSuspend, 0)]
    public void ExclusiveFullscreen_DoesNotSuspendAgain_UntilCleared(LedgerStage stage, int count)
    {
        var exclusive = Listed("11:10:00", Target(100)) with { ExclusiveFullscreen = true };

        var waiting = LockEngine.Decide(WithLedger(Entry(100, stage, count)), exclusive);
        var blocked = LockEngine.Decide(waiting.State, exclusive with { NowUtc = At("11:10:05") });
        var cleared = LockEngine.Decide(blocked.State, Listed("11:10:06", Target(100)));

        Assert.Empty(waiting.Operations);
        Assert.Empty(blocked.Operations);
        AssertSet(blocked.State.Ledger, Entry(100, stage, count));
        Assert.Equal(FullscreenWait.Waiting, waiting.View.Fullscreen);
        Assert.Equal(FullscreenWait.Blocked, blocked.View.Fullscreen);
        Assert.Equal(DialogMode.Locked, blocked.View.Mode);
        Assert.IsType<LockNotice.Beep>(Assert.Single(blocked.Notices));
        AssertSet(cleared.Operations, SuspendOf(100));
        Assert.Equal(FullscreenWait.None, cleared.View.Fullscreen);
    }

    // 全スレッドを調べない周期があっても，止め直しを待っている時間は数え直さない
    [Fact]
    public void ExclusiveFullscreen_WaitIsKept_OnTicksWithoutThreadCheck()
    {
        var exclusive = Listed("11:10:00", Target(100)) with { ExclusiveFullscreen = true };
        var first = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.Suspended, 1)), exclusive);

        var unchecked_ = LockEngine.Decide(first.State, exclusive with { NowUtc = At("11:10:04"), FullySuspended = null });
        var checked_ = LockEngine.Decide(unchecked_.State, exclusive with { NowUtc = At("11:10:05") });

        Assert.Equal(FullscreenWait.Waiting, unchecked_.View.Fullscreen);
        Assert.Equal(FullscreenWait.Blocked, checked_.View.Fullscreen);
    }

    // 外から戻されたものがもう止まっていれば，待たない
    [Fact]
    public void ExclusiveFullscreen_NothingToSuspend_DoesNotWait()
    {
        var input = Listed("11:10:00", Target(100)) with { ExclusiveFullscreen = true, FullySuspended = Set(Id(100)) };

        var decision = LockEngine.Decide(WithLedger(Entry(100, LedgerStage.Suspended, 1)), input);

        Assert.Equal(FullscreenWait.None, decision.View.Fullscreen);
        Assert.Null(Assert.Single(decision.State.Rounds).BlockedSinceUtc);
    }

    // Apply は一覧を受け取らないので，排他の全画面で待っているゲームは，直前の決定の様子から引き継ぐ
    [Fact]
    public void Apply_KeepsGamesWaitingForFullscreen_FromThePreviousView()
    {
        var decision = LockEngine.Decide(Confirmed(), Listed("11:00:00", Target(100)) with { ExclusiveFullscreen = true });

        var applied = LockEngine.Apply(decision.State, [], At("11:00:00"), decision.View);
        var withoutPrevious = LockEngine.Apply(decision.State, [], At("11:00:00"));

        Assert.Equal(new StoppedGame(Foo, "Foo"), Assert.Single(applied.View.Games));
        Assert.Equal(DialogMode.Locked, applied.View.Mode);
        Assert.Equal(FullscreenWait.Waiting, applied.View.Fullscreen);
        Assert.Empty(withoutPrevious.View.Games);
    }

    // 引き継ぐのは台帳になかった組だけ．この Apply で台帳から消えた組は，出さない
    [Fact]
    public void Apply_DoesNotCarryOverGamesThatLeftTheLedger()
    {
        var state = WithLedger(Entry(100, LedgerStage.BeforeSuspend, 0));
        state = state with { Rounds = [state.Rounds[0] with { BlockedSinceUtc = At("11:10:00") }] };
        var previous = new LockView(
            DialogMode.Locked, [new(Foo, "Foo"), new(Bar, "Bar")], At("12:00:00"), 3, false, null, FullscreenWait.Waiting);

        var applied = LockEngine.Apply(state, [new(SuspendOf(100), OperationOutcome.Gone)], At("11:10:00"), previous);

        Assert.Equal(new StoppedGame(Bar, "Bar"), Assert.Single(applied.View.Games));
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
