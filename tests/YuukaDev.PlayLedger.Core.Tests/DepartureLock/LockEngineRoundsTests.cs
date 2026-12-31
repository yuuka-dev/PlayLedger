using YuukaDev.PlayLedger.Core.DepartureLock;
using static YuukaDev.PlayLedger.Core.Tests.LockEngineFixture;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>
/// 曜日の回と宣言の回が並ぶときの決まり．宣言の回は 09:00〜12:00（相手は Foo），曜日の回は 11:00〜12:00．
/// </summary>
public class LockEngineRoundsTests
{
    private static string Weekly => Confirmed().Rounds[0].Id;

    private static string Declared => Quiet().Id;

    /// <summary>出発の前の知らせを出し終えた宣言の回（知らせは <see cref="LockEngineNoticeTests"/> で確かめる）．</summary>
    private static ConfirmedRound Quiet(string start = "09:00:00", string departure = "11:00:00", string end = "12:00:00") =>
        DeclaredRound(start, departure, end) with { NoticesShown = ["30", "10"] };

    private static ConfirmedRound WeeklyRound => Confirmed().Rounds[0];

    /// <summary>曜日の回と，宣言の回の両方がある状態．</summary>
    private static LockState Both(params LedgerEntry[] ledger) =>
        WithRounds(WeeklyRound, Quiet()) with { Ledger = ledger };

    /// <summary>宣言の回だけがある状態．</summary>
    private static LockState DeclaredOnly(params LedgerEntry[] ledger) => WithRounds(Quiet()) with { Ledger = ledger };

    /// <summary>宣言で選んだゲームのプロセス．</summary>
    private static LockTarget Selected(int pid, string game = "Foo", string start = "10:00:00") =>
        Target(pid, game, start: start) with { DeclaredVerdict = TargetVerdict.Stop };

    private static LockInput Stopped(string now, params LockTarget[] targets) =>
        Listed(now, targets) with { FullySuspended = Set([.. targets.Select(target => target.Identity)]) };

    private static ConfirmedRound Round(LockState state, string id) => Assert.Single(state.Rounds, round => round.Id == id);

    // 宣言の回だけのときは，選んだゲームだけを止める．行の持ち主は，宣言の回
    [Fact]
    public void Declared_SuspendsOnlyDeclaredTarget()
    {
        var decision = LockEngine.Decide(DeclaredOnly(), Listed("10:30:00", Selected(100), Target(200, "Bar")));

        AssertSet(decision.Operations, SuspendOf(100));
        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.BeforeSuspend, 0, "Foo", Declared));
    }

    // 宣言の回の間に起動した選んだゲームは，終了させる．知らせに，選んだゲームだけの印が付く
    [Fact]
    public void Declared_LaunchedSelectedGame_IsTerminated_WithSelectedOnly()
    {
        var decision = LockEngine.Decide(DeclaredOnly(), Listed("10:30:00", Selected(100, start: "10:29:50")));

        AssertSet(decision.Operations, TerminateOf(100, start: "10:29:50"));
        Assert.Equal(new LockNotice.Terminated("Foo", At("12:00:00"), SelectedOnly: true), Assert.Single(decision.Notices));
        Assert.Empty(decision.State.Ledger);
    }

    // 宣言の回だけの間に起動した，選んでいないゲームには，何もしない
    [Fact]
    public void Declared_LaunchedOtherGame_IsLeftAlone()
    {
        var decision = LockEngine.Decide(DeclaredOnly(), Listed("10:30:00", Target(200, "Bar", start: "10:29:50")));

        Assert.Empty(decision.Operations);
        Assert.Empty(decision.Notices);
        Assert.Empty(decision.State.Ledger);
    }

    // 印のある選んだゲームは，宣言の回だけが手放す．知らせは 1 回で，操作はしない
    [Fact]
    public void Declared_AntiCheatGame_IsHandedOffOnce_NoOperation()
    {
        var target = Target(100, verdict: TargetVerdict.Untouched) with { DeclaredVerdict = TargetVerdict.AntiCheat };

        var first = LockEngine.Decide(Both(), Listed("11:10:00", target));
        var second = LockEngine.Decide(first.State, Listed("11:10:01", target));

        Assert.Equal(new LockNotice.Skipped("Foo", HandsOffReason.AntiCheat), Assert.Single(first.Notices));
        Assert.Empty(second.Notices);
        Assert.Empty(first.Operations);
        Assert.Empty(second.Operations);
        Assert.Equal(new HandsOffGroup(Foo, HandsOffReason.AntiCheat), Assert.Single(Round(second.State, Declared).HandsOff));
        Assert.Empty(Round(second.State, Weekly).HandsOff);
    }

    // 両方の回が印を見ても，知らせは 1 回．両方の回が手放す
    [Fact]
    public void AntiCheatForBothRounds_NoticesOnce()
    {
        var target = Target(100, verdict: TargetVerdict.AntiCheat) with { DeclaredVerdict = TargetVerdict.AntiCheat };

        var decision = LockEngine.Decide(Both(), Listed("11:10:00", target));

        Assert.Equal(new LockNotice.Skipped("Foo", HandsOffReason.AntiCheat), Assert.Single(decision.Notices));
        Assert.Single(Round(decision.State, Declared).HandsOff);
        Assert.Single(Round(decision.State, Weekly).HandsOff);
    }

    // 宣言の回だけの間は，選んでいないゲームの印は知らせない
    [Fact]
    public void Declared_AntiCheatOfUnselectedGame_IsNotNoticed()
    {
        var decision = LockEngine.Decide(
            DeclaredOnly(), Listed("10:30:00", Target(200, "Bar", TargetVerdict.AntiCheat)));

        Assert.Empty(decision.Notices);
        Assert.Empty(Assert.Single(decision.State.Rounds).HandsOff);
    }

    // 両方の回の相手は，1 回だけ止めて，行の持ち主は両方（始まりの早い順）
    [Fact]
    public void BothRounds_SameGame_IsSuspendedOnce_WithBothHolders()
    {
        var decision = LockEngine.Decide(Both(), Listed("11:10:00", Selected(100)));

        AssertSet(decision.Operations, SuspendOf(100));
        Assert.Equal(Entry(100, LedgerStage.BeforeSuspend, 0, "Foo", Declared, Weekly), Assert.Single(decision.State.Ledger));
    }

    // 宣言の回が止めている間に曜日の回が始まったら，持ち主を足すだけで，重ねて止めない
    [Fact]
    public void WeeklyStarts_WhileDeclaredHolds_AddsHolder_WithoutSuspend()
    {
        var state = Both(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared));

        var first = LockEngine.Decide(state, Stopped("11:00:00", Selected(100)));
        var second = LockEngine.Decide(first.State, Stopped("11:00:01", Selected(100)));

        Assert.Empty(first.Operations);
        Assert.Equal(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared, Weekly), Assert.Single(first.State.Ledger));
        Assert.Same(first.State, second.State);
    }

    // 曜日の回が終わっても，宣言の回が続いていれば止めたまま．「再開する」は効かない
    [Fact]
    public void WeeklyEnds_DeclaredContinues_RowStays_AndResumeGameIsIgnored()
    {
        var declared = Quiet(departure: "12:30:00", end: "13:30:00");
        var state = WithRounds(WeeklyRound, declared) with
        {
            Ledger = [Entry(100, LedgerStage.Suspended, 1, "Foo", declared.Id, Weekly)],
        };

        var decision = LockEngine.Decide(
            state, Stopped("12:10:00", Selected(100)) with { Commands = [new LockCommand.ResumeGame(Foo)] });

        Assert.Empty(decision.Operations);
        Assert.Same(state, decision.State);
    }

    // 宣言の回が終わっても，曜日の回が続いていれば止めたまま（動いていれば，止め直す）
    [Fact]
    public void DeclaredEnds_WeeklyContinues_RowStays()
    {
        var declared = Quiet(departure: "10:30:00", end: "11:30:00");
        var state = WithRounds(WeeklyRound, declared) with
        {
            Ledger = [Entry(100, LedgerStage.Suspended, 1, "Foo", declared.Id, Weekly)],
        };

        var stopped = LockEngine.Decide(
            state, Stopped("11:40:00", Target(100)) with { Commands = [new LockCommand.ResumeGame(Foo)] });
        var running = LockEngine.Decide(state, Listed("11:40:00", Target(100)));

        Assert.Empty(stopped.Operations);
        Assert.Same(state, stopped.State);
        AssertSet(running.Operations, SuspendOf(100));
    }

    // 非常口は，曜日の回だけを外して，宣言の回が持たない行だけを戻す
    [Fact]
    public void Release_ReleasesWeeklyOnly_ResumesRowsNotHeldByDeclared()
    {
        var state = Both(
            Entry(100, LedgerStage.Suspended, 1, "Foo", Declared, Weekly),
            Entry(200, LedgerStage.Suspended, 1, "Bar", Weekly));
        var input = Stopped("11:10:00", Selected(100), Target(200, "Bar")) with { Commands = [new LockCommand.Release("r1")] };

        var decision = LockEngine.Decide(state, input);

        AssertSet(decision.Operations, ResumeOf(200, 1, "Bar"));
        AssertSet(
            decision.State.Ledger,
            Entry(100, LedgerStage.Suspended, 1, "Foo", Declared, Weekly),
            Entry(200, LedgerStage.BeforeResume, 1, "Bar", Weekly));
        Assert.True(Round(decision.State, Weekly).Released);
        Assert.False(Round(decision.State, Declared).Released);
    }

    // 選んだゲームに足したばかりで持ち主が付いていない行も，非常口では戻さない
    [Fact]
    public void Release_RowOfNewlySelectedGame_IsKept()
    {
        var state = Both(Entry(100, LedgerStage.Suspended, 1, "Foo", Weekly));
        var input = Stopped("11:10:00", Selected(100)) with { Commands = [new LockCommand.Release("r1")] };

        var decision = LockEngine.Decide(state, input);

        Assert.Empty(decision.Operations);
        Assert.Equal(
            Entry(100, LedgerStage.Suspended, 1, "Foo", Weekly, Declared), Assert.Single(decision.State.Ledger));
    }

    // 宣言の回だけのときの非常口は，何も変えない（依頼は取り込む）
    [Fact]
    public void Release_OnlyDeclaredRound_ChangesNothing_ButTakesRequest()
    {
        var state = DeclaredOnly(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared));
        var input = Stopped("10:30:00", Selected(100)) with { Commands = [new LockCommand.Release("r1")] };

        var decision = LockEngine.Decide(state, input);

        Assert.Empty(decision.Operations);
        Assert.Equal(state.Rounds, decision.State.Rounds);
        Assert.Equal(state.Ledger, decision.State.Ledger);
        Assert.Equal(["r1"], decision.State.HandledRequests);
    }

    // 台帳を読めなかったときの非常口でも，続いている宣言の回の相手は戻さず，印を下ろさない
    [Fact]
    public void Release_LedgerUnreadable_DoesNotResumeDeclaredTargets_AndKeepsTheFlag()
    {
        var state = Both() with { LedgerUnreadable = true };
        var input = Stopped("11:10:00", Selected(100), Target(200, "Bar")) with { Commands = [new LockCommand.Release("r1")] };

        var decision = LockEngine.Decide(state, input);

        // Foo は戻さない．台帳にないので，宣言の回が，あらためて台帳に書いて止める．
        AssertSet(decision.Operations, ResumeOf(200, 1, "Bar"), SuspendOf(100));
        Assert.True(decision.State.LedgerUnreadable);
    }

    // 故障のときの戻し道は，全部戻す．回は変えない
    [Fact]
    public void ResumeAll_ResumesEverything_KeepsRounds()
    {
        var state = Both(
            Entry(100, LedgerStage.Suspended, 1, "Foo", Declared, Weekly),
            Entry(200, LedgerStage.Suspended, 1, "Bar", Weekly));
        var input = Stopped("11:10:00", Selected(100), Target(200, "Bar")) with { Commands = [new LockCommand.ResumeAll("a1")] };

        var decision = LockEngine.Decide(state, input);
        var again = LockEngine.Decide(decision.State, input with { NowUtc = At("11:10:01") });

        AssertSet(decision.Operations, ResumeOf(100, 1), ResumeOf(200, 1, "Bar"));
        Assert.Equal(state.Rounds, decision.State.Rounds);
        Assert.Equal(["a1"], decision.State.HandledRequests);
        Assert.Equal(["a1"], again.State.HandledRequests);
    }

    // 台帳を読めなかったときの故障の戻し道は，宣言の回の相手も戻す
    [Fact]
    public void ResumeAll_LedgerUnreadable_ResumesDeclaredTargetsToo()
    {
        var state = Both() with { LedgerUnreadable = true };
        var input = Stopped("11:10:00", Selected(100)) with { Commands = [new LockCommand.ResumeAll("a1")] };

        var decision = LockEngine.Decide(state, input);

        AssertSet(decision.Operations, ResumeOf(100, 1));
        Assert.False(decision.State.LedgerUnreadable);
    }

    // 戻したあとの周期で，まだ相手のゲームが動いていれば，止め直す（終了させない）
    [Fact]
    public void ResumeAll_ThenNextCycle_SuspendsHeldGameAgain()
    {
        const string Start = "08:00:00";
        var state = Both(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared, Weekly) with { Process = Id(100, Start) });
        var restored = DecideAndApply(
            state, Stopped("11:10:00", Selected(100, start: Start)) with { Commands = [new LockCommand.ResumeAll("a1")] });

        var next = LockEngine.Decide(restored.State, Listed("11:10:01", Selected(100, start: Start)));

        Assert.Empty(restored.State.Ledger);
        AssertSet(next.Operations, SuspendOf(100, start: Start));
    }

    // 宣言の回が終わっていない間は，「使わない」の依頼は断る
    [Fact]
    public void Quit_WithUnfinishedDeclaredRound_IsRefused()
    {
        var state = DeclaredOnly(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared));

        var decision = LockEngine.Decide(
            state, Stopped("10:30:00", Selected(100)) with { Commands = [new LockCommand.Quit("q1")] });

        Assert.False(decision.Exit);
        Assert.Empty(decision.Operations);
        Assert.Equal(["q1"], decision.State.HandledRequests);
    }

    // 外から戻されたゲームは，宣言の回が持っていれば，止め直す
    [Fact]
    public void ResumedFromOutside_HeldByDeclared_IsSuspendedAgain()
    {
        var state = DeclaredOnly(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared));

        var decision = LockEngine.Decide(state, Listed("10:30:00", Selected(100)));

        AssertSet(decision.Operations, SuspendOf(100));
    }

    // 外から戻されたゲームは，持ち主がいなければ，行を消すだけ
    [Fact]
    public void ResumedFromOutside_NotHeld_RowIsRemoved()
    {
        var state = DeclaredOnly(Entry(200, LedgerStage.Suspended, 1, "Bar", "20261216T1100Z"));

        var decision = LockEngine.Decide(state, Listed("10:30:00", Target(200, "Bar")));

        Assert.Empty(decision.Operations);
        Assert.Empty(decision.State.Ledger);
    }

    // PC の終了では，宣言の回が持つ行も戻す．回は残る
    [Fact]
    public void SessionEnding_ResumesAll_EvenIfHeldByDeclared()
    {
        var state = DeclaredOnly(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared));

        var decision = LockEngine.Decide(
            state, Stopped("10:30:00", Selected(100)) with { Commands = [new LockCommand.SessionEnding()] });

        AssertSet(decision.Operations, ResumeOf(100, 1));
        Assert.Equal(state.Rounds, decision.State.Rounds);
    }

    // 宣言の回が終わったあとは，何も止め直さない．止めたゲームは，そのまま
    [Fact]
    public void AfterDeclaredEnd_NothingIsSuspendedAgain()
    {
        var state = DeclaredOnly(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared));

        var decision = LockEngine.Decide(state, Stopped("15:00:00", Selected(100)));

        Assert.Empty(decision.Operations);
        Assert.Same(state, decision.State);
        Assert.False(LockHolds.IsHeld(state, state.Ledger[0], At("15:00:00")));
    }

    // あとから印が見つかって宣言の回が手放しても，曜日の回が持っていれば，戻さない
    [Fact]
    public void MarkFoundLater_DeclaredHandsOff_ButWeeklyStillHolds_NoResume()
    {
        var state = Both(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared, Weekly));
        var target = Target(100) with { DeclaredVerdict = TargetVerdict.AntiCheat };

        var first = LockEngine.Decide(state, Stopped("11:10:00", target));
        var second = LockEngine.Decide(first.State, Stopped("11:10:01", target));

        Assert.Empty(first.Operations);
        AssertSet(first.State.Ledger, Entry(100, LedgerStage.Suspended, 1, "Foo", Declared, Weekly));
        Assert.Single(Round(first.State, Declared).HandsOff);
        Assert.Empty(Round(first.State, Weekly).HandsOff);
        Assert.Empty(second.Notices);
        Assert.Same(first.State, second.State);
    }

    // あとから両方の回に印が見つかったら，両方が手放して，戻す
    [Fact]
    public void MarkFoundLater_BothHandOff_Resumes()
    {
        var state = Both(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared, Weekly));
        var target = Target(100, verdict: TargetVerdict.AntiCheat) with { DeclaredVerdict = TargetVerdict.AntiCheat };

        var decision = LockEngine.Decide(state, Stopped("11:10:00", target));

        AssertSet(decision.Operations, ResumeOf(100, 1));
        Assert.Equal(new LockNotice.Skipped("Foo", HandsOffReason.AntiCheat), Assert.Single(decision.Notices));
    }

    // 止められないプロセスがあった組は，続いている回の全部が手放して，戻す
    [Fact]
    public void SuspendFails_HandsOffEveryActiveRound()
    {
        var decision = LockEngine.Decide(Both(), Listed("11:10:00", Selected(100), Selected(101)));
        var applied = LockEngine.Apply(
            decision.State,
            [new(SuspendOf(100), OperationOutcome.Done), new(SuspendOf(101), OperationOutcome.Failed)],
            At("11:10:00"));

        AssertSet(applied.Operations, ResumeOf(100, 1));
        Assert.Single(Round(applied.State, Declared).HandsOff);
        Assert.Single(Round(applied.State, Weekly).HandsOff);
        Assert.Single(applied.Notices);
    }

    // 終わったと分かったプロセスは，続いている回の全部が覚える
    [Fact]
    public void SuspendGone_IsMarkedDeadInEveryActiveRound()
    {
        var decision = LockEngine.Decide(Both(), Listed("11:10:00", Selected(100)));

        var applied = LockEngine.Apply(decision.State, Results(decision.Operations, OperationOutcome.Gone), At("11:10:00"));

        Assert.Equal(Id(100), Assert.Single(Round(applied.State, Declared).Dead));
        Assert.Equal(Id(100), Assert.Single(Round(applied.State, Weekly).Dead));
    }

    // 両方の回の相手を起動したら，終了させる．終わりは遅いほうで，選んだゲームだけの印は付かない
    [Fact]
    public void LaunchedUnderBothRounds_UsesLatestEnd_NotSelectedOnly()
    {
        var declared = Quiet(departure: "12:00:00", end: "13:00:00");

        var decision = LockEngine.Decide(
            WithRounds(WeeklyRound, declared), Listed("11:10:00", Selected(100, start: "11:09:50")));

        AssertSet(decision.Operations, TerminateOf(100, start: "11:09:50"));
        Assert.Equal(new LockNotice.Terminated("Foo", At("13:00:00")), Assert.Single(decision.Notices));
    }

    // 宣言の回の前から動いていた選んでいないゲームは，曜日の回の始まりの直前に起動したものでも，終了させずに止める
    [Fact]
    public void StartedBeforeWeekly_DuringDeclared_IsSuspended_NotTerminated()
    {
        var decision = LockEngine.Decide(Both(), Listed("11:00:00", Target(200, "Bar", start: "10:59:50")));

        AssertSet(decision.Operations, SuspendOf(200, "Bar", "10:59:50"));
        Assert.Empty(decision.Notices);
    }

    // 排他の全画面で待つ時刻は，始まりがいちばん早い回に書く．外れたら消す
    [Fact]
    public void ExclusiveFullscreen_IsWrittenOnTheEarliestActiveRound()
    {
        var blocked = LockEngine.Decide(Both(), Listed("11:10:00", Selected(100)) with { ExclusiveFullscreen = true });
        var cleared = LockEngine.Decide(blocked.State, Listed("11:10:01", Selected(100)));

        Assert.Equal(At("11:10:00"), Round(blocked.State, Declared).BlockedSinceUtc);
        Assert.Null(Round(blocked.State, Weekly).BlockedSinceUtc);
        Assert.Null(Round(cleared.State, Declared).BlockedSinceUtc);
        AssertSet(cleared.Operations, SuspendOf(100));
    }

    /// <summary>「1 分」を押した周期の入力．どれも全部止まっている．</summary>
    private static LockInput Press(string now, params LockTarget[] targets) =>
        Stopped(now, targets) with { Commands = [new LockCommand.Minute()] };

    private static LockState WithDeclaredUses(LockState state, int used) => state with
    {
        Rounds = [.. state.Rounds.Select(round => round.Kind == RoundKind.Declared ? round with { MinutesUsed = used } : round)],
    };

    /// <summary>Foo は両方の回が持ち，Bar は曜日の回だけが持つ．どちらも止めた状態．</summary>
    private static LockState FooByBothBarByWeekly() => Both(
        Entry(100, LedgerStage.Suspended, 1, "Foo", Declared, Weekly),
        Entry(200, LedgerStage.Suspended, 1, "Bar", Weekly));

    // 両方の回が持つゲームを「1 分」で戻すと，両方の回から 1 回ずつ引く
    [Fact]
    public void Minute_GameHeldByBoth_ChargesBothRounds()
    {
        var state = Both(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared, Weekly));

        var decision = LockEngine.Decide(state, Press("11:10:00", Selected(100)));

        AssertSet(decision.Operations, ResumeOf(100, 1));
        Assert.All(decision.State.Rounds, round =>
        {
            Assert.Equal(1, round.MinutesUsed);
            Assert.Equal(At("11:11:00"), round.MinuteEndsUtc);
        });
        Assert.Equal(DialogMode.MinuteGrace, decision.View.Mode);
    }

    // 片方の回が使い切っていれば，その回が持たないゲームだけを戻して，持つ回だけから引く
    [Fact]
    public void Minute_DeclaredExhausted_ResumesOnlyGamesNotHeldByIt()
    {
        var state = WithDeclaredUses(FooByBothBarByWeekly(), 3);

        var decision = LockEngine.Decide(state, Press("11:10:00", Selected(100), Target(200, "Bar")));

        AssertSet(decision.Operations, ResumeOf(200, 1, "Bar"));
        Assert.Equal(3, Round(decision.State, Declared).MinutesUsed);
        Assert.Null(Round(decision.State, Declared).MinuteEndsUtc);
        Assert.Equal(1, Round(decision.State, Weekly).MinutesUsed);
        Assert.Equal(At("11:11:00"), Round(decision.State, Weekly).MinuteEndsUtc);
    }

    // 戻せる行がなければ何もせず，ボタンも押せない
    [Fact]
    public void Minute_NoEligibleRow_DoesNothing_AndViewCannotUseMinute()
    {
        var state = WithDeclaredUses(Both(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared, Weekly)), 3);

        var decision = LockEngine.Decide(state, Press("11:10:00", Selected(100)));

        Assert.Same(state, decision.State);
        Assert.Empty(decision.Operations);
        Assert.False(decision.View.CanUseMinute);
    }

    // ほかのアプリも止めていたら，引いた回の全部に 1 回ずつ戻して，止め直す
    [Fact]
    public void Minute_OtherHolderDetected_RefundsEveryChargedRound()
    {
        var pressed = DecideAndApply(
            Both(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared, Weekly)), Press("11:10:00", Selected(100)));

        var decision = LockEngine.Decide(pressed.State, Stopped("11:10:01.5", Selected(100)));

        Assert.Equal(new LockNotice.OtherHolder("Foo"), Assert.Single(decision.Notices));
        Assert.All(decision.State.Rounds, round =>
        {
            Assert.Equal(0, round.MinutesUsed);
            Assert.Null(round.MinuteEndsUtc);
        });
        AssertSet(decision.Operations, SuspendOf(100));
    }

    // 「1 分」が終わったら，持ち主のいる行は止め直し，いない行は台帳から消す
    [Fact]
    public void MinuteEnds_HeldRowIsSuspendedAgain_UnheldRowIsDropped()
    {
        var declared = Quiet(departure: "12:30:00", end: "13:30:00");
        var state = WithRounds(WeeklyRound, declared) with
        {
            Ledger =
            [
                Entry(100, LedgerStage.Suspended, 1, "Foo", declared.Id, Weekly),
                Entry(200, LedgerStage.Suspended, 1, "Bar", Weekly),
            ],
        };
        var pressed = DecideAndApply(state, Press("11:59:30", Selected(100), Target(200, "Bar")));

        var ended = LockEngine.Decide(pressed.State, Listed("12:00:30", Selected(100), Target(200, "Bar")));

        AssertSet(ended.Operations, SuspendOf(100));
        Assert.Equal(
            Entry(100, LedgerStage.BeforeSuspend, 0, "Foo", declared.Id, Weekly), Assert.Single(ended.State.Ledger));
    }

    // 回が始まった周期に押しても，その回からも引く
    [Fact]
    public void Minute_PressedOnTheTickWeeklyStarts_ChargesBoth()
    {
        var state = Both(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared));

        var decision = LockEngine.Decide(state, Press("11:00:00", Selected(100)));

        Assert.All(decision.State.Rounds, round => Assert.Equal(1, round.MinutesUsed));
    }

    // どれかの回が「1 分」の最中の間は，ほかの回の分も使えない
    [Fact]
    public void Minute_WhileAnotherRoundIsInMinute_IsIgnored()
    {
        var state = Both(
            Entry(100, LedgerStage.MinuteGrace, 0, "Foo", Declared),
            Entry(200, LedgerStage.Suspended, 1, "Bar", Weekly));
        state = state with
        {
            Rounds = [state.Rounds[0], state.Rounds[1] with { MinutesUsed = 1, MinuteEndsUtc = At("11:10:50") }],
        };

        var decision = LockEngine.Decide(state, Press("11:10:30", Selected(100), Target(200, "Bar")));

        Assert.Empty(decision.Operations);
        Assert.Equal(0, Round(decision.State, Weekly).MinutesUsed);
        Assert.False(decision.View.CanUseMinute);
    }

    // 出すゲームを持つ回が宣言の回だけなら，見出しは宣言
    [Fact]
    public void View_AllHoldersDeclared_HeadingIsDeclared()
    {
        var state = Both(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared));

        var decision = LockEngine.Decide(state, Stopped("10:30:00", Selected(100)));

        Assert.Equal(DialogHeading.Declared, decision.View.Heading);
        Assert.Equal(DialogMode.Locked, decision.View.Mode);
    }

    // 曜日の回が 1 つでも持っていれば，見出しは出発
    [Fact]
    public void View_WeeklyHolder_HeadingIsDeparture()
    {
        var decision = LockEngine.Decide(FooByBothBarByWeekly(), Stopped("11:10:00", Selected(100), Target(200, "Bar")));

        Assert.Equal(DialogHeading.Departure, decision.View.Heading);
    }

    // 残りの時間は，出すゲームを持つ回の，いちばん遅い終わり
    [Fact]
    public void View_RoundEndUtc_IsLatestHolderEnd()
    {
        var declared = Quiet(departure: "12:30:00", end: "13:30:00");
        var state = WithRounds(WeeklyRound, declared) with
        {
            Ledger =
            [
                Entry(100, LedgerStage.Suspended, 1, "Foo", declared.Id, Weekly),
                Entry(200, LedgerStage.Suspended, 1, "Bar", Weekly),
            ],
        };
        var onlyWeekly = state with { Ledger = [state.Ledger[1]] };

        Assert.Equal(
            At("13:30:00"),
            LockEngine.Decide(state, Stopped("11:10:00", Selected(100), Target(200, "Bar"))).View.RoundEndUtc);
        Assert.Equal(
            At("12:00:00"), LockEngine.Decide(onlyWeekly, Stopped("11:10:00", Target(200, "Bar"))).View.RoundEndUtc);
    }

    // 「1 分」の残りは，出すゲームを持つ回のうち，いちばん少ない回の残り
    [Fact]
    public void View_MinuteUsesLeft_IsSmallestAmongHolders()
    {
        var state = WithDeclaredUses(FooByBothBarByWeekly(), 2);

        var decision = LockEngine.Decide(state, Stopped("11:10:00", Selected(100), Target(200, "Bar")));

        Assert.Equal(1, decision.View.MinuteUsesLeft);
        Assert.True(decision.View.CanUseMinute);
    }

    // 曜日の回だけが終わったら，持ち主のいないゲームは「再開する」が出て，形はロック中のまま
    [Fact]
    public void View_WeeklyEnded_DeclaredContinues_BarCanResume_FooCannot_ModeLocked()
    {
        var declared = Quiet(departure: "12:30:00", end: "13:30:00");
        var state = WithRounds(WeeklyRound, declared) with
        {
            Ledger =
            [
                Entry(100, LedgerStage.Suspended, 1, "Foo", declared.Id, Weekly),
                Entry(200, LedgerStage.Suspended, 1, "Bar", Weekly),
            ],
        };

        var decision = LockEngine.Decide(state, Stopped("12:10:00", Selected(100), Target(200, "Bar")));

        AssertSet(decision.View.Games, new StoppedGame(Foo, "Foo"), new StoppedGame(Bar, "Bar", CanResume: true));
        Assert.Equal(DialogMode.Locked, decision.View.Mode);
        Assert.Equal(At("13:30:00"), decision.View.RoundEndUtc);
        Assert.Equal(DialogHeading.Declared, decision.View.Heading);
    }

    // 全部の回が終わったら，全部「再開する」が出る
    [Fact]
    public void View_AfterAllRoundsEnd_ModeEnded_AllCanResume()
    {
        var decision = LockEngine.Decide(FooByBothBarByWeekly(), Stopped("15:00:00", Selected(100), Target(200, "Bar")));

        AssertSet(
            decision.View.Games,
            new StoppedGame(Foo, "Foo", CanResume: true), new StoppedGame(Bar, "Bar", CanResume: true));
        Assert.Equal(DialogMode.Ended, decision.View.Mode);
        Assert.Null(decision.View.RoundEndUtc);
        Assert.Equal(0, decision.View.MinuteUsesLeft);
        Assert.False(decision.View.CanUseMinute);
        Assert.Equal(DialogHeading.Departure, decision.View.Heading);
    }

    // 宣言の回の最中でも，持ち主のいないゲームは「再開する」で戻せる
    [Fact]
    public void ResumeGame_UnheldGame_WhileDeclaredRoundActive_Resumes()
    {
        var state = DeclaredOnly(
            Entry(100, LedgerStage.Suspended, 1, "Foo", Declared),
            Entry(200, LedgerStage.Suspended, 1, "Bar", "20261216T1100Z"));
        var input = Stopped("10:30:00", Selected(100), Target(200, "Bar")) with
        {
            Commands = [new LockCommand.ResumeGame(Bar)],
        };

        var decision = LockEngine.Decide(state, input);

        AssertSet(decision.Operations, ResumeOf(200, 1, "Bar"));
    }

    // 排他の全画面で待っているゲームにも，持つ回の終わりと見出しが出る．Apply のあとも同じ
    [Fact]
    public void View_WaitingForFullscreen_KeepsHolderValuesThroughApply()
    {
        var input = Listed("10:30:00", Selected(100)) with { ExclusiveFullscreen = true };

        var decision = LockEngine.Decide(DeclaredOnly(), input);
        var applied = LockEngine.Apply(decision.State, [], At("10:30:00"), decision.View);

        Assert.All(new[] { decision.View, applied.View }, view =>
        {
            Assert.Equal(new StoppedGame(Foo, "Foo"), Assert.Single(view.Games));
            Assert.Equal(DialogMode.Locked, view.Mode);
            Assert.Equal(At("12:00:00"), view.RoundEndUtc);
            Assert.Equal(0, view.MinuteUsesLeft);
            Assert.Equal(DialogHeading.Declared, view.Heading);
        });
    }

    // 止めたあとに印を調べられなくなっても，曜日の回は手放さない．止めたままで，「再開する」は効かない
    [Fact]
    public void MarkFailedAfterSuspend_Weekly_RowStaysHeld_ResumeGameIsIgnored()
    {
        var state = WithLedger(Entry(100, LedgerStage.Suspended, 1));
        var failed = Target(100, verdict: TargetVerdict.MarkFailed);

        var pressed = LockEngine.Decide(
            state, Stopped("11:10:00", failed) with { Commands = [new LockCommand.ResumeGame(Foo)] });
        var resumedOutside = LockEngine.Decide(pressed.State, Listed("11:10:01", failed));
        var scannedAgain = LockEngine.Decide(resumedOutside.State, Listed("11:10:02", Target(100)));

        Assert.Empty(pressed.Operations);
        Assert.Empty(pressed.Notices);
        Assert.Same(state, pressed.State);
        Assert.Equal(DialogMode.Locked, pressed.View.Mode);
        Assert.Equal(new StoppedGame(Foo, "Foo"), Assert.Single(pressed.View.Games));

        // 調べられない間は，止める権限で開かない．行は残り，調べられたら止め直す．
        Assert.Empty(resumedOutside.Operations);
        AssertSet(resumedOutside.State.Ledger, Entry(100, LedgerStage.Suspended, 1));
        AssertSet(scannedAgain.Operations, SuspendOf(100));
    }

    // 宣言の回も同じ．持っている行があれば，調べられなくなっても手放さない
    [Fact]
    public void MarkFailedAfterSuspend_Declared_RowStaysHeld()
    {
        var state = DeclaredOnly(Entry(100, LedgerStage.Suspended, 1, "Foo", Declared));
        var failed = Target(100) with { DeclaredVerdict = TargetVerdict.MarkFailed };

        var decision = LockEngine.Decide(
            state, Stopped("10:30:00", failed) with { Commands = [new LockCommand.ResumeGame(Foo)] });

        Assert.Empty(decision.Operations);
        Assert.Empty(decision.Notices);
        Assert.Same(state, decision.State);
        Assert.Equal(new StoppedGame(Foo, "Foo"), Assert.Single(decision.View.Games));
    }

    // まだ止めていない組は，これまでどおり手放して，知らせる（宣言の回）
    [Fact]
    public void MarkFailedBeforeSuspend_Declared_IsHandedOff()
    {
        var target = Target(100) with { DeclaredVerdict = TargetVerdict.MarkFailed };

        var decision = LockEngine.Decide(DeclaredOnly(), Listed("10:30:00", target));

        Assert.Empty(decision.Operations);
        Assert.Equal(new LockNotice.Skipped("Foo", HandsOffReason.ScanFailed), Assert.Single(decision.Notices));
        Assert.Single(Round(decision.State, Declared).HandsOff);
    }

    // 「1 分」の残りは，戻せる行の持ち主で数える（使い切った回が持つ行は，数えない）
    [Fact]
    public void View_MixedExhaustedAndFresh_MinuteUsesLeftCountsEligibleRowsOnly()
    {
        var state = WithDeclaredUses(FooByBothBarByWeekly(), 3);

        var decision = LockEngine.Decide(state, Stopped("11:10:00", Selected(100), Target(200, "Bar")));

        Assert.True(decision.View.CanUseMinute);
        Assert.Equal(3, decision.View.MinuteUsesLeft);
    }
}
