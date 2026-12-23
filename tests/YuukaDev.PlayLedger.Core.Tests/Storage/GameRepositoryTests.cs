namespace YuukaDev.PlayLedger.Core.Tests;

public class GameRepositoryTests
{
    private static readonly GameKey Key = new(GameKind.Steam, "1062090");

    [Fact]
    public void GetOrCreate_SameKey_ReturnsSameGame()
    {
        using var t = TestDb.Create();
        var r = new GameRepository(t.Db);
        var a = r.GetOrCreate(Key, "Timberborn", null, T("10:00:00"));
        var b = r.GetOrCreate(Key, "Timberborn", null, T("11:00:00"));
        Assert.Equal(a.Id, b.Id);
    }

    [Fact]
    public void GetOrCreate_NewGame_StoresAllFields()
    {
        using var t = TestDb.Create();
        var r = new GameRepository(t.Db);
        var g = r.GetOrCreate(new(GameKind.Emulator, "PS2|ラチェット"), "ラチェット", "PS2", T("10:00:00"));
        Assert.Equal(new Game(g.Id, new(GameKind.Emulator, "PS2|ラチェット"), "ラチェット", "PS2", false, null, null), r.Find(g.Id));
    }

    // 手動で付け替えた名前を自動記録が上書きしない
    [Fact]
    public void GetOrCreate_ExistingGame_KeepsDisplayName()
    {
        using var t = TestDb.Create();
        var r = new GameRepository(t.Db);
        r.GetOrCreate(Key, "手で付けた名前", null, T("10:00:00"));
        Assert.Equal("手で付けた名前", r.GetOrCreate(Key, "Timberborn", null, T("11:00:00")).DisplayName);
    }

    [Fact]
    public void GetOrCreate_KeyDiffersOnlyByCase_IsSameGame()
    {
        using var t = TestDb.Create();
        var r = new GameRepository(t.Db);
        var a = r.GetOrCreate(new(GameKind.Folder, "Foo"), "Foo", null, T("10:00:00"));
        Assert.Equal(a.Id, r.GetOrCreate(new(GameKind.Folder, "FOO"), "FOO", null, T("10:00:00")).Id);
    }

    [Fact]
    public void GetOrCreate_SameValueDifferentKind_IsDifferentGame()
    {
        using var t = TestDb.Create();
        var r = new GameRepository(t.Db);
        var a = r.GetOrCreate(new(GameKind.Folder, "X"), "X", null, T("10:00:00"));
        Assert.NotEqual(a.Id, r.GetOrCreate(new(GameKind.Steam, "X"), "X", null, T("10:00:00")).Id);
    }

    [Fact]
    public void Find_UnknownId_ReturnsNull()
    {
        using var t = TestDb.Create();
        Assert.Null(new GameRepository(t.Db).Find(12345));
    }

    [Fact]
    public void SetIgnored_IsStored()
    {
        using var t = TestDb.Create();
        var r = new GameRepository(t.Db);
        var a = r.GetOrCreate(Key, "Timberborn", null, T("10:00:00"));
        r.SetIgnored(a.Id, true);
        Assert.True(r.Find(a.Id)!.Ignored);
    }

    [Fact]
    public void Resolve_MergedGame_ReturnsTarget()
    {
        using var t = TestDb.Create();
        var r = new GameRepository(t.Db);
        var a = r.GetOrCreate(new(GameKind.Folder, "A"), "A", null, T("10:00:00"));
        var b = r.GetOrCreate(new(GameKind.Folder, "B"), "B", null, T("10:00:00"));
        r.SetMergedInto(a.Id, b.Id);
        Assert.Equal(b.Id, r.Resolve(r.Find(a.Id)!).Id);
    }

    [Fact]
    public void Resolve_CyclicMerge_StopsWithoutHanging()
    {
        using var t = TestDb.Create();
        var r = new GameRepository(t.Db);
        var a = r.GetOrCreate(new(GameKind.Folder, "A"), "A", null, T("10:00:00"));
        var b = r.GetOrCreate(new(GameKind.Folder, "B"), "B", null, T("10:00:00"));
        r.SetMergedInto(a.Id, b.Id);
        r.SetMergedInto(b.Id, a.Id);
        Assert.NotNull(r.Resolve(r.Find(a.Id)!));
    }

    // 統合を何段重ねても，最後の統合先までたどる
    [Fact]
    public void Resolve_LongMergeChain_ReachesFinalTarget()
    {
        using var t = TestDb.Create();
        var r = new GameRepository(t.Db);
        var chain = Enumerable.Range(0, 12)
            .Select(i => r.GetOrCreate(new(GameKind.Folder, $"G{i}"), $"G{i}", null, T("10:00:00")))
            .ToList();
        for (var i = 0; i < chain.Count - 1; i++)
        {
            r.SetMergedInto(chain[i].Id, chain[i + 1].Id);
        }

        Assert.Equal(chain[^1].Id, r.Resolve(r.Find(chain[0].Id)!).Id);
    }

    [Fact]
    public void Resolve_TargetNoLongerExists_ReturnsLastFoundGame()
    {
        using var t = TestDb.Create();
        var r = new GameRepository(t.Db);
        var a = r.GetOrCreate(new(GameKind.Folder, "A"), "A", null, T("10:00:00"));
        var orphan = a with { MergedIntoId = 99999 };
        Assert.Equal(a.Id, r.Resolve(orphan).Id);
    }

    [Fact]
    public void GetAll_ReturnsEveryGameIncludingIgnoredAndMerged_OrderedById()
    {
        using var t = TestDb.Create();
        var games = new GameRepository(t.Db);
        var a = games.GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, T("10:00:00"));
        var b = games.GetOrCreate(new GameKey(GameKind.Folder, "b"), "B", null, T("10:00:00"));
        var c = games.GetOrCreate(new GameKey(GameKind.Emulator, "PS3:c"), "C", "PS3", T("10:00:00"));
        games.SetIgnored(b.Id, true);
        games.SetMergedInto(c.Id, a.Id);

        var all = games.GetAll();

        Assert.Equal([a.Id, b.Id, c.Id], all.Select(g => g.Id));
        Assert.True(all[1].Ignored);
        Assert.Equal(a.Id, all[2].MergedIntoId);
        Assert.Equal("PS3", all[2].Platform);
    }
}
