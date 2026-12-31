using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>触らないゲーム（止めない，終了させない，知らせない）の鍵の集合．</summary>
/// <param name="AiKeys">AI 用の印があるゲームの鍵．</param>
/// <param name="IgnoredKeys">
/// 「今後記録しない」にしたゲームの鍵．<see cref="Intersect"/> の結果では，AI 用の印が片方にしかないものも，ここに入る．
/// </param>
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
        var ignored = allGames.Where(game => game.Ignored || GameMerge.Follow(game, byId).Ignored).Select(game => game.Key);

        var marked = aiGames.ToHashSet(GameKeyComparer.Instance);
        var groups = GameMerge.Groups(allGames);
        var markedGroups = allGames.Where(game => marked.Contains(game.Key)).Select(game => groups[game.Id]).ToHashSet();
        var ai = aiGames.Concat(allGames.Where(game => markedGroups.Contains(groups[game.Id])).Select(game => game.Key));

        return new UntouchedSet([.. ai.Distinct(GameKeyComparer.Instance)], [.. ignored]);
    }

    /// <summary>触らないゲームか（AI 用の印か，「今後記録しない」）．Steam と監視フォルダの組に使う．</summary>
    public bool Contains(GameKey key) => HasAi(key) || IgnoredKeys.Contains(key, GameKeyComparer.Instance);

    /// <summary>AI 用の印があるか．エミュレータに使う．</summary>
    public bool HasAi(GameKey key) => AiKeys.Contains(key, GameKeyComparer.Instance);

    /// <summary>
    /// 両方で触らないゲームだけにする．理由（AI 用の印か「今後記録しない」か）は，側ごとに違っていてよい．
    /// <see cref="HasAi"/> になるのは，両方に AI 用の印があるものだけで，ほかは <see cref="IgnoredKeys"/> に入れる．
    /// </summary>
    public UntouchedSet Intersect(UntouchedSet other)
    {
        var ai = AiKeys.Where(other.HasAi).ToList();
        var rest = AiKeys.Concat(IgnoredKeys)
            .Where(key => other.Contains(key) && !ai.Contains(key, GameKeyComparer.Instance))
            .Distinct(GameKeyComparer.Instance);
        return new UntouchedSet(ai, [.. rest]);
    }
}
