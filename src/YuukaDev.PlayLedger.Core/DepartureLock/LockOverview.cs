using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>画面の節に出す，出発ロックのいまの様子．</summary>
/// <param name="Next">次の回．確定した回（始まる前を含む）があれば，それ．なければ null のこともある．</param>
/// <param name="NextIsConfirmed">次の回が確定しているか．</param>
/// <param name="NextCutoffUtc">次の回の締め切りの時刻．まだ確定していない回にだけ入る．</param>
/// <param name="CanTurnOff">出発ロックを切れるか（確定した回が終わっていないあいだは，切れない）．</param>
/// <param name="ShowsRelease">非常口を出すか．</param>
/// <param name="MinutesUsed">いまの回で使った「1 分」の回数．いまの回がなければ 0．</param>
/// <param name="Stopped">止めているゲーム（組ごとに 1 つ）．</param>
public sealed record LockOverview(
    LockRound? Next,
    bool NextIsConfirmed,
    DateTimeOffset? NextCutoffUtc,
    bool CanTurnOff,
    bool ShowsRelease,
    int MinutesUsed,
    IReadOnlyList<StoppedGame> Stopped);

/// <summary>設定と状態から，<see cref="LockOverview"/> を作る．</summary>
public static class LockOverviewBuilder
{
    // 次の回を探す日数．休みが続く週や，先の「その日だけ」を見落とさないように，1 年先まで見る．
    private const int SearchDays = 366;

    /// <summary>いまの様子を作る．</summary>
    /// <param name="settings">いまの設定．まだ保存していなければ null．</param>
    /// <param name="state">状態のファイルを読んだ結果．ない・壊れているときは，確定した回と台帳がないものとして扱う．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    public static LockOverview Build(LockSettings? settings, LockStateRead state, DateTimeOffset nowUtc)
    {
        var known = state is LockStateRead.Loaded loaded ? loaded.State : LockState.Empty;
        var current = LockConfirmation.Current(known, nowUtc);
        var next = current is null
            ? NextUnconfirmed(settings, known, nowUtc)
            : new LockRound(current.Id, current.LocalDate, current.StartUtc, current.EndUtc);

        return new LockOverview(
            next,
            NextIsConfirmed: current is not null,
            NextCutoffUtc: current is null && next is not null ? next.StartUtc - settings!.Cutoff : null,
            CanTurnOff: current is null,
            ShowsRelease: current is not null || known.Ledger.Count > 0 || known.LedgerUnreadable || state is LockStateRead.Broken,
            MinutesUsed: current?.MinutesUsed ?? 0,
            Stopped: StoppedOf(known));
    }

    // 設定のこれからの回のうち，同じ日付の曜日の回が状態にないもの（非常口で外した日や，済んだ日ではないもの）の，いちばん早いもの．
    private static LockRound? NextUnconfirmed(LockSettings? settings, LockState state, DateTimeOffset nowUtc) =>
        settings is null
            ? null
            : LockSchedule.Upcoming(settings, nowUtc, SearchDays)
                .FirstOrDefault(round => state.Rounds.All(
                    confirmed => confirmed.Kind != RoundKind.Weekly || confirmed.LocalDate != round.LocalDate));

    // 戻している最中のもの（もうすぐ台帳から消える）は，数えない（止める役のダイアログと同じ）．
    private static List<StoppedGame> StoppedOf(LockState state) =>
    [
        .. state.Ledger
            .Where(entry => entry.Stage != LedgerStage.BeforeResume)
            .Select(entry => new StoppedGame(entry.Group, entry.DisplayName))
            .DistinctBy(game => game.Group, GameKeyComparer.Instance),
    ];
}
