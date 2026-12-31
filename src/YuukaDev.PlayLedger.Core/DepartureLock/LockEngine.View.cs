using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

public static partial class LockEngine
{
    /// <summary>出すゲームを持つ回の様子をまとめたもの．持つ回がなければ，既定の値．</summary>
    /// <param name="RoundEndUtc">いちばん遅い終わり．持つ回がなければ null．</param>
    /// <param name="MinuteUsesLeft">「1 分」の残りがいちばん少ない回の残り．</param>
    /// <param name="DeclaredOnly">持つ回が，全部，宣言の回．</param>
    private readonly record struct Holding(DateTimeOffset? RoundEndUtc, int MinuteUsesLeft, bool DeclaredOnly)
    {
        public static Holding Of(IReadOnlyList<ConfirmedRound> rounds) => rounds.Count == 0
            ? default
            : new(
                rounds.Max(round => round.EndUtc),
                rounds.Min(round => LockDefaults.MinuteCount - round.MinutesUsed),
                rounds.All(round => round.Kind == RoundKind.Declared));

        /// <summary>直前の様子から引き継ぐ．</summary>
        public static Holding Of(LockView view) =>
            new(view.RoundEndUtc, view.MinuteUsesLeft, view.Heading == DialogHeading.Declared);

        public Holding Combine(Holding other) =>
            RoundEndUtc is not { } end ? other
            : other.RoundEndUtc is not { } otherEnd ? this
            : new(
                end > otherEnd ? end : otherEnd,
                Math.Min(MinuteUsesLeft, other.MinuteUsesLeft),
                DeclaredOnly && other.DeclaredOnly);
    }

    /// <summary>排他の全画面で止めるのを待っている，台帳にないゲームと，それを持つ回の様子．</summary>
    private sealed record WaitingGames(IReadOnlyList<StoppedGame> Games, Holding Holding)
    {
        public static WaitingGames None { get; } = new([], default);
    }

    /// <summary>
    /// いまの様子．排他の全画面で待っている具合は，続いている回のうち始まりがいちばん早い回の，待ち始めの時刻から出す．
    /// 待っている間は，台帳にない待っているゲーム（<paramref name="waiting"/>）も出す．
    /// 終わったゲームの行（<paramref name="exited"/>）は出さない．出すゲームがなく，待ってもいなければ，ダイアログも出さない．
    /// </summary>
    private static LockView ViewOf(Draft draft, WaitingGames waiting, Func<LedgerEntry, bool> exited)
    {
        var active = draft.ActiveRounds;
        var fullscreen = active.FirstOrDefault()?.BlockedSinceUtc is not { } since ? FullscreenWait.None
            : draft.NowUtc - since >= LockDefaults.ExclusiveWait ? FullscreenWait.Blocked
            : FullscreenWait.Waiting;
        if (fullscreen == FullscreenWait.None)
        {
            waiting = WaitingGames.None;
        }

        // 「再開する」で戻せるのは，その組の行が，どれも持ち主のいないときだけ（待っているゲームは戻せない）．
        bool CanResume(GameKey group) =>
            !waiting.Games.Any(game => GameKeyComparer.Instance.Equals(game.Group, group))
            && !draft.Ledger.Any(entry => GameKeyComparer.Instance.Equals(entry.Group, group) && draft.IsHeld(entry));

        var shown = draft.Ledger.Where(entry => entry.Stage != LedgerStage.BeforeResume && !exited(entry)).ToList();
        var games = shown
            .Select(entry => new StoppedGame(entry.Group, entry.DisplayName, CanResume(entry.Group)))
            .Concat(waiting.Games)
            .DistinctBy(game => game.Group, GameKeyComparer.Instance)
            .ToList();
        var holding = Holding
            .Of([.. shown.SelectMany(draft.HoldersOf).DistinctBy(round => round.Id)])
            .Combine(waiting.Holding);

        var mode = games.Count == 0 && fullscreen == FullscreenWait.None ? DialogMode.None
            : active.Any(round => round.MinuteEndsUtc is not null) ? DialogMode.MinuteGrace
            : games.Count > 0 && games.All(game => game.CanResume) ? DialogMode.Ended
            : DialogMode.Locked;

        return new LockView(
            mode,
            games,
            holding.RoundEndUtc,
            holding.MinuteUsesLeft,
            MinuteRows(draft, fullySuspended: null).Count > 0,
            active.Max(round => round.MinuteEndsUtc),
            fullscreen,
            holding.DeclaredOnly ? DialogHeading.Declared : DialogHeading.Departure);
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
