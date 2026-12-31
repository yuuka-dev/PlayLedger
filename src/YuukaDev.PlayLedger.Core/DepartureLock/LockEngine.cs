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

        // 宣言は，ほかの命令より先に扱う（できた回が，同じ周期で，動いている選んだゲームを止めて，非常口からも守る）．
        RunDeclarations(draft, input);

        // 命令や突き合わせの前に，持ち主をそろえる（いま始まった回や，相手に足したばかりのゲームの分）．
        AddHolders(draft, input);
        var exit = RunCommands(draft, input);
        var waiting = WaitingGames.None;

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
        /// <summary>この決定で「触らない」を知らせた組．</summary>
        private readonly HashSet<GameKey> _skipped = new(GameKeyComparer.Instance);

        public DateTimeOffset NowUtc => nowUtc;

        public List<ConfirmedRound> Rounds { get; } = [.. state.Rounds];

        public List<LedgerEntry> Ledger { get; } = [.. state.Ledger];

        /// <summary>この決定を始めたときの台帳．</summary>
        public IReadOnlyList<LedgerEntry> LedgerAtStart => state.Ledger;

        public List<ResumeCheck> ResumeChecks { get; } = [.. state.ResumeChecks];

        public List<string> HandledRequests { get; } = [.. state.HandledRequests];

        public bool LedgerUnreadable { get; set; } = state.LedgerUnreadable;

        /// <summary>最後に正しく読めた設定．まだ読めていなければ null．</summary>
        public LockSettings? LastGoodSettings => state.LastGoodSettings;

        /// <summary>最後に正しく読めた，宣言で止めるゲームの集合．</summary>
        public DeclaredSet LastGoodDeclared => state.LastGoodDeclared;

        public DeclareResult? LastDeclare { get; set; } = state.LastDeclare;

        public List<LockOperation> Operations { get; } = [];

        public List<LockNotice> Notices { get; } = [];

        /// <summary>この周期の命令で扱った台帳のプロセス．突き合わせでは，そのままにする．</summary>
        public HashSet<ProcessIdentity> Touched { get; } = [];

        /// <summary>排他の全画面が外れるのを待っている，止め直しがある．</summary>
        public bool WaitingToSuspendAgain { get; set; }

        /// <summary>作り直している途中の回と台帳で見た，状態．</summary>
        public LockState Snapshot => state with { Rounds = Rounds, Ledger = Ledger };

        /// <summary>続いている回（始まっていて，外していなくて，終わっていない）．始まりの早い順．</summary>
        public IReadOnlyList<ConfirmedRound> ActiveRounds => [.. LockConfirmation.Active(Snapshot, nowUtc)];

        /// <summary>続いている回のどれかが「1 分」の最中か．</summary>
        public bool InMinute => ActiveRounds.Any(round => round.MinuteEndsUtc > nowUtc);

        /// <summary>この行を，いま持っている回．</summary>
        public IReadOnlyList<ConfirmedRound> HoldersOf(LedgerEntry entry) => LockHolds.HoldersOf(Snapshot, entry, nowUtc);

        public bool IsHeld(LedgerEntry entry) => HoldersOf(entry).Count > 0;

        /// <summary>この回が持っている，この組の行が台帳にあるか．</summary>
        public bool HasRow(ConfirmedRound round, GameKey group) =>
            Ledger.Any(entry => entry.Holders.Contains(round.Id) && GameKeyComparer.Instance.Equals(entry.Group, group));

        public void Replace(LedgerEntry before, LedgerEntry after) => Ledger[Ledger.IndexOf(before)] = after;

        /// <summary>回を作り直す．ID で引くので，同じ周期に何度作り直しても，前の作り直しは残る．</summary>
        public void UpdateRound(string id, Func<ConfirmedRound, ConfirmedRound> update)
        {
            var index = Rounds.FindIndex(round => round.Id == id);
            Rounds[index] = update(Rounds[index]);
        }

        /// <summary>続いている回の全部を作り直す．</summary>
        public void UpdateActiveRounds(Func<ConfirmedRound, ConfirmedRound> update)
        {
            foreach (var round in ActiveRounds)
            {
                UpdateRound(round.Id, update);
            }
        }

        /// <summary>続いている回のどれかが，この組を触らないと決めてあるか．</summary>
        public bool IsHandedOffByAny(GameKey group) => ActiveRounds.Any(round => LockHolds.IsHandedOff(round, group));

        /// <summary>
        /// 続いている回のうち，当てはまる回は，この組を触らないと決める．新しく決めた回があれば true．
        /// </summary>
        public bool HandOff(GameKey group, HandsOffReason reason, Func<ConfirmedRound, bool> applies)
        {
            var rounds = ActiveRounds.Where(round => applies(round) && !LockHolds.IsHandedOff(round, group)).ToList();
            foreach (var round in rounds)
            {
                UpdateRound(round.Id, current => current with { HandsOff = [.. current.HandsOff, new HandsOffGroup(group, reason)] });
            }

            return rounds.Count > 0;
        }

        /// <summary>「触らない」の知らせを出す．1 回の決定の中では，組ごとに 1 回まで．</summary>
        public void NoticeSkipped(GameKey group, string displayName, HandsOffReason reason)
        {
            if (_skipped.Add(group))
            {
                Notices.Add(new LockNotice.Skipped(displayName, reason));
            }
        }

        /// <summary>続いている回の全部に，もう終わったプロセスとして覚える．</summary>
        public void MarkDead(ProcessIdentity process) => UpdateActiveRounds(
            round => round.Dead.Contains(process) ? round : round with { Dead = [.. round.Dead, process] });

        public LockDecision Finish(WaitingGames waiting, bool exit, Func<LedgerEntry, bool> exited) =>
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
                LastDeclare = LastDeclare,
            };
            return next == state ? state : next;
        }

        /// <summary>中身が同じなら，元の一覧のままにする．</summary>
        private static IReadOnlyList<T> Kept<T>(IReadOnlyList<T> before, List<T> after) =>
            after.SequenceEqual(before) ? before : after;
    }
}
