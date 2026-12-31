using YuukaDev.PlayLedger.Core.Detection;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Core.Steam;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>出発ロックで，ゲームのプロセスをどう扱うか．</summary>
public enum TargetVerdict
{
    /// <summary>触らないゲーム（AI 用の印か，「今後記録しない」）．何もしない．</summary>
    Untouched,

    /// <summary>アンチチートの印がある．</summary>
    AntiCheat,

    /// <summary>アンチチートの印を調べられなかった．</summary>
    MarkFailed,

    /// <summary>アンチチートの印の調べが，まだ済んでいない．</summary>
    MarkPending,

    /// <summary>止める．</summary>
    Stop,
}

/// <summary>ゲームのプロセス 1 つ．対象外（記録係がゲームと見ないもの，自分たちの exe，Steam のランタイム）は，一覧に入らない．</summary>
/// <param name="Process">プロセス．</param>
/// <param name="Group">ゲームの組の鍵．</param>
/// <param name="DisplayName">ゲームの名前．エミュレータは種類の名前．</param>
/// <param name="Verdict">曜日の回から見た扱い．</param>
/// <param name="DeclaredVerdict">
/// 宣言の回から見た扱い．選んだゲームでなければ null．選んだゲームは，<see cref="TargetVerdict.Untouched"/> にはならない．
/// </param>
public sealed record LockTarget(
    ProcessInfo Process, GameKey Group, string DisplayName, TargetVerdict Verdict, TargetVerdict? DeclaredVerdict = null)
{
    /// <summary>プロセスを特定する鍵．</summary>
    public ProcessIdentity Identity => new(Process.Pid, Process.StartUtc);
}

/// <summary>対象の決めの結果．</summary>
/// <param name="Targets">ゲームのプロセス（一覧にあった順）．</param>
/// <param name="NewDecisions">今回決めた，エミュレータのプロセスごとの判断．</param>
public sealed record ResolvedTargets(IReadOnlyList<LockTarget> Targets, IReadOnlyList<EmulatorDecision> NewDecisions);

/// <summary>プロセスの一覧から，ゲームのプロセスを組に分けて，どう扱うかを決める．</summary>
/// <param name="classifier">記録係と同じ分類器．</param>
/// <param name="titles">エミュレータのウィンドウのタイトルの取得元．</param>
/// <param name="marks">根のフォルダの，アンチチートの印の調べ．</param>
public sealed class LockTargetResolver(ProcessClassifier classifier, IWindowTitleSource titles, IAntiCheatMarkSource marks)
{
    /// <summary>
    /// プロセスの一覧を，扱いつきのゲームのプロセスにする．順番は，対象外 → 触らないゲーム → アンチチートの印 → 止める．
    /// 宣言で選んだゲームは，触らないゲームかどうかを見ずに，アンチチートの印 → 止める，の順で決める．
    /// </summary>
    /// <param name="snapshot">プロセスの一覧．</param>
    /// <param name="untouched">触らないゲーム．</param>
    /// <param name="decisions">この回で決めてある，エミュレータのプロセスごとの判断．</param>
    /// <param name="decideEmulators">まだ決めていないエミュレータのプロセスを，いま決めるか．</param>
    /// <param name="declared">宣言で選んだゲーム．省けば，ない．</param>
    public ResolvedTargets Resolve(
        IReadOnlyList<ProcessInfo> snapshot, UntouchedSet untouched,
        IReadOnlyList<EmulatorDecision> decisions, bool decideEmulators, DeclaredSet? declared = null)
    {
        var games = new List<FoundGame>();
        var newDecisions = new List<EmulatorDecision>();
        foreach (var process in snapshot)
        {
            var (classification, root) = classifier.ClassifyWithRoot(process.ExePath);
            switch (classification)
            {
                case Classification.Steam { App: var app } when !SteamDefaults.IgnoredAppIds.Contains(app.AppId):
                    var steam = new GameKey(GameKind.Steam, app.AppId);
                    games.Add(new FoundGame(process, steam, app.Name, untouched.Contains(steam), FolderToScan(process, root)));
                    break;
                case Classification.Folder { GameName: var name }:
                    var folder = new GameKey(GameKind.Folder, name);
                    games.Add(new FoundGame(process, folder, name, untouched.Contains(folder), FolderToScan(process, root)));
                    break;
                case Classification.Emulator { Kind: var kind }:
                    var emulator = new GameKey(GameKind.Emulator, PathNormalizer.Normalize(process.ExePath));
                    var exempt = IsExempt(process, kind, untouched, decisions, decideEmulators, newDecisions);
                    games.Add(new FoundGame(process, emulator, kind.DisplayName, exempt, FolderToScan(process, root)));
                    break;
            }
        }

        bool IsDeclared(FoundGame game) => declared?.Contains(game.Group) == true;

        // 印の調べは，触らないゲームでない組と，選んだゲームの組についてだけ行う．
        var verdicts = games
            .Where(game => !game.Untouched || IsDeclared(game))
            .GroupBy(game => game.Group, GameKeyComparer.Instance)
            .ToDictionary(group => group.Key, group => VerdictOf([.. group]), GameKeyComparer.Instance);

        return new ResolvedTargets(
            [.. games.Select(game => new LockTarget(
                game.Process, game.Group, game.DisplayName,
                game.Untouched ? TargetVerdict.Untouched : verdicts[game.Group],
                IsDeclared(game) ? verdicts[game.Group] : null))],
            newDecisions);
    }

    /// <summary>根がフォルダのときは，そのフォルダ．根が exe（直下の exe，エミュレータ）のときは，調べるフォルダはない．</summary>
    private static string? FolderToScan(ProcessInfo process, string? root) =>
        root is not null && !PathNormalizer.IsSamePlace(root, process.ExePath) ? root : null;

    /// <summary>
    /// エミュレータのプロセスを触らないか．決めてあれば，そのとおり．なくて，決める周期なら，
    /// 読み込んでいるゲームに AI 用の印があるかで決めて，<paramref name="newDecisions"/> に足す．
    /// 決めない周期は，触らないとはしない．
    /// </summary>
    private bool IsExempt(
        ProcessInfo process, EmulatorKind kind, UntouchedSet untouched,
        IReadOnlyList<EmulatorDecision> decisions, bool decideEmulators, List<EmulatorDecision> newDecisions)
    {
        var identity = new ProcessIdentity(process.Pid, process.StartUtc);
        if (decisions.FirstOrDefault(decision => decision.Process == identity) is { } decided)
        {
            return decided.Exempt;
        }

        if (!decideEmulators)
        {
            return false;
        }

        var exempt = titles.GetTitles(process.Pid) is { } windowTitles
            && ActiveGameResolver.LoadedEmulatorGameKey(kind, windowTitles) is { } loaded
            && untouched.HasAi(loaded);
        newDecisions.Add(new EmulatorDecision(identity, exempt));
        return exempt;
    }

    /// <summary>
    /// 印を調べる組の扱い．exe の名前が印に当たるか，どれかの根に印があれば AntiCheat．
    /// そうでなく，調べられなかった根があれば MarkFailed，調べが済んでいない根があれば MarkPending．残りは Stop．
    /// 監視フォルダが違えば，同じ組に根が 2 つ以上あることがある．
    /// </summary>
    private TargetVerdict VerdictOf(IReadOnlyList<FoundGame> group)
    {
        if (group.Any(game => AntiCheatMarks.Matches(Path.GetFileName(PathNormalizer.Normalize(game.Process.ExePath)))))
        {
            return TargetVerdict.AntiCheat;
        }

        var states = group
            .Select(game => game.ScanFolder)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(marks.Check)
            .ToList();
        return states.Contains(MarkState.Marked) ? TargetVerdict.AntiCheat
            : states.Contains(MarkState.Failed) ? TargetVerdict.MarkFailed
            : states.Contains(MarkState.Unknown) ? TargetVerdict.MarkPending
            : TargetVerdict.Stop;
    }

    /// <summary>分類した直後の，ゲームのプロセス 1 つ．</summary>
    private sealed record FoundGame(ProcessInfo Process, GameKey Group, string DisplayName, bool Untouched, string? ScanFolder);
}
