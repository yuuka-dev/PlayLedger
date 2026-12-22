using System.Globalization;

namespace YuukaDev.PlayLedger.Core.Tests;

public class SessionTrackerTests
{
    private static ActiveGame Steam(string start) => new(new(GameKind.Steam, "1062090"), "Timberborn", null, T(start), true);

    private static ActiveGame Emu(string start, string title = "ラチェット") => new(new(GameKind.Emulator, $"PS2|{title}"), title, "PS2", T(start), false);

    private static (SessionTracker Tracker, SessionRepository Sessions, GameRepository Games) Make(TestDb t)
    {
        var games = new GameRepository(t.Db);
        var sessions = new SessionRepository(t.Db);
        return (new SessionTracker(games, sessions, TrackerOptions.Default), sessions, games);
    }

    private static long Count(TestDb t, string tableAndWhere) => TestHelpers.Scalar(t.Db, $"SELECT count(*) FROM {tableAndWhere}");

    private static DateTimeOffset Scalar(TestDb t, string sql) =>
        DateTimeOffset.FromUnixTimeMilliseconds(Convert.ToInt64(ScalarObj(t.Db, sql), CultureInfo.InvariantCulture));

    private static void Exec(TestDb t, string sql) => TestHelpers.Exec(t.Db, sql);

    /// <summary>別の接続で書き込みロックを握る．Dispose で離す．</summary>
    private static SqliteConnection LockFromOutside(TestDb t)
    {
        // 待ち時間を短くして，テストが速く終わるようにする．
        TestHelpers.Exec(t.Db, "PRAGMA busy_timeout=50");
        t.Db.Connection.DefaultTimeout = 1;
        var other = new SqliteConnection($"Data Source={t.Path};Pooling=False");
        other.Open();
        using var cmd = other.CreateCommand();
        cmd.CommandText = "BEGIN IMMEDIATE";
        cmd.ExecuteNonQuery();
        return other;
    }

    [Fact]
    public void Tick_NewGame_OpensSessionAtProcessStart()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        var ch = tr.Tick([Steam("10:00:00")], T("10:00:03"));
        var change = Assert.Single(ch);
        Assert.Equal(SessionChangeKind.Opened, change.Kind);
        Assert.Equal("Timberborn", change.Game.DisplayName);
        Assert.Equal(T("10:00:00"), s.GetOpen().Single().StartUtc);
    }

    // エミュレータの起動時刻ではなく，ゲームを見つけた時刻から数える
    [Fact]
    public void Tick_NewEmulatorGame_OpensSessionAtNow()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Emu("09:00:00")], T("10:00:03"));
        Assert.Equal(T("10:00:03"), s.GetOpen().Single().StartUtc);
    }

    [Fact]
    public void Tick_GameGone_ClosesAtNow()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        var ch = tr.Tick([], T("10:00:10"));
        var change = Assert.Single(ch);
        Assert.Equal(SessionChangeKind.Closed, change.Kind);
        Assert.Equal(T("10:00:10"), change.Session.EndUtc);
        Assert.Empty(s.GetOpen());
    }

    // ランチャー → 本体の受け渡し
    [Fact]
    public void Tick_RestartWithin60Seconds_ReopensSameSession()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([], T("10:00:10"));
        var ch = tr.Tick([Steam("10:00:40")], T("10:00:45"));
        Assert.Equal(SessionChangeKind.Reopened, Assert.Single(ch).Kind);
        Assert.Equal(T("10:00:00"), s.GetOpen().Single().StartUtc);
        Assert.Equal(1L, Count(t, "sessions"));

        // つなぎ直した時点で，動いているのを確認している．
        Assert.Equal(T("10:00:45"), s.GetOpen().Single().LastSeenUtc);
    }

    [Fact]
    public void Tick_RestartAfter61Seconds_OpensNewSession()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([], T("10:00:10"));
        tr.Tick([Steam("10:01:11")], T("10:01:15"));
        Assert.Equal(2L, Count(t, "sessions"));
        Assert.Equal(T("10:01:11"), s.GetOpen().Single().StartUtc);
    }

    [Fact]
    public void Tick_HeartbeatIsThrottledTo30Seconds()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([Steam("10:00:00")], T("10:00:10"));
        Assert.Equal(T("10:00:05"), s.GetOpen().Single().LastSeenUtc);
        tr.Tick([Steam("10:00:00")], T("10:00:35"));
        Assert.Equal(T("10:00:35"), s.GetOpen().Single().LastSeenUtc);
    }

    [Fact]
    public void Tick_AfterSleepGap_ClosesAtLastSeen_AndStartsNewSessionAtNow()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([Steam("10:00:00")], T("10:00:35"));
        tr.Tick([Steam("10:00:00")], T("18:00:00"));                    // 7 時間半のスリープ
        Assert.Equal(2L, Count(t, "sessions"));
        Assert.Equal(T("18:00:00"), s.GetOpen().Single().StartUtc);
        Assert.Equal(T("10:00:35"), Scalar(t, "SELECT end_utc_ms FROM sessions WHERE end_utc_ms IS NOT NULL"));
    }

    [Fact]
    public void Tick_TwoGamesAtOnce_AreTrackedIndependently()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00"), Emu("09:00:00")], T("10:00:05"));
        tr.Tick([Emu("09:00:00")], T("10:00:10"));
        Assert.Single(s.GetOpen());
        Assert.Equal(2L, Count(t, "sessions"));
    }

    // エミュレータで別のゲームに切り替えた
    [Fact]
    public void Tick_EmulatorSwitchesGame_ClosesOldAndOpensNew()
    {
        using var t = TestDb.Create();
        var (tr, s, g) = Make(t);
        tr.Tick([Emu("09:00:00", "A")], T("10:00:05"));
        var ch = tr.Tick([Emu("09:00:00", "B")], T("10:00:10"));
        Assert.Equal(2, ch.Count);
        var open = s.GetOpen().Single();
        Assert.Equal("B", g.Find(open.GameId)!.DisplayName);
        Assert.Equal(T("10:00:10"), open.StartUtc);
        Assert.Equal(T("10:00:10"), Scalar(t, "SELECT end_utc_ms FROM sessions WHERE end_utc_ms IS NOT NULL"));
    }

    [Fact]
    public void Tick_IgnoredGame_IsNotRecorded()
    {
        using var t = TestDb.Create();
        var (tr, s, g) = Make(t);
        g.SetIgnored(g.GetOrCreate(new(GameKind.Steam, "1062090"), "Timberborn", null, T("09:00:00")).Id, true);
        Assert.Empty(tr.Tick([Steam("10:00:00")], T("10:00:05")));
        Assert.Empty(s.GetOpen());
    }

    [Fact]
    public void Tick_MergedGame_RecordsUnderTarget()
    {
        using var t = TestDb.Create();
        var (tr, s, g) = Make(t);
        var a = g.GetOrCreate(new(GameKind.Steam, "1062090"), "A", null, T("09:00:00"));
        var b = g.GetOrCreate(new(GameKind.Folder, "B"), "B", null, T("09:00:00"));
        g.SetMergedInto(a.Id, b.Id);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        Assert.Equal(b.Id, s.GetOpen().Single().GameId);
    }

    // 統合元と統合先が同時に動いていても，セッションは 1 つ
    [Fact]
    public void Tick_TwoActiveKeysMergedIntoSameGame_OpenOneSession()
    {
        using var t = TestDb.Create();
        var (tr, s, g) = Make(t);
        var a = g.GetOrCreate(new(GameKind.Steam, "1062090"), "A", null, T("09:00:00"));
        var b = g.GetOrCreate(new(GameKind.Folder, "B"), "B", null, T("09:00:00"));
        g.SetMergedInto(a.Id, b.Id);
        var folderB = new ActiveGame(new(GameKind.Folder, "B"), "B", null, T("09:59:00"), true);
        tr.Tick([Steam("10:00:00"), folderB], T("10:00:05"));
        tr.Tick([Steam("10:00:00"), folderB], T("10:00:10"));
        var open = Assert.Single(s.GetOpen());
        Assert.Equal(T("09:59:00"), open.StartUtc);
        Assert.Equal(1L, Count(t, "sessions"));
    }

    // インポートで中身が入れ替わった場合
    [Fact]
    public void Tick_OpenSessionDeletedFromOutside_IsRecreated()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        Exec(t, "DELETE FROM sessions");
        tr.Tick([Steam("10:00:00")], T("10:00:10"));
        Assert.Single(s.GetOpen());
    }

    // Review Focus 1
    [Fact]
    public void Tick_WhenClockGoesBack_NeverWritesEndBeforeStart()
    {
        using var t = TestDb.Create();
        var (tr, _, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([], T("09:00:00"));
        Assert.Equal(1L, Count(t, "sessions"));
        Assert.Equal(0L, Count(t, "sessions WHERE end_utc_ms < start_utc_ms"));
    }

    // Review Focus 1: 時計を戻したあとに見つけたゲームは，プロセスの開始が「未来」になる
    [Fact]
    public void Tick_ProcessStartIsInTheFuture_StartsSessionAtNow()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("12:00:00")], T("10:00:05"));
        Assert.Equal(T("10:00:05"), s.GetOpen().Single().StartUtc);
    }

    // Review Focus 2: データベースを長く握られていただけなら，スリープ扱いにしない
    [Fact]
    public void Tick_DatabaseLockedLongerThanSleepGap_IsNotTreatedAsSleep()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        using (LockFromOutside(t))
        {
            Assert.Throws<SqliteException>(() => tr.Tick([Steam("10:00:00")], T("10:01:00")));
            Assert.Throws<SqliteException>(() => tr.Tick([Steam("10:00:00")], T("10:02:00")));
        }

        Assert.Empty(tr.Tick([Steam("10:00:00")], T("10:02:05")));
        Assert.Equal(1L, Count(t, "sessions"));
        Assert.Equal(T("10:02:05"), s.GetOpen().Single().LastSeenUtc);
    }

    // Review Focus 2: スリープから戻った最初の周期が失敗しても，次の周期でセッションを切る
    [Fact]
    public void Tick_FailsRightAfterSleep_StillSplitsSessionOnNextTick()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        using (LockFromOutside(t))
        {
            Assert.Throws<SqliteException>(() => tr.Tick([Steam("10:00:00")], T("18:00:00")));
        }

        tr.Tick([Steam("10:00:00")], T("18:00:05"));
        Assert.Equal(2L, Count(t, "sessions"));
        Assert.Equal(T("18:00:05"), s.GetOpen().Single().StartUtc);
        Assert.Equal(T("10:00:05"), Scalar(t, "SELECT end_utc_ms FROM sessions WHERE end_utc_ms IS NOT NULL"));
    }

    // ユーザーが手で直した記録は，自動のつなぎ直しで書き換えない
    [Fact]
    public void Tick_DoesNotReopenManualSession()
    {
        using var t = TestDb.Create();
        var (tr, s, g) = Make(t);
        var game = g.GetOrCreate(new(GameKind.Steam, "1062090"), "Timberborn", null, T("09:00:00"));
        var manual = s.Insert(game.Id, T("09:00:00"), T("09:00:00"), SessionOrigin.Manual);
        s.Close(manual.Id, T("09:59:50"));
        var ch = tr.Tick([Steam("10:00:00")], T("10:00:05"));
        Assert.Equal(SessionChangeKind.Opened, Assert.Single(ch).Kind);
        Assert.Equal(2L, Count(t, "sessions"));
        Assert.Equal(T("09:59:50"), Scalar(t, $"SELECT end_utc_ms FROM sessions WHERE id = {manual.Id}"));
    }

    // Review Focus 1: 進んでいた時計が直されたあと，「未来に終わった」過去のセッションへつながない
    // （デュアルブートで時計が 9 時間ずれていた，など）
    [Fact]
    public void Tick_AfterClockRollback_DoesNotReopenSessionThatEndedInTheFuture()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("19:00:00")], T("19:00:05"));
        tr.Tick([], T("19:00:10"));
        var ch = tr.Tick([Steam("11:05:00")], T("11:05:03"));     // 時計が約 8 時間戻った
        Assert.Equal(SessionChangeKind.Opened, Assert.Single(ch).Kind);
        Assert.Equal(2L, Count(t, "sessions"));

        // 時刻が大きく飛んだ直後の周期では，プロセスの開始時刻を使わず「いま」から数える
        // （飛ぶ前の時計で記録された開始時刻かもしれないため）．
        Assert.Equal(T("11:05:03"), s.GetOpen().Single().StartUtc);
        Assert.Equal(T("19:00:10"), Scalar(t, "SELECT end_utc_ms FROM sessions WHERE end_utc_ms IS NOT NULL"));
    }

    // 遊んでいる最中に時計が大きく戻ったら，戻る前に確認できた時刻までを残し，戻ったあとは新しいセッションにする
    // （切らずに続けると，閉じる時刻が開始より前になり，それまでの記録が長さ 0 になる）
    [Fact]
    public void Tick_ClockGoesBackFarWhilePlaying_KeepsTimeBeforeTheRollbackAndStartsNewSession()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([Steam("10:00:00")], T("10:01:05"));
        tr.Tick([Steam("10:00:00")], T("10:02:05"));
        tr.Tick([Steam("10:00:00")], T("09:00:00"));                    // 時計が 1 時間戻った
        tr.Tick([], T("09:00:10"));                                     // ゲームを終えた
        Assert.Empty(s.GetOpen());
        Assert.Equal(2L, Count(t, "sessions"));
        Assert.Equal(T("10:00:00"), Scalar(t, "SELECT start_utc_ms FROM sessions ORDER BY id LIMIT 1"));
        Assert.Equal(T("10:02:05"), Scalar(t, "SELECT end_utc_ms FROM sessions ORDER BY id LIMIT 1"));
        Assert.Equal(T("09:00:00"), Scalar(t, "SELECT start_utc_ms FROM sessions ORDER BY id DESC LIMIT 1"));
        Assert.Equal(T("09:00:10"), Scalar(t, "SELECT end_utc_ms FROM sessions ORDER BY id DESC LIMIT 1"));
    }

    // 時計が少し戻っただけなら，セッションは切らない．閉じる時刻は，動いているのを確認できた時刻より前にしない
    [Fact]
    public void Tick_ClockGoesBackSlightly_ClosesNoEarlierThanLastSeen()
    {
        using var t = TestDb.Create();
        var (tr, _, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([Steam("10:00:00")], T("10:00:35"));                    // 最後に確認した時刻は 10:00:35
        var ch = tr.Tick([], T("10:00:20"));                            // 時計が 15 秒戻り，ゲームも終わっていた
        Assert.Equal(T("10:00:35"), Assert.Single(ch).Session.EndUtc);
        Assert.Equal(1L, Count(t, "sessions"));
        Assert.Equal(T("10:00:35"), Scalar(t, "SELECT end_utc_ms FROM sessions"));
    }

    // 時計が少し戻っても，「最後に確認した時刻」の書き込みを止めない
    [Fact]
    public void Tick_ClockGoesBackSlightly_KeepsWritingLastSeen()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([Steam("10:00:00")], T("10:00:35"));
        tr.Tick([Steam("10:00:00")], T("10:00:20"));                    // 時計が 15 秒戻った
        tr.Tick([Steam("10:00:00")], T("10:00:50"));                    // 戻ってから 30 秒
        Assert.Equal(T("10:00:50"), s.GetOpen().Single().LastSeenUtc);
        Assert.Equal(1L, Count(t, "sessions"));
    }

    // スリープとみなす間隔（90 秒）ちょうどでは切らない．超えたら切る．進んでも戻っても同じ
    [Theory]
    [InlineData("10:02:05", 1L)]    // 90 秒進んだ
    [InlineData("10:02:06", 2L)]    // 91 秒進んだ
    [InlineData("09:59:05", 1L)]    // 90 秒戻った
    [InlineData("09:59:04", 2L)]    // 91 秒戻った
    public void Tick_SplitsSessionOnlyWhenTheGapExceedsSleepGap(string next, long expectedSessions)
    {
        using var t = TestDb.Create();
        var (tr, _, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([Steam("10:00:00")], T("10:00:35"));
        tr.Tick([Steam("10:00:00")], T(next));
        Assert.Equal(expectedSessions, Count(t, "sessions"));
    }

    // 大きく戻った直後は，閉じたばかりの記録につなぎ直さない
    // （「最後に確認した時刻」は 30 秒ごとにしか書かないので，戻った先との差が 90 秒以内に見えることがある）
    [Fact]
    public void Tick_ClockGoesBackFar_LastSeenWithinSleepGapOfNow_StillSplitsSession()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));                    // 最後に確認した時刻は 10:00:05
        tr.Tick([Steam("10:00:00")], T("10:00:30"));                    // まだ 30 秒たっていないので書かない
        tr.Tick([Steam("10:00:00")], T("09:58:55"));                    // 95 秒戻った．10:00:05 との差は 70 秒
        Assert.Equal(2L, Count(t, "sessions"));
        Assert.Equal(T("09:58:55"), s.GetOpen().Single().StartUtc);
        Assert.Equal(T("10:00:05"), Scalar(t, "SELECT end_utc_ms FROM sessions WHERE end_utc_ms IS NOT NULL"));
    }

    // 時計が少し戻った直後にランチャーが終わり，本体が続けて始まった．
    // 少しの戻りでは切らない決まりなので，この受け渡しも 1 本につなぐ
    [Fact]
    public void Tick_ClockGoesBackSlightly_ThenRestartWithin60Seconds_ReopensSameSession()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([Steam("10:00:00")], T("10:00:35"));                    // 最後に確認した時刻は 10:00:35
        tr.Tick([], T("10:00:00"));                                     // 時計が 35 秒戻り，ランチャーも終わっていた（10:00:35 で閉じる）
        var ch = tr.Tick([Steam("10:00:02")], T("10:00:05"));           // 本体が始まった
        Assert.Equal(SessionChangeKind.Reopened, Assert.Single(ch).Kind);
        Assert.Equal(1L, Count(t, "sessions"));

        // 戻る前に確認できた時刻は，開き直しても残す．
        Assert.Equal(T("10:00:35"), s.GetOpen().Single().LastSeenUtc);
    }

    // 終了が少し先（時計が少し戻った）の記録をつなぎ直し，時計が追いつく前にまた終わった．
    // いったん書いた終了より前では閉じない（閉じると，記録済みの時間が減る）
    [Fact]
    public void Tick_ReopenedSessionWhoseEndIsAheadOfTheClock_NeverEndsBeforeItsFormerEnd()
    {
        using var t = TestDb.Create();
        var (tr, _, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([Steam("10:00:00")], T("10:00:35"));                    // 最後に確認した時刻は 10:00:35
        tr.Tick([], T("10:00:55"));                                     // ランチャーが終わった．終了は 10:00:55
        tr.Tick([Steam("10:00:02")], T("10:00:05"));                    // 時計が 50 秒戻り，本体が始まった（つなぐ）
        tr.Tick([], T("10:00:15"));                                     // 時計が追いつく前に，また終わった
        Assert.Equal(1L, Count(t, "sessions"));
        Assert.Equal(T("10:00:55"), Scalar(t, "SELECT end_utc_ms FROM sessions"));
    }

    // 同じ形で，つなぎ直したあとに記録係が落ちた．起動時の始末でも，いったん書いた終了より前では閉じない
    [Fact]
    public void Recover_ReopenedSessionWhoseEndWasAheadOfTheClock_NeverEndsBeforeItsFormerEnd()
    {
        using var t = TestDb.Create();
        var (tr, _, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([Steam("10:00:00")], T("10:00:35"));                    // 最後に確認した時刻は 10:00:35
        tr.Tick([], T("10:00:55"));                                     // 終了は 10:00:55
        tr.Tick([Steam("10:00:02")], T("10:00:05"));                    // 時計が 50 秒戻り，本体が始まった（つなぐ）
        var (tr2, _, _) = Make(t);                                         // 記録係が落ちて起動し直した．ゲームはもう動いていない
        tr2.Recover([], T("10:00:15"));
        Assert.Equal(1L, Count(t, "sessions"));
        Assert.Equal(T("10:00:55"), Scalar(t, "SELECT end_utc_ms FROM sessions"));
    }

    // 「時計が大きく戻された」とみなす境界は，スリープとみなす間隔（90 秒）と同じ．
    // 最後に閉じた記録の終了が，いまよりちょうど 90 秒先まではつなぐ
    [Theory]
    [InlineData("10:00:30", SessionChangeKind.Reopened)]    // 最後の終了（10:02:00）は，いまより 90 秒先
    [InlineData("10:00:29", SessionChangeKind.Opened)]      // 91 秒先
    public void Tick_LastSessionEndedInTheFuture_ReopensOnlyWithinSleepGap(string now, SessionChangeKind expected)
    {
        using var t = TestDb.Create();
        var (tr, _, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.CloseAll(T("10:02:00"));
        var (tr2, _, _) = Make(t);                                         // 記録を再開した．時計は戻っている
        Assert.Equal(expected, Assert.Single(tr2.Tick([Steam("10:00:00")], T(now))).Kind);
    }

    // 記録を止めている間に時計が大きく戻された．ゲームのプロセスは戻る前から動いている．
    // 新しいセッションは「いま」から数える（プロセスの開始時刻は戻る前の時計のものなので，
    // 使うと，戻る前に閉じた記録と同じ時間をもう一度数える）
    [Fact]
    public void Tick_LastSessionEndedFarInTheFuture_StartsNewSessionAtNow()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("07:30:00")], T("10:00:05"));
        tr.CloseAll(T("10:01:05"));                                     // 記録を止めた．ゲームは動いたまま
        var (tr2, _, _) = Make(t);                                         // 記録を再開した．時計は 2 時間戻っている
        Assert.Empty(tr2.Recover([Steam("07:30:00")], T("08:00:00")));
        tr2.Tick([Steam("07:30:00")], T("08:00:05"));
        Assert.Equal(2L, Count(t, "sessions"));
        Assert.Equal(T("08:00:05"), s.GetOpen().Single().StartUtc);
    }

    [Fact]
    public void Recover_ProcessStillRunning_ContinuesSession()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        var (tr2, _, _) = Make(t);                                         // 記録係が落ちて起動し直した
        Assert.Empty(tr2.Recover([Steam("10:00:00")], T("10:00:50")));
        Assert.Equal(T("10:00:50"), s.GetOpen().Single().LastSeenUtc);
        Assert.Empty(tr2.Tick([Steam("10:00:00")], T("10:00:55")));
        Assert.Equal(1L, Count(t, "sessions"));

        // 起動時に書いたばかりなので，30 秒たつまでは書き直さない．
        Assert.Equal(T("10:00:50"), s.GetOpen().Single().LastSeenUtc);
    }

    // 起動時の始末のあと，最初の周期までに長く空いたら（起動してすぐスリープに入った），飛びとして切る
    [Fact]
    public void Recover_ThenLongGapBeforeFirstTick_SplitsSession()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        var (tr2, _, _) = Make(t);
        tr2.Recover([Steam("10:00:00")], T("10:00:50"));                 // 続ける．最後に確認した時刻は 10:00:50
        tr2.Tick([Steam("10:00:00")], T("18:00:00"));
        Assert.Equal(2L, Count(t, "sessions"));
        Assert.Equal(T("10:00:50"), Scalar(t, "SELECT end_utc_ms FROM sessions WHERE end_utc_ms IS NOT NULL"));
        Assert.Equal(T("18:00:00"), s.GetOpen().Single().StartUtc);
    }

    [Fact]
    public void Recover_ProcessGone_ClosesAtLastSeen()
    {
        using var t = TestDb.Create();
        var (tr, _, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        var (tr2, _, _) = Make(t);
        Assert.Equal(SessionChangeKind.Closed, Assert.Single(tr2.Recover([], T("12:00:00"))).Kind);
        Assert.Equal(T("10:00:05"), Scalar(t, "SELECT end_utc_ms FROM sessions"));
    }

    [Fact]
    public void Recover_SameGameButProcessStartedAfterLastSeen_ClosesOldOne()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        var (tr2, _, _) = Make(t);
        tr2.Recover([Steam("11:00:00")], T("11:00:10"));
        Assert.Empty(s.GetOpen());
        tr2.Tick([Steam("11:00:00")], T("11:00:15"));
        Assert.Equal(T("11:00:00"), s.GetOpen().Single().StartUtc);
        Assert.Equal(2L, Count(t, "sessions"));
    }

    // 起動し直したときに時計が大きく戻っていたら，続けずに「最後に確認した時刻」で閉じる
    // （続けると，時計が追いつくまでの間に遊んだ分が記録されない）
    [Fact]
    public void Recover_ClockWentBackFar_ClosesAtLastSeenAndStartsNewSession()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([Steam("10:00:00")], T("10:01:05"));
        var (tr2, _, _) = Make(t);                                         // 起動し直した．時計は 2 時間戻っている
        Assert.Equal(SessionChangeKind.Closed, Assert.Single(tr2.Recover([Steam("10:00:00")], T("08:00:00"))).Kind);
        tr2.Tick([Steam("10:00:00")], T("08:00:05"));
        Assert.Equal(2L, Count(t, "sessions"));
        Assert.Equal(T("10:01:05"), Scalar(t, "SELECT end_utc_ms FROM sessions WHERE end_utc_ms IS NOT NULL"));
        Assert.Equal(T("08:00:05"), s.GetOpen().Single().StartUtc);
    }

    // 時計のずれが小さければ（スリープとみなす間隔以内），起動し直しても同じセッションを続ける
    [Fact]
    public void Recover_ClockWentBackSlightly_ContinuesSession()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([Steam("10:00:00")], T("10:01:05"));
        var (tr2, _, _) = Make(t);
        Assert.Empty(tr2.Recover([Steam("10:00:00")], T("10:00:30")));    // 35 秒戻っている
        Assert.Single(s.GetOpen());
        Assert.Equal(1L, Count(t, "sessions"));
    }

    // 起動し直したときの境界も 90 秒．ちょうど 90 秒の戻りまでは続け，超えたら閉じて新しく始める
    [Theory]
    [InlineData("09:59:35", 1L)]    // 90 秒戻っている
    [InlineData("09:59:34", 2L)]    // 91 秒戻っている
    public void Recover_ContinuesOnlyWhenTheClockWentBackWithinSleepGap(string now, long expectedSessions)
    {
        using var t = TestDb.Create();
        var (tr, _, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([Steam("10:00:00")], T("10:01:05"));                    // 最後に確認した時刻は 10:01:05
        var (tr2, _, _) = Make(t);
        tr2.Recover([Steam("10:00:00")], T(now));
        tr2.Tick([Steam("10:00:00")], T(now));
        Assert.Equal(expectedSessions, Count(t, "sessions"));
    }

    // 起動し直したときに時計が大きく戻っていて，ゲームのプロセスは戻る前から動き続けている．
    // 新しいセッションは「いま」から数える（プロセスの開始時刻は戻る前の時計のものなので，
    // 使うと，閉じたばかりの記録と同じ開始になり，戻る前の分をもう一度数える）
    [Fact]
    public void Recover_ClockWentBackFar_ProcessStartedBeforeNow_StartsNewSessionAtNow()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("07:30:00")], T("10:00:05"));
        tr.Tick([Steam("07:30:00")], T("10:01:05"));
        var (tr2, _, _) = Make(t);                                         // 起動し直した．時計は 2 時間戻っている
        tr2.Recover([Steam("07:30:00")], T("08:00:00"));
        tr2.Tick([Steam("07:30:00")], T("08:00:05"));
        Assert.Equal(2L, Count(t, "sessions"));
        Assert.Equal(T("10:01:05"), Scalar(t, "SELECT end_utc_ms FROM sessions WHERE end_utc_ms IS NOT NULL"));
        Assert.Equal(T("08:00:05"), s.GetOpen().Single().StartUtc);
    }

    // 起動時に「大きく戻った」と見て閉じた記録を，次の周期で開き直さない
    // （5 秒たつと，閉じた時刻との差が 90 秒以内に見えることがある）
    [Fact]
    public void Recover_ClockWentBackJustOverSleepGap_NextTickDoesNotReopenTheClosedSession()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("09:00:00")], T("10:00:05"));                    // 最後に確認した時刻は 10:00:05
        var (tr2, _, _) = Make(t);                                         // 起動し直した．時計は 93 秒戻っている
        tr2.Recover([Steam("09:00:00")], T("09:58:32"));
        tr2.Tick([Steam("09:00:00")], T("09:58:37"));                   // 次の周期．10:00:05 との差は 88 秒
        Assert.Equal(2L, Count(t, "sessions"));
        Assert.Equal(T("09:58:37"), s.GetOpen().Single().StartUtc);
    }

    [Fact]
    public void CloseAll_ClosesEverythingAtNow()
    {
        using var t = TestDb.Create();
        var (tr, s, _) = Make(t);
        tr.Tick([Steam("10:00:00"), Emu("09:00:00")], T("10:00:05"));
        Assert.Equal(2, tr.CloseAll(T("10:10:00")).Count);
        Assert.Empty(s.GetOpen());
        Assert.Equal(2L, Count(t, $"sessions WHERE end_utc_ms = {T("10:10:00").ToUnixTimeMilliseconds()}"));
    }

    // 時計が戻った直後に終了しても，動いているのを確認できた時刻より前では閉じない
    [Fact]
    public void CloseAll_AfterClockWentBack_ClosesNoEarlierThanLastSeen()
    {
        using var t = TestDb.Create();
        var (tr, _, _) = Make(t);
        tr.Tick([Steam("10:00:00")], T("10:00:05"));
        tr.Tick([Steam("10:00:00")], T("10:00:35"));
        tr.CloseAll(T("10:00:20"));
        Assert.Equal(T("10:00:35"), Scalar(t, "SELECT end_utc_ms FROM sessions"));
    }

    [Fact]
    public void Options_Default_UsesDesignValues()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), TrackerOptions.Default.MergeGap);
        Assert.Equal(TimeSpan.FromSeconds(90), TrackerOptions.Default.SleepGap);
        Assert.Equal(TimeSpan.FromSeconds(30), TrackerOptions.Default.HeartbeatInterval);
    }

    [Fact]
    public void Options_SleepGapNotGreaterThanMergeGap_Throws()
    {
        Assert.Throws<ArgumentException>(() => new TrackerOptions(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(30)));
    }
}
