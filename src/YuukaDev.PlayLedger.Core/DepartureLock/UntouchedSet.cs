using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>触らないゲーム（止めない，終了させない，知らせない）の鍵の集合．</summary>
/// <param name="AiKeys">AI 用の印があるゲームの鍵．</param>
/// <param name="IgnoredKeys">「今後記録しない」にしたゲームの鍵．</param>
public sealed record UntouchedSet(IReadOnlyList<GameKey> AiKeys, IReadOnlyList<GameKey> IgnoredKeys)
{
    /// <summary>何もない集合．</summary>
    public static UntouchedSet Empty { get; } = new([], []);

    /// <summary>
    /// 設定の AI 用の印と，games 表から作る．統合は，統合先をたどった先で見る．
    /// 「今後記録しない」は記録係と同じく，そのゲームか，たどった先がそうなら当てはまる．
    /// AI 用の印は，統合でつながったゲームのどれかにあれば，その全部の鍵に効く（games 表に行がない鍵の印は，その鍵だけ）．
    /// </summary>
    public static UntouchedSet Build(IReadOnlyList<GameKey> aiGames, IReadOnlyList<Game> allGames)
    {
        var byId = allGames.ToDictionary(game => game.Id);
        var ignored = allGames.Where(game => game.Ignored || Resolve(game, byId).Ignored).Select(game => game.Key);

        var marked = aiGames.ToHashSet(GameKeyComparer.Instance);
        var groups = MergeGroups(allGames);
        var markedGroups = allGames.Where(game => marked.Contains(game.Key)).Select(game => groups[game.Id]).ToHashSet();
        var ai = aiGames.Concat(allGames.Where(game => markedGroups.Contains(groups[game.Id])).Select(game => game.Key));

        return new UntouchedSet([.. ai.Distinct(GameKeyComparer.Instance)], [.. ignored]);
    }

    /// <summary>触らないゲームか（AI 用の印か，「今後記録しない」）．Steam と監視フォルダの組に使う．</summary>
    public bool Contains(GameKey key) => HasAi(key) || IgnoredKeys.Contains(key, GameKeyComparer.Instance);

    /// <summary>AI 用の印があるか．エミュレータに使う．</summary>
    public bool HasAi(GameKey key) => AiKeys.Contains(key, GameKeyComparer.Instance);

    /// <summary>両方にあるものだけにする．印は印どうし，「今後記録しない」は「今後記録しない」どうしで比べる．</summary>
    public UntouchedSet Intersect(UntouchedSet other) => new(
        [.. AiKeys.Where(other.HasAi)],
        [.. IgnoredKeys.Where(key => other.IgnoredKeys.Contains(key, GameKeyComparer.Instance))]);

    /// <summary>統合先をたどった先のゲーム（<c>GameRepository.Resolve</c> と同じ．輪になっていても止まる）．</summary>
    private static Game Resolve(Game game, Dictionary<long, Game> byId)
    {
        var current = game;
        var visited = new HashSet<long> { game.Id };
        while (current.MergedIntoId is { } targetId && visited.Add(targetId) && byId.TryGetValue(targetId, out var target))
        {
            current = target;
        }

        return current;
    }

    /// <summary>
    /// 統合の向きを無視して，つながったゲームを 1 つの組にする（ゲームの ID → 組の代表の ID）．
    /// 統合が輪になっていても，1 つの組になる．
    /// </summary>
    private static Dictionary<long, long> MergeGroups(IReadOnlyList<Game> allGames)
    {
        var parent = allGames.ToDictionary(game => game.Id, game => game.Id);

        long Find(long id)
        {
            while (parent[id] != id)
            {
                id = parent[id];
            }

            return id;
        }

        foreach (var game in allGames)
        {
            // 代表どうしをつなぐので，つなぐ先の連なりは輪にならない．
            if (game.MergedIntoId is { } targetId && parent.ContainsKey(targetId))
            {
                parent[Find(game.Id)] = Find(targetId);
            }
        }

        return allGames.ToDictionary(game => game.Id, game => Find(game.Id));
    }
}
