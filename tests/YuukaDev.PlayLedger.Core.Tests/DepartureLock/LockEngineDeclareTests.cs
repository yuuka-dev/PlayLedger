using YuukaDev.PlayLedger.Core.DepartureLock;
using static YuukaDev.PlayLedger.Core.Tests.LockEngineFixture;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>宣言の取り込み．設定 W のロックの長さは 60 分で，選んだゲームは Foo．</summary>
public class LockEngineDeclareTests
{
    private const string Now = "10:00:00";

    private static LockState Ready() => LockState.Empty with
    {
        LastGoodSettings = LockTestSettings.W(),
        LastGoodDeclared = new DeclaredSet([Foo], []),
    };

    private static LockInput Declare(string now, DateTimeOffset departure, string id = "d1", params LockTarget[] targets) =>
        Listed(now, targets) with { Commands = [new LockCommand.Declare(id, departure)] };

    private static LockTarget Selected(int pid, string start = "09:00:00") =>
        Target(pid, start: start) with { DeclaredVerdict = TargetVerdict.Stop };

    // 受け付けたら，受け取った時刻から，出発の時刻＋ロックの長さまでの回ができる
    [Fact]
    public void Declare_Accepted_AddsDeclaredRound()
    {
        var decision = LockEngine.Decide(Ready(), Declare(Now, At("11:00:00")));

        var round = Assert.Single(decision.State.Rounds);
        Assert.Equal("D20261223T100000Z", round.Id);
        Assert.Equal(RoundKind.Declared, round.Kind);
        Assert.Equal(new DateOnly(2026, 12, 23), round.LocalDate);
        Assert.Equal(At("10:00:00"), round.StartUtc);
        Assert.Equal(At("11:00:00"), round.DepartureUtc);
        Assert.Equal(At("12:00:00"), round.EndUtc);
        Assert.Equal([Foo], round.Declared.Games);
        Assert.Empty(round.Untouched.AiKeys);
        Assert.Empty(round.Untouched.IgnoredKeys);
        Assert.False(round.Released);
        Assert.Equal(0, round.MinutesUsed);
        Assert.Equal(new DeclareResult("d1", DeclareOutcome.Accepted), decision.State.LastDeclare);
        Assert.Equal(["d1"], decision.State.HandledRequests);
    }

    // 日付は，出発の時刻の，設定のタイムゾーンでの日付
    [Fact]
    public void Declare_LocalDate_IsDepartureDateInTheSettingsZone()
    {
        var decision = LockEngine.Decide(Ready(), Declare(Now, At("15:30:00")));

        Assert.Equal(new DateOnly(2026, 12, 24), Assert.Single(decision.State.Rounds).LocalDate);
    }

    // 受け付けた周期に，動いている選んだゲームを止める
    [Fact]
    public void Declare_SameCycle_SuspendsRunningDeclaredGame()
    {
        var decision = LockEngine.Decide(Ready(), Declare(Now, At("11:00:00"), "d1", Selected(100)));

        AssertSet(decision.Operations, SuspendOf(100, start: "09:00:00"));
        Assert.Equal(["D20261223T100000Z"], Assert.Single(decision.State.Ledger).Holders);
        Assert.Equal(DialogHeading.Declared, decision.View.Heading);
    }

    // 宣言は，ほかの命令より先に扱う．同じ周期の非常口で，選んだゲームは戻らない
    [Fact]
    public void Declare_InTheSameCycleAsRelease_KeepsSelectedGameStopped()
    {
        var state = WithLedger(Entry(100, LedgerStage.Suspended, 1)) with
        {
            LastGoodSettings = LockTestSettings.W(),
            LastGoodDeclared = new DeclaredSet([Foo], []),
        };
        var input = Listed("11:10:00", Selected(100, start: "10:00:00")) with
        {
            FullySuspended = Set(Id(100)),
            Commands = [new LockCommand.Release("r1"), new LockCommand.Declare("d1", At("12:00:00"))],
        };

        var decision = LockEngine.Decide(state, input);

        Assert.Empty(decision.Operations);
        Assert.Equal(LedgerStage.Suspended, Assert.Single(decision.State.Ledger).Stage);
    }

    // 出発の時刻が，受け取った時刻ちょうどなら断る
    [Fact]
    public void Declare_DepartureEqualsNow_IsNotFuture()
    {
        var decision = LockEngine.Decide(Ready(), Declare(Now, At(Now)));

        Assert.Equal(DeclareOutcome.DepartureNotFuture, decision.State.LastDeclare?.Outcome);
        Assert.Empty(decision.State.Rounds);
    }

    // 過ぎた時刻も断る
    [Fact]
    public void Declare_DepartureInPast_IsNotFuture()
    {
        var decision = LockEngine.Decide(Ready(), Declare(Now, At("09:59:59")));

        Assert.Equal(DeclareOutcome.DepartureNotFuture, decision.State.LastDeclare?.Outcome);
    }

    // ちょうど 24 時間先は受け付ける
    [Fact]
    public void Declare_DepartureExactly24HoursAhead_IsAccepted()
    {
        var decision = LockEngine.Decide(Ready(), Declare(Now, At(Now).AddHours(24)));

        Assert.Equal(DeclareOutcome.Accepted, decision.State.LastDeclare?.Outcome);
        Assert.Single(decision.State.Rounds);
    }

    // 24 時間を 1 秒でも超えたら断る
    [Fact]
    public void Declare_DepartureOneSecondOver24Hours_IsTooFar()
    {
        var decision = LockEngine.Decide(Ready(), Declare(Now, At(Now).AddHours(24).AddSeconds(1)));

        Assert.Equal(DeclareOutcome.DepartureTooFar, decision.State.LastDeclare?.Outcome);
        Assert.Empty(decision.State.Rounds);
    }

    // 宣言の回が終わっていない間は，次の宣言を断って，何も足さない
    [Fact]
    public void Declare_WhileDeclaredRoundUnfinished_IsAlreadyDeclared_AndAddsNothing()
    {
        var first = LockEngine.Decide(Ready(), Declare(Now, At("11:00:00")));

        var second = LockEngine.Decide(first.State, Declare("11:59:59", At("12:30:00"), "d2"));

        Assert.Equal(new DeclareResult("d2", DeclareOutcome.AlreadyDeclared), second.State.LastDeclare);
        Assert.Equal(first.State.Rounds, second.State.Rounds);
        Assert.Equal(["d1", "d2"], second.State.HandledRequests);
    }

    // 前の宣言の回が終わっていれば，次を受け付ける
    [Fact]
    public void Declare_AfterPreviousEnded_IsAccepted()
    {
        var first = LockEngine.Decide(Ready(), Declare(Now, At("11:00:00")));

        var second = LockEngine.Decide(first.State, Declare("12:00:00", At("12:30:00"), "d2"));

        Assert.Equal(new DeclareResult("d2", DeclareOutcome.Accepted), second.State.LastDeclare);
        Assert.Equal(2, second.State.Rounds.Count);
    }

    // 選んだゲームがなければ断る
    [Fact]
    public void Declare_NoDeclaredGames_IsNoGames()
    {
        var decision = LockEngine.Decide(
            Ready() with { LastGoodDeclared = DeclaredSet.Empty }, Declare(Now, At("11:00:00")));

        Assert.Equal(DeclareOutcome.NoGames, decision.State.LastDeclare?.Outcome);
        Assert.Empty(decision.State.Rounds);
    }

    // 選んだのがエミュレータだけでも受け付ける
    [Fact]
    public void Declare_OnlyEmulatorSelected_IsAccepted()
    {
        var state = Ready() with { LastGoodDeclared = new DeclaredSet([], [@"e:\emu\pcsx2-qt.exe"]) };

        var decision = LockEngine.Decide(state, Declare(Now, At("11:00:00")));

        Assert.Equal(DeclareOutcome.Accepted, decision.State.LastDeclare?.Outcome);
    }

    // 設定を一度も読めていなければ断る
    [Fact]
    public void Declare_NoSettings_IsNoSettings()
    {
        var decision = LockEngine.Decide(Ready() with { LastGoodSettings = null }, Declare(Now, At("11:00:00")));

        Assert.Equal(DeclareOutcome.NoSettings, decision.State.LastDeclare?.Outcome);
        Assert.Empty(decision.State.Rounds);
    }

    // 同じ依頼は，二度取り込まない（結果も書き換えない）
    [Fact]
    public void Declare_SameRequestTwice_IsAppliedOnce()
    {
        var first = LockEngine.Decide(Ready(), Declare(Now, At("11:00:00")));

        var second = LockEngine.Decide(first.State, Declare("10:00:01", At("11:00:00")));

        Assert.Single(second.State.Rounds);
        Assert.Equal(new DeclareResult("d1", DeclareOutcome.Accepted), second.State.LastDeclare);
        Assert.Same(first.State, second.State);
    }

    // あとでロックの長さを変えても，回の終わりは動かない
    [Fact]
    public void Declare_ThenLockMinutesChanges_EndStays()
    {
        var first = LockEngine.Decide(Ready(), Declare(Now, At("11:00:00")));
        var changed = first.State with { LastGoodSettings = LockTestSettings.W() with { LockMinutes = 180 } };

        var next = LockEngine.Decide(changed, Listed("10:00:01"));

        Assert.Equal(At("12:00:00"), Assert.Single(next.State.Rounds).EndUtc);
    }

    // どの理由で断っても，回は増えない
    [Theory]
    [InlineData(DeclareOutcome.NoSettings)]
    [InlineData(DeclareOutcome.AlreadyDeclared)]
    [InlineData(DeclareOutcome.DepartureNotFuture)]
    [InlineData(DeclareOutcome.DepartureTooFar)]
    [InlineData(DeclareOutcome.NoGames)]
    public void Declare_RejectedOnes_NeverAddRound(DeclareOutcome outcome)
    {
        var state = outcome switch
        {
            DeclareOutcome.NoSettings => Ready() with { LastGoodSettings = null },
            DeclareOutcome.AlreadyDeclared => Ready() with { Rounds = [DeclaredRound()] },
            DeclareOutcome.NoGames => Ready() with { LastGoodDeclared = DeclaredSet.Empty },
            _ => Ready(),
        };
        var departure = outcome switch
        {
            DeclareOutcome.DepartureNotFuture => At("09:00:00"),
            DeclareOutcome.DepartureTooFar => At(Now).AddDays(2),
            _ => At("11:00:00"),
        };

        var decision = LockEngine.Decide(state, Declare(Now, departure));

        Assert.Equal(new DeclareResult("d1", outcome), decision.State.LastDeclare);
        Assert.Equal(state.Rounds, decision.State.Rounds);
    }
}
