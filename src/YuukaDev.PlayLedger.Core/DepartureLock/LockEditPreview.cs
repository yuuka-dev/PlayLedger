using YuukaDev.PlayLedger.Core.Detection;
using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>設定の変更の，効き方．</summary>
public enum EditEffect
{
    /// <summary>ふつうに効く（確定した回には関わらない）．</summary>
    Normal,

    /// <summary>確定した回（今日の回など．終わっていないもの）には効かない（次の回から効く）．</summary>
    NotForToday,

    /// <summary>締め切りを過ぎた回ができる・変わるので，保存するとすぐ確定する．</summary>
    ConfirmsNow,

    /// <summary>いまの宣言の回には効かない（次の宣言から効く）．</summary>
    NotForDeclared,
}

/// <summary>保存の前に，設定の変更の効き方を調べる．</summary>
public static class LockEditPreview
{
    /// <summary>
    /// 設定を <paramref name="before"/> から <paramref name="after"/> へ替えたときの効き方．
    /// いくつか当たるときは，<see cref="EditEffect.ConfirmsNow"/>，<see cref="EditEffect.NotForToday"/>，
    /// <see cref="EditEffect.NotForDeclared"/> の順で，先のものを返す．
    /// </summary>
    /// <param name="before">いまの設定．まだ保存していなければ null．</param>
    /// <param name="after">保存しようとしている設定．</param>
    /// <param name="state">止める役の状態．状態のファイルがないときは <see cref="LockState.Empty"/>（あるのに読めないときは，画面は，この関数を呼ばずに，保存を止める）．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    /// <param name="allGames">games 表の全部のゲーム（外すゲームと統合でつながった行を当てる）．省けば，鍵が同じ行だけを見る．</param>
    public static EditEffect For(
        LockSettings? before, LockSettings after, LockState state, DateTimeOffset nowUtc, IReadOnlyList<Game>? allGames = null)
    {
        if (LockSchedule.Upcoming(after, nowUtc).Any(round => ConfirmsAtOnce(before, after, state, round, nowUtc)))
        {
            return EditEffect.ConfirmsNow;
        }

        if (MissesConfirmedRound(before, after, state, nowUtc))
        {
            return EditEffect.NotForToday;
        }

        return MissesDeclaredRound(before, after, state, nowUtc, allGames ?? []) ? EditEffect.NotForDeclared : EditEffect.Normal;
    }

    // 締め切りを過ぎていて，同じ日の曜日の回がまだ確定しておらず，いまの設定のその日の回と違う（増える，始まりか終わりが変わる）回は，
    // 保存すると，止める役がすぐ確定する．
    private static bool ConfirmsAtOnce(
        LockSettings? before, LockSettings after, LockState state, LockRound round, DateTimeOffset nowUtc) =>
        nowUtc >= round.StartUtc - after.Cutoff
        && state.Rounds.All(confirmed => confirmed.Kind != RoundKind.Weekly || confirmed.LocalDate != round.LocalDate)
        && RoundOn(before, round.LocalDate) != round;

    // 確定した曜日の回（始まる前を含む）は，確定したとおりに行うので，その日の回を変える・AI 用の印を足すのは，効かない．
    // 確定した回は 2 つあることがある（夜をまたぐ時刻や，長い締め切り）ので，全部を見る．宣言の回は，曜日の予定に関わらない．
    private static bool MissesConfirmedRound(
        LockSettings? before, LockSettings after, LockState state, DateTimeOffset nowUtc)
    {
        var confirmed = LockConfirmation.Unfinished(state, nowUtc).Where(round => round.Kind == RoundKind.Weekly).ToList();
        return confirmed.Count > 0
            && (confirmed.Any(round => RoundOn(before, round.LocalDate) != RoundOn(after, round.LocalDate))
                || after.AiGames.Except(before?.AiGames ?? [], GameKeyComparer.Instance).Any());
    }

    // 宣言の回は，受け取ったときの相手の写しを持つので，その相手を一覧から外す・AI 用の印を足すのは，その回には効かない．
    // 宣言のあとに足した相手は写しにないが，その回がもう止めていれば（台帳の行を，その回が持っていれば），外しても，回の終わりまで戻らない．
    // まだ止めていなければ，外せばすぐ効く．
    private static bool MissesDeclaredRound(
        LockSettings? before, LockSettings after, LockState state, DateTimeOffset nowUtc, IReadOnlyList<Game> allGames)
    {
        if (LockConfirmation.UnfinishedDeclared(state, nowUtc) is not { } round)
        {
            return false;
        }

        var removedGames = (before?.DeclaredGames ?? []).Except(after.DeclaredGames, GameKeyComparer.Instance);
        var addedAi = after.AiGames.Except(before?.AiGames ?? [], GameKeyComparer.Instance);
        var removedKeys = removedGames.Concat(addedAi).ToList();
        var removedExes = (before?.DeclaredEmulators ?? []).Select(PathNormalizer.Normalize)
            .Except(after.DeclaredEmulators.Select(PathNormalizer.Normalize), StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (removedKeys.Any(key => round.Declared.Games.Contains(key, GameKeyComparer.Instance))
            || removedExes.Any(exe => round.Declared.EmulatorExes.Contains(exe, StringComparer.OrdinalIgnoreCase)))
        {
            return true;
        }

        // 行の当て方は，止める役と同じ（統合でつながったゲームは，つながった全部の鍵．エミュレータは exe の場所）．
        var removed = DeclaredSet.Build(removedKeys, removedExes, allGames);
        return state.Ledger.Any(entry => removed.Contains(entry.Group)
            && LockHolds.HoldersOf(state, entry, nowUtc).Any(holder => holder.Id == round.Id));
    }

    private static LockRound? RoundOn(LockSettings? settings, DateOnly date) =>
        settings is null ? null : LockSchedule.RoundOn(settings, date);
}
