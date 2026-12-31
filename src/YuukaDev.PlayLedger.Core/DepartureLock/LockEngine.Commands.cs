using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

public static partial class LockEngine
{
    /// <summary>宣言を取り込んで，受け付けたかを状態に残す（同じ依頼の 2 回目は，何も書き換えない）．</summary>
    private static void RunDeclarations(Draft draft, LockInput input)
    {
        foreach (var declare in input.Commands.OfType<LockCommand.Declare>())
        {
            if (Take(draft, declare.RequestId))
            {
                draft.LastDeclare = new DeclareResult(declare.RequestId, AddDeclaredRound(draft, declare.DepartureUtc));
            }
        }
    }

    /// <summary>
    /// 確かめて，宣言の回を足す: いまから，出発の時刻＋いまのロックの長さまで．相手は，いまの選んだゲームの写し．
    /// 足せないときは，何も足さずに，理由を返す．
    /// </summary>
    private static DeclareOutcome AddDeclaredRound(Draft draft, DateTimeOffset departureUtc)
    {
        var now = draft.NowUtc;
        if (draft.LastGoodSettings is not { } settings)
        {
            return DeclareOutcome.NoSettings;
        }

        if (LockConfirmation.UnfinishedDeclared(draft.Snapshot, now) is not null)
        {
            return DeclareOutcome.AlreadyDeclared;
        }

        if (departureUtc <= now)
        {
            return DeclareOutcome.DepartureNotFuture;
        }

        if (departureUtc > now + LockDefaults.DeclareMaxAhead)
        {
            return DeclareOutcome.DepartureTooFar;
        }

        if (draft.LastGoodDeclared.IsEmpty)
        {
            return DeclareOutcome.NoGames;
        }

        var departure = departureUtc.ToUniversalTime();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZoneId);
        var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(departure, zone).DateTime);
        draft.Rounds.Add(new ConfirmedRound(
            LockSchedule.DeclaredRoundId(now), localDate, now, departure + settings.LockLength, UntouchedSet.Empty,
            [], [], [], 0, null, null, null, [], false, RoundKind.Declared, departure, draft.LastGoodDeclared));
        return DeclareOutcome.Accepted;
    }

    /// <summary>命令を，順に行う（宣言は，先に <see cref="RunDeclarations"/> で扱う）．止める役を終わらせるときは true．</summary>
    private static bool RunCommands(Draft draft, LockInput input)
    {
        var exit = false;
        foreach (var command in input.Commands)
        {
            switch (command)
            {
                case LockCommand.SessionEnding:
                    RestoreAll(draft, input, keepHeld: false);
                    break;

                case LockCommand.Release release:
                    if (Take(draft, release.RequestId))
                    {
                        ReleaseWeeklyRound(draft);
                        RestoreAll(draft, input, keepHeld: true);
                    }

                    break;

                case LockCommand.ResumeAll all:
                    if (Take(draft, all.RequestId))
                    {
                        RestoreAll(draft, input, keepHeld: false);
                    }

                    break;

                case LockCommand.Quit quit:
                    // 終わっていない回（種類を問わず，始まる前を含む）があるうちは，依頼を取り込むだけで断る．
                    if (Take(draft, quit.RequestId) && !LockConfirmation.Unfinished(draft.Snapshot, draft.NowUtc).Any())
                    {
                        Restore(draft, input.FullySuspended, _ => true);
                        exit = true;
                    }

                    break;

                case LockCommand.ResumeGame resume:
                    ResumeGame(draft, input, resume.Group);
                    break;
            }
        }

        // 「1 分」は，ほかの命令のあとで扱う（同じ周期の非常口や PC の終了を，先に効かせる）．
        if (input.Commands.Any(command => command is LockCommand.Minute))
        {
            UseMinute(draft, input);
        }

        return exit;
    }

    /// <summary>依頼を取り込む．もう取り込んだ依頼なら false（同じ依頼は，二度取り込まない）．</summary>
    private static bool Take(Draft draft, string requestId)
    {
        if (draft.HandledRequests.Contains(requestId))
        {
            return false;
        }

        draft.HandledRequests.Add(requestId);
        return true;
    }

    /// <summary>非常口で外すのは，終わっていない曜日の回のうち，始まりがいちばん早い 1 つ（始まる前を含む）．</summary>
    private static void ReleaseWeeklyRound(Draft draft)
    {
        if (LockConfirmation.CurrentWeekly(draft.Snapshot, draft.NowUtc) is { } round)
        {
            draft.UpdateRound(round.Id, current => current with { Released = true });
        }
    }

    /// <summary>
    /// 非常口，故障のときの戻し道，PC の終了: 台帳を戻す．非常口（<paramref name="keepHeld"/>）は，持ち主のいない行だけを戻し，
    /// 続いている宣言の回の相手は戻さない．台帳を読めなかったときは，止まっている「止める」ゲーム（前の実行が止めた分は，
    /// 台帳にない）も，「戻す前」を書いてから戻す．一覧か，全スレッドの調べがない周期は，台帳の分だけを戻す．
    /// 「止める」ゲームには，曜日の回からは触らないが，宣言で選んだものも入る（失った宣言の回が止めたかもしれない）．
    /// </summary>
    private static void RestoreAll(Draft draft, LockInput input, bool keepHeld)
    {
        bool Restorable(LedgerEntry entry) => !keepHeld || !draft.IsHeld(entry);
        if (!draft.LedgerUnreadable || input.Targets is not { } targets || input.FullySuspended is not { } suspended)
        {
            Restore(draft, input.FullySuspended, Restorable);
            return;
        }

        var keepDeclared = keepHeld && draft.ActiveRounds.Any(round => round.Kind == RoundKind.Declared);
        bool Kept(LockTarget target) => keepDeclared && target.DeclaredVerdict is not null;
        bool ToResume(LockTarget target) =>
            (target.Verdict == TargetVerdict.Stop || target.DeclaredVerdict == TargetVerdict.Stop) && !Kept(target);
        static bool MarkUnknown(TargetVerdict? verdict) => verdict is TargetVerdict.MarkPending or TargetVerdict.MarkFailed;

        var stopped = targets.Where(target => suspended.Contains(target.Identity)).ToList();
        var recorded = draft.Ledger.Select(entry => entry.Process).ToHashSet();

        // 前の実行が止めたものを，空の台帳で起きた実行が重ねて止めていることがあるので，台帳にある分は 1 回多く戻す．
        var oneMore = stopped.Where(ToResume).Select(target => target.Identity).ToHashSet();
        Restore(draft, suspended, Restorable, oneMore);

        // 台帳を読めなかったので，台帳にないものも，自分が 1 回止めたものとして戻す．戻す前を書くので，戻せなければやり直す．
        foreach (var target in stopped.Where(target => ToResume(target) && !recorded.Contains(target.Identity)))
        {
            draft.Touched.Add(target.Identity);
            draft.Ledger.Add(new LedgerEntry(
                target.Identity, target.Process.ExePath, target.Group, target.DisplayName, 1, LedgerStage.BeforeResume, []));
            draft.Operations.Add(new LockOperation.Resume(target.Identity, target.Group, target.DisplayName, 1));
        }

        // 印の調べが済んでいない・調べられないものや，宣言の回の相手で戻さなかったものが止まっていれば，前の実行が
        // 止めた分が残りうる（台帳にあっても，台帳の回数しか戻さない）ので，あとの非常口で戻せるように，印は下ろさない．
        draft.LedgerUnreadable = stopped.Any(target =>
            Kept(target) || MarkUnknown(target.Verdict) || MarkUnknown(target.DeclaredVerdict));
    }

    /// <summary>
    /// 「再開する」: その組の行が，どれも持ち主のいないときだけ，戻して，少しあとに，止まったままでないかを確かめる．
    /// </summary>
    private static void ResumeGame(Draft draft, LockInput input, GameKey group)
    {
        bool SameGroup(LedgerEntry entry) => GameKeyComparer.Instance.Equals(entry.Group, group);

        if (draft.Ledger.Any(entry => SameGroup(entry) && draft.IsHeld(entry)))
        {
            return;
        }

        var checkAt = input.NowUtc + LockDefaults.OtherHolderDelay;
        foreach (var entry in Restore(draft, input.FullySuspended, SameGroup))
        {
            draft.ResumeChecks.RemoveAll(check => check.Process == entry.Process);
            draft.ResumeChecks.Add(new ResumeCheck(entry.Process, entry.DisplayName, checkAt));
        }
    }

    /// <summary>
    /// 台帳のうち，当てはまるものを戻す．戻す回数があれば「戻す前」にして Resume を出し，なければ台帳から消す．
    /// Resume を出した分を返す．この周期にもう扱ったものは，飛ばす．
    /// <paramref name="oneMore"/> にあるプロセスは，自分が止めている回数（<see cref="CountHeld"/>）より 1 回多く戻す．
    /// </summary>
    private static List<LedgerEntry> Restore(
        Draft draft, IReadOnlySet<ProcessIdentity>? fullySuspended, Func<LedgerEntry, bool> matches,
        IReadOnlySet<ProcessIdentity>? oneMore = null)
    {
        var resumed = new List<LedgerEntry>();
        foreach (var entry in draft.Ledger.Where(entry => !draft.Touched.Contains(entry.Process) && matches(entry)).ToList())
        {
            draft.Touched.Add(entry.Process);
            var count = CountHeld(entry, fullySuspended) + (oneMore?.Contains(entry.Process) == true ? 1 : 0);
            if (count <= 0)
            {
                draft.Ledger.Remove(entry);
                continue;
            }

            var restoring = entry with { SuspendCount = count, Stage = LedgerStage.BeforeResume };
            draft.Replace(entry, restoring);
            draft.Operations.Add(new LockOperation.Resume(entry.Process, entry.Group, entry.DisplayName, count));
            resumed.Add(restoring);
        }

        return resumed;
    }

    /// <summary>台帳の 1 件を自分が止めている回数．「止める前」のまま落ちて，実際には全部止まっていたものは，1 回足す．</summary>
    private static int CountHeld(LedgerEntry entry, IReadOnlySet<ProcessIdentity>? fullySuspended) =>
        entry.Stage == LedgerStage.BeforeSuspend && fullySuspended?.Contains(entry.Process) == true
            ? entry.SuspendCount + 1
            : entry.SuspendCount;

    /// <summary>
    /// 戻して少したったプロセスを確かめる．まだ全スレッドが止まっていれば，ほかのアプリも止めていると知らせる．
    /// 全スレッドを調べなかった周期は，持ち越す．
    /// </summary>
    private static void CheckResumes(Draft draft, LockInput input)
    {
        if (input.FullySuspended is not { } suspended)
        {
            return;
        }

        var stillStopped = draft.ResumeChecks
            .Where(check => check.CheckAtUtc <= input.NowUtc && suspended.Contains(check.Process))
            .Select(check => check.DisplayName)
            .Distinct();
        draft.Notices.AddRange(stillStopped.Select(name => new LockNotice.OtherHolder(name)));
        draft.ResumeChecks.RemoveAll(check => check.CheckAtUtc <= input.NowUtc);
    }
}
