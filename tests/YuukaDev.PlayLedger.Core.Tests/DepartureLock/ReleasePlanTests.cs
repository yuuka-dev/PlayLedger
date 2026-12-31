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

    // 宣言の回が先に始まっていても，待つ相手と窓に出す回は，曜日の回（始まる前でも）
    [Fact]
    public void For_UnfinishedWeekly_WaitsForThatRound_EvenIfDeclaredIsEarlier()
    {
        var declared = DeclaredRound("09:00:00");
        var weekly = Assert.Single(Confirmed().Rounds);
        var state = WithRounds(declared, weekly) with { Ledger = [Entry(1, LedgerStage.Suspended, 1, "Foo", declared.Id)] };

        var (step, round) = ReleasePlan.For(new LockStateRead.Loaded(state), At("10:00:00"));

        Assert.Equal(ReleaseStep.WaitThenRelease, step);
        Assert.Equal(weekly, round);
    }

    // 宣言の回だけで，止めているゲームがなければ，することがない
    [Fact]
    public void For_OnlyDeclared_NoRows_IsNothing() => Assert.Equal(
        (ReleaseStep.Nothing, null),
        ReleasePlan.For(new LockStateRead.Loaded(WithRounds(DeclaredRound())), At("10:00:00")));

    // 止めているゲームを，全部，宣言の回が持っている
    [Fact]
    public void For_OnlyDeclared_AllRowsHeld_IsHeldByDeclared()
    {
        var declared = DeclaredRound();
        var state = WithRounds(declared) with
        {
            Ledger =
            [
                Entry(1, LedgerStage.Suspended, 1, "Foo", declared.Id),
                Entry(2, LedgerStage.MinuteGrace, 0, "Foo", declared.Id),
            ],
        };

        Assert.Equal((ReleaseStep.HeldByDeclared, null), ReleasePlan.For(new LockStateRead.Loaded(state), At("10:00:00")));
    }

    // 持ち主のいない行が 1 つでもあれば，待たずに戻す
    [Fact]
    public void For_DeclaredAndFreeRow_IsReleaseNow()
    {
        var declared = DeclaredRound();
        var state = WithRounds(declared) with
        {
            Ledger =
            [
                Entry(1, LedgerStage.Suspended, 1, "Foo", declared.Id),
                Entry(2, LedgerStage.Suspended, 1, "Bar", "20261216T1100Z"),
            ],
        };

        Assert.Equal((ReleaseStep.ReleaseNow, null), ReleasePlan.For(new LockStateRead.Loaded(state), At("10:00:00")));
    }

    // 宣言の回の終わりの時刻ちょうどからは，行の持ち主がいないので，待たずに戻す
    [Fact]
    public void For_DeclaredAtItsEnd_IsReleaseNow()
    {
        var declared = DeclaredRound();
        var state = WithRounds(declared) with { Ledger = [Entry(1, LedgerStage.Suspended, 1, "Foo", declared.Id)] };

        Assert.Equal((ReleaseStep.HeldByDeclared, null), ReleasePlan.For(new LockStateRead.Loaded(state), At("11:59:59")));
        Assert.Equal((ReleaseStep.ReleaseNow, null), ReleasePlan.For(new LockStateRead.Loaded(state), At("12:00:00")));
    }

    // 台帳を読めなかった印があれば，宣言の回が行を持っていても，待たずに戻す（台帳にないゲームが止まっているかもしれない）
    [Fact]
    public void For_DeclaredAndLedgerUnreadable_IsReleaseNow()
    {
        var declared = DeclaredRound();
        var state = WithRounds(declared) with
        {
            Ledger = [Entry(1, LedgerStage.Suspended, 1, "Foo", declared.Id)],
            LedgerUnreadable = true,
        };

        Assert.Equal((ReleaseStep.ReleaseNow, null), ReleasePlan.For(new LockStateRead.Loaded(state), At("10:00:00")));
    }

    [Fact]
    public void For_Broken_IsReleaseNow() =>
        Assert.Equal((ReleaseStep.ReleaseNow, null), ReleasePlan.For(new LockStateRead.Broken("x"), At("10:00:00")));
}
