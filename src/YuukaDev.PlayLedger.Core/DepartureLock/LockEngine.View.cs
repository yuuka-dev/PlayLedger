using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

public static partial class LockEngine
{
    /// <summary>
    /// いまの様子．排他の全画面で待っている具合は，状態の待ち始めの時刻から出す．
    /// 待っている間は，台帳にない待っているゲーム（<paramref name="waiting"/>）も出す．
    /// 終わったゲームの行（<paramref name="exited"/>）は出さない．出すゲームがなく，待ってもいなければ，ダイアログも出さない．
    /// </summary>
    private static LockView ViewOf(Draft draft, IReadOnlyList<StoppedGame> waiting, Func<LedgerEntry, bool> exited)
    {
        var active = draft.ActiveRounds.FirstOrDefault();
        var current = LockConfirmation.Current(draft.Snapshot, draft.NowUtc);
        var fullscreen = active?.BlockedSinceUtc is not { } since ? FullscreenWait.None
            : draft.NowUtc - since >= LockDefaults.ExclusiveWait ? FullscreenWait.Blocked
            : FullscreenWait.Waiting;
        var games = draft.Ledger
            .Where(entry => entry.Stage != LedgerStage.BeforeResume && !exited(entry))
            .Select(entry => new StoppedGame(entry.Group, entry.DisplayName))
            .Concat(fullscreen == FullscreenWait.None ? [] : waiting)
            .DistinctBy(game => game.Group, GameKeyComparer.Instance)
            .ToList();

        var mode = active is null ? (games.Count > 0 ? DialogMode.Ended : DialogMode.None)
            : games.Count == 0 && fullscreen == FullscreenWait.None ? DialogMode.None
            : active.MinuteEndsUtc is not null ? DialogMode.MinuteGrace
            : DialogMode.Locked;

        return new LockView(
            mode,
            games,
            active?.EndUtc,
            current is null ? 0 : LockDefaults.MinuteCount - current.MinutesUsed,
            active is not null && CanUseMinute(draft, active, fullySuspended: null),
            active?.MinuteEndsUtc,
            fullscreen);
    }

    /// <summary>終わったゲームの行: この周期の一覧にない，回数 0 の行（組が動いていたことを覚えておくために残した行）．</summary>
    private static bool IsExitedRow(LockInput input, LedgerEntry entry) =>
        entry.SuspendCount == 0 && IsGone(input, entry.Process);

    /// <summary>
    /// 直前の決定で出さなかった，終わったゲームの行．<see cref="Apply"/> は一覧を持たないので，直前の様子で見分ける．
    /// </summary>
    private static bool WasHidden(LockView? previous, LedgerEntry entry) =>
        previous is not null
        && entry.Stage == LedgerStage.MinuteGrace
        && entry.SuspendCount == 0
        && previous.Games.All(game => !GameKeyComparer.Instance.Equals(game.Group, entry.Group));
}
