namespace YuukaDev.PlayLedger.Core.DepartureLock;

public static partial class LockEngine
{
    /// <summary>
    /// 「1 分」: 使える条件がそろっているときだけ効く．回数を先に数えて，止めたゲームを全部戻し，台帳は「1 分の最中」にする．
    /// </summary>
    private static void UseMinute(Draft draft, LockInput input)
    {
        if (draft.ActiveRounds.FirstOrDefault() is not { } round || !CanUseMinute(draft, round, input.FullySuspended))
        {
            return;
        }

        draft.UpdateRound(round.Id, active => active with
        {
            MinutesUsed = active.MinutesUsed + 1,
            MinuteEndsUtc = input.NowUtc + LockDefaults.MinuteLength,
        });
        foreach (var entry in draft.Ledger.Where(entry => IsStopped(entry, input.FullySuspended)).ToList())
        {
            draft.Touched.Add(entry.Process);
            var count = CountHeld(entry, input.FullySuspended);
            draft.Replace(entry, entry with { SuspendCount = count, Stage = LedgerStage.MinuteGrace });
            draft.Operations.Add(new LockOperation.Resume(entry.Process, entry.Group, entry.DisplayName, count));
        }
    }

    /// <summary>「1 分」を使えるか: 回数の残りがあり，最中でなく，止めたゲームがある（回の最中の回で呼ぶ）．</summary>
    private static bool CanUseMinute(Draft draft, ConfirmedRound active, IReadOnlySet<ProcessIdentity>? fullySuspended) =>
        active.MinutesUsed < LockDefaults.MinuteCount
        && active.MinuteEndsUtc is null
        && draft.Ledger.Any(entry => IsStopped(entry, fullySuspended));

    /// <summary>台帳で「止めた」もの（「止める前」のまま落ちて，実際には全部止まっていたものを含む）．</summary>
    private static bool IsStopped(LedgerEntry entry, IReadOnlySet<ProcessIdentity>? fullySuspended) =>
        entry.Stage == LedgerStage.Suspended
        || (entry.Stage == LedgerStage.BeforeSuspend && fullySuspended?.Contains(entry.Process) == true);

    /// <summary>「1 分」が続いているか（終わりの扱いを，PC の終了の合図のあとで次の周期へ送っている間を含む）．</summary>
    private static bool MinuteGoesOn(Draft draft, LockInput input) =>
        draft.Rounds.Any(round => !round.Released
            && round.MinuteEndsUtc is { } ends && (ends > input.NowUtc || input.SuspendPaused));

    /// <summary>
    /// 「1 分」の続き．最中は，戻したのに止まったままのものがないかを確かめる．終わったら，回の最中は止め直し，
    /// 回の外は台帳から消す（回が終わったあとは，止め直さない）．PC の終了の合図のあとは，終わりの扱いを次の周期へ送る．
    /// </summary>
    private static void ReconcileMinute(Draft draft, LockInput input)
    {
        var now = input.NowUtc;
        if (draft.ActiveRounds.FirstOrDefault(round => round.MinuteEndsUtc > now) is { MinuteEndsUtc: { } ends })
        {
            CheckOtherHolders(draft, input, ends);
            return;
        }

        if (input.SuspendPaused)
        {
            return;
        }

        foreach (var round in draft.Rounds.Where(round => round.MinuteEndsUtc <= now).ToList())
        {
            draft.UpdateRound(round.Id, current => current with { MinuteEndsUtc = null });
        }

        // 回が終わっていても，「1 分」が終わるまでは，そのままにする．
        if (draft.Rounds.Any(round => !round.Released && round.MinuteEndsUtc > now))
        {
            return;
        }

        EndMinute(draft, input);
    }

    /// <summary>
    /// 「1 分」を始めて少しの間に，戻したのに全部止まったままのものがあれば，ほかのアプリも止めている．
    /// 知らせて，この「1 分」は数えずに，止め直す．
    /// </summary>
    private static void CheckOtherHolders(Draft draft, LockInput input, DateTimeOffset minuteEndsUtc)
    {
        var elapsed = input.NowUtc - (minuteEndsUtc - LockDefaults.MinuteLength);
        if (input.SuspendPaused
            || elapsed < LockDefaults.OtherHolderDelay
            || elapsed >= LockDefaults.MinuteOtherHolderLimit
            || input.FullySuspended is not { } suspended)
        {
            return;
        }

        var names = MinuteEntries(draft, input)
            .Where(entry => suspended.Contains(entry.Process))
            .Select(entry => entry.DisplayName)
            .Distinct()
            .ToList();
        if (names.Count == 0)
        {
            return;
        }

        draft.Notices.AddRange(names.Select(name => new LockNotice.OtherHolder(name)));
        draft.UpdateActiveRounds(active => active.MinuteEndsUtc == minuteEndsUtc
            ? active with { MinutesUsed = active.MinutesUsed - 1, MinuteEndsUtc = null }
            : active);
        EndMinute(draft, input);
    }

    /// <summary>
    /// 「1 分の最中」だったものの扱いを決める．持ち主のいる行は「止める前」にして，止め直す（排他の全画面の間は，
    /// 出さずに外れるのを待つ）．持ち主のいない行は，台帳から消す（戻せていなかった分は，「戻す前」にする）．
    /// ほかのアプリが止めていて，いまは止め直せないものは，自分が止めた分がないので，台帳から消す
    /// （残すと，あとの突き合わせで自分が止めたとみなしてしまう．止め直せるようになれば，新しく止めるものとして止める）．
    /// </summary>
    private static void EndMinute(Draft draft, LockInput input)
    {
        // 終わったプロセスの行は，操作を出さずに消すか，残す（ほかのアプリの確かめで終えるときは，まだ残っている）．
        DropGoneRows(draft, input, minuteGoesOn: false);

        foreach (var entry in MinuteEntries(draft, input))
        {
            if (!draft.IsHeld(entry))
            {
                LetGo(draft, entry);
                continue;
            }

            draft.Touched.Add(entry.Process);
            var waiting = entry with { Stage = LedgerStage.BeforeSuspend };
            var suspendable = CanSuspendAgain(draft, input, waiting);
            var heldByOthers = entry.SuspendCount == 0 && input.FullySuspended?.Contains(entry.Process) == true;
            if (heldByOthers && (!suspendable || input.ExclusiveFullscreen))
            {
                draft.Ledger.Remove(entry);
                continue;
            }

            draft.Replace(entry, waiting);
            if (!suspendable)
            {
                continue;
            }

            if (input.ExclusiveFullscreen)
            {
                draft.WaitingToSuspendAgain = true;
            }
            else
            {
                draft.Operations.Add(new LockOperation.Suspend(entry.Process, entry.Group, entry.DisplayName));
            }
        }
    }

    /// <summary>持ち主のいない「1 分の最中」の行は，止め直さない．</summary>
    private static void LetGo(Draft draft, LedgerEntry entry)
    {
        if (entry.SuspendCount <= 0)
        {
            draft.Ledger.Remove(entry);
        }
        else
        {
            // 戻せていなかった分は，忘れないように「戻す前」にする（このあとの突き合わせで戻す）．
            draft.Replace(entry, entry with { Stage = LedgerStage.BeforeResume });
        }
    }

    /// <summary>この周期の命令で扱っていない，まだあるプロセスの「1 分の最中」の台帳．</summary>
    private static List<LedgerEntry> MinuteEntries(Draft draft, LockInput input) =>
        [.. draft.Ledger.Where(entry => entry.Stage == LedgerStage.MinuteGrace && !draft.Touched.Contains(entry.Process)
            && !IsGone(input, entry.Process))];
}
