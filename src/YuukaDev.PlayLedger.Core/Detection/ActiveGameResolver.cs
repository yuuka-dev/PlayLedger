using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Core.Steam;

namespace YuukaDev.PlayLedger.Core.Detection;

/// <summary>ゲームを，動いているものと，全スレッドが止まっているものに分けた結果．</summary>
/// <param name="Active">プロセスが 1 つでも動いているゲーム．</param>
/// <param name="Suspended">全部のプロセスの全スレッドが止まっているゲーム．</param>
public sealed record ResolvedGames(IReadOnlyList<ActiveGame> Active, IReadOnlyList<ActiveGame> Suspended);

/// <summary>プロセスの一覧から，いま動いているゲームの一覧を作る．</summary>
/// <param name="classifier">プロセスがゲームかどうかを分ける．</param>
/// <param name="titles">ウィンドウのタイトルの取得元．</param>
/// <param name="suspension">全スレッドが止まっているプロセスを調べる窓口．なければ調べない．</param>
public sealed class ActiveGameResolver(ProcessClassifier classifier, IWindowTitleSource titles, ISuspensionProbe? suspension = null)
{
    private static readonly IReadOnlySet<int> NoPids = new HashSet<int>();

    /// <summary>
    /// 動いているゲームを返す．同じゲームのプロセスが複数あれば 1 件にまとめ，開始は最も早いものにする．
    /// 全スレッドが止まっているかは見ない．
    /// </summary>
    public IReadOnlyList<ActiveGame> Resolve(IReadOnlyList<ProcessInfo> snapshot) =>
        GroupByGame(snapshot).Select(group => group.Game).ToList();

    /// <summary>
    /// ゲームを，動いているものと，全スレッドが止まっているものに分ける．プロセスが 1 つでも動いていれば動いている．
    /// まとめ方（件数，順番，開始の時刻）は <see cref="Resolve"/> と同じ．
    /// </summary>
    public ResolvedGames ResolveWithSuspension(IReadOnlyList<ProcessInfo> snapshot)
    {
        var groups = GroupByGame(snapshot);
        var stopped = FullySuspended(groups.SelectMany(group => group.Pids).ToList());

        var active = new List<ActiveGame>();
        var suspended = new List<ActiveGame>();
        foreach (var (game, pids) in groups)
        {
            if (pids.All(stopped.Contains))
            {
                suspended.Add(game);
            }
            else
            {
                active.Add(game);
            }
        }

        return new ResolvedGames(active, suspended);
    }

    /// <summary>エミュレータが読み込んでいるゲームの鍵．タイトルから読めたときだけ返す（読み込んでいないときは null）．</summary>
    public static GameKey? LoadedEmulatorGameKey(EmulatorKind kind, IReadOnlyList<string> windowTitles) =>
        EmulatorTitleParser.Parse(kind, windowTitles) is { } parsed ? EmulatorGameKey(kind, parsed) : null;

    /// <summary>ゲームと分類したプロセスを，ゲームごとにまとめる（最初に現れた順）．pid はそのゲームの全プロセス．</summary>
    private List<(ActiveGame Game, List<int> Pids)> GroupByGame(IReadOnlyList<ProcessInfo> snapshot)
    {
        // 鍵の値は大文字小文字を区別しない（データベースの games.key と同じ扱い）．
        var indexes = new Dictionary<GameKey, int>(GameKeyComparer.Instance);
        var groups = new List<(ActiveGame Game, List<int> Pids)>();

        foreach (var process in snapshot)
        {
            if (ToActiveGame(process) is not { } game)
            {
                continue;
            }

            if (!indexes.TryGetValue(game.Key, out var index))
            {
                indexes[game.Key] = groups.Count;
                groups.Add((game, [process.Pid]));
                continue;
            }

            var (existing, pids) = groups[index];
            pids.Add(process.Pid);
            if (game.ProcessStartUtc < existing.ProcessStartUtc)
            {
                groups[index] = (existing with { ProcessStartUtc = game.ProcessStartUtc }, pids);
            }
        }

        return groups;
    }

    /// <summary>
    /// 渡した pid のうち，全スレッドが止まっているもの．調べ役がないか，ゲームのプロセスがなければ，呼ばない．
    /// 調べ役が失敗したときは，止まっているものはないとする（記録を止めないため）．
    /// </summary>
    private IReadOnlySet<int> FullySuspended(IReadOnlyCollection<int> pids)
    {
        if (suspension is null || pids.Count == 0)
        {
            return NoPids;
        }

        try
        {
            return suspension.FullySuspended(pids);
        }
        catch (Exception)
        {
            return NoPids;
        }
    }

    private ActiveGame? ToActiveGame(ProcessInfo process) => classifier.Classify(process.ExePath) switch
    {
        Classification.Steam { App: var app } when !SteamDefaults.IgnoredAppIds.Contains(app.AppId) =>
            new ActiveGame(new GameKey(GameKind.Steam, app.AppId), app.Name, null, process.StartUtc, StartsWithProcess: true),
        Classification.Folder { GameName: var name } =>
            new ActiveGame(new GameKey(GameKind.Folder, name), name, null, process.StartUtc, StartsWithProcess: true),
        Classification.Emulator { Kind: var kind } => ToEmulatorGame(kind, process),
        _ => null,
    };

    private ActiveGame? ToEmulatorGame(EmulatorKind kind, ProcessInfo process)
    {
        if (titles.GetTitles(process.Pid) is not { } windowTitles)
        {
            // タイトルを読めない（権限が足りないなど）ときは，エミュレータの名前で記録する．
            return new ActiveGame(
                new GameKey(GameKind.Emulator, $"{kind.Platform}|?{kind.Id}"), kind.DisplayName, kind.Platform, process.StartUtc, StartsWithProcess: false);
        }

        if (EmulatorTitleParser.Parse(kind, windowTitles) is not { } parsed)
        {
            // ゲームを読み込んでいない．
            return null;
        }

        return new ActiveGame(EmulatorGameKey(kind, parsed), parsed.Title, kind.Platform, process.StartUtc, StartsWithProcess: false);
    }

    private static GameKey EmulatorGameKey(EmulatorKind kind, ParsedTitle parsed) =>
        new(GameKind.Emulator, $"{kind.Platform}|{parsed.Id ?? parsed.Title}");
}
