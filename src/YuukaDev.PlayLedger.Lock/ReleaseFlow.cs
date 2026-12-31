using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Detection;
using YuukaDev.PlayLedger.Core.Localization;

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

    /// <summary>宣言の回が続いているので，何も戻さなかった（止める役は応えた）．</summary>
    HeldByDeclared,
}

/// <summary>
/// 非常口の流れ: 確定した曜日の回が終わっていなければ待つ → 依頼を置く → 止める役の応えを待つ → 戻し終わるのを確かめる．
/// 応えがなければ自分で戻す．止めているゲームが全部，宣言の回のものなら，止める役が応えた時点で終わる
/// （何も戻らない）．窓やプロセスに触る所は，呼ぶ側が渡す．
/// </summary>
/// <param name="loadState">状態のファイルを読む．</param>
/// <param name="writeRequest">依頼を置く．置けなければ false．</param>
/// <param name="waitOrCancel">確定した曜日の回を外す前に待つ（窓）．やめたら false．</param>
/// <param name="waitForStopper">止める役が依頼を取り込むのを，渡した時間まで待つ．取り込まれたら true．</param>
/// <param name="takeOver">依頼の ID で，自分で戻す．戻し切れたら true．</param>
/// <param name="time">時計．</param>
/// <param name="sleep">戻し終わるのを待つときの眠り方（テストで差し替える）．省けば <see cref="Thread.Sleep(TimeSpan)"/>．</param>
internal sealed class ReleaseFlow(
    Func<LockStateRead> loadState,
    Func<LockRequest, bool> writeRequest,
    Func<ConfirmedRound, bool> waitOrCancel,
    Func<TimeSpan, bool> waitForStopper,
    Func<string, bool> takeOver,
    TimeProvider time,
    Action<TimeSpan>? sleep = null)
{
    /// <summary>止める役の exe の名前．非常口は，この名前の exe だけを，固まった止める役とみなす．</summary>
    private const string StopperExeName = "YuukaDev.PlayLedger.Lock.exe";

    private readonly Action<TimeSpan> _sleep = sleep ?? Thread.Sleep;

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
            // 宣言の回が持つ行は戻らないので，戻し終わりは待たない．
            if (step == ReleaseStep.HeldByDeclared)
            {
                return ReleaseOutcome.HeldByDeclared;
            }

            // 取り込まれただけでは，戻ったとは限らない．戻らなくても，止める役は応えているので，自分では戻さない．
            return WaitUntilResumed() ? ReleaseOutcome.HandledByStopper : ReleaseOutcome.Failed;
        }

        return takeOver(request.Id) ? ReleaseOutcome.TakenOver : ReleaseOutcome.Failed;
    }

    /// <summary>
    /// 非常口が終わらせる相手: 自分ではなく，自分と同じ場所の exe（大文字小文字と区切りの違いは同じと見る）で動くプロセス．
    /// exe の場所を読めないものは入れない．自分の exe が止める役の名前でなければ（dotnet.exe で起こしたときなど），何も終わらせない．
    /// </summary>
    /// <param name="processes">プロセスの PID と，exe の場所（読めなければ null）．</param>
    /// <param name="ownPid">自分の PID．</param>
    /// <param name="ownExePath">自分の exe の場所．</param>
    /// <returns>終わらせるプロセスの PID．</returns>
    public static IReadOnlyList<int> OtherStoppers(
        IEnumerable<(int Pid, string? ExePath)> processes, int ownPid, string? ownExePath)
    {
        if (ownExePath is null
            || !string.Equals(Path.GetFileName(ownExePath), StopperExeName, StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        return
        [
            .. processes
                .Where(process => process.Pid != ownPid && process.ExePath is { } path && PathNormalizer.IsSamePlace(path, ownExePath))
                .Select(process => process.Pid),
        ];
    }

    // 持ち主のいない行がなくなり（宣言の回が持つ行は，止めたままでよい），台帳を読めなかった印もなくなるのを，少しずつ待つ
    // （止める役は，戻す前を書いて，戻して，消して，保存する）．
    private bool WaitUntilResumed()
    {
        var started = time.GetTimestamp();
        while (true)
        {
            if (loadState() is LockStateRead.Loaded { State: { LedgerUnreadable: false } state }
                && LockHolds.FreeRows(state, time.GetUtcNow()).Count == 0)
            {
                return true;
            }

            if (time.GetElapsedTime(started) >= LockDefaults.ResumeConfirmWait)
            {
                return false;
            }

            _sleep(LockDefaults.ResumeConfirmInterval);
        }
    }

    /// <summary>結果を利用者に伝える文言のキー．</summary>
    public static string MessageKey(ReleaseOutcome outcome) => outcome switch
    {
        ReleaseOutcome.NothingToDo => "lock.release.nothing",
        ReleaseOutcome.Cancelled => "lock.release.cancelled",
        ReleaseOutcome.HandledByStopper or ReleaseOutcome.TakenOver => "lock.release.done",
        ReleaseOutcome.HeldByDeclared => "lock.release.heldByDeclared",
        _ => "lock.release.failed",
    };

    /// <summary>
    /// 結果の文のあとに足す 1 行（<see cref="LockDialogModel.DeclaredNote"/>）．足すのは，止める役が戻したときだけ
    /// （自分で戻したときは，宣言の回の相手も戻っている）．なければ空．
    /// </summary>
    public static string ResultNote(ReleaseOutcome outcome, LockStateRead read, DateTimeOffset nowUtc, Localizer text) =>
        outcome == ReleaseOutcome.HandledByStopper ? LockDialogModel.DeclaredNote(read, nowUtc, text) : string.Empty;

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
