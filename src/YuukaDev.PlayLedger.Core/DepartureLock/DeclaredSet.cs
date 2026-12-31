using System.Text.Json.Serialization;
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
}
