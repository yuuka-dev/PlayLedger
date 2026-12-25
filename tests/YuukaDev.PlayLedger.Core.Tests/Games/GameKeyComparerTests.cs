namespace YuukaDev.PlayLedger.Core.Tests;

public class GameKeyComparerTests
{
    // 値は大文字小文字を区別せず，種別は区別する．ハッシュも同じ決まり
    [Fact]
    public void GameKeyComparer_IgnoresCaseOfValue_ButNotKind()
    {
        var comparer = GameKeyComparer.Instance;
        var upper = new GameKey(GameKind.Folder, "A");
        var lower = new GameKey(GameKind.Folder, "a");
        var steam = new GameKey(GameKind.Steam, "a");

        Assert.True(comparer.Equals(upper, lower));
        Assert.False(comparer.Equals(lower, steam));
        Assert.Equal(comparer.GetHashCode(upper), comparer.GetHashCode(lower));
        Assert.Equal(2, new HashSet<GameKey>([upper, lower, steam], comparer).Count);
    }
}
