using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

public class UntouchedSetTests
{
    private static GameKey Folder(string value) => new(GameKind.Folder, value);

    private static Game Row(long id, string name, long? mergedInto = null, bool ignored = false) =>
        new(id, Folder(name), name, null, ignored, mergedInto, null);

    // 設定の AI 用の印があるゲームは，触らない．印があることも分かる
    [Fact]
    public void Build_AiGame_IsContained_AndHasAi()
    {
        var set = UntouchedSet.Build([Folder("Foo")], [Row(1, "Foo")]);

        Assert.True(set.Contains(Folder("Foo")));
        Assert.True(set.HasAi(Folder("Foo")));
    }

    // 「今後記録しない」のゲームは，触らない．AI 用の印があるわけではない
    [Fact]
    public void Build_IgnoredGame_IsContained_ButHasNoAi()
    {
        var set = UntouchedSet.Build([], [Row(1, "Foo", ignored: true)]);

        Assert.True(set.Contains(Folder("Foo")));
        Assert.False(set.HasAi(Folder("Foo")));
    }

    // 統合先に印があれば，統合元の鍵で動いているゲームも同じ
    [Fact]
    public void Build_MergedSource_FollowsTargetAiMark()
    {
        var set = UntouchedSet.Build([Folder("Target")], [Row(1, "Target"), Row(2, "Source", mergedInto: 1)]);

        Assert.True(set.Contains(Folder("Source")));
        Assert.True(set.HasAi(Folder("Source")));
    }

    // 統合先が「今後記録しない」なら，統合元の鍵も同じ
    [Fact]
    public void Build_MergedSource_FollowsTargetIgnored()
    {
        var set = UntouchedSet.Build([], [Row(1, "Target", ignored: true), Row(2, "Source", mergedInto: 1)]);

        Assert.True(set.Contains(Folder("Source")));
        Assert.False(set.HasAi(Folder("Source")));
    }

    // 統合元に印があれば，統合元はもちろん，同じ統合先につながる鍵の全部に効く
    [Fact]
    public void Build_AiMarkOnSource_CoversTheSource()
    {
        var set = UntouchedSet.Build(
            [Folder("Source")],
            [Row(1, "Target"), Row(2, "Source", mergedInto: 1), Row(3, "Sibling", mergedInto: 1), Row(4, "Other")]);

        Assert.True(set.HasAi(Folder("Source")));
        Assert.True(set.HasAi(Folder("Target")));
        Assert.True(set.HasAi(Folder("Sibling")));
        Assert.False(set.Contains(Folder("Other")));
    }

    // 2 段以上の統合も，先まで見る
    [Fact]
    public void Build_MergeChain_FollowsToTheEnd()
    {
        var set = UntouchedSet.Build(
            [Folder("C")],
            [Row(1, "A", mergedInto: 2), Row(2, "B", mergedInto: 3), Row(3, "C")]);

        Assert.True(set.HasAi(Folder("A")));
        Assert.True(set.HasAi(Folder("B")));
    }

    // 統合が輪になっていても止まる．印は，輪の全部に効く
    [Fact]
    public void Build_MergeCycle_DoesNotHang()
    {
        var set = UntouchedSet.Build([Folder("A")], [Row(1, "A", mergedInto: 2), Row(2, "B", mergedInto: 1)]);

        Assert.True(set.HasAi(Folder("A")));
        Assert.True(set.HasAi(Folder("B")));
    }

    // 輪の中に「今後記録しない」があっても止まる
    [Fact]
    public void Build_MergeCycleWithIgnored_DoesNotHang()
    {
        var set = UntouchedSet.Build([], [Row(1, "A", mergedInto: 2), Row(2, "B", mergedInto: 1, ignored: true)]);

        Assert.True(set.Contains(Folder("A")));
        Assert.True(set.Contains(Folder("B")));
    }

    // 統合元だけが「今後記録しない」なら，記録係はそのゲームを記録しないので，触らない．統合先は記録するので，触る
    [Fact]
    public void Build_IgnoredSource_IsContained_ButNotTheTarget()
    {
        var set = UntouchedSet.Build([], [Row(1, "Target"), Row(2, "Source", mergedInto: 1, ignored: true)]);

        Assert.True(set.Contains(Folder("Source")));
        Assert.False(set.Contains(Folder("Target")));
    }

    // 統合先が games 表にないときは，そのゲーム自身を見る
    [Fact]
    public void Build_MergedIntoMissingGame_IsJudgedByItself()
    {
        var set = UntouchedSet.Build([], [Row(1, "Foo", mergedInto: 99), Row(2, "Bar", mergedInto: 99, ignored: true)]);

        Assert.False(set.Contains(Folder("Foo")));
        Assert.True(set.Contains(Folder("Bar")));
    }

    // games 表に行がないゲームに印があっても，触らない
    [Fact]
    public void Build_AiGameWithoutRow_IsContained()
    {
        var set = UntouchedSet.Build([Folder("Foo")], []);

        Assert.True(set.Contains(Folder("Foo")));
        Assert.True(set.HasAi(Folder("Foo")));
    }

    // 値の大文字小文字は区別しない．種別は区別する
    [Fact]
    public void Contains_IgnoresCaseOfValue()
    {
        var set = UntouchedSet.Build([Folder("Marked")], [Row(1, "Dropped", ignored: true)]);

        Assert.True(set.Contains(Folder("MARKED")));
        Assert.True(set.HasAi(Folder("marked")));
        Assert.True(set.Contains(Folder("DROPPED")));
        Assert.False(set.Contains(new GameKey(GameKind.Steam, "Marked")));
    }

    // 両方にある鍵だけが残る．印は印どうし，「今後記録しない」はどうしで比べる
    [Fact]
    public void Intersect_KeepsOnlyKeysInBoth()
    {
        var first = new UntouchedSet([Folder("A"), Folder("B")], [Folder("C"), Folder("D")]);
        var second = new UntouchedSet([Folder("a"), Folder("Z")], [Folder("d"), Folder("E")]);

        var both = first.Intersect(second);

        Assert.Equal([Folder("A")], both.AiKeys);
        Assert.Equal([Folder("D")], both.IgnoredKeys);
    }

    // 締め切りのあとに，AI 用の印を外して「今後記録しない」にしても，触らないまま（AI 用の印があるとはみなさない）
    [Fact]
    public void Intersect_AiThenIgnored_StaysUntouched_ButIsNotAi()
    {
        var snapshot = new UntouchedSet([Folder("A")], []);
        var current = new UntouchedSet([], [Folder("a")]);

        var effective = snapshot.Intersect(current);

        Assert.True(effective.Contains(Folder("A")));
        Assert.False(effective.HasAi(Folder("A")));
    }

    // 「今後記録しない」だったゲームに，AI 用の印を付け替えたときも，同じ
    [Fact]
    public void Intersect_IgnoredThenAi_StaysUntouched_ButIsNotAi()
    {
        var snapshot = new UntouchedSet([], [Folder("A")]);
        var current = new UntouchedSet([Folder("a")], []);

        var effective = snapshot.Intersect(current);

        Assert.True(effective.Contains(Folder("A")));
        Assert.False(effective.HasAi(Folder("A")));
    }
}
