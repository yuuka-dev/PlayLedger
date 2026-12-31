using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

public static partial class LockEngine
{
    /// <summary>これから止めるプロセスと，その持ち主になれる回（始まりの早い順）．</summary>
    private sealed record Candidate(LockTarget Target, IReadOnlyList<ConfirmedRound> Rounds);

    /// <summary>この回が，このプロセスを「止める」と見るか．曜日の回と宣言の回で，見る扱いが違う．</summary>
    private static bool Stops(ConfirmedRound round, LockTarget target) => round.Kind == RoundKind.Declared
        ? target.DeclaredVerdict == TargetVerdict.Stop
        : target.Verdict == TargetVerdict.Stop;

    /// <summary>持ち主になれる回: 続いている回のうち，「止める」と見ていて，その組を手放していないもの．始まりの早い順．</summary>
    private static List<ConfirmedRound> CandidatesFor(IReadOnlyList<ConfirmedRound> active, LockTarget target) =>
        [.. active.Where(round => Stops(round, target) && !LockHolds.IsHandedOff(round, target.Group))];

    /// <summary>一覧のうち，続いている回のどれも「もう終わった」と覚えていないもの．</summary>
    private static List<LockTarget> Living(IReadOnlyList<ConfirmedRound> active, IReadOnlyList<LockTarget> targets) =>
        [.. targets.Where(target => !active.Any(round => round.Dead.Contains(target.Identity)))];

    /// <summary>
    /// もう台帳にあるプロセスに，足りない持ち主を足す（重ねて止めない）．この周期の命令で扱った行と，戻しかけの行は，そのままにする．
    /// </summary>
    private static void AddHolders(Draft draft, LockInput input)
    {
        if (input.Targets is not { } targets)
        {
            return;
        }

        var active = draft.ActiveRounds;
        foreach (var target in Living(active, targets))
        {
            var candidates = CandidatesFor(active, target).Select(round => round.Id).ToList();
            foreach (var entry in draft.Ledger
                         .Where(entry => entry.Process == target.Identity && entry.Stage != LedgerStage.BeforeResume
                             && !draft.Touched.Contains(entry.Process))
                         .ToList())
            {
                var missing = candidates.Where(id => !entry.Holders.Contains(id)).ToList();
                if (missing.Count > 0)
                {
                    draft.Replace(entry, entry with { Holders = [.. entry.Holders, .. missing] });
                }
            }
        }
    }

    /// <summary>
    /// 回の最中に，ロックの間に起動したゲームを終了させ，まだ台帳にない「止める」ゲームを止める．
    /// 排他の全画面の間は，新しく止めることも止め直すこともせずに，外れるのを待つ（終了はさせる）．
    /// 返すのは，外れるのを待つ新しいゲーム（止め直しを待つ分は，台帳にある）．
    /// </summary>
    private static WaitingGames StopNewGames(Draft draft, LockInput input)
    {
        if (draft.ActiveRounds.Count == 0)
        {
            return WaitingGames.None;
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

            return new WaitingGames(
                [.. found.Select(candidate => new StoppedGame(candidate.Target.Group, candidate.Target.DisplayName))],
                Holding.Of([.. found.SelectMany(candidate => candidate.Rounds)]));
        }

        StopWaiting(draft);
        if (input.SuspendPaused)
        {
            return WaitingGames.None;
        }

        foreach (var (target, rounds) in found)
        {
            draft.Ledger.Add(new LedgerEntry(
                target.Identity, target.Process.ExePath, target.Group, target.DisplayName, 0, LedgerStage.BeforeSuspend,
                [.. rounds.Select(round => round.Id)]));
            draft.Operations.Add(new LockOperation.Suspend(target.Identity, target.Group, target.DisplayName));
        }

        return WaitingGames.None;
    }

    /// <summary>
    /// 一覧のうち，これから止める，まだ台帳にない「止める」ゲーム．印がある組などは，先に，その回は触らないと決める．
    /// ロックの間に起動したゲームは，ここで終了させて返さない．「1 分」の最中は，新しく止めるものはない（終わりにまとめて止める）．
    /// </summary>
    private static List<Candidate> FindGamesToStop(Draft draft, LockInput input)
    {
        if (draft.ActiveRounds.Count == 0 || input.Targets is not { } targets)
        {
            return [];
        }

        var listed = Living(draft.ActiveRounds, targets);
        HandOffMarkedGames(draft, listed);

        // 手放した分を反映した回で，持ち主を決める．
        var active = draft.ActiveRounds;
        var recorded = draft.Ledger.Select(entry => entry.Process).ToHashSet();
        var found = listed
            .Where(target => !recorded.Contains(target.Identity))
            .Select(target => new Candidate(target, CandidatesFor(active, target)))
            .Where(candidate => candidate.Rounds.Count > 0)
            .ToList();
        var stoppable = TerminateLaunchedGames(draft, active, listed, found);
        return draft.InMinute ? [] : stoppable;
    }

    /// <summary>
    /// <paramref name="found"/> のうち，ロックの間に起動したゲームを終了させて，残りを返す．
    /// それまで動いていなかった組が，終了させる相手．動いていた組は，台帳にあるか（この周期で消えた行も含む），
    /// 新しくない「止める」プロセスがある組（触らないプロセスは数えない）．
    /// 「1 分」の最中でも，排他の全画面でも行う．終了させるものは，台帳に書かない．
    /// </summary>
    private static List<Candidate> TerminateLaunchedGames(
        Draft draft, IReadOnlyList<ConfirmedRound> active, IReadOnlyList<LockTarget> listed, IReadOnlyList<Candidate> found)
    {
        var running = draft.LedgerAtStart.Concat(draft.Ledger).Select(entry => entry.Group)
            .Concat(listed
                .Where(target => CandidatesFor(active, target) is { Count: > 0 } rounds && !IsFresh(target, rounds, draft.NowUtc))
                .Select(target => target.Group))
            .ToHashSet(GameKeyComparer.Instance);
        foreach (var game in found.Where(candidate => !running.Contains(candidate.Target.Group))
                     .GroupBy(candidate => candidate.Target.Group, GameKeyComparer.Instance))
        {
            foreach (var (target, _) in game)
            {
                draft.Operations.Add(new LockOperation.Terminate(target.Identity, target.Group, target.DisplayName));
            }

            var rounds = game.SelectMany(candidate => candidate.Rounds).ToList();
            draft.Notices.Add(new LockNotice.Terminated(
                game.First().Target.DisplayName, rounds.Max(round => round.EndUtc),
                rounds.All(round => round.Kind == RoundKind.Declared)));
        }

        return [.. found.Where(candidate => running.Contains(candidate.Target.Group))];
    }

    /// <summary>
    /// ロックの間の起動とみなす，新しいプロセスか: 持ち主になれる回のうち，いちばん早い始まり以後に作られて，
    /// 作られてから 30 秒以内．
    /// </summary>
    private static bool IsFresh(LockTarget target, IReadOnlyList<ConfirmedRound> rounds, DateTimeOffset nowUtc) =>
        target.Process.StartUtc >= rounds.Min(round => round.StartUtc)
        && nowUtc - target.Process.StartUtc <= LockDefaults.FreshLimit;

    /// <summary>
    /// 一覧か全スレッドの調べがない周期は，止めたいものが残っているか分からないので，待っていた分は待ち続ける．
    /// </summary>
    private static bool IsStillWaiting(Draft draft, LockInput input) =>
        draft.ActiveRounds.FirstOrDefault()?.BlockedSinceUtc is not null
        && (input.Targets is null
            || (input.FullySuspended is null
                && draft.Ledger.Any(entry => entry.Stage is LedgerStage.BeforeSuspend or LedgerStage.Suspended)));

    /// <summary>止めるのを待つのをやめる．</summary>
    private static void StopWaiting(Draft draft) =>
        draft.UpdateActiveRounds(round => round with { BlockedSinceUtc = null, LastBeepUtc = null });

    /// <summary>
    /// 印がある組と，印を調べられなかった組は，その扱いを見た種類の回は触らないと決めて，そのとき 1 回だけ知らせる．
    /// ただし，調べられないだけなら，その組の行を持っている回は手放さない（調べの失敗は，フォルダを読めなくすれば作れるので，
    /// 止めたあとに，回の最中に戻せる道にしない）．
    /// </summary>
    private static void HandOffMarkedGames(Draft draft, IReadOnlyList<LockTarget> targets)
    {
        static HandsOffReason? ReasonFor(TargetVerdict? verdict) => verdict switch
        {
            TargetVerdict.AntiCheat => HandsOffReason.AntiCheat,
            TargetVerdict.MarkFailed => HandsOffReason.ScanFailed,
            _ => null,
        };

        bool GivesUp(ConfirmedRound round, RoundKind kind, GameKey group, HandsOffReason reason) =>
            round.Kind == kind && (reason != HandsOffReason.ScanFailed || !draft.HasRow(round, group));

        foreach (var target in targets)
        {
            if (ReasonFor(target.Verdict) is { } weekly
                && draft.HandOff(target.Group, weekly, round => GivesUp(round, RoundKind.Weekly, target.Group, weekly)))
            {
                draft.NoticeSkipped(target.Group, target.DisplayName, weekly);
            }

            if (ReasonFor(target.DeclaredVerdict) is { } declared
                && draft.HandOff(target.Group, declared, round => GivesUp(round, RoundKind.Declared, target.Group, declared)))
            {
                draft.NoticeSkipped(target.Group, target.DisplayName, declared);
            }
        }
    }

    /// <summary>
    /// 排他の全画面で待ち始めた時刻を覚え，待っても外れない間は，間をあけて音を鳴らす．
    /// 覚える先は，続いている回のうち，始まりがいちばん早い回．
    /// </summary>
    private static void WaitForFullscreen(Draft draft)
    {
        if (draft.ActiveRounds.FirstOrDefault() is not { } round)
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

        draft.UpdateRound(
            round.Id, active => active with { BlockedSinceUtc = since, LastBeepUtc = beep ? now : active.LastBeepUtc });
    }
}
