using System.Text.Json.Serialization;
using YuukaDev.PlayLedger.Core.Detection;
using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>宣言で止めるゲームの集合．</summary>
/// <param name="Games">ゲームの鍵（Steam と監視フォルダ）．</param>
/// <param name="EmulatorExes">エミュレータの exe の場所（<c>PathNormalizer.Normalize</c> した形）．</param>
public sealed record DeclaredSet(IReadOnlyList<GameKey> Games, IReadOnlyList<string> EmulatorExes)
{
    /// <summary>何もない集合．</summary>
    public static DeclaredSet Empty { get; } = new([], []);

    /// <summary>ゲームもエミュレータもないか．</summary>
    [JsonIgnore]
    public bool IsEmpty => Games.Count == 0 && EmulatorExes.Count == 0;

    /// <summary>
    /// 選んだゲームとエミュレータから作る．統合でつながったゲームのどれかを選んでいれば，つながった全部の鍵を入れる
    /// （games 表に行がない鍵は，その鍵だけ）．exe の場所は，そろえる．
    /// </summary>
    public static DeclaredSet Build(
        IReadOnlyList<GameKey> games, IReadOnlyList<string> emulatorExes, IReadOnlyList<Game> allGames)
    {
        var selected = games.ToHashSet(GameKeyComparer.Instance);
        var groups = GameMerge.Groups(allGames);
        var selectedGroups = allGames.Where(game => selected.Contains(game.Key)).Select(game => groups[game.Id]).ToHashSet();
        var keys = games.Concat(allGames.Where(game => selectedGroups.Contains(groups[game.Id])).Select(game => game.Key));

        return new DeclaredSet(
            [.. keys.Distinct(GameKeyComparer.Instance)],
            [.. emulatorExes.Select(PathNormalizer.Normalize).Distinct(StringComparer.OrdinalIgnoreCase)]);
    }

    /// <summary>両方のどちらかにあるものの集合（重ならない）．</summary>
    public DeclaredSet Union(DeclaredSet other) => new(
        [.. Games.Union(other.Games, GameKeyComparer.Instance)],
        [.. EmulatorExes.Union(other.EmulatorExes, StringComparer.OrdinalIgnoreCase)]);

    /// <summary>
    /// このゲームの組が，選んだものか．Steam と監視フォルダは鍵で，エミュレータは exe の場所（組の鍵の値）で見る．
    /// </summary>
    public bool Contains(GameKey group) => group.Kind == GameKind.Emulator
        ? EmulatorExes.Contains(group.Value, StringComparer.OrdinalIgnoreCase)
        : Games.Contains(group, GameKeyComparer.Instance);
}
