namespace YuukaDev.PlayLedger.Core.Tests;

public class DayReportReaderTests
{
    private static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(90);

    private static readonly TimeZoneInfo Plus9 = TimeZoneInfo.CreateCustomTimeZone("test+9", TimeSpan.FromHours(9), "test+9", "test+9");

    // 読み取り専用の接続から，その日の集計が取れる
    [Fact]
    public void Read_ThroughAReadOnlyConnection_ReturnsTheDay()
    {
        using var t = TestDb.Create();
        var game = new GameRepository(t.Db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, T("10:00:00"));
        var sessions = new SessionRepository(t.Db);
        sessions.Close(sessions.Insert(game.Id, T("10:00:00"), T("10:00:00"), SessionOrigin.Recorded).Id, T("10:30:00"));

        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        var report = DayReportReader.Read(reader, new DateOnly(2026, 12, 22), TimeZoneInfo.Utc, T("23:00:00"), StalledAfter);

        Assert.Equal(TimeSpan.FromMinutes(30), report.Total);
        Assert.Equal("A", Assert.Single(report.Games).Game.DisplayName);
    }

    // 日の区切りは，渡したタイムゾーンの 0:00．UTC+9 では，12-22 16:00Z（現地では 12-23 01:00）に始まったセッションは，12-23 にだけ出て，12-22 には出ない
    // （タイムゾーンを捨てて UTC で区切ると，12-22 に出てしまう）
    [Fact]
    public void Read_ZoneAheadOfUtc_PutsTheSessionOnTheLocalDayOnly()
    {
        using var t = TestDb.Create();
        var game = new GameRepository(t.Db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, T("10:00:00"));
        var sessions = new SessionRepository(t.Db);
        sessions.Close(sessions.Insert(game.Id, T("16:00:00"), T("16:00:00"), SessionOrigin.Recorded).Id, T("17:00:00"));

        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        var onThe22nd = DayReportReader.Read(reader, new DateOnly(2026, 12, 22), Plus9, T("23:00:00"), StalledAfter);
        var onThe23rd = DayReportReader.Read(reader, new DateOnly(2026, 12, 23), Plus9, T("23:00:00"), StalledAfter);

        Assert.Empty(onThe22nd.Sessions);
        Assert.Equal(T("15:00:00"), onThe23rd.Range.StartUtc);       // 現地の 12-23 0:00 は，12-22 15:00Z
        Assert.Equal("A", Assert.Single(onThe23rd.Games).Game.DisplayName);
        Assert.Equal(TimeSpan.FromHours(1), onThe23rd.Total);
    }

    // 記録係が書いている最中（確定前）のセッションは，まだ出さない．例外にもならない．確定すれば，同じ読み手にも見える
    [Fact]
    public void Read_WhileWriterHasAnUncommittedSession_ShowsOnlyCommittedOnes()
    {
        using var t = TestDb.Create();
        var game = new GameRepository(t.Db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, T("10:00:00"));
        using var write = t.Db.Connection.BeginTransaction(deferred: false);
        new SessionRepository(t.Db).Insert(game.Id, T("10:00:00"), T("10:00:00"), SessionOrigin.Recorded);

        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        var report = DayReportReader.Read(reader, new DateOnly(2026, 12, 22), TimeZoneInfo.Utc, T("10:00:30"), StalledAfter);

        Assert.Empty(report.Sessions);

        write.Commit();
        var afterCommit = DayReportReader.Read(reader, new DateOnly(2026, 12, 22), TimeZoneInfo.Utc, T("10:00:30"), StalledAfter);

        Assert.Single(afterCommit.Sessions);
    }

    // 統合先をたどる処理は，集計の中と GameRepository の 2 か所にある．片方だけ変えたら，ここで落ちる
    [Fact]
    public void Read_MergedGames_AreResolvedTheSameWayAsGameRepositoryResolve()
    {
        using var t = TestDb.Create();
        var games = new GameRepository(t.Db);
        var sessions = new SessionRepository(t.Db);

        // ゲームを作り，その日のセッションを 1 つ入れる．ゲームの ID を返す
        long CreateWithSession(string key)
        {
            var game = games.GetOrCreate(new GameKey(GameKind.Steam, key), key, null, T("09:00:00"));
            sessions.Close(sessions.Insert(game.Id, T("10:00:00"), T("10:00:00"), SessionOrigin.Recorded).Id, T("10:10:00"));
            return game.Id;
        }

        // 鎖（A → B → C），輪（D → E → D），統合なし（F）
        var (a, b, c, d, e, f) = (
            CreateWithSession("A"), CreateWithSession("B"), CreateWithSession("C"),
            CreateWithSession("D"), CreateWithSession("E"), CreateWithSession("F"));
        games.SetMergedInto(a, b);
        games.SetMergedInto(b, c);
        games.SetMergedInto(d, e);
        games.SetMergedInto(e, d);

        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        var report = DayReportReader.Read(reader, new DateOnly(2026, 12, 22), TimeZoneInfo.Utc, T("23:00:00"), StalledAfter);

        // 6 つのゲームのセッションが，1 つずつ出ている
        Assert.Equal([a, b, c, d, e, f], report.Sessions.Select(row => row.Session.GameId).Order());

        // 鎖は末端（C）まで，実際にたどれている（そうでないと，下の比べ方に意味がない）
        Assert.Equal(c, games.Resolve(games.Find(a)!).Id);

        foreach (var row in report.Sessions)
        {
            // 統合先を設定したあとの，保存されているままのゲームから，GameRepository でたどる
            var original = games.Find(row.Session.GameId)!;
            Assert.Equal(games.Resolve(original).Id, row.Game.Id);
        }
    }
}
