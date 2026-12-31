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
}

/// <summary>保存の前に，設定の変更の効き方を調べる．</summary>
public static class LockEditPreview
{
    /// <summary>
    /// 設定を <paramref name="before"/> から <paramref name="after"/> へ替えたときの効き方．
    /// 両方に当たるときは <see cref="EditEffect.ConfirmsNow"/>．
    /// </summary>
    /// <param name="before">いまの設定．まだ保存していなければ null．</param>
    /// <param name="after">保存しようとしている設定．</param>
    /// <param name="state">止める役の状態．状態のファイルがないときは <see cref="LockState.Empty"/>（あるのに読めないときは，画面は，この関数を呼ばずに，保存を止める）．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    public static EditEffect For(LockSettings? before, LockSettings after, LockState state, DateTimeOffset nowUtc)
    {
        if (LockSchedule.Upcoming(after, nowUtc).Any(round => ConfirmsAtOnce(before, after, state, round, nowUtc)))
        {
            return EditEffect.ConfirmsNow;
        }

        return MissesConfirmedRound(before, after, state, nowUtc) ? EditEffect.NotForToday : EditEffect.Normal;
    }

    // 締め切りを過ぎていて，同じ日の曜日の回がまだ確定しておらず，いまの設定のその日の回と違う（増える，始まりか終わりが変わる）回は，
    // 保存すると，止める役がすぐ確定する．
    private static bool ConfirmsAtOnce(
        LockSettings? before, LockSettings after, LockState state, LockRound round, DateTimeOffset nowUtc) =>
        nowUtc >= round.StartUtc - after.Cutoff
        && state.Rounds.All(confirmed => confirmed.Kind != RoundKind.Weekly || confirmed.LocalDate != round.LocalDate)
        && RoundOn(before, round.LocalDate) != round;

    // 確定した回（始まる前を含む）は，確定したとおりに行うので，その日の回を変える・AI 用の印を足すのは，効かない．
    // 確定した回は 2 つあることがある（夜をまたぐ時刻や，長い締め切り）ので，全部を見る．
    private static bool MissesConfirmedRound(
        LockSettings? before, LockSettings after, LockState state, DateTimeOffset nowUtc)
    {
        var confirmed = LockConfirmation.Unfinished(state, nowUtc).ToList();
        return confirmed.Count > 0
            && (confirmed.Any(round => RoundOn(before, round.LocalDate) != RoundOn(after, round.LocalDate))
                || after.AiGames.Except(before?.AiGames ?? [], GameKeyComparer.Instance).Any());
    }

    private static LockRound? RoundOn(LockSettings? settings, DateOnly date) =>
        settings is null ? null : LockSchedule.RoundOn(settings, date);
}
