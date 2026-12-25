namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>回の確定（締め切り）．確定した回は，そのあと設定が変わっても，確定したとおりに行う．</summary>
public static class LockConfirmation
{
    /// <summary>終わってから，この時間を過ぎた回は，状態から捨てる．</summary>
    private static readonly TimeSpan KeepAfterEnd = TimeSpan.FromDays(2);

    /// <summary>
    /// 締め切りを過ぎた回を確定して足し，終わって 2 日を過ぎた回を捨てる．変わらなければ，同じものを返す．
    /// 同じ日付の回がもうあれば（終わった・外した，を含む），足さない（回は 1 日に 1 つまで）．
    /// </summary>
    public static LockState Apply(LockState state, LockSettings settings, UntouchedSet untouched, DateTimeOffset nowUtc)
    {
        var rounds = state.Rounds.Where(round => nowUtc - round.EndUtc <= KeepAfterEnd).ToList();
        var changed = rounds.Count != state.Rounds.Count;
        foreach (var upcoming in LockSchedule.Upcoming(settings, nowUtc))
        {
            if (nowUtc >= upcoming.StartUtc - settings.Cutoff && rounds.All(round => round.LocalDate != upcoming.LocalDate))
            {
                rounds.Add(Confirm(upcoming, untouched));
                changed = true;
            }
        }

        return changed ? state with { Rounds = rounds } : state;
    }

    /// <summary>
    /// 確定していて，外していなくて，終わっていない回の全部（始まる前を含む）．夜をまたぐ時刻や，長い締め切りでは，2 つになることがある．
    /// </summary>
    public static IEnumerable<ConfirmedRound> Unfinished(LockState state, DateTimeOffset nowUtc) =>
        state.Rounds.Where(round => !round.Released && round.EndUtc > nowUtc);

    /// <summary>いまの回: <see cref="Unfinished"/> のうち，始まりがいちばん早いもの（始まる前を含む）．</summary>
    public static ConfirmedRound? Current(LockState state, DateTimeOffset nowUtc) =>
        Unfinished(state, nowUtc).MinBy(round => round.StartUtc);

    /// <summary>その回で触らないゲーム．確定したときの写しと，いまの集合の両方にあるものだけ．</summary>
    public static UntouchedSet EffectiveUntouched(ConfirmedRound round, UntouchedSet current) =>
        round.Untouched.Intersect(current);

    private static ConfirmedRound Confirm(LockRound round, UntouchedSet untouched) => new(
        round.Id, round.LocalDate, round.StartUtc, round.EndUtc, untouched, [], [], [], 0, null, null, null, [], false);
}
