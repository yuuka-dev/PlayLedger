namespace YuukaDev.PlayLedger.Core.Tests;

public class SessionRepositoryTests
{
    private static (Game Game, SessionRepository Sessions) Repos(TestDb t)
    {
        var game = new GameRepository(t.Db).GetOrCreate(new(GameKind.Steam, "1062090"), "Timberborn", null, T("09:00:00"));
        return (game, new SessionRepository(t.Db));
    }

    [Fact]
    public void Insert_ThenGetOpen_ReturnsIt()
    {
        using var t = TestDb.Create();
        var (g, s) = Repos(t);
        var x = s.Insert(g.Id, T("10:00:00"), T("10:00:05"), SessionOrigin.Recorded);
        var open = Assert.Single(s.GetOpen());
        Assert.Equal(x.Id, open.Id);
        Assert.Null(open.EndUtc);
        Assert.Equal(T("10:00:00"), open.StartUtc);
        Assert.Equal(new Session(x.Id, g.Id, T("10:00:00"), null, T("10:00:05"), SessionOrigin.Recorded), open);
    }

    [Fact]
    public void Close_RemovesFromOpen_AndSetsEnd()
    {
        using var t = TestDb.Create();
        var (g, s) = Repos(t);
        var x = s.Insert(g.Id, T("10:00:00"), T("10:00:05"), SessionOrigin.Recorded);
        s.Close(x.Id, T("11:30:00"));
        Assert.Empty(s.GetOpen());
        Assert.Equal(T("11:30:00"), s.GetLastClosed(g.Id)!.EndUtc);
    }

    // Review Focus 1: 時計が巻き戻っても，終了が開始より前にならない
    [Fact]
    public void Close_EndBeforeStart_ClampsToStart()
    {
        using var t = TestDb.Create();
        var (g, s) = Repos(t);
        var x = s.Insert(g.Id, T("10:00:00"), T("10:00:05"), SessionOrigin.Recorded);
        s.Close(x.Id, T("09:00:00"));
        Assert.Equal(T("10:00:00"), s.GetLastClosed(g.Id)!.EndUtc);
    }

    // Review Focus 1
    [Fact]
    public void UpdateLastSeen_NeverMovesBackward()
    {
        using var t = TestDb.Create();
        var (g, s) = Repos(t);
        var x = s.Insert(g.Id, T("10:00:00"), T("10:05:00"), SessionOrigin.Recorded);
        s.UpdateLastSeen(x.Id, T("10:01:00"));
        Assert.Equal(T("10:05:00"), s.GetOpen().Single().LastSeenUtc);
    }

    [Fact]
    public void UpdateLastSeen_MovesForward()
    {
        using var t = TestDb.Create();
        var (g, s) = Repos(t);
        var x = s.Insert(g.Id, T("10:00:00"), T("10:00:05"), SessionOrigin.Recorded);
        s.UpdateLastSeen(x.Id, T("10:00:35"));
        Assert.Equal(T("10:00:35"), s.GetOpen().Single().LastSeenUtc);
    }

    [Fact]
    public void Reopen_ClearsEnd()
    {
        using var t = TestDb.Create();
        var (g, s) = Repos(t);
        var x = s.Insert(g.Id, T("10:00:00"), T("10:00:05"), SessionOrigin.Recorded);
        s.Close(x.Id, T("10:30:00"));
        s.Reopen(x.Id, T("10:30:40"));
        var open = Assert.Single(s.GetOpen());
        Assert.Null(open.EndUtc);
        Assert.Equal(T("10:30:40"), open.LastSeenUtc);
    }

    [Fact]
    public void GetLastClosed_ReturnsLatestByEnd()
    {
        using var t = TestDb.Create();
        var (g, s) = Repos(t);
        s.Close(s.Insert(g.Id, T("08:00:00"), T("08:00:00"), SessionOrigin.Recorded).Id, T("09:00:00"));
        s.Close(s.Insert(g.Id, T("10:00:00"), T("10:00:00"), SessionOrigin.Recorded).Id, T("11:00:00"));
        Assert.Equal(T("11:00:00"), s.GetLastClosed(g.Id)!.EndUtc);
    }

    [Fact]
    public void GetLastClosed_NoClosedSession_ReturnsNull()
    {
        using var t = TestDb.Create();
        var (g, s) = Repos(t);
        s.Insert(g.Id, T("10:00:00"), T("10:00:05"), SessionOrigin.Recorded);
        Assert.Null(s.GetLastClosed(g.Id));
    }
}
