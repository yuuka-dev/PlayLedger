using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

public static partial class LockEngine
{
    /// <summary>
    /// 操作の結果を，状態に反映する．止められなかった組があれば，その組で止めた分を戻す操作を返す
    /// （呼ぶ側は，操作が空になるまで，実行と Apply を繰り返す）．
    /// 様子には，排他の全画面で止めるのを待っているゲームの名前は入らない（<see cref="Decide"/> でしか分からない）．
    /// </summary>
    public static LockDecision Apply(LockState state, IReadOnlyList<OperationResult> results, DateTimeOffset nowUtc)
    {
        var draft = new Draft(state, nowUtc);
        var failed = new List<LockOperation>();

        // 同じまとまりの中の，できた分ともうない分を先に反映してから，止められなかった組を巻き戻す．
        foreach (var (operation, outcome) in results)
        {
            if (operation is LockOperation.Suspend && outcome == OperationOutcome.Failed)
            {
                failed.Add(operation);
            }
            else
            {
                Reflect(draft, operation, outcome);
            }
        }

        foreach (var operation in failed.DistinctBy(operation => operation.Group, GameKeyComparer.Instance))
        {
            RollBack(draft, operation);
        }

        return draft.Finish([], exit: false);
    }

    /// <summary>できた操作と，相手がもうなかった操作を，台帳に反映する．戻せなかった分は，そのままにする．</summary>
    private static void Reflect(Draft draft, LockOperation operation, OperationOutcome outcome)
    {
        // 台帳にないもの（台帳を読めなかったときの戻し）の結果は，捨てる．
        if (draft.Ledger.Find(entry => entry.Process == operation.Process) is not { } entry)
        {
            return;
        }

        switch (operation)
        {
            case LockOperation.Suspend when outcome == OperationOutcome.Done:
                draft.Replace(entry, entry with { SuspendCount = entry.SuspendCount + 1, Stage = LedgerStage.Suspended });
                break;

            case LockOperation.Suspend when outcome == OperationOutcome.Gone:
                draft.Ledger.Remove(entry);
                draft.MarkDead(entry.Process);
                break;

            case LockOperation.Resume when outcome == OperationOutcome.Done:
                // 「1 分」の最中の戻しは，あとで止め直すので，台帳に残す．
                if (entry.Stage == LedgerStage.BeforeResume)
                {
                    draft.Ledger.Remove(entry);
                }
                else
                {
                    draft.Replace(entry, entry with { SuspendCount = 0 });
                }

                break;

            case LockOperation.Resume when outcome == OperationOutcome.Gone:
                draft.Ledger.Remove(entry);
                break;
        }
    }

    /// <summary>組は，全部か，なしか: 止められないプロセスがあった組は，止めた分を戻して，この回は触らない．</summary>
    private static void RollBack(Draft draft, LockOperation failed)
    {
        Restore(draft, fullySuspended: null, entry => GameKeyComparer.Instance.Equals(entry.Group, failed.Group));
        if (draft.HandOff(failed.Group, HandsOffReason.OpenFailed))
        {
            draft.Notices.Add(new LockNotice.Skipped(failed.DisplayName, HandsOffReason.OpenFailed));
        }
    }
}
