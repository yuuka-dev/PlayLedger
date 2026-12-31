using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

public static partial class LockEngine
{
    /// <summary>台帳を，実際のプロセスに突き合わせる．この周期の命令で扱ったものは，そのままにする．</summary>
    private static void Reconcile(Draft draft, LockInput input)
    {
        DropGoneRows(draft, input, MinuteGoesOn(draft, input));
        ResumeAntiCheatGames(draft, input);
        ReconcileMinute(draft, input);

        foreach (var entry in draft.Ledger.Where(entry => !draft.Touched.Contains(entry.Process)).ToList())
        {
            ReconcileEntry(draft, input, entry);
        }
    }

    /// <summary>この周期の一覧で，もうないと分かったプロセスか（開始の時刻も比べる）．一覧を取らなかった周期は false．</summary>
    private static bool IsGone(LockInput input, ProcessIdentity process) => input.Alive?.Contains(process) == false;

    /// <summary>
    /// 終わったプロセスの行を消す．ただし，組が動いていたことを覚えておく間は残す（忘れると，そのゲームが起こした子が，
    /// 起動の終了の相手になる）: 「1 分」が続いている間の「1 分の最中」の行と，排他の全画面で止めるのを待っている間の，
    /// 台帳にない「止める」プロセスがいる組の行．残す行は，どの道でも操作が出ないように，回数 0 の「1 分の最中」にする．
    /// </summary>
    private static void DropGoneRows(Draft draft, LockInput input, bool minuteGoesOn)
    {
        foreach (var entry in draft.Ledger
                     .Where(entry => !draft.Touched.Contains(entry.Process) && IsGone(input, entry.Process))
                     .ToList())
        {
            if ((minuteGoesOn && entry.Stage == LedgerStage.MinuteGrace)
                || (input.ExclusiveFullscreen && HasProcessWaitingToStop(draft, input, entry.Group)))
            {
                draft.Replace(entry, entry with { Stage = LedgerStage.MinuteGrace, SuspendCount = 0 });
            }
            else
            {
                draft.Ledger.Remove(entry);
            }
        }
    }

    /// <summary>回の最中に，その組に，止める対象なのに台帳にないプロセスがあるか．</summary>
    private static bool HasProcessWaitingToStop(Draft draft, LockInput input, GameKey group)
    {
        var active = draft.ActiveRounds;
        return input.Targets is { } targets
            && Living(active, targets).Any(target => GameKeyComparer.Instance.Equals(target.Group, group)
                && CandidatesFor(active, target).Count > 0
                && draft.Ledger.All(entry => entry.Process != target.Identity));
    }

    /// <summary>
    /// 台帳の組に，アンチチートの印が見つかったら，印を見つけた種類の回は触らないと決めて，持ち主がいなくなった分を戻す．
    /// </summary>
    private static void ResumeAntiCheatGames(Draft draft, LockInput input)
    {
        if (input.Targets is not { } targets)
        {
            return;
        }

        var weekly = targets
            .Where(target => target.Verdict == TargetVerdict.AntiCheat)
            .Select(target => target.Group)
            .ToHashSet(GameKeyComparer.Instance);
        var declared = targets
            .Where(target => target.DeclaredVerdict == TargetVerdict.AntiCheat)
            .Select(target => target.Group)
            .ToHashSet(GameKeyComparer.Instance);
        bool ToResume(LedgerEntry entry) => entry.Stage != LedgerStage.BeforeResume && !IsGone(input, entry.Process);
        var stopped = draft.Ledger
            .Where(entry => ToResume(entry) && !draft.Touched.Contains(entry.Process)
                && (weekly.Contains(entry.Group) || declared.Contains(entry.Group)))
            .DistinctBy(entry => entry.Group, GameKeyComparer.Instance)
            .ToList();
        foreach (var first in stopped)
        {
            bool SameGroup(LedgerEntry entry) => GameKeyComparer.Instance.Equals(entry.Group, first.Group);
            bool Found(ConfirmedRound round) =>
                (round.Kind == RoundKind.Declared ? declared : weekly).Contains(first.Group);
            var already = draft.ActiveRounds.Any(round => Found(round) && LockHolds.IsHandedOff(round, first.Group));
            var handedOff = draft.HandOff(first.Group, HandsOffReason.AntiCheat, Found);
            var held = draft.Ledger.Any(entry => ToResume(entry) && SameGroup(entry) && draft.IsHeld(entry));
            Restore(draft, input.FullySuspended, entry => ToResume(entry) && SameGroup(entry) && !draft.IsHeld(entry));

            // 回の外で戻したときも知らせる．
            if (handedOff || (!already && !held))
            {
                draft.NoticeSkipped(first.Group, first.DisplayName, HandsOffReason.AntiCheat);
            }
        }
    }

    /// <summary>
    /// 台帳の 1 件を，実際の様子に合わせる．全スレッドを調べなかった周期は，止まっているかどうかが分からないので，そのままにする．
    /// 「1 分の最中」のものは，ここでは扱わない（<see cref="ReconcileMinute"/>）．
    /// </summary>
    private static void ReconcileEntry(Draft draft, LockInput input, LedgerEntry entry)
    {
        if (input.FullySuspended is not { } suspended)
        {
            return;
        }

        var stopped = suspended.Contains(entry.Process);
        switch (entry.Stage)
        {
            case LedgerStage.BeforeSuspend when stopped:
                draft.Replace(entry, entry with { SuspendCount = entry.SuspendCount + 1, Stage = LedgerStage.Suspended });
                break;

            case LedgerStage.BeforeSuspend or LedgerStage.Suspended when !stopped:
                if (!draft.IsHeld(entry))
                {
                    // 持ち主がいないのに動いていれば，利用者かほかのアプリが戻した．
                    draft.Ledger.Remove(entry);
                }
                else if (CanSuspendAgain(draft, input, entry))
                {
                    if (input.ExclusiveFullscreen)
                    {
                        // 排他の全画面の間は止め直さない．段階はそのままにして，外れるのを待つ．
                        draft.WaitingToSuspendAgain = true;
                    }
                    else
                    {
                        draft.Replace(entry, entry with { Stage = LedgerStage.BeforeSuspend });
                        draft.Operations.Add(new LockOperation.Suspend(entry.Process, entry.Group, entry.DisplayName));
                    }
                }

                break;

            case LedgerStage.BeforeResume when stopped:
                draft.Operations.Add(new LockOperation.Resume(entry.Process, entry.Group, entry.DisplayName, entry.SuspendCount));
                break;

            case LedgerStage.BeforeResume:
                draft.Ledger.Remove(entry);
                break;
        }
    }

    /// <summary>
    /// 動いているのを見つけたものを，止め直してよいか．「1 分」の最中でも，PC の終了の合図のあとでもなく，
    /// 回数が上限に達していないこと．また，この周期の一覧で，持ち主の回のどれかが「止める」と見るゲームであること
    /// （印の調べが済んでいないゲームや，触らないゲームのプロセスは，止める権限で開かない）．
    /// </summary>
    private static bool CanSuspendAgain(Draft draft, LockInput input, LedgerEntry entry)
    {
        var holders = draft.HoldersOf(entry);
        return !input.SuspendPaused
            && !draft.InMinute
            && entry.SuspendCount < LockDefaults.MaxSuspendCount
            && input.Targets?.Any(target =>
                target.Identity == entry.Process && holders.Any(round => Stops(round, target))) == true;
    }
}
