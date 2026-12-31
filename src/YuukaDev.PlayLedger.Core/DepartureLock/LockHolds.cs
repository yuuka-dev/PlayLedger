using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>台帳の行を，いまどの回が持っているか．</summary>
public static class LockHolds
{
    /// <summary>
    /// 行の持ち主（<see cref="LedgerEntry.Holders"/>）のうち，続いている回（<see cref="LockConfirmation.Active"/>）で，
    /// その回が組を手放していないもの．始まりの早い順．
    /// </summary>
    public static IReadOnlyList<ConfirmedRound> HoldersOf(LockState state, LedgerEntry entry, DateTimeOffset nowUtc) =>
        [.. LockConfirmation.Active(state, nowUtc)
            .Where(round => entry.Holders.Contains(round.Id) && !IsHandedOff(round, entry.Group))];

    /// <summary>行に持ち主（<see cref="HoldersOf"/>）がいるか．いる間は，止めたままにする．</summary>
    public static bool IsHeld(LockState state, LedgerEntry entry, DateTimeOffset nowUtc) =>
        HoldersOf(state, entry, nowUtc).Count > 0;

    /// <summary>持ち主のいない行．</summary>
    public static IReadOnlyList<LedgerEntry> FreeRows(LockState state, DateTimeOffset nowUtc) =>
        [.. state.Ledger.Where(entry => !IsHeld(state, entry, nowUtc))];

    /// <summary>この回は，この組を触らないと決めてあるか．</summary>
    internal static bool IsHandedOff(ConfirmedRound round, GameKey group) =>
        round.HandsOff.Any(handsOff => GameKeyComparer.Instance.Equals(handsOff.Group, group));
}
