using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>
/// 出発ロックで次にすることを決める．時計も乱数も読まないので，同じ状態と入力なら，同じ結果になる．
/// 渡した状態は書き換えず，作り直して返す（変えることがなければ，同じものを返す）．
/// </summary>
public static partial class LockEngine
{
    /// <summary>
    /// 1 周期ぶんの決定．状態は，操作の「前」の形（止める前・戻す前）で返す．呼ぶ側は，状態を保存してから，操作を行う．
    /// </summary>
    public static LockDecision Decide(LockState state, LockInput input)
    {
        var draft = new Draft(state, input.NowUtc);
        var exit = RunCommands(draft, input);
        IReadOnlyList<StoppedGame> waiting = [];

        // PC の終了の合図の周期は，戻すだけにする．
        if (!input.Commands.Any(command => command is LockCommand.SessionEnding))
        {
            Reconcile(draft, input);
            waiting = StopNewGames(draft, input);
            CheckResumes(draft, input);
            AnnounceDepartures(draft, input);
        }

        return draft.Finish(waiting, exit, entry => IsExitedRow(input, entry));
    }

    /// <summary>1 回の決定の間，作り直していく状態と，出すもの．</summary>
    private sealed class Draft(LockState state, DateTimeOffset nowUtc)
    {
        public DateTimeOffset NowUtc => nowUtc;

        public List<ConfirmedRound> Rounds { get; } = [.. state.Rounds];

        public List<LedgerEntry> Ledger { get; } = [.. state.Ledger];

        /// <summary>この決定を始めたときの台帳．</summary>
        public IReadOnlyList<LedgerEntry> LedgerAtStart => state.Ledger;

        public List<ResumeCheck> ResumeChecks { get; } = [.. state.ResumeChecks];

        public List<string> HandledRequests { get; } = [.. state.HandledRequests];

        public bool LedgerUnreadable { get; set; } = state.LedgerUnreadable;

        public List<LockOperation> Operations { get; } = [];

        public List<LockNotice> Notices { get; } = [];

        /// <summary>この周期の命令で扱った台帳のプロセス．突き合わせでは，そのままにする．</summary>
        public HashSet<ProcessIdentity> Touched { get; } = [];

        /// <summary>排他の全画面が外れるのを待っている，止め直しがある．</summary>
        public bool WaitingToSuspendAgain { get; set; }

        /// <summary>いまの回（始まる前を含む）．</summary>
        public ConfirmedRound? CurrentRound => LockConfirmation.Current(state with { Rounds = Rounds }, nowUtc);

        /// <summary>回の最中の回（始まっていて，外していなくて，終わっていない）．</summary>
        public ConfirmedRound? ActiveRound => CurrentRound is { } round && round.StartUtc <= nowUtc ? round : null;

        public void Replace(LedgerEntry before, LedgerEntry after) => Ledger[Ledger.IndexOf(before)] = after;

        public void Replace(ConfirmedRound before, ConfirmedRound after) => Rounds[Rounds.IndexOf(before)] = after;

        /// <summary>回の最中の回を作り直す．回の外なら，何もしない．</summary>
        public void UpdateActiveRound(Func<ConfirmedRound, ConfirmedRound> update)
        {
            if (ActiveRound is { } round)
            {
                Replace(round, update(round));
            }
        }

        /// <summary>いまの回を外す．</summary>
        public void ReleaseCurrentRound()
        {
            if (CurrentRound is { } round)
            {
                Replace(round, round with { Released = true });
            }
        }

        public bool IsHandedOff(GameKey group) => ActiveRound is { } round && IsHandedOff(round, group);

        public static bool IsHandedOff(ConfirmedRound round, GameKey group) =>
            round.HandsOff.Any(handsOff => GameKeyComparer.Instance.Equals(handsOff.Group, group));

        /// <summary>回の最中なら，この組を，この回は触らないと決める．もう決めてあったのでなければ（知らせるとき）true．</summary>
        public bool HandOff(GameKey group, HandsOffReason reason)
        {
            if (IsHandedOff(group))
            {
                return false;
            }

            UpdateActiveRound(round => round with { HandsOff = [.. round.HandsOff, new HandsOffGroup(group, reason)] });
            return true;
        }

        /// <summary>回の最中なら，もう終わったプロセスとして覚える．</summary>
        public void MarkDead(ProcessIdentity process) => UpdateActiveRound(
            round => round.Dead.Contains(process) ? round : round with { Dead = [.. round.Dead, process] });

        public LockDecision Finish(IReadOnlyList<StoppedGame> waiting, bool exit, Func<LedgerEntry, bool> exited) =>
            new(ToState(), Operations, Notices, ViewOf(this, waiting, exited), exit);

        private LockState ToState()
        {
            var next = state with
            {
                Rounds = Kept(state.Rounds, Rounds),
                Ledger = Kept(state.Ledger, Ledger),
                ResumeChecks = Kept(state.ResumeChecks, ResumeChecks),
                HandledRequests = Kept(state.HandledRequests, HandledRequests),
                LedgerUnreadable = LedgerUnreadable,
            };
            return next == state ? state : next;
        }

        /// <summary>中身が同じなら，元の一覧のままにする．</summary>
        private static IReadOnlyList<T> Kept<T>(IReadOnlyList<T> before, List<T> after) =>
            after.SequenceEqual(before) ? before : after;
    }
}
