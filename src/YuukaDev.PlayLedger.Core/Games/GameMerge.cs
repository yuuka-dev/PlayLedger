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
}
