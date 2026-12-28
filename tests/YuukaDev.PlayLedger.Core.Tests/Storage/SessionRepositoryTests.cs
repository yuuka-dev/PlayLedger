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

    // 端がちょうど触れるだけのものは入れない．開いたままのものは入れる（どこまで数えるかは集計が決める）
    [Fact]
    public void GetOverlapping_ReturnsSessionsThatReachIntoTheRange_OrderedByStart()
    {
        using var t = TestDb.Create();
        var game = new GameRepository(t.Db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, T("00:00:00"));
        var s = new SessionRepository(t.Db);
        long Closed(string start, string end)
        {
            var x = s.Insert(game.Id, T(start), T(start), SessionOrigin.Recorded);
            s.Close(x.Id, T(end));
            return x.Id;
        }

        Closed("09:00:00", "10:00:00");                       // 10:00 ちょうどで終わる → 入らない
        var crossesFrom = Closed("09:30:00", "10:00:01");
        var inside = Closed("10:30:00", "10:40:00");
        var crossesTo = Closed("11:59:59", "12:30:00");
        Closed("12:00:00", "12:10:00");                       // 12:00 ちょうどに始まる → 入らない
        var open = s.Insert(game.Id, T("08:00:00"), T("08:00:30"), SessionOrigin.Recorded).Id;

        var ids = s.GetOverlapping(T("10:00:00"), T("12:00:00")).Select(x => x.Id).ToArray();

        Assert.Equal([open, crossesFrom, inside, crossesTo], ids);
    }

    // 時計が戻ると，開始と終了が同じセッションができる．期間の最初の瞬間にあっても落とさない（その日の起動に数えるため）
    [Fact]
    public void GetOverlapping_ZeroLengthSessionAtTheStartOfTheRange_IsIncluded()
    {
        using var t = TestDb.Create();
        var (g, s) = Repos(t);
        var x = s.Insert(g.Id, T("10:00:00"), T("10:00:00"), SessionOrigin.Recorded);
        s.Close(x.Id, T("10:00:00"));

        var found = Assert.Single(s.GetOverlapping(T("10:00:00"), T("12:00:00")));

        Assert.Equal(x.Id, found.Id);
    }

    // セッションが 1 つもなければ，いちばん早い始まりはない
    [Fact]
    public void GetEarliestStart_NoSessions_IsNull()
    {
        using var t = TestDb.Create();

        Assert.Null(new SessionRepository(t.Db).GetEarliestStart());
    }

    // 足した順（ID の順）ではなく，始まりの時刻でいちばん早いもの．開いたままのセッションも入る
    [Fact]
    public void GetEarliestStart_PicksTheEarliestWhateverTheInsertOrder()
    {
        using var t = TestDb.Create();
        var (g, s) = Repos(t);
        s.Close(s.Insert(g.Id, T("15:00:00"), T("15:00:00"), SessionOrigin.Recorded).Id, T("16:00:00"));     // 遅い
        s.Close(s.Insert(g.Id, T("10:00:00"), T("10:00:00"), SessionOrigin.Recorded).Id, T("11:00:00"));     // 早い
        s.Insert(g.Id, T("12:00:00"), T("12:00:00"), SessionOrigin.Recorded);                                // 開いたまま

        Assert.Equal(T("10:00:00"), s.GetEarliestStart());

        s.Insert(g.Id, T("08:00:00"), T("08:00:00"), SessionOrigin.Recorded);      // 開いたままのものが，いちばん早い

        Assert.Equal(T("08:00:00"), s.GetEarliestStart());
    }

    // ゲームごとに，いちばん早い始まりを返す（足した順ではない）
    [Fact]
    public void GetFirstStartsByGame_ReturnsTheEarliestStartOfEachGame()
    {
        using var t = TestDb.Create();
        var (a, s) = Repos(t);
        var b = new GameRepository(t.Db).GetOrCreate(new(GameKind.Steam, "2"), "B", null, T("09:00:00"));
        s.Close(s.Insert(a.Id, T("15:00:00"), T("15:00:00"), SessionOrigin.Recorded).Id, T("16:00:00"));
        s.Close(s.Insert(a.Id, T("10:00:00"), T("10:00:00"), SessionOrigin.Recorded).Id, T("11:00:00"));
        s.Close(s.Insert(b.Id, T("12:00:00"), T("12:00:00"), SessionOrigin.Recorded).Id, T("13:00:00"));
        s.Close(s.Insert(b.Id, T("14:00:00"), T("14:00:00"), SessionOrigin.Recorded).Id, T("14:30:00"));

        var firstStarts = s.GetFirstStartsByGame();

        Assert.Equal(2, firstStarts.Count);
        Assert.Equal(T("10:00:00"), firstStarts[a.Id]);
        Assert.Equal(T("12:00:00"), firstStarts[b.Id]);
    }

    // セッションが 1 つもなければ，空．セッションのないゲームは入らない
    [Fact]
    public void GetFirstStartsByGame_NoSessions_IsEmpty()
    {
        using var t = TestDb.Create();
        var (_, s) = Repos(t);

        Assert.Empty(s.GetFirstStartsByGame());
    }

    // 開いたままのセッションも数える
    [Fact]
    public void GetFirstStartsByGame_OpenSession_Counts()
    {
        using var t = TestDb.Create();
        var (g, s) = Repos(t);
        s.Insert(g.Id, T("10:00:00"), T("10:00:00"), SessionOrigin.Recorded);

        Assert.Equal(T("10:00:00"), Assert.Single(s.GetFirstStartsByGame()).Value);
    }
}
