using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.DepartureLock;

/// <summary>非常口の結果．</summary>
internal enum ReleaseOutcome
{
    /// <summary>することがなかった．</summary>
    NothingToDo,

    /// <summary>利用者がやめた．</summary>
    Cancelled,

    /// <summary>止める役が，依頼を取り込んだ．</summary>
    HandledByStopper,

    /// <summary>止める役の代わりに，自分で戻した．</summary>
    TakenOver,

    /// <summary>戻せなかった．</summary>
    Failed,
}

/// <summary>
/// 非常口の流れ: 確定した回が終わっていなければ待つ → 依頼を置く → 止める役の応えを待つ → 応えがなければ自分で戻す．
/// 窓やプロセスに触る所は，呼ぶ側が渡す．
/// </summary>
/// <param name="loadState">状態のファイルを読む．</param>
/// <param name="writeRequest">依頼を置く．置けなければ false．</param>
/// <param name="waitOrCancel">確定した回を外す前に待つ（窓）．やめたら false．</param>
/// <param name="waitForStopper">止める役が依頼を取り込むのを，渡した時間まで待つ．取り込まれたら true．</param>
/// <param name="takeOver">依頼の ID で，自分で戻す．戻し切れたら true．</param>
/// <param name="time">時計．</param>
internal sealed class ReleaseFlow(
    Func<LockStateRead> loadState,
    Func<LockRequest, bool> writeRequest,
    Func<ConfirmedRound, bool> waitOrCancel,
    Func<TimeSpan, bool> waitForStopper,
    Func<string, bool> takeOver,
    TimeProvider time)
{
    /// <summary>非常口を通す．</summary>
    public ReleaseOutcome Run()
    {
        var (step, round) = ReleasePlan.For(loadState(), time.GetUtcNow());
        if (step == ReleaseStep.Nothing)
        {
            return ReleaseOutcome.NothingToDo;
        }

        if (step == ReleaseStep.WaitThenRelease && !waitOrCancel(round!))
        {
            return ReleaseOutcome.Cancelled;
        }

        // 依頼は，待ったあとの時刻で作る（止める役は，古い依頼を取り込まない）．
        var request = new LockRequest(Guid.NewGuid().ToString("N"), LockRequestKind.Release, time.GetUtcNow());
        if (writeRequest(request) && waitForStopper(LockDefaults.RequestTimeout))
        {
            return ReleaseOutcome.HandledByStopper;
        }

        return takeOver(request.Id) ? ReleaseOutcome.TakenOver : ReleaseOutcome.Failed;
    }

    /// <summary>結果を利用者に伝える文言のキー．</summary>
    public static string MessageKey(ReleaseOutcome outcome) => outcome switch
    {
        ReleaseOutcome.NothingToDo => "lock.release.nothing",
        ReleaseOutcome.Cancelled => "lock.release.cancelled",
        ReleaseOutcome.HandledByStopper or ReleaseOutcome.TakenOver => "lock.release.done",
        _ => "lock.release.failed",
    };

    /// <summary>止める役が依頼を取り込む（状態の取り込み済みに ID が入る）のを，少しずつ待つ．時間内に取り込まれれば true．</summary>
    /// <param name="load">状態のファイルを読む．</param>
    /// <param name="requestId">依頼の ID．</param>
    /// <param name="timeout">待つ上限．</param>
    /// <param name="time">時間を測る．</param>
    /// <param name="sleep">眠る．</param>
    internal static bool WaitUntilHandled(
        Func<LockStateRead> load, string requestId, TimeSpan timeout, TimeProvider time, Action<TimeSpan> sleep)
    {
        var started = time.GetTimestamp();
        while (true)
        {
            if (load() is LockStateRead.Loaded loaded && loaded.State.HandledRequests.Contains(requestId))
            {
                return true;
            }

            if (time.GetElapsedTime(started) >= timeout)
            {
                return false;
            }

            sleep(LockDefaults.RequestPollInterval);
        }
    }
}
