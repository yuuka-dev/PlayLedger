using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>
/// 次にすることの決定のテストで，状態・一覧・入力を短く作る補助．
/// 時刻は 2026-12-23（水）の UTC．設定 W の回は，11:00Z に始まり，12:00Z に終わる．
/// ゲームは監視フォルダ D:\Games のもので，プロセスは，言わなければ回より前の 10:00Z に始まっている．
/// </summary>
public static class LockEngineFixture
{
    public static GameKey Foo { get; } = new(GameKind.Folder, "Foo");

    public static GameKey Bar { get; } = new(GameKind.Folder, "Bar");

    public static DateTimeOffset At(string hms) => DateTimeOffset.Parse($"2026-12-23T{hms}Z", CultureInfo.InvariantCulture);

    /// <summary>設定 W の水曜の回を，締め切り（08:00Z）に確定した状態．</summary>
    public static LockState Confirmed() =>
        LockConfirmation.Apply(LockState.Empty, LockTestSettings.W(), UntouchedSet.Empty, At("08:00:00"));

    /// <summary>回を確定して，台帳に <paramref name="entries"/> がある状態．</summary>
    public static LockState WithLedger(params LedgerEntry[] entries) => Confirmed() with { Ledger = entries };

    public static ProcessIdentity Id(int pid, string start = "10:00:00") => new(pid, At(start));

    public static LockTarget Target(
        int pid, string game = "Foo", TargetVerdict verdict = TargetVerdict.Stop, string start = "10:00:00") =>
        new(new ProcessInfo(pid, Exe(game), At(start)), new GameKey(GameKind.Folder, game), game, verdict);

    /// <summary>台帳の 1 件．<paramref name="holders"/> を省けば，<see cref="Confirmed"/> の回が持つ．</summary>
    public static LedgerEntry Entry(
        int pid, LedgerStage stage, int count, string game = "Foo", params string[] holders) =>
        new(Id(pid), Exe(game), new GameKey(GameKind.Folder, game), game, count, stage,
            holders.Length == 0 ? [Confirmed().Rounds[0].Id] : holders);

    /// <summary>
    /// 宣言の回．時刻は基準日の UTC で，ID は始まりの時刻から作る．
    /// 選んだゲームは <paramref name="games"/>（省けば <see cref="Foo"/>）．
    /// </summary>
    public static ConfirmedRound DeclaredRound(
        string start = "09:00:00", string departure = "11:00:00", string end = "12:00:00", params GameKey[] games) => new(
        "D" + At(start).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture),
        DateOnly.FromDateTime(At(start).UtcDateTime), At(start), At(end), UntouchedSet.Empty,
        [], [], [], 0, null, null, null, [], false,
        RoundKind.Declared, At(departure), new DeclaredSet(games.Length == 0 ? [Foo] : games, []));

    /// <summary>この回だけがある状態．</summary>
    public static LockState WithRounds(params ConfirmedRound[] rounds) => LockState.Empty with { Rounds = rounds };

    public static HashSet<ProcessIdentity> Set(params ProcessIdentity[] processes) => [.. processes];

    /// <summary>
    /// 一覧を取り，全スレッドの調べもした周期の入力．一覧にあるのは <paramref name="targets"/> だけで，どれも動いている．
    /// </summary>
    public static LockInput Listed(string now, params LockTarget[] targets) =>
        new(At(now), Set([.. targets.Select(target => target.Identity)]), targets, Set(), false, false, []);

    /// <summary>一覧も調べもしなかった周期の入力．</summary>
    public static LockInput Unlisted(string now) => new(At(now), null, null, null, false, false, []);

    public static LockOperation SuspendOf(int pid, string game = "Foo", string start = "10:00:00") =>
        new LockOperation.Suspend(Id(pid, start), new GameKey(GameKind.Folder, game), game);

    public static LockOperation TerminateOf(int pid, string game = "Foo", string start = "10:00:00") =>
        new LockOperation.Terminate(Id(pid, start), new GameKey(GameKind.Folder, game), game);

    public static LockOperation ResumeOf(int pid, int count, string game = "Foo") =>
        new LockOperation.Resume(Id(pid), new GameKey(GameKind.Folder, game), game, count);

    /// <summary>操作の全部に，同じ結果を付ける．</summary>
    public static List<OperationResult> Results(
        IReadOnlyList<LockOperation> operations, OperationOutcome outcome = OperationOutcome.Done) =>
        [.. operations.Select(operation => new OperationResult(operation, outcome))];

    /// <summary>決定して，操作が全部できたことにして反映する．返すのは，反映したあとの結果．</summary>
    public static LockDecision DecideAndApply(LockState state, LockInput input)
    {
        var decision = LockEngine.Decide(state, input);
        return LockEngine.Apply(decision.State, Results(decision.Operations), input.NowUtc);
    }

    /// <summary>順番を問わず，同じものが同じ数だけあること．</summary>
    public static void AssertSet<T>(IEnumerable<T> actual, params T[] expected)
    {
        var list = actual.ToList();
        Assert.Equal(expected.Length, list.Count);
        Assert.Equal(expected.ToHashSet(), list.ToHashSet());
    }

    private static string Exe(string game) => $@"D:\Games\{game}\{game}.exe";
}
