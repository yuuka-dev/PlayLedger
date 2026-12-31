namespace YuukaDev.PlayLedger.Core.Games;

/// <summary>ゲームの統合をたどる．</summary>
internal static class GameMerge
{
    /// <summary>
    /// 統合先をたどった先のゲームを返す．<c>GameRepository.Resolve</c> と同じ結果になる
    /// （こちらはデータベースを引かず，渡された一覧の中でたどる）．
    /// </summary>
    public static Game Follow(Game game, IReadOnlyDictionary<long, Game> byId)
    {
        // 統合が輪になっていても止まるよう，通ったゲームを覚えておく．先が一覧になければ，たどれたところまで．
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
    public static IReadOnlyDictionary<long, long> Groups(IReadOnlyList<Game> allGames)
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
