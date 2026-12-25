namespace YuukaDev.PlayLedger.Core.DepartureLock;

public static partial class LockEngine
{
    /// <summary>
    /// 回の最中に，まだ台帳にない「止める」ゲームを止める．排他の全画面の間は，新しく止めることも止め直すこともせずに，
    /// 外れるのを待つ．返すのは，外れるのを待つ新しいゲーム（止め直しを待つ分は，台帳にある）．
    /// </summary>
    private static IReadOnlyList<StoppedGame> StopNewGames(Draft draft, LockInput input)
    {
        if (draft.ActiveRound is null)
        {
            return [];
        }

        var found = FindGamesToStop(draft, input);

        if (input.ExclusiveFullscreen)
        {
            // 排他の全画面のまま止めると，画面が固まったまま戻れなくなる恐れがあるので，先にダイアログを出して待つ．
            if (found.Count > 0 || draft.WaitingToSuspendAgain || IsStillWaiting(draft, input))
            {
                WaitForFullscreen(draft);
            }
            else
            {
                StopWaiting(draft);
            }

            return [.. found.Select(target => new StoppedGame(target.Group, target.DisplayName))];
        }

        StopWaiting(draft);
        if (input.SuspendPaused)
        {
            return [];
        }

        foreach (var target in found)
        {
            draft.Ledger.Add(new LedgerEntry(
                target.Identity, target.Process.ExePath, target.Group, target.DisplayName, 0, LedgerStage.BeforeSuspend));
            draft.Operations.Add(new LockOperation.Suspend(target.Identity, target.Group, target.DisplayName));
        }

        return [];
    }

    /// <summary>一覧のうち，まだ台帳にない「止める」ゲーム．印がある組などは，先に，この回は触らないと決める．</summary>
    private static List<LockTarget> FindGamesToStop(Draft draft, LockInput input)
    {
        if (draft.ActiveRound is not { } round || input.Targets is not { } targets)
        {
            return [];
        }

        var listed = targets.Where(target => !round.Dead.Contains(target.Identity)).ToList();
        HandOffMarkedGames(draft, listed);

        var recorded = draft.Ledger.Select(entry => entry.Process).ToHashSet();
        return listed
            .Where(target => target.Verdict == TargetVerdict.Stop && !draft.IsHandedOff(target.Group)
                && !recorded.Contains(target.Identity))
            .ToList();
    }

    /// <summary>
    /// 一覧か全スレッドの調べがない周期は，止めたいものが残っているか分からないので，待っていた分は待ち続ける．
    /// </summary>
    private static bool IsStillWaiting(Draft draft, LockInput input) =>
        draft.ActiveRound?.BlockedSinceUtc is not null
        && (input.Targets is null
            || (input.FullySuspended is null
                && draft.Ledger.Any(entry => entry.Stage is LedgerStage.BeforeSuspend or LedgerStage.Suspended)));

    /// <summary>止めるのを待つのをやめる．</summary>
    private static void StopWaiting(Draft draft) =>
        draft.UpdateActiveRound(round => round with { BlockedSinceUtc = null, LastBeepUtc = null });

    /// <summary>印がある組と，印を調べられなかった組は，この回は触らないと決めて，そのとき 1 回だけ知らせる．</summary>
    private static void HandOffMarkedGames(Draft draft, IReadOnlyList<LockTarget> targets)
    {
        foreach (var target in targets)
        {
            HandsOffReason? reason = target.Verdict switch
            {
                TargetVerdict.AntiCheat => HandsOffReason.AntiCheat,
                TargetVerdict.MarkFailed => HandsOffReason.ScanFailed,
                _ => null,
            };
            if (reason is { } found && draft.HandOff(target.Group, found))
            {
                draft.Notices.Add(new LockNotice.Skipped(target.DisplayName, found));
            }
        }
    }

    /// <summary>排他の全画面で待ち始めた時刻を覚え，待っても外れない間は，間をあけて音を鳴らす．</summary>
    private static void WaitForFullscreen(Draft draft)
    {
        if (draft.ActiveRound is not { } round)
        {
            return;
        }

        var now = draft.NowUtc;
        var since = round.BlockedSinceUtc ?? now;
        var beep = now - since >= LockDefaults.ExclusiveWait
            && (round.LastBeepUtc is not { } last || now - last >= LockDefaults.BeepInterval);
        if (beep)
        {
            draft.Notices.Add(new LockNotice.Beep());
        }

        draft.UpdateActiveRound(active => active with { BlockedSinceUtc = since, LastBeepUtc = beep ? now : active.LastBeepUtc });
    }
}
