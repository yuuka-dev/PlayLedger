namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>非常口がすること．</summary>
public enum ReleaseStep
{
    /// <summary>することがない（止めているゲームも，外す回もない）．</summary>
    Nothing,

    /// <summary>確定した回が終わっていないので，待ってから外す．</summary>
    WaitThenRelease,

    /// <summary>待たずに戻す（終わっていない回がない）．</summary>
    ReleaseNow,
}

/// <summary>状態から，非常口がすることを決める．</summary>
public static class ReleasePlan
{
    /// <summary>
    /// 状態がなければ何もしない．読めなければ待たずに戻す．終わっていない回（外していない．始まる前を含む）があれば，
    /// 待ってから外す．なければ，台帳が空でないか，台帳を読めなかった印があるときだけ，待たずに戻す．
    /// </summary>
    /// <param name="state">状態のファイルを読んだ結果．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    /// <returns>することと，待つときに窓に出す回．</returns>
    public static (ReleaseStep Step, ConfirmedRound? Round) For(LockStateRead state, DateTimeOffset nowUtc) => state switch
    {
        LockStateRead.Broken => (ReleaseStep.ReleaseNow, null),
        LockStateRead.Loaded { State: var loaded } => For(loaded, nowUtc),
        _ => (ReleaseStep.Nothing, null),
    };

    private static (ReleaseStep Step, ConfirmedRound? Round) For(LockState state, DateTimeOffset nowUtc)
    {
        if (LockConfirmation.Current(state, nowUtc) is { } round)
        {
            return (ReleaseStep.WaitThenRelease, round);
        }

        return state.Ledger.Count > 0 || state.LedgerUnreadable
            ? (ReleaseStep.ReleaseNow, null)
            : (ReleaseStep.Nothing, null);
    }
}
