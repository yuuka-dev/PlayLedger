namespace YuukaDev.PlayLedger.Core.Tests;

public class SuspendedGameStoreTests
{
    // 保存した覚えは，そのまま読める．保存していないときは空で，保存は前のものを置き換える
    [Fact]
    public void Store_Save_ThenLoad()
    {
        using var t = TestDb.Create();
        var store = new SuspendedGameStore(t.Db);
        Assert.Empty(store.Load());

        store.Save(new HashSet<long> { 3, 1 }, T("10:00:00"));
        Assert.Equal([1L, 3L], store.Load().Order());

        store.Save(new HashSet<long>(), T("10:00:05"));
        Assert.Empty(store.Load());
    }

    // 版の番号は進めない（進めると，版を見ている常駐と画面が，周期ごとに設定を読み直してしまう）
    [Fact]
    public void Store_Save_DoesNotBumpRevision()
    {
        using var t = TestDb.Create();
        var settings = new SettingsRepository(t.Db);
        settings.SetLanguage("en", T("09:00:00"));
        var before = settings.GetRevision();

        new SuspendedGameStore(t.Db).Save(new HashSet<long> { 1 }, T("10:00:00"));

        Assert.Equal(before, settings.GetRevision());
    }

    // 読めない値は，空とする（記録を止めないため）
    [Theory]
    [InlineData("これは JSON ではない")]
    [InlineData("{\"a\":1}")]
    [InlineData("null")]
    [InlineData("[\"1\"]")]
    [InlineData("")]
    public void Store_Load_Garbage_IsEmpty(string value)
    {
        using var t = TestDb.Create();
        Exec(t.Db, $"INSERT INTO settings(key, value, updated_utc_ms) VALUES('recorder.suspended_games', '{value}', 0)");

        Assert.Empty(new SuspendedGameStore(t.Db).Load());
    }
}
