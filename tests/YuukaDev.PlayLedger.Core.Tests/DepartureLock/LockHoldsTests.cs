using YuukaDev.PlayLedger.Core.DepartureLock;
using static YuukaDev.PlayLedger.Core.Tests.LockEngineFixture;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>台帳の行の持ち主．</summary>
public class LockHoldsTests
{
    // 持ち主は，続いている回だけ．終わった・外した・始まる前・組を手放した回と，行が持たれていない回は数えない
    [Fact]
    public void HoldersOf_SkipsEndedReleasedNotStartedAndHandedOff()
    {
        var active = DeclaredRound("09:00:00");
        var ended = DeclaredRound("07:00:00", "08:00:00", "09:30:00");
        var released = DeclaredRound("08:00:00") with { Released = true };
        var notStarted = DeclaredRound("10:30:01");
        var handedOff = DeclaredRound("08:30:00") with { HandsOff = [new(Foo, HandsOffReason.ScanFailed)] };
        var notHolding = DeclaredRound("09:30:00");
        var state = WithRounds(active, ended, released, notStarted, handedOff, notHolding);
        var entry = Entry(
            100, LedgerStage.Suspended, 1, "Foo", active.Id, ended.Id, released.Id, notStarted.Id, handedOff.Id, "unknown");

        var holders = LockHolds.HoldersOf(state, entry, At("10:30:00"));

        Assert.Equal(active, Assert.Single(holders));
        Assert.True(LockHolds.IsHeld(state, entry, At("10:30:00")));
    }

    // 始まりの時刻ちょうどは持ち主，終わりの時刻ちょうどは持ち主でない．順は，始まりの早い順
    [Fact]
    public void HoldersOf_BoundariesAndOrder()
    {
        var later = DeclaredRound("10:00:00", "11:00:00", "12:00:00");
        var earlier = DeclaredRound("09:00:00", "11:00:00", "12:00:00");
        var state = WithRounds(later, earlier);
        var entry = Entry(100, LedgerStage.Suspended, 1, "Foo", later.Id, earlier.Id);

        Assert.Equal([earlier, later], LockHolds.HoldersOf(state, entry, At("10:00:00")));
        Assert.Equal([earlier], LockHolds.HoldersOf(state, entry, At("09:59:59")));
        Assert.Empty(LockHolds.HoldersOf(state, entry, At("12:00:00")));
    }

    // 持ち主のいない行だけを返す
    [Fact]
    public void FreeRows_ReturnsRowsWithoutActiveHolder()
    {
        var declared = DeclaredRound();
        var held = Entry(100, LedgerStage.Suspended, 1, "Foo", declared.Id);
        var old = Entry(200, LedgerStage.Suspended, 1, "Bar", "20261216T1100Z");
        var none = Entry(300, LedgerStage.BeforeResume, 1, "Baz") with { Holders = [] };
        var state = WithRounds(declared) with { Ledger = [held, old, none] };

        Assert.Equal([old, none], LockHolds.FreeRows(state, At("10:30:00")));
        Assert.False(LockHolds.IsHeld(state, old, At("10:30:00")));
    }
}
