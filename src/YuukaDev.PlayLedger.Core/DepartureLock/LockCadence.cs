namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>次の周期までの間隔と，次の周期に調べるもの．</summary>
/// <param name="Interval">次の周期まで待つ時間．</param>
/// <param name="ListProcesses">プロセスの一覧を取るか．</param>
/// <param name="CheckThreads">台帳と確かめの予定のプロセスの，全スレッドが止まっているかを調べるか．</param>
public sealed record Cadence(TimeSpan Interval, bool ListProcesses, bool CheckThreads);

/// <summary>見張りの間隔と，調べるものを決める．全スレッドを調べる周期は，必ず一覧も取る．</summary>
public static class LockCadence
{
    /// <summary>状態と時刻から，次の周期の間隔と調べるものを決める．</summary>
    /// <param name="state">止める役の状態．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    /// <param name="lastThreadCheckUtc">最後に全スレッドを調べた時刻．まだなら null．</param>
    public static Cadence For(LockState state, DateTimeOffset nowUtc, DateTimeOffset? lastThreadCheckUtc)
    {
        var watched = state.Ledger.Count > 0 || state.ResumeChecks.Count > 0;
        var rounds = state.Rounds.Where(round => !round.Released && round.EndUtc > nowUtc).ToList();
        var weekly = rounds.Where(round => round.Kind == RoundKind.Weekly).ToList();
        var (interval, list) =
            weekly.Any(round => nowUtc >= round.StartUtc - LockDefaults.RoundWatchLead) ? (LockDefaults.RoundInterval, true)
            : weekly.Any(round => nowUtc >= round.StartUtc - LockDefaults.NearWatchLead) ? (LockDefaults.NearInterval, true)
            : (LockDefaults.IdleInterval, watched);

        // 宣言の回は，始まる前の見張りがない．続いている間は，曜日の回の短い間隔が当たらなければ，1 秒ごと．
        if (rounds.Any(round => round.Kind == RoundKind.Declared && round.StartUtc <= nowUtc))
        {
            interval = interval < LockDefaults.DeclaredInterval ? interval : LockDefaults.DeclaredInterval;
            list = true;
        }

        var checkThreads = watched
            && (lastThreadCheckUtc is not { } last
                || nowUtc - last >= LockDefaults.ThreadCheckInterval
                || NeedsEveryTick(state, rounds, nowUtc));
        return new Cadence(interval, list, checkThreads);
    }

    /// <summary>
    /// 全スレッドを毎周期調べるか: 確かめの予定の時刻が来ている，「1 分」を始めたばかり（ほかのアプリも止めていないかを確かめる），
    /// 「1 分」が終わった（ほかのアプリが止めているものを見分ける），排他の全画面が外れるのを待っている（外れた周期に
    /// 止め直せるように），のいずれか．
    /// </summary>
    private static bool NeedsEveryTick(LockState state, IReadOnlyList<ConfirmedRound> rounds, DateTimeOffset nowUtc) =>
        state.ResumeChecks.Any(check => check.CheckAtUtc <= nowUtc)
        || state.Rounds.Any(round => !round.Released && round.MinuteEndsUtc <= nowUtc)
        || rounds.Any(round => round.BlockedSinceUtc is not null
            || (round.MinuteEndsUtc is { } ends
                && nowUtc - (ends - LockDefaults.MinuteLength) < LockDefaults.MinuteOtherHolderLimit));
}
