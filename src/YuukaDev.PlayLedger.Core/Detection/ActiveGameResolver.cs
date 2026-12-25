using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Core.Steam;

namespace YuukaDev.PlayLedger.Core.Detection;

/// <summary>プロセスの一覧から，いま動いているゲームの一覧を作る．</summary>
public sealed class ActiveGameResolver(ProcessClassifier classifier, IWindowTitleSource titles)
{
    /// <summary>
    /// 動いているゲームを返す．同じゲームのプロセスが複数あれば 1 件にまとめ，開始は最も早いものにする．
    /// </summary>
    public IReadOnlyList<ActiveGame> Resolve(IReadOnlyList<ProcessInfo> snapshot)
    {
        // 鍵の値は大文字小文字を区別しない（データベースの games.key と同じ扱い）．
        var games = new Dictionary<GameKey, ActiveGame>(GameKeyComparer.Instance);
        var order = new List<GameKey>();

        foreach (var process in snapshot)
        {
            if (ToActiveGame(process) is not { } game)
            {
                continue;
            }

            if (!games.TryGetValue(game.Key, out var existing))
            {
                games[game.Key] = game;
                order.Add(game.Key);
            }
            else if (game.ProcessStartUtc < existing.ProcessStartUtc)
            {
                games[game.Key] = existing with { ProcessStartUtc = game.ProcessStartUtc };
            }
        }

        return order.Select(key => games[key]).ToList();
    }

    /// <summary>エミュレータが読み込んでいるゲームの鍵．タイトルから読めたときだけ返す（読み込んでいないときは null）．</summary>
    public static GameKey? LoadedEmulatorGameKey(EmulatorKind kind, IReadOnlyList<string> windowTitles) =>
        EmulatorTitleParser.Parse(kind, windowTitles) is { } parsed ? EmulatorGameKey(kind, parsed) : null;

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
