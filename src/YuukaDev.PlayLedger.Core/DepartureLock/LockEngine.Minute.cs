namespace YuukaDev.PlayLedger.Core.DepartureLock;

public static partial class LockEngine
{
    /// <summary>
    /// 「1 分」: 戻せる行（<see cref="MinuteRows"/>）があるときだけ効く．戻す行を持つ回の全部から 1 回ずつ引いて，
    /// 行を戻し，台帳は「1 分の最中」にする．
    /// </summary>
    private static void UseMinute(Draft draft, LockInput input)
    {
        var rows = MinuteRows(draft, input.FullySuspended);
        var charged = rows.SelectMany(draft.HoldersOf).Select(round => round.Id).Distinct().ToList();
        var ends = input.NowUtc + LockDefaults.MinuteLength;
        foreach (var id in charged)
        {
            draft.UpdateRound(id, round => round with { MinutesUsed = round.MinutesUsed + 1, MinuteEndsUtc = ends });
        }

        foreach (var entry in rows)
        {
            draft.Touched.Add(entry.Process);
            var count = CountHeld(entry, input.FullySuspended);
            draft.Replace(entry, entry with { SuspendCount = count, Stage = LedgerStage.MinuteGrace });
            draft.Operations.Add(new LockOperation.Resume(entry.Process, entry.Group, entry.DisplayName, count));
        }
    }

    /// <summary>
    /// 「1 分」で戻す行: 「止めた」行のうち，持ち主の回があって，その全部に回数の残りがあるもの．
    /// 「1 分」は全体で 1 つなので，続いている回のどれかが最中なら，ない．
    /// </summary>
    private static List<LedgerEntry> MinuteRows(Draft draft, IReadOnlySet<ProcessIdentity>? fullySuspended)
    {
        if (draft.ActiveRounds.Any(round => round.MinuteEndsUtc is not null))
        {
            return [];
        }

        return [.. draft.Ledger.Where(entry => IsStopped(entry, fullySuspended) && HasMinuteLeft(draft.HoldersOf(entry)))];
    }

    /// <summary>この持ち主の行は，「1 分」の回数が足りるか: 持ち主の回があって，その全部に残りがある．</summary>
    private static bool HasMinuteLeft(IReadOnlyList<ConfirmedRound> holders) =>
        holders.Count > 0 && holders.All(round => round.MinutesUsed < LockDefaults.MinuteCount);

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

        // この「1 分」で引いた回の全部に，1 回ずつ戻す．
        foreach (var id in draft.Rounds.Where(round => round.MinuteEndsUtc == minuteEndsUtc).Select(round => round.Id).ToList())
        {
            draft.UpdateRound(id, round => round with { MinutesUsed = round.MinutesUsed - 1, MinuteEndsUtc = null });
        }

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
