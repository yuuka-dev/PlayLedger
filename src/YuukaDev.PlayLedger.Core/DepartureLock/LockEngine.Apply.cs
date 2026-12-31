using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

public static partial class LockEngine
{
    /// <summary>
    /// 操作の結果を，状態に反映する．止められなかった組，終了させられなかった組は，この回は触らないと決めて，
    /// その組で止めた分を戻す操作を返す（呼ぶ側は，操作が空になるまで，実行と Apply を繰り返す）．
    /// </summary>
    /// <param name="state">操作の前の状態（<see cref="Decide"/> か，前の Apply が返したもの）．</param>
    /// <param name="results">操作の結果．行わなかった操作は入れない．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    /// <param name="previous">
    /// 直前の決定の様子．排他の全画面で止めるのを待っているゲームと，終わったゲームは，一覧がないと分からないので，
    /// ここから引き継ぐ（待っているゲームは出し，出さなかった終わったゲームは出さない）．
    /// </param>
    public static LockDecision Apply(
        LockState state, IReadOnlyList<OperationResult> results, DateTimeOffset nowUtc, LockView? previous = null)
    {
        var draft = new Draft(state, nowUtc);
        var failed = new List<LockOperation>();

        // 同じまとまりの中の，できた分ともうない分を先に反映してから，止められなかった組を巻き戻す．
        foreach (var (operation, outcome) in results)
        {
            if (operation is LockOperation.Suspend or LockOperation.Terminate && outcome == OperationOutcome.Failed)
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

        // 操作の前の台帳になかった組は，排他の全画面で待っていたもの．
        var carried = previous?.Games
            .Where(game => !state.Ledger.Any(entry => GameKeyComparer.Instance.Equals(entry.Group, game.Group)))
            .ToList() ?? [];
        var waiting = carried.Count == 0 ? WaitingGames.None : new WaitingGames(carried, Holding.Of(previous!));
        return draft.Finish(waiting, exit: false, entry => WasHidden(previous, entry));
    }

    /// <summary>できた操作と，相手がもうなかった操作を，台帳に反映する．戻せなかった分は，そのままにする．</summary>
    private static void Reflect(Draft draft, LockOperation operation, OperationOutcome outcome)
    {
        // 終了させた（もう終わっていた）プロセスは，一覧に残っていても数えない．終了させたものは，台帳にない．
        if (operation is LockOperation.Terminate)
        {
            draft.MarkDead(operation.Process);
            return;
        }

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

    /// <summary>
    /// 組は，全部か，なしか: 止められない（終了させられない）プロセスがあった組は，止めた分を戻して，続いている回の全部が
    /// 触らない．
    /// </summary>
    private static void RollBack(Draft draft, LockOperation failed)
    {
        Restore(draft, fullySuspended: null, entry => GameKeyComparer.Instance.Equals(entry.Group, failed.Group));
        var already = draft.IsHandedOffByAny(failed.Group);
        if (draft.HandOff(failed.Group, HandsOffReason.OpenFailed, _ => true) || !already)
        {
            draft.NoticeSkipped(failed.Group, failed.DisplayName, HandsOffReason.OpenFailed);
        }
    }
}
