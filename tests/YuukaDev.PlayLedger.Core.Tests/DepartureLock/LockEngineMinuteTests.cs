using YuukaDev.PlayLedger.Core.DepartureLock;
using static YuukaDev.PlayLedger.Core.Tests.LockEngineFixture;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>「1 分以内にセーブして終了する」．</summary>
public class LockEngineMinuteTests
{
    /// <summary>回の最中に，Foo と Bar を止めている状態．</summary>
    private static LockState Both() =>
        WithLedger(Entry(100, LedgerStage.Suspended, 1), Entry(200, LedgerStage.Suspended, 1, "Bar"));

    /// <summary>どちらも動いている周期の入力．</summary>
    private static LockInput Running(string now) => Listed(now, Target(100), Target(200, "Bar"));

    /// <summary>どちらも全部止まっている周期の入力．</summary>
    private static LockInput Stopped(string now) => Running(now) with { FullySuspended = Set(Id(100), Id(200)) };

    private static LockInput Press(string now) => Stopped(now) with { Commands = [new LockCommand.Minute()] };

    /// <summary>11:10:00 に「1 分」を押して，戻し終わった状態（終わりは 11:11:00）．</summary>
    private static LockState Graced() => DecideAndApply(Both(), Press("11:10:00")).State;

    /// <summary>Foo だけを止めて，11:10:00 に「1 分」を押して，戻し終わった状態（終わりは 11:11:00）．</summary>
    private static LockState GracedFoo() => DecideAndApply(
        WithLedger(Entry(100, LedgerStage.Suspended, 1)),
        Listed("11:10:00", Target(100)) with { FullySuspended = Set(Id(100)), Commands = [new LockCommand.Minute()] }).State;

    private static LockState With(LockState state, Func<ConfirmedRound, ConfirmedRound> change) =>
        state with { Rounds = [change(state.Rounds[0])] };

    private static ConfirmedRound Round(LockDecision decision) => Assert.Single(decision.State.Rounds);

    // 回数を先に数え，止めたゲームを全部戻す
    [Fact]
    public void Minute_CountsFirst_ThenResumesAll()
    {
        var decision = LockEngine.Decide(Both(), Press("11:10:00"));

        Assert.Equal(1, Round(decision).MinutesUsed);
        Assert.Equal(At("11:11:00"), Round(decision).MinuteEndsUtc);
        AssertSet(
            decision.State.Ledger,
            Entry(100, LedgerStage.MinuteGrace, 1),
            Entry(200, LedgerStage.MinuteGrace, 1, "Bar"));
        AssertSet(decision.Operations, ResumeOf(100, 1), ResumeOf(200, 1, "Bar"));
        Assert.Equal(DialogMode.MinuteGrace, decision.View.Mode);
        Assert.Equal(At("11:11:00"), decision.View.MinuteEndsUtc);
        Assert.Equal(2, decision.View.MinuteUsesLeft);
        Assert.False(decision.View.CanUseMinute);
    }

    // 「1 分」の戻しは台帳に残し，回数を 0 にする
    [Fact]
    public void Apply_ResumeDone_DuringMinute_KeepsTheEntry_WithCountZero()
    {
        var applied = DecideAndApply(Both(), Press("11:10:00"));

        AssertSet(
            applied.State.Ledger,
            Entry(100, LedgerStage.MinuteGrace, 0),
            Entry(200, LedgerStage.MinuteGrace, 0, "Bar"));
    }

    // 60 秒たったら，まだ動いているものを止め直し，終わったものは台帳から消す
    [Fact]
    public void Minute_After60Seconds_SuspendsWhatStillRuns_AndClearsTheTimer()
    {
        var decision = LockEngine.Decide(Graced(), Listed("11:11:00", Target(100)));

        AssertSet(decision.Operations, SuspendOf(100));
        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.BeforeSuspend, 0));
        Assert.Null(Round(decision).MinuteEndsUtc);
        Assert.Equal(1, Round(decision).MinutesUsed);
        Assert.Equal(DialogMode.Locked, decision.View.Mode);
    }

    // 60 秒たつ前は，まだ止めない
    [Fact]
    public void Minute_At59Seconds_DoesNotSuspend()
    {
        var decision = LockEngine.Decide(Graced(), Running("11:10:59"));

        Assert.Empty(decision.Operations);
        Assert.Equal(At("11:11:00"), Round(decision).MinuteEndsUtc);
    }

    // 3 回使い切ったら，押しても何も変わらない
    [Fact]
    public void Minute_FourthPress_IsIgnored()
    {
        var state = With(Both(), round => round with { MinutesUsed = 3 });

        var decision = LockEngine.Decide(state, Press("11:10:00"));

        Assert.Same(state, decision.State);
        Assert.Empty(decision.Operations);
    }

    // 「1 分」の最中にもう一度押しても，何も変わらない
    [Fact]
    public void Minute_WhileOneIsRunning_IsIgnored()
    {
        var state = With(
            WithLedger(Entry(100, LedgerStage.Suspended, 1)),
            round => round with { MinutesUsed = 1, MinuteEndsUtc = At("11:10:50") });
        var input = Listed("11:10:30", Target(100)) with { FullySuspended = Set(Id(100)), Commands = [new LockCommand.Minute()] };

        var decision = LockEngine.Decide(state, input);

        Assert.Same(state, decision.State);
        Assert.Empty(decision.Operations);
    }

    // 止めたゲームがなければ，数えない
    [Fact]
    public void Minute_NothingStopped_IsIgnored()
    {
        var state = Confirmed();

        var decision = LockEngine.Decide(state, Listed("11:10:00") with { Commands = [new LockCommand.Minute()] });

        Assert.Same(state, decision.State);
        Assert.Empty(decision.Operations);
    }

    // 回の外では，効かない
    [Fact]
    public void Minute_OutsideRound_IsIgnored()
    {
        var state = Both();

        var decision = LockEngine.Decide(state, Press("12:10:00"));

        Assert.Same(state, decision.State);
        Assert.Empty(decision.Operations);
    }

    // 戻したのに止まったままのゲームは，ほかのアプリも止めている．知らせて，回数を戻し，全部を止め直す
    [Fact]
    public void Minute_OtherHolder_Refunds_Notices_AndSuspendsAgain()
    {
        var input = Running("11:10:01.5") with { FullySuspended = Set(Id(100)) };

        var decision = LockEngine.Decide(Graced(), input);
        var applied = LockEngine.Apply(decision.State, Results(decision.Operations), At("11:10:01.5"));

        Assert.Equal(new LockNotice.OtherHolder("Foo"), Assert.Single(decision.Notices));
        Assert.Equal(0, Round(decision).MinutesUsed);
        Assert.Null(Round(decision).MinuteEndsUtc);
        AssertSet(decision.Operations, SuspendOf(100), SuspendOf(200, "Bar"));
        AssertSet(
            applied.State.Ledger,
            Entry(100, LedgerStage.Suspended, 1),
            Entry(200, LedgerStage.Suspended, 1, "Bar"));
        Assert.Equal(DialogMode.Locked, decision.View.Mode);
    }

    // ほかのアプリの確かめは，戻して 1 秒以上・3 秒未満の間だけ
    [Theory]
    [InlineData("11:10:00.5", false)]
    [InlineData("11:10:01", true)]
    [InlineData("11:10:02.9", true)]
    [InlineData("11:10:03", false)]
    [InlineData("11:10:10", false)]
    public void Minute_OtherHolderCheck_OnlyBetween1And3Seconds(string now, bool noticed)
    {
        var input = Running(now) with { FullySuspended = Set(Id(100)) };

        var decision = LockEngine.Decide(Graced(), input);

        LockNotice[] expected = noticed ? [new LockNotice.OtherHolder("Foo")] : [];
        AssertSet(decision.Notices, expected);
        Assert.Equal(noticed ? 0 : 1, Round(decision).MinutesUsed);
        Assert.Equal(noticed ? 2 : 0, decision.Operations.Count);
    }

    // 「1 分」の最中にゲームが起こした補助のプロセスには触らず，終わりにまとめて止める
    [Fact]
    public void Minute_HelperSpawnedDuringGrace_IsNotTouched_ThenSuspendedAtTheEnd()
    {
        var helper = Target(101, start: "11:10:45");

        var during = LockEngine.Decide(Graced(), Listed("11:10:50", Target(100), Target(200, "Bar"), helper));
        var end = LockEngine.Decide(during.State, Listed("11:11:00", Target(100), Target(200, "Bar"), helper));

        Assert.Empty(during.Operations);
        AssertSet(end.Operations, SuspendOf(100), SuspendOf(200, "Bar"), SuspendOf(101, start: "11:10:45"));
    }

    // 「1 分」の間にゲームが子を起こして終わっても，子は終了させない（終わったプロセスの行は，「1 分」が終わるまで残す）
    [Fact]
    public void Minute_ParentExitsDuringGrace_ChildIsNotTerminated()
    {
        var decision = LockEngine.Decide(GracedFoo(), Listed("11:10:50", Target(101, start: "11:10:45")));

        Assert.Empty(decision.Operations);
        Assert.Empty(decision.Notices);
        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.MinuteGrace, 0));
    }

    // 「1 分」の終わりには，終わった親の行を消して，子は止める（終了させない）
    [Fact]
    public void Minute_Ends_AfterParentExited_ChildIsSuspended_NotTerminated()
    {
        var child = Target(101, start: "11:10:45");
        var during = LockEngine.Decide(GracedFoo(), Listed("11:10:50", child));

        var end = LockEngine.Decide(during.State, Listed("11:11:00", child));

        AssertSet(end.Operations, SuspendOf(101, start: "11:10:45"));
        AssertSet(end.State.Ledger, Entry(101, LedgerStage.BeforeSuspend, 0) with { Process = Id(101, "11:10:45") });
    }

    // 「1 分」の終わりが排他の全画面に重なっても，終わった親が起こした子は終了させない．親の行を残して，待つ
    [Fact]
    public void Minute_EndsInExclusiveFullscreen_AfterParentExited_ChildIsNotTerminated()
    {
        var child = Target(101, start: "11:10:45");
        var during = LockEngine.Decide(GracedFoo(), Listed("11:10:50", child));

        var end = LockEngine.Decide(during.State, Listed("11:11:00", child) with { ExclusiveFullscreen = true });
        var next = LockEngine.Decide(end.State, Listed("11:11:00.5", child) with { ExclusiveFullscreen = true });

        Assert.Empty(end.Operations);
        Assert.Empty(next.Operations);
        AssertSet(next.State.Ledger, Entry(100, LedgerStage.MinuteGrace, 0));
        Assert.Equal(FullscreenWait.Waiting, next.View.Fullscreen);
        Assert.Equal(new StoppedGame(Foo, "Foo"), Assert.Single(next.View.Games));
    }

    // 排他の全画面が外れた周期に，子を止めて，親の行を消す
    [Fact]
    public void Minute_EndsInExclusiveFullscreen_Cleared_ChildIsSuspended_AndParentRowRemoved()
    {
        var child = Target(101, start: "11:10:45");
        var during = LockEngine.Decide(GracedFoo(), Listed("11:10:50", child));
        var blocked = LockEngine.Decide(during.State, Listed("11:11:00", child) with { ExclusiveFullscreen = true });

        var cleared = LockEngine.Decide(blocked.State, Listed("11:11:01", child));

        AssertSet(cleared.Operations, SuspendOf(101, start: "11:10:45"));
        AssertSet(cleared.State.Ledger, Entry(101, LedgerStage.BeforeSuspend, 0) with { Process = Id(101, "11:10:45") });
    }

    // 終わりに「止める前」にして待っている間に，親が子を起こして終わっても同じ
    [Fact]
    public void Minute_ParentExitsWhileWaitingForFullscreen_ChildIsNotTerminated()
    {
        var end = LockEngine.Decide(GracedFoo(), Listed("11:11:00", Target(100)) with { ExclusiveFullscreen = true });
        var child = Target(101, start: "11:11:05");

        var exited = LockEngine.Decide(end.State, Listed("11:11:06", child) with { ExclusiveFullscreen = true });
        var next = LockEngine.Decide(exited.State, Listed("11:11:06.5", child) with { ExclusiveFullscreen = true });

        Assert.Empty(exited.Operations);
        Assert.Empty(next.Operations);
        AssertSet(next.State.Ledger, Entry(100, LedgerStage.MinuteGrace, 0));
    }

    // ほかのアプリの確かめで終える周期が排他の全画面でも，終わった親の行を残して，子は終了させない
    [Fact]
    public void Minute_OtherHolderInExclusiveFullscreen_AfterParentExited_ChildIsNotTerminated()
    {
        var child = Target(101, start: "11:10:01");
        var input = Listed("11:10:01.5", child, Target(200, "Bar")) with
        {
            FullySuspended = Set(Id(200)),
            ExclusiveFullscreen = true,
        };

        var end = LockEngine.Decide(Graced(), input);
        var next = LockEngine.Decide(end.State, input with { NowUtc = At("11:10:02") });

        Assert.Empty(end.Operations);
        Assert.Empty(next.Operations);
        AssertSet(next.State.Ledger, Entry(100, LedgerStage.MinuteGrace, 0));
    }

    // 排他で待つ間に残した行の PID を別のプロセスが使っていても，そちらには何も出さない
    [Fact]
    public void Minute_EndsInExclusiveFullscreen_GoneRow_PidReused_GetsNoOperation()
    {
        var child = Target(101, start: "11:10:45");
        var during = LockEngine.Decide(GracedFoo(), Listed("11:10:50", child));
        var input = Listed("11:11:00", child) with
        {
            ExclusiveFullscreen = true,
            Alive = Set(Id(100, "11:10:58"), Id(101, "11:10:45")),
            FullySuspended = Set(Id(100), Id(100, "11:10:58")),
        };

        var end = LockEngine.Decide(during.State, input);
        var next = LockEngine.Decide(end.State, input with { NowUtc = At("11:11:00.5") });

        Assert.Empty(end.Operations);
        Assert.Empty(next.Operations);
        AssertSet(next.State.Ledger, Entry(100, LedgerStage.MinuteGrace, 0));
    }

    // 「1 分」の間に終わったゲームは，残した行があっても，ダイアログに出さない
    [Fact]
    public void Minute_ParentExitsDuringGrace_ItsNameIsNotShown()
    {
        var decision = LockEngine.Decide(Graced(), Listed("11:10:50", Target(200, "Bar")));

        Assert.Equal(new StoppedGame(Bar, "Bar"), Assert.Single(decision.View.Games));
        Assert.Equal(DialogMode.MinuteGrace, decision.View.Mode);
    }

    // 出すゲームがなくなれば，ダイアログも出さない．「1 分」の数えと台帳は，そのまま
    [Fact]
    public void Minute_AllGamesExitedDuringGrace_ShowsNothing()
    {
        var decision = LockEngine.Decide(GracedFoo(), Listed("11:10:50"));

        Assert.Empty(decision.View.Games);
        Assert.Equal(DialogMode.None, decision.View.Mode);
        Assert.Equal(At("11:11:00"), Round(decision).MinuteEndsUtc);
        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.MinuteGrace, 0));
    }

    // 回が終わって「1 分」がまだ続いていても，終わったゲームに「再開する」は出さない
    [Fact]
    public void Minute_RoundEnded_OnlyExitedGames_ShowsNoResume()
    {
        var pressed = DecideAndApply(
            WithLedger(Entry(100, LedgerStage.Suspended, 1)),
            Listed("11:59:30", Target(100)) with { FullySuspended = Set(Id(100)), Commands = [new LockCommand.Minute()] });

        var after = LockEngine.Decide(pressed.State, Listed("12:00:10"));

        Assert.Empty(after.View.Games);
        Assert.Equal(DialogMode.None, after.View.Mode);
    }

    // Apply は一覧を持たないので，直前の決定で出さなかった終わったゲームは，引き続き出さない
    [Fact]
    public void Apply_DoesNotShowExitedGamesHiddenByThePreviousView()
    {
        var decision = LockEngine.Decide(
            Graced(), Listed("11:10:50", Target(200, "Bar"), Target(300, "Baz", start: "11:10:49")));

        var applied = LockEngine.Apply(decision.State, Results(decision.Operations), At("11:10:50"), decision.View);

        AssertSet(decision.Operations, TerminateOf(300, "Baz", "11:10:49"));
        Assert.Equal(new StoppedGame(Bar, "Bar"), Assert.Single(applied.View.Games));
    }

    // 排他の全画面で待っている間に子もいなくなれば，残した親の行を消す
    [Fact]
    public void Minute_EndsInExclusiveFullscreen_ChildAlsoExits_ParentRowIsRemoved()
    {
        var child = Target(101, start: "11:10:45");
        var during = LockEngine.Decide(GracedFoo(), Listed("11:10:50", child));
        var blocked = LockEngine.Decide(during.State, Listed("11:11:00", child) with { ExclusiveFullscreen = true });

        var exited = LockEngine.Decide(blocked.State, Listed("11:11:01") with { ExclusiveFullscreen = true });

        Assert.Empty(exited.State.Ledger);
        Assert.Empty(exited.Operations);
    }

    // 排他の全画面で待っている間に回が終われば，残した親の行を消す．子には何も出さない
    [Fact]
    public void Minute_EndsInExclusiveFullscreen_RoundEnds_ParentRowIsRemoved_AndChildIsLeftAlone()
    {
        var pressed = DecideAndApply(
            WithLedger(Entry(100, LedgerStage.Suspended, 1)),
            Listed("11:58:59", Target(100)) with { FullySuspended = Set(Id(100)), Commands = [new LockCommand.Minute()] });
        var child = Target(101, start: "11:59:50");
        var blocked = LockEngine.Decide(pressed.State, Listed("11:59:59", child) with { ExclusiveFullscreen = true });

        var ended = LockEngine.Decide(blocked.State, Listed("12:00:00", child) with { ExclusiveFullscreen = true });

        AssertSet(blocked.State.Ledger, Entry(100, LedgerStage.MinuteGrace, 0));
        Assert.Empty(ended.State.Ledger);
        Assert.Empty(ended.Operations);
    }

    // 残した行の PID を別のプロセスが使っていても，開始の時刻が違うので，そちらには何も出さない
    [Fact]
    public void Minute_GoneRow_PidReusedByAnotherProcess_GetsNoOperation()
    {
        // PID で調べた結果を，行のプロセスと取り違えても（終わった行も止まっていると言われても），動かない．
        var reused = Listed("11:10:01.5") with
        {
            Alive = Set(Id(100, "11:10:01")),
            FullySuspended = Set(Id(100), Id(100, "11:10:01")),
        };

        var during = LockEngine.Decide(GracedFoo(), reused);
        var end = LockEngine.Decide(during.State, reused with { NowUtc = At("11:11:00") });

        Assert.Empty(during.Operations);
        Assert.Empty(during.Notices);
        AssertSet(during.State.Ledger, Entry(100, LedgerStage.MinuteGrace, 0));
        Assert.Empty(end.Operations);
        Assert.Empty(end.State.Ledger);
    }

    // ほかのアプリも止めていて「1 分」を終えるときも，終わったプロセスの行には何も出さずに消す
    [Fact]
    public void Minute_OtherHolder_GoneRow_IsRemovedWithoutOperation()
    {
        var input = Listed("11:10:01.5", Target(200, "Bar")) with { FullySuspended = Set(Id(200)) };

        var decision = LockEngine.Decide(Graced(), input);

        AssertSet(decision.Operations, SuspendOf(200, "Bar"));
        AssertSet(decision.State.Ledger, Entry(200, LedgerStage.BeforeSuspend, 0, "Bar"));
    }

    // 「1 分」の最中でも，新しいゲームの起動は終了させる
    [Fact]
    public void Minute_NewGameLaunchedDuringGrace_IsTerminated()
    {
        var input = Listed("11:10:30", Target(100), Target(200, "Bar"), Target(300, "Baz", start: "11:10:29"));

        var decision = LockEngine.Decide(Graced(), input);

        AssertSet(decision.Operations, TerminateOf(300, "Baz", "11:10:29"));
        Assert.Equal(new LockNotice.Terminated("Baz", At("12:00:00")), Assert.Single(decision.Notices));
    }

    // 「1 分」の間に回が終わったら，止め直さずに，台帳から消す
    [Fact]
    public void Minute_RoundEndsDuringGrace_GamesAreFree()
    {
        var pressed = DecideAndApply(Both(), Press("11:59:30"));

        var after = LockEngine.Decide(pressed.State, Running("12:00:30"));

        Assert.All(pressed.State.Ledger, entry => Assert.Equal(LedgerStage.MinuteGrace, entry.Stage));
        Assert.Empty(after.State.Ledger);
        Assert.Empty(after.Operations);
        Assert.Equal(DialogMode.None, after.View.Mode);
    }

    // 回が終わっても，「1 分」が終わるまではそのまま
    [Fact]
    public void Minute_RoundEnded_ButMinuteStillRunning_IsLeftAlone()
    {
        var pressed = DecideAndApply(Both(), Press("11:59:30"));

        var after = LockEngine.Decide(pressed.State, Running("12:00:10"));

        Assert.Same(pressed.State, after.State);
        Assert.Empty(after.Operations);
    }

    // 確かめの間に全部動いていれば，「1 分」はそのまま続く
    [Fact]
    public void Minute_OtherHolderCheck_AllRunning_KeepsTheMinute()
    {
        var decision = LockEngine.Decide(Graced(), Running("11:10:01.5"));

        Assert.Empty(decision.Notices);
        Assert.Empty(decision.Operations);
        Assert.Equal(1, Round(decision).MinutesUsed);
        Assert.Equal(At("11:11:00"), Round(decision).MinuteEndsUtc);
    }

    // 戻せていなかった分は，回が終わっても忘れずに戻す
    [Fact]
    public void Minute_ResumeFailed_RoundEnds_IsStillResumed()
    {
        var pressed = LockEngine.Decide(Both(), Press("11:59:30"));
        var applied = LockEngine.Apply(
            pressed.State,
            [new(ResumeOf(100, 1), OperationOutcome.Failed), new(ResumeOf(200, 1, "Bar"), OperationOutcome.Done)],
            At("11:59:30"));

        var after = LockEngine.Decide(applied.State, Running("12:00:30") with { FullySuspended = Set(Id(100)) });

        AssertSet(after.Operations, ResumeOf(100, 1));
        AssertSet(after.State.Ledger, Entry(100, LedgerStage.BeforeResume, 1));
    }

    // 回数は，回ごと
    [Fact]
    public void MinutesUsed_IsPerRound()
    {
        var used = With(Both(), round => round with { MinutesUsed = 3 });
        var nextWeek = LockConfirmation.Apply(used, LockTestSettings.W(), UntouchedSet.Empty, At("08:00:00").AddDays(7));
        var input = Press("11:10:00") with { NowUtc = At("11:10:00").AddDays(7) };

        var decision = LockEngine.Decide(nextWeek, input);

        Assert.Equal(1, Round(decision).MinutesUsed);
    }

    // 「1 分」を使えるのは，止めたゲームがあって，残りがあり，最中でないとき（回の最中だけ）
    [Fact]
    public void View_CanUseMinute_FollowsTheConditions()
    {
        static bool CanUse(LockState state, LockInput input) => LockEngine.Decide(state, input).View.CanUseMinute;

        Assert.True(CanUse(Both(), Stopped("11:10:00")));
        Assert.False(CanUse(Both(), Stopped("12:10:00")));
        Assert.False(CanUse(With(Both(), round => round with { MinutesUsed = 3 }), Stopped("11:10:00")));
        Assert.False(CanUse(
            With(Both(), round => round with { MinutesUsed = 1, MinuteEndsUtc = At("11:10:50") }), Stopped("11:10:30")));
        Assert.False(CanUse(Confirmed(), Listed("11:10:00")));
    }

    // PC の終了の合図のあとは，「1 分」の終わりの扱いを次の周期へ送る
    [Fact]
    public void Minute_SuspendPaused_PostponesTheEnd()
    {
        var paused = LockEngine.Decide(Graced(), Running("11:11:00") with { SuspendPaused = true });
        var next = LockEngine.Decide(paused.State, Running("11:11:01"));

        Assert.Empty(paused.Operations);
        Assert.Equal(At("11:11:00"), Round(paused).MinuteEndsUtc);
        AssertSet(next.Operations, SuspendOf(100), SuspendOf(200, "Bar"));
        Assert.Null(Round(next).MinuteEndsUtc);
    }

    // 終わりが排他の全画面の間なら，終わりの扱いはして，止めるのは外れてから
    [Fact]
    public void Minute_EndDuringExclusiveFullscreen_WaitsToSuspend()
    {
        var blocked = LockEngine.Decide(Graced(), Running("11:11:00") with { ExclusiveFullscreen = true });
        var cleared = LockEngine.Decide(blocked.State, Running("11:11:01"));

        Assert.Empty(blocked.Operations);
        Assert.Null(Round(blocked).MinuteEndsUtc);
        AssertSet(
            blocked.State.Ledger,
            Entry(100, LedgerStage.BeforeSuspend, 0),
            Entry(200, LedgerStage.BeforeSuspend, 0, "Bar"));
        Assert.Equal(FullscreenWait.Waiting, blocked.View.Fullscreen);
        AssertSet(cleared.Operations, SuspendOf(100), SuspendOf(200, "Bar"));
    }

    // 排他の全画面で止め直せない間，ほかのアプリが止めているものは，自分の分として数えない
    [Fact]
    public void Minute_OtherHolderDuringExclusiveFullscreen_DoesNotCountTheOtherHold()
    {
        var held = Running("11:10:01.5") with { FullySuspended = Set(Id(100)), ExclusiveFullscreen = true };

        var blocked = LockEngine.Decide(Graced(), held);
        var cleared = LockEngine.Decide(blocked.State, Running("11:10:04") with { FullySuspended = Set(Id(100)) });
        var applied = LockEngine.Apply(cleared.State, Results(cleared.Operations), At("11:10:04"));

        Assert.Empty(blocked.Operations);
        AssertSet(blocked.State.Ledger, Entry(200, LedgerStage.BeforeSuspend, 0, "Bar"));
        AssertSet(blocked.View.Games, new StoppedGame(Foo, "Foo"), new StoppedGame(Bar, "Bar"));
        AssertSet(cleared.Operations, SuspendOf(100), SuspendOf(200, "Bar"));
        AssertSet(
            applied.State.Ledger,
            Entry(100, LedgerStage.Suspended, 1),
            Entry(200, LedgerStage.Suspended, 1, "Bar"));
    }

    // 「1 分」が終わるときに「止める」でないゲームは，止めない．あとで「止める」と分かれば止める
    [Fact]
    public void Minute_NotStopTargetAtTheEnd_IsNotSuspended_UntilStop()
    {
        var input = Listed("11:11:00", Target(100, verdict: TargetVerdict.MarkPending), Target(200, "Bar"));

        var end = LockEngine.Decide(Graced(), input);
        var applied = LockEngine.Apply(end.State, Results(end.Operations), At("11:11:00"));
        var clean = LockEngine.Decide(applied.State, Running("11:11:05") with { FullySuspended = Set(Id(200)) });

        AssertSet(end.Operations, SuspendOf(200, "Bar"));
        AssertSet(clean.Operations, SuspendOf(100));
    }

    // 同じ周期の非常口が先に効く．「1 分」は数えず，戻すのは 1 回ずつ
    [Fact]
    public void Minute_InTheSameTickAsRelease_IsIgnored()
    {
        var input = Stopped("11:10:00") with { Commands = [new LockCommand.Minute(), new LockCommand.Release("r1")] };

        var decision = LockEngine.Decide(Both(), input);

        Assert.Equal(0, Round(decision).MinutesUsed);
        AssertSet(decision.Operations, ResumeOf(100, 1), ResumeOf(200, 1, "Bar"));
    }

    // 止める前に落ちて実際には止まっていたものも，「1 分」で戻す
    [Fact]
    public void Minute_BeforeSuspendEntryFoundSuspended_IsResumedToo()
    {
        var state = WithLedger(Entry(100, LedgerStage.BeforeSuspend, 0));
        var input = Listed("11:10:00", Target(100)) with { FullySuspended = Set(Id(100)), Commands = [new LockCommand.Minute()] };

        var decision = LockEngine.Decide(state, input);

        AssertSet(decision.Operations, ResumeOf(100, 1));
        AssertSet(decision.State.Ledger, Entry(100, LedgerStage.MinuteGrace, 1));
    }
}
