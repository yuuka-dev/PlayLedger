namespace YuukaDev.PlayLedger.Core.Games;

/// <summary>
/// 種別が同じで，値が大文字小文字を区別せずに同じなら，同じ鍵とする（データベースの <c>games.key</c> と同じ扱い）．
/// </summary>
public sealed class GameKeyComparer : IEqualityComparer<GameKey>
{
    private GameKeyComparer()
    {
    }

    /// <summary>この比べ方．</summary>
    public static GameKeyComparer Instance { get; } = new();

    /// <inheritdoc />
    public bool Equals(GameKey x, GameKey y) =>
        x.Kind == y.Kind && string.Equals(x.Value, y.Value, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public int GetHashCode(GameKey obj) =>
        HashCode.Combine(obj.Kind, obj.Value is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Value));
}
