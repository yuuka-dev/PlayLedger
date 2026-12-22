namespace YuukaDev.PlayLedger.Core.Tests;

public class DayReportReaderTests
{
    private static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(90);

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

    // 記録係が書いている最中（確定前）のセッションは，まだ出さない．例外にもならない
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
    }
}
