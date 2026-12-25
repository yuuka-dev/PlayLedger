using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

public static partial class LockEngine
{
    /// <summary>
    /// いまの様子．排他の全画面で待っている具合は，状態の待ち始めの時刻から出す．
    /// 待っている間は，台帳にない待っているゲーム（<paramref name="waiting"/>）も出す．
    /// </summary>
    private static LockView ViewOf(Draft draft, IReadOnlyList<StoppedGame> waiting)
    {
        var active = draft.ActiveRound;
        var current = draft.CurrentRound;
        var fullscreen = active?.BlockedSinceUtc is not { } since ? FullscreenWait.None
            : draft.NowUtc - since >= LockDefaults.ExclusiveWait ? FullscreenWait.Blocked
            : FullscreenWait.Waiting;
        var games = draft.Ledger
            .Where(entry => entry.Stage != LedgerStage.BeforeResume)
            .Select(entry => new StoppedGame(entry.Group, entry.DisplayName))
            .Concat(fullscreen == FullscreenWait.None ? [] : waiting)
            .DistinctBy(game => game.Group, GameKeyComparer.Instance)
            .ToList();

        var mode = active is null ? (games.Count > 0 ? DialogMode.Ended : DialogMode.None)
            : active.MinuteEndsUtc is not null ? DialogMode.MinuteGrace
            : games.Count > 0 || fullscreen != FullscreenWait.None ? DialogMode.Locked
            : DialogMode.None;

        return new LockView(
            mode,
            games,
            active?.EndUtc,
            current is null ? 0 : LockDefaults.MinuteCount - current.MinutesUsed,
            active is not null && CanUseMinute(draft, active, fullySuspended: null),
            active?.MinuteEndsUtc,
            fullscreen);
    }
}
