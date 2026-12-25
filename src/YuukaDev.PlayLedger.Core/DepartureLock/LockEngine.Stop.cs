namespace YuukaDev.PlayLedger.Core.DepartureLock;

public static partial class LockEngine
{
    /// <summary>
    /// 回の最中に，まだ台帳にない「止める」ゲームを止める．排他の全画面の間は止めずに，外れるのを待つゲームを返す．
    /// </summary>
    private static IReadOnlyList<StoppedGame> StopNewGames(Draft draft, LockInput input)
    {
        if (draft.ActiveRound is not { } round || input.Targets is not { } targets)
        {
            return [];
        }

        var listed = targets.Where(target => !round.Dead.Contains(target.Identity)).ToList();
        HandOffMarkedGames(draft, listed);

        var recorded = draft.Ledger.Select(entry => entry.Process).ToHashSet();
        var found = listed
            .Where(target => target.Verdict == TargetVerdict.Stop && !draft.IsHandedOff(target.Group)
                && !recorded.Contains(target.Identity))
            .ToList();

        if (found.Count == 0 || !input.ExclusiveFullscreen)
        {
            draft.UpdateActiveRound(active => active with { BlockedSinceUtc = null, LastBeepUtc = null });
        }

        if (found.Count == 0)
        {
            return [];
        }

        if (input.ExclusiveFullscreen)
        {
            // 排他の全画面のまま止めると，画面が固まったまま戻れなくなる恐れがあるので，先にダイアログを出して待つ．
            WaitForFullscreen(draft);
            return [.. found.Select(target => new StoppedGame(target.Group, target.DisplayName))];
        }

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
