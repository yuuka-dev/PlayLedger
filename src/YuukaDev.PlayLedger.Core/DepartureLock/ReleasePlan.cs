namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>非常口がすること．</summary>
public enum ReleaseStep
{
    /// <summary>することがない（止めているゲームも，外す回もない）．</summary>
    Nothing,

    /// <summary>確定した曜日の回が終わっていないので，待ってから外す．</summary>
    WaitThenRelease,

    /// <summary>待たずに戻す（終わっていない曜日の回がない）．</summary>
    ReleaseNow,

    /// <summary>止めているゲームを，全部，宣言の回が持っている（戻せるのは，止める役が応えないときだけ）．</summary>
    HeldByDeclared,
}

/// <summary>状態から，非常口がすることを決める．</summary>
public static class ReleasePlan
{
    /// <summary>
    /// 状態がなければ何もしない．読めなければ待たずに戻す．終わっていない曜日の回（外していない．始まる前を含む）があれば，
    /// 待ってから外す（宣言の回は外せないので，待つ相手にしない）．なければ，持ち主のいない行があるか，
    /// 台帳を読めなかった印があるときは，待たずに戻す．台帳の行を全部，宣言の回が持っていれば，
    /// <see cref="ReleaseStep.HeldByDeclared"/>．行がなければ何もしない．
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
        if (LockConfirmation.CurrentWeekly(state, nowUtc) is { } round)
        {
            return (ReleaseStep.WaitThenRelease, round);
        }

        if (state.LedgerUnreadable || LockHolds.FreeRows(state, nowUtc).Count > 0)
        {
            return (ReleaseStep.ReleaseNow, null);
        }

        return (state.Ledger.Count > 0 ? ReleaseStep.HeldByDeclared : ReleaseStep.Nothing, null);
    }
}
