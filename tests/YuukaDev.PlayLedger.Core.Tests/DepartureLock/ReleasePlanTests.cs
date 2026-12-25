using YuukaDev.PlayLedger.Core.DepartureLock;
using static YuukaDev.PlayLedger.Core.Tests.LockEngineFixture;

namespace YuukaDev.PlayLedger.Core.Tests;

public class ReleasePlanTests
{
    [Fact]
    public void Plan_MissingState_IsNothing() =>
        Assert.Equal((ReleaseStep.Nothing, null), ReleasePlan.For(new LockStateRead.Missing(), At("11:00:00")));

    // 状態を読めなければ，待たずに戻す（止まっているゲームがあるかもしれない）
    [Fact]
    public void Plan_BrokenState_IsReleaseNow() =>
        Assert.Equal((ReleaseStep.ReleaseNow, null), ReleasePlan.For(new LockStateRead.Broken("x"), At("11:00:00")));

    // 確定した回は，始まる前でも，待ってから外す
    [Fact]
    public void Plan_ConfirmedRound_BeforeStart_Waits()
    {
        var state = Confirmed();

        var (step, round) = ReleasePlan.For(new LockStateRead.Loaded(state), At("10:00:00"));

        Assert.Equal(ReleaseStep.WaitThenRelease, step);
        Assert.Equal(Assert.Single(state.Rounds), round);
    }

    [Fact]
    public void Plan_ConfirmedRound_InProgress_Waits()
    {
        var state = WithLedger(Entry(1, LedgerStage.Suspended, 1));

        var (step, round) = ReleasePlan.For(new LockStateRead.Loaded(state), At("11:30:00"));

        Assert.Equal(ReleaseStep.WaitThenRelease, step);
        Assert.Equal(Assert.Single(state.Rounds), round);
    }

    // 回が終わって，止めたゲームが残っているだけなら，待たない
    [Fact]
    public void Plan_RoundEnded_WithLedger_IsReleaseNow()
    {
        var state = WithLedger(Entry(1, LedgerStage.Suspended, 1));

        Assert.Equal((ReleaseStep.ReleaseNow, null), ReleasePlan.For(new LockStateRead.Loaded(state), At("12:00:00")));
    }

    // 外した回は，終わっていないものに数えない
    [Fact]
    public void Plan_ReleasedRound_WithLedger_IsReleaseNow()
    {
        var confirmed = WithLedger(Entry(1, LedgerStage.BeforeResume, 1));
        var state = confirmed with { Rounds = [.. confirmed.Rounds.Select(round => round with { Released = true })] };

        Assert.Equal((ReleaseStep.ReleaseNow, null), ReleasePlan.For(new LockStateRead.Loaded(state), At("11:30:00")));
    }

    [Fact]
    public void Plan_NoRound_EmptyLedger_IsNothing() => Assert.Equal(
        (ReleaseStep.Nothing, null), ReleasePlan.For(new LockStateRead.Loaded(LockState.Empty), At("11:00:00")));

    [Fact]
    public void Plan_NoRound_LedgerUnreadable_IsReleaseNow() => Assert.Equal(
        (ReleaseStep.ReleaseNow, null),
        ReleasePlan.For(new LockStateRead.Loaded(LockState.Empty with { LedgerUnreadable = true }), At("11:00:00")));
}
