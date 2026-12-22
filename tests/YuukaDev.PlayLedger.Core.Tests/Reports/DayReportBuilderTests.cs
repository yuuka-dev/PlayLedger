namespace YuukaDev.PlayLedger.Core.Tests;

public class DayReportBuilderTests
{
    private static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(90);
    private static readonly DayRange Day = DayRange.For(new DateOnly(2026, 12, 22), TimeZoneInfo.Utc);

    private static Game G(long id, string name, long? mergedInto = null, bool ignored = false) =>
        new(id, new GameKey(GameKind.Steam, id.ToString(CultureInfo.InvariantCulture)), name, null, ignored, mergedInto, null);

    private static Session Closed(long id, long gameId, DateTimeOffset start, DateTimeOffset end) =>
        new(id, gameId, start, end, end, SessionOrigin.Recorded);

    private static Session Open(long id, long gameId, DateTimeOffset start, DateTimeOffset lastSeen) =>
        new(id, gameId, start, null, lastSeen, SessionOrigin.Recorded);

    private static DayReport Build(IReadOnlyList<Session> sessions, IReadOnlyList<Game> games, DateTimeOffset now) =>
        DayReportBuilder.Build(Day, sessions, games, now, StalledAfter);

    // 設計書 5.2 の見本と同じ数字
    [Fact]
    public void Build_TwoGamesOnTheDay_SumsTimesAndSharesAddUpTo100()
    {
        var report = Build(
            [Closed(1, 1, T("19:02:11"), T("21:42:30")), Closed(2, 2, T("12:05:40"), T("13:35:02"))],
            [G(1, "A"), G(2, "B")],
            T("23:00:00"));

        Assert.Equal(new TimeSpan(4, 9, 41), report.Total);
        Assert.Equal(2, report.GamesPlayed);
        Assert.Equal(2, report.Launches);
        Assert.Equal(["A", "B"], report.Games.Select(g => g.Game.DisplayName));               // 時間の多い順
        Assert.Equal([64, 36], report.Games.Select(g => g.SharePercent));
        Assert.Equal(new TimeSpan(2, 40, 19), report.Games[0].Time);
        Assert.Equal([2L, 1L], report.Sessions.Select(s => s.Session.Id));                    // 始まった順
        Assert.Equal(new TimeSpan(1, 29, 22), report.Sessions[0].TimeInDay);
    }

    // 日をまたぐセッションは，その日に入る分だけを数える．起動の回数は，始まった日にだけ数える
    [Fact]
    public void Build_SessionsAcrossMidnight_CountOnlyThePartInsideTheDay()
    {
        var report = Build(
            [
                Closed(1, 1, T("00:00:00").AddHours(-1), T("00:30:00")),        // 前の日の 23:00 から
                Closed(2, 1, T("23:30:00"), T("00:00:00").AddHours(25)),         // 次の日の 1:00 まで
            ],
            [G(1, "A")],
            T("00:00:00").AddDays(2));

        var row = Assert.Single(report.Games);
        Assert.Equal(TimeSpan.FromHours(1), row.Time);
        Assert.Equal(1, report.Launches);
        Assert.Equal([(Day.StartUtc, T("00:30:00")), (T("23:30:00"), Day.EndUtc)], row.Segments.Select(s => (s.StartUtc, s.EndUtc)));
        Assert.Equal([TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(30)], report.Sessions.Select(s => s.TimeInDay));
    }

    // 同時に動いたゲームは別々に数える．合計は実時間（1 時間 30 分）を超える
    [Fact]
    public void Build_GamesRunningAtTheSameTime_AreCountedSeparately()
    {
        var report = Build(
            [Closed(1, 1, T("10:00:00"), T("11:00:00")), Closed(2, 2, T("10:30:00"), T("11:30:00"))],
            [G(1, "A"), G(2, "B")],
            T("23:00:00"));

        Assert.Equal(TimeSpan.FromHours(2), report.Total);
        Assert.Equal([50, 50], report.Games.Select(g => g.SharePercent));
    }

    // 割り切れない割合は，足して 100 になるように配る（端数が同じなら上の行から）
    [Fact]
    public void Build_SharesThatDoNotDivideEvenly_StillAddUpTo100()
    {
        var report = Build(
            [
                Closed(1, 1, T("10:00:00"), T("10:10:00")),
                Closed(2, 2, T("11:00:00"), T("11:10:00")),
                Closed(3, 3, T("12:00:00"), T("12:10:00")),
            ],
            [G(1, "A"), G(2, "B"), G(3, "C")],
            T("23:00:00"));

        Assert.Equal(["A", "B", "C"], report.Games.Select(g => g.Game.DisplayName));   // 時間が同じなら，早く始まった順
        Assert.Equal([34, 33, 33], report.Games.Select(g => g.SharePercent));
    }

    // 開いたままのセッション: 最後の確認が 90 秒以内なら「いま」まで，より古ければ最後の確認まで
    [Theory]
    [InlineData("10:29:40", SessionState.Running, "00:30:00")]
    [InlineData("10:28:30", SessionState.Running, "00:30:00")]   // ちょうど 90 秒
    [InlineData("10:28:29", SessionState.Stalled, "00:28:29")]   // 91 秒
    public void Build_OpenSession_RunsUntilNowOnlyWhileItWasSeenRecently(string lastSeen, SessionState state, string time)
    {
        var report = Build([Open(1, 1, T("10:00:00"), T(lastSeen))], [G(1, "A")], T("10:30:00"));

        var row = Assert.Single(report.Games);
        Assert.Equal(TimeSpan.Parse(time, CultureInfo.InvariantCulture), row.Time);
        Assert.Equal(state == SessionState.Running, row.IsRunning);
        Assert.Equal(state, Assert.Single(row.Segments).State);
        Assert.Equal(state, Assert.Single(report.Sessions).State);
    }

    // 統合したゲームは，統合先として数える（2 段たどる）
    [Fact]
    public void Build_MergedGames_AreCountedAsTheFinalTarget()
    {
        var report = Build(
            [Closed(1, 1, T("10:00:00"), T("10:10:00")), Closed(2, 3, T("11:00:00"), T("11:20:00"))],
            [G(1, "Old", mergedInto: 2), G(2, "Middle", mergedInto: 3), G(3, "New")],
            T("23:00:00"));

        var row = Assert.Single(report.Games);
        Assert.Equal("New", row.Game.DisplayName);
        Assert.Equal(TimeSpan.FromMinutes(30), row.Time);
        Assert.All(report.Sessions, s => Assert.Equal("New", s.Game.DisplayName));
    }

    // 統合が輪になっていても止まる．統合先が一覧になければ，たどれたところまで
    [Fact]
    public void Build_MergeCycleOrMissingTarget_StillReturns()
    {
        var cycle = Build([Closed(1, 1, T("10:00:00"), T("10:10:00"))], [G(1, "A", mergedInto: 2), G(2, "B", mergedInto: 1)], T("23:00:00"));
        Assert.Equal("B", Assert.Single(cycle.Games).Game.DisplayName);

        var missing = Build([Closed(1, 1, T("10:00:00"), T("10:10:00"))], [G(1, "A", mergedInto: 9)], T("23:00:00"));
        Assert.Equal("A", Assert.Single(missing.Games).Game.DisplayName);
    }

    // 「今後記録しない」にしたゲームも，すでにある記録は出す
    [Fact]
    public void Build_IgnoredGame_IsStillShown() =>
        Assert.Single(Build([Closed(1, 1, T("10:00:00"), T("10:10:00"))], [G(1, "A", ignored: true)], T("23:00:00")).Games);

    // 時計が戻って「いま」が開始より前になった．負の時間にせず，長さ 0 で表に残す
    [Fact]
    public void Build_NowBeforeStart_CountsZeroAndKeepsTheSessionRow()
    {
        var report = Build([Open(1, 1, T("10:00:00"), T("10:00:00"))], [G(1, "A")], T("09:59:00"));

        Assert.Empty(report.Games);
        Assert.Equal(TimeSpan.Zero, report.Total);
        Assert.Equal(0, report.GamesPlayed);
        Assert.Equal(1, report.Launches);
        Assert.Equal(TimeSpan.Zero, Assert.Single(report.Sessions).TimeInDay);
    }

    // 何日も動き続けているセッション: 見ている日に入る分だけ．前の日を見れば 24 時間ぶん
    [Fact]
    public void Build_SessionRunningSinceBeforeTheDay_FillsTheDayUpToNow()
    {
        var session = Open(1, 1, T("00:00:00").AddDays(-2), T("09:59:50"));
        var today = Build([session], [G(1, "A")], T("10:00:00"));
        Assert.Equal(TimeSpan.FromHours(10), today.Total);
        Assert.Equal(0, today.Launches);
        Assert.True(Assert.Single(today.Games).IsRunning);

        var dayBefore = DayReportBuilder.Build(
            DayRange.For(new DateOnly(2026, 12, 21), TimeZoneInfo.Utc), [session], [G(1, "A")], T("10:00:00"), StalledAfter);
        Assert.Equal(TimeSpan.FromHours(24), dayBefore.Total);
        Assert.Equal(SessionState.Running, Assert.Single(dayBefore.Sessions).State);
    }

    // 何日も前に確認が途切れたままのセッションは，その日には出さない
    [Fact]
    public void Build_SessionThatStalledDaysAgo_IsNotOnTheDay()
    {
        var report = Build([Open(1, 1, T("00:00:00").AddDays(-3), T("01:00:00").AddDays(-3))], [G(1, "A")], T("10:00:00"));
        Assert.Empty(report.Sessions);
        Assert.Empty(report.Games);
    }

    [Fact]
    public void Build_NoSessions_IsEmptyWithZeroTotals()
    {
        var report = Build([], [G(1, "A")], T("10:00:00"));
        Assert.Equal((TimeSpan.Zero, 0, 0), (report.Total, report.GamesPlayed, report.Launches));
        Assert.Empty(report.Games);
        Assert.Empty(report.Sessions);
        Assert.Equal(Day, report.Range);
    }

    // 読んでいる間に足されたゲームなど，一覧にないゲームのセッションは捨てる
    [Fact]
    public void Build_SessionOfAGameNotInTheList_IsSkipped() =>
        Assert.Empty(Build([Closed(1, 7, T("10:00:00"), T("10:10:00"))], [G(1, "A")], T("23:00:00")).Sessions);
}
