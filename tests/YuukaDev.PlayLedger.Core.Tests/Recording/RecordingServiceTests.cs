namespace YuukaDev.PlayLedger.Core.Tests;

public class RecordingServiceTests
{
    private sealed record Harness(RecordingService Service, FakeProcesses Processes, FakeTimeProvider Time, List<string> Logs);

    private static Harness Make(
        TestDb t, string? watch, Func<SteamLibraryIndex>? loadSteam = null, FakeTimeProvider? time = null, IReadOnlyList<string>? ownExePaths = null,
        ISuspensionProbe? suspension = null)
    {
        time ??= new FakeTimeProvider(T("10:00:00"));
        if (watch is not null)
        {
            new SettingsRepository(t.Db).SaveRecorderSettings(RecorderSettings.Default with { WatchFolders = [watch] }, time.GetUtcNow());
        }

        var processes = new FakeProcesses();
        var logs = new List<string>();
        var service = new RecordingService(
            processes, new FakeTitles(), () => t.Db, loadSteam ?? (() => SteamLibraryIndex.Empty), time, logs.Add, ownExePaths, suspension);
        return new Harness(service, processes, time, logs);
    }

    // 全スレッドが止まっている間は，どのセッションにも入らない．再開したら，新しいセッションになる
    [Fact]
    public void RecordingService_SuspendedGame_IsNotCounted()
    {
        using var t = TestDb.Create();
        var probe = new FakeSuspensionProbe();
        var time = new FakeTimeProvider(T("12:00:00"));
        var x = Make(t, watch: @"E:\Games", time: time, suspension: probe);
        x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", time.GetUtcNow()));
        x.Service.Start();

        // 12:00:00 から 13:10:00 まで，5 秒ごと．12:10:00 の周期から 13:00:00 の直前まで，全スレッドが止まっている．
        for (var now = T("12:00:00"); now <= T("13:10:00"); now = now.AddSeconds(5))
        {
            time.SetUtcNow(now);
            probe.Stopped.Clear();
            if (now >= T("12:10:00") && now < T("13:00:00"))
            {
                probe.Stopped.Add(1);
            }

            Assert.True(x.Service.TickOnce());
        }

        x.Service.Stop();

        Assert.Equal(2L, Scalar(t.Db, "SELECT count(*) FROM sessions"));
        Assert.Equal(T("12:00:00").ToUnixTimeMilliseconds(), Scalar(t.Db, "SELECT start_utc_ms FROM sessions ORDER BY id LIMIT 1"));
        Assert.Equal(T("12:10:00").ToUnixTimeMilliseconds(), Scalar(t.Db, "SELECT end_utc_ms FROM sessions ORDER BY id LIMIT 1"));
        Assert.Equal(T("13:00:00").ToUnixTimeMilliseconds(), Scalar(t.Db, "SELECT start_utc_ms FROM sessions ORDER BY id DESC LIMIT 1"));
        Assert.Equal(T("13:10:00").ToUnixTimeMilliseconds(), Scalar(t.Db, "SELECT end_utc_ms FROM sessions ORDER BY id DESC LIMIT 1"));
    }

    // 調べ役の失敗は，続いても（判定の部品が作り直されても）1 回だけログに書く．直ったあとで，また失敗したら，もう 1 回書く
    [Fact]
    public void TickOnce_ProbeKeepsThrowing_LogsOncePerStreak()
    {
        using var t = TestDb.Create();
        var probe = new FakeSuspensionProbe { Error = new InvalidOperationException("調べられない") };
        var x = Make(t, watch: @"E:\Games", suspension: probe);
        x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
        List<string> ProbeLines() => [.. x.Logs.Where(line => line.StartsWith("error suspension probe:", StringComparison.Ordinal))];
        x.Service.Start();
        x.Service.TickOnce();
        x.Time.Advance(RecorderDefaults.SteamReloadInterval);  // Steam を読み直して，判定の部品を作り直す
        x.Service.TickOnce();

        Assert.Equal(["error suspension probe: InvalidOperationException: 調べられない"], ProbeLines());

        probe.Error = null;
        x.Service.TickOnce();
        probe.Error = new InvalidOperationException("また調べられない");
        x.Service.TickOnce();
        x.Service.TickOnce();

        Assert.Equal(
            ["error suspension probe: InvalidOperationException: 調べられない", "error suspension probe: InvalidOperationException: また調べられない"],
            ProbeLines());
    }

    // 調べ役が失敗しても，記録は続ける（止まっているものはないとする）
    [Fact]
    public void TickOnce_ProbeThrows_KeepsRecording()
    {
        using var t = TestDb.Create();
        var probe = new FakeSuspensionProbe { Error = new InvalidOperationException("調べられない") };
        var x = Make(t, watch: @"E:\Games", suspension: probe);
        x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
        x.Service.Start();

        Assert.True(x.Service.TickOnce());

        Assert.NotEmpty(probe.Calls);
        Assert.Single(new SessionRepository(t.Db).GetOpen());
    }

    // 調べ役を渡さないときは，覚えを使わない（これまでと同じく，すぐ戻ったゲームは開き直す）
    [Fact]
    public void TickOnce_WithoutProbe_IgnoresTheSuspendedMark()
    {
        using var t = TestDb.Create();
        var x = Make(t, watch: @"E:\Games");
        var game = new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow());
        x.Processes.Set(game);
        x.Service.Start();
        x.Service.TickOnce();
        x.Processes.Set();
        x.Time.Advance(TimeSpan.FromSeconds(5));
        x.Service.TickOnce();
        var store = new SuspendedGameStore(t.Db);
        store.Save(new HashSet<long> { Scalar(t.Db, "SELECT id FROM games") }, x.Time.GetUtcNow());

        x.Processes.Set(game);
        x.Time.Advance(TimeSpan.FromSeconds(5));
        x.Service.TickOnce();

        Assert.Equal(1L, Scalar(t.Db, "SELECT count(*) FROM sessions"));
        Assert.Single(new SessionRepository(t.Db).GetOpen());
        Assert.Single(store.Load());
    }

    /// <summary>別の接続で書き込みロックを握る．Dispose で離す．</summary>
    private static SqliteConnection LockFromOutside(TestDb t)
    {
        // 待ち時間を短くして，テストが速く終わるようにする．
        Exec(t.Db, "PRAGMA busy_timeout=50");
        t.Db.Connection.DefaultTimeout = 1;
        var other = new SqliteConnection($"Data Source={t.Path};Pooling=False");
        other.Open();
        using var cmd = other.CreateCommand();
        cmd.CommandText = "BEGIN IMMEDIATE";
        cmd.ExecuteNonQuery();
        return other;
    }

    [Fact]
    public void StartThenTick_RecordsFolderGame()
    {
        using var t = TestDb.Create();
        var x = Make(t, watch: @"E:\Games");
        x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
        x.Service.Start();
        Assert.True(x.Service.TickOnce());
        Assert.Single(new SessionRepository(t.Db).GetOpen());
    }

    [Fact]
    public void SettingsChangedWhileRunning_IsPickedUpOnNextTick()
    {
        using var t = TestDb.Create();
        var x = Make(t, watch: null);
        x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
        x.Service.Start();
        x.Service.TickOnce();
        Assert.Empty(new SessionRepository(t.Db).GetOpen());
        new SettingsRepository(t.Db).SaveRecorderSettings(RecorderSettings.Default with { WatchFolders = [@"E:\Games"] }, x.Time.GetUtcNow());
        x.Time.Advance(TimeSpan.FromSeconds(5));
        x.Service.TickOnce();
        Assert.Single(new SessionRepository(t.Db).GetOpen());
    }

    // 起動して最初に設定を読めた所で，言語も読む
    [Fact]
    public void LanguageId_IsReadOnStart()
    {
        using var t = TestDb.Create();
        new SettingsRepository(t.Db).SetLanguage("en", T("09:00:00"));
        var x = Make(t, watch: null);
        Assert.Null(x.Service.LanguageId);
        x.Service.Start();
        Assert.Equal("en", x.Service.LanguageId);
    }

    // 画面で言語を替えたら（版が進んだら），次の周期で読み直す
    [Fact]
    public void LanguageId_ChangedWhileRunning_IsPickedUpOnNextTick()
    {
        using var t = TestDb.Create();
        var x = Make(t, watch: null);
        x.Service.Start();
        Assert.Equal("ja", x.Service.LanguageId);
        new SettingsRepository(t.Db).SetLanguage("ja-menhera", x.Time.GetUtcNow());
        x.Time.Advance(TimeSpan.FromSeconds(5));
        x.Service.TickOnce();
        Assert.Equal("ja-menhera", x.Service.LanguageId);
    }

    // 起動のときにデータベースを開けなくても，開けるようになった周期で，言語を読む
    [Fact]
    public void LanguageId_DatabaseUnavailableAtStart_IsReadWhenItOpens()
    {
        using var t = TestDb.Create();
        new SettingsRepository(t.Db).SetLanguage("ja-kansai", T("09:00:00"));
        var unavailable = true;
        var service = new RecordingService(
            new FakeProcesses(), new FakeTitles(),
            () => unavailable ? throw new InvalidOperationException("開けない") : t.Db,
            () => SteamLibraryIndex.Empty, new FakeTimeProvider(T("10:00:00")), _ => { });
        service.Start();
        Assert.Null(service.LanguageId);
        unavailable = false;
        Assert.True(service.TickOnce());
        Assert.Equal("ja-kansai", service.LanguageId);
    }

    [Fact]
    public void Stop_ClosesOpenSessions()
    {
        using var t = TestDb.Create();
        var x = Make(t, watch: @"E:\Games");
        x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
        x.Service.Start();
        x.Service.TickOnce();
        x.Service.Stop();
        Assert.Empty(new SessionRepository(t.Db).GetOpen());
    }

    // 終了処理のあとに遅れて来た周期が，セッションを開き直さない
    [Fact]
    public void TickOnce_AfterStop_ReturnsFalseAndOpensNothing()
    {
        using var t = TestDb.Create();
        var x = Make(t, watch: @"E:\Games");
        x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
        x.Service.Start();
        x.Service.TickOnce();
        x.Service.Stop();
        x.Time.Advance(TimeSpan.FromSeconds(5));
        Assert.False(x.Service.TickOnce());
        Assert.Empty(new SessionRepository(t.Db).GetOpen());
    }

    // スリープに入る通知で閉じたあとも，見張りは続く
    [Fact]
    public void CloseSessions_ThenTick_KeepsRecording()
    {
        using var t = TestDb.Create();
        var x = Make(t, watch: @"E:\Games");
        x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
        x.Service.Start();
        x.Service.TickOnce();
        x.Service.CloseSessions();
        Assert.Empty(new SessionRepository(t.Db).GetOpen());
        x.Time.Advance(TimeSpan.FromSeconds(5));
        Assert.True(x.Service.TickOnce());
        Assert.Single(new SessionRepository(t.Db).GetOpen());
    }

    // 監視フォルダの下に置いた記録係自身は記録しない．同じ監視フォルダの別のゲームは記録する
    [Fact]
    public void OwnExeUnderWatchFolder_IsNotRecorded()
    {
        using var t = TestDb.Create();
        var x = Make(t, watch: @"D:\Tools", ownExePaths: [@"D:\Tools\PlayLedger\YuukaDev.PlayLedger.Recorder.exe"]);
        x.Processes.Set(
            new ProcessInfo(1, @"D:\Tools\PlayLedger\YuukaDev.PlayLedger.Recorder.exe", x.Time.GetUtcNow()),
            new ProcessInfo(2, @"D:\Tools\RealGame\game.exe", x.Time.GetUtcNow()));
        x.Service.Start();
        Assert.True(x.Service.TickOnce());
        Assert.Equal("RealGame", (string)ScalarObj(t.Db, "SELECT key FROM games"));
        Assert.Equal(1L, Scalar(t.Db, "SELECT count(*) FROM games"));
        Assert.Single(new SessionRepository(t.Db).GetOpen());
    }

    // 設定の 1 か所が壊れていても，ほかのゲームの記録は止めない
    [Fact]
    public void BrokenEmulatorEntryInSettings_DoesNotStopOtherGames()
    {
        using var t = TestDb.Create();
        Exec(t.Db, """
            INSERT INTO settings(key,value,updated_utc_ms) VALUES('recorder',
            '{"WatchFolders":["E:\\Games"],"Emulators":[null,{"ExePath":"E:\\Emu\\emu.exe","KindId":"mine"}],"CustomEmulatorKinds":[{"Id":"mine","DisplayName":"Mine","Platform":"X","TitlePattern":null}]}',0)
            """);
        var x = Make(t, watch: null);
        x.Processes.Set(
            new ProcessInfo(1, @"E:\Emu\emu.exe", x.Time.GetUtcNow()),
            new ProcessInfo(2, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
        x.Service.Start();
        Assert.True(x.Service.TickOnce());
        Assert.Single(new SessionRepository(t.Db).GetOpen());
    }

    // 記録係が落ちたあとの起動: ゲームがもう動いていなければ，最後に確認した時刻で閉じる
    [Fact]
    public void Start_ClosesSessionLeftOpenByPreviousRun()
    {
        using var t = TestDb.Create();
        var time = new FakeTimeProvider(T("10:00:00"));
        var first = Make(t, watch: @"E:\Games", time: time);
        first.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", time.GetUtcNow()));
        first.Service.Start();
        first.Service.TickOnce();

        time.Advance(TimeSpan.FromHours(2));
        var second = Make(t, watch: null, time: time);
        second.Service.Start();

        Assert.Empty(new SessionRepository(t.Db).GetOpen());
        Assert.Equal(T("10:00:00").ToUnixTimeMilliseconds(), Scalar(t.Db, "SELECT end_utc_ms FROM sessions"));
        Assert.Contains(second.Logs, l => l.StartsWith("closed Foo", StringComparison.Ordinal));
    }

    // 記録係が落ちたあとの起動: ゲームが動き続けていれば，同じセッションを続ける
    [Fact]
    public void Start_ContinuesSessionWhenGameIsStillRunning()
    {
        using var t = TestDb.Create();
        var time = new FakeTimeProvider(T("10:00:00"));
        var game = new ProcessInfo(1, @"E:\Games\Foo\foo.exe", time.GetUtcNow());
        var first = Make(t, watch: @"E:\Games", time: time);
        first.Processes.Set(game);
        first.Service.Start();
        first.Service.TickOnce();

        time.Advance(TimeSpan.FromSeconds(50));
        var second = Make(t, watch: null, time: time);
        second.Processes.Set(game);
        second.Service.Start();
        second.Service.TickOnce();

        Assert.Single(new SessionRepository(t.Db).GetOpen());
        Assert.Equal(1L, Scalar(t.Db, "SELECT count(*) FROM sessions"));
    }

    // 記録係が落ちている間に時計が大きく戻された．ゲームは戻る前から動き続けている．
    // 起動し直したあとの記録は「いま」から数える（プロセスの開始から数えると，戻る前の分をもう一度数える）
    [Fact]
    public void Start_AfterClockWentBackFar_StartsNewSessionAtNow()
    {
        using var t = TestDb.Create();
        var game = new ProcessInfo(1, @"E:\Games\Foo\foo.exe", T("07:30:00"));
        var first = Make(t, watch: @"E:\Games", time: new FakeTimeProvider(T("10:00:00")));
        first.Processes.Set(game);
        first.Service.Start();
        first.Service.TickOnce();                                       // 最後に確認した時刻は 10:00:00

        var time = new FakeTimeProvider(T("08:00:00"));                 // 起動し直した．時計は 2 時間戻っている
        var second = Make(t, watch: null, time: time);
        second.Processes.Set(game);
        second.Service.Start();
        time.Advance(TimeSpan.FromSeconds(5));
        second.Service.TickOnce();

        Assert.Equal(2L, Scalar(t.Db, "SELECT count(*) FROM sessions"));
        Assert.Equal(T("10:00:00").ToUnixTimeMilliseconds(), Scalar(t.Db, "SELECT end_utc_ms FROM sessions WHERE end_utc_ms IS NOT NULL"));
        Assert.Equal(T("08:00:05"), new SessionRepository(t.Db).GetOpen().Single().StartUtc);
    }

    // Review Focus 2
    [Fact]
    public void TickOnce_WhenDatabaseIsLocked_ReturnsFalseAndRecoversNextTick()
    {
        using var t = TestDb.Create();
        var x = Make(t, watch: @"E:\Games");
        x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
        x.Service.Start();
        using (LockFromOutside(t))
        {
            Assert.False(x.Service.TickOnce());                     // 落ちない
        }

        Assert.True(x.Service.TickOnce());
        Assert.Single(new SessionRepository(t.Db).GetOpen());
        Assert.Contains(x.Logs, l => l.Contains("locked", StringComparison.OrdinalIgnoreCase) || l.Contains("busy", StringComparison.OrdinalIgnoreCase));
    }

    // Review Focus 2: 起動時にロックされていても，前回の残りの始末は最初に成功した周期で行う
    [Fact]
    public void Start_WhenDatabaseIsLocked_RecoversOnFirstSuccessfulTick()
    {
        using var t = TestDb.Create();
        var time = new FakeTimeProvider(T("10:00:00"));
        var first = Make(t, watch: @"E:\Games", time: time);
        first.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", time.GetUtcNow()));
        first.Service.Start();
        first.Service.TickOnce();

        time.Advance(TimeSpan.FromHours(2));
        var second = Make(t, watch: null, time: time);
        using (LockFromOutside(t))
        {
            second.Service.Start();                                 // 落ちない
        }

        Assert.True(second.Service.TickOnce());
        Assert.Equal(T("10:00:00").ToUnixTimeMilliseconds(), Scalar(t.Db, "SELECT end_utc_ms FROM sessions"));
    }

    // 前回の残りの始末が済む前に，スリープやログオフの通知が来た．残りのセッションを「いま」で閉じない
    // （「いま」で閉じると，記録係が止まっていた時間が遊んだ時間になる．始末が「最後に確認した時刻」で閉じる）
    [Fact]
    public void CloseSessions_BeforeRecoverSucceeds_LeavesPreviousRunsSessionForRecover()
    {
        using var t = TestDb.Create();
        var time = new FakeTimeProvider(T("10:00:00"));
        var first = Make(t, watch: @"E:\Games", time: time);
        first.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", time.GetUtcNow()));
        first.Service.Start();
        first.Service.TickOnce();                                   // 最後に確認した時刻は 10:00:00

        time.Advance(TimeSpan.FromHours(2));                        // 記録係が落ち，ゲームも終わっていた
        var second = Make(t, watch: null, time: time);
        using (LockFromOutside(t))
        {
            second.Service.Start();                                 // データベースは開けたが，始末は書けなかった
        }

        second.Service.CloseSessions();
        Assert.Single(new SessionRepository(t.Db).GetOpen());

        Assert.True(second.Service.TickOnce());                     // 次の周期で始末する
        Assert.Equal(T("10:00:00").ToUnixTimeMilliseconds(), Scalar(t.Db, "SELECT end_utc_ms FROM sessions"));
    }

    // 同じ状況で「記録を止めて終了」を選んだ．残りのセッションは，次の起動の始末に任せる
    [Fact]
    public void Stop_BeforeRecoverSucceeds_LeavesPreviousRunsSessionForNextStart()
    {
        using var t = TestDb.Create();
        var time = new FakeTimeProvider(T("10:00:00"));
        var first = Make(t, watch: @"E:\Games", time: time);
        first.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", time.GetUtcNow()));
        first.Service.Start();
        first.Service.TickOnce();                                   // 最後に確認した時刻は 10:00:00

        time.Advance(TimeSpan.FromHours(2));                        // 記録係が落ち，ゲームも終わっていた
        var second = Make(t, watch: null, time: time);
        using (LockFromOutside(t))
        {
            second.Service.Start();                                 // データベースは開けたが，始末は書けなかった
        }

        second.Service.Stop();
        Assert.Single(new SessionRepository(t.Db).GetOpen());

        Make(t, watch: null, time: time).Service.Start();           // 次の起動で始末する
        Assert.Equal(T("10:00:00").ToUnixTimeMilliseconds(), Scalar(t.Db, "SELECT end_utc_ms FROM sessions"));
    }

    // データベースを開けない間は周期が失敗し，開けるようになったら記録を始める
    // （開けないときに終了すると，タスクスケジューラが毎分起動しては同じ失敗を繰り返すだけになる）
    [Fact]
    public void DatabaseCannotBeOpenedAtFirst_RecordsOnceItOpens()
    {
        using var t = TestDb.Create();
        var time = new FakeTimeProvider(T("10:00:00"));
        new SettingsRepository(t.Db).SaveRecorderSettings(RecorderSettings.Default with { WatchFolders = [@"E:\Games"] }, time.GetUtcNow());
        var available = false;
        var opened = 0;
        var processes = new FakeProcesses();
        var logs = new List<string>();
        var service = new RecordingService(
            processes,
            new FakeTitles(),
            () =>
            {
                opened++;
                return available ? t.Db : throw new IOException("データベースを開けません");
            },
            () => SteamLibraryIndex.Empty,
            time,
            logs.Add);
        processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", time.GetUtcNow()));

        service.Start();                                            // 落ちない
        Assert.False(service.TickOnce());
        Assert.Contains(logs, l => l.Contains("データベースを開けません", StringComparison.Ordinal));
        Assert.Empty(new SessionRepository(t.Db).GetOpen());

        available = true;
        Assert.True(service.TickOnce());
        Assert.Single(new SessionRepository(t.Db).GetOpen());

        // 一度開けたら，周期ごとに開き直さない．
        var openedSoFar = opened;
        Assert.True(service.TickOnce());
        Assert.Equal(openedSoFar, opened);
    }

    // データベースを開けないうちに終了やスリープの通知が来ても，開こうとしない（余計な失敗をログに足さない）
    [Fact]
    public void StopAndCloseSessions_BeforeDatabaseOpens_DoNothing()
    {
        var opened = 0;
        var logs = new List<string>();
        var service = new RecordingService(
            new FakeProcesses(),
            new FakeTitles(),
            () =>
            {
                opened++;
                throw new IOException("データベースを開けません");
            },
            () => SteamLibraryIndex.Empty,
            new FakeTimeProvider(T("10:00:00")),
            logs.Add);
        service.Start();
        Assert.Equal(1, opened);
        var logged = logs.Count;

        service.CloseSessions();
        service.Stop();

        Assert.Equal(1, opened);
        Assert.Equal(logged, logs.Count);
    }

    [Fact]
    public void ProcessSourceThrows_TickReturnsFalse_AndNextTickWorks()
    {
        using var t = TestDb.Create();
        var x = Make(t, watch: @"E:\Games");
        x.Service.Start();
        x.Processes.ThrowOnce = new InvalidOperationException("boom");
        Assert.False(x.Service.TickOnce());
        Assert.True(x.Service.TickOnce());
        Assert.Contains(x.Logs, l => l.Contains("boom", StringComparison.Ordinal));
    }

    // Review Focus 5
    [Fact]
    public void WorksWithoutSteam()
    {
        using var t = TestDb.Create();
        var x = Make(t, watch: @"E:\Games", loadSteam: () => SteamLibraryIndex.Empty);
        x.Service.Start();
        Assert.True(x.Service.TickOnce());
    }

    // Review Focus 5
    [Fact]
    public void LoadSteamThrows_IsTreatedAsNoSteam()
    {
        using var t = TestDb.Create();
        var x = Make(t, watch: @"E:\Games", loadSteam: () => throw new IOException("x"));
        x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
        x.Service.Start();
        Assert.True(x.Service.TickOnce());
        Assert.Single(new SessionRepository(t.Db).GetOpen());
    }

    [Fact]
    public void SteamGame_IsRecordedByAppId()
    {
        using var t = TestDb.Create();
        using var s = SteamFixture.Create();
        var x = Make(t, watch: null, loadSteam: () => SteamLibraryIndex.Load(s.SteamPath));
        x.Processes.Set(new ProcessInfo(1, Path.Combine(s.Library2, @"steamapps\common\Factorio\bin\factorio.exe"), x.Time.GetUtcNow()));
        x.Service.Start();
        x.Service.TickOnce();
        Assert.Equal("427520", (string)ScalarObj(t.Db, "SELECT key FROM games"));
    }

    // 記録係を動かしたまま Steam にゲームを入れた場合に備えて，ときどき読み直す
    [Fact]
    public void SteamLibrary_IsReloadedEveryTenMinutes()
    {
        using var t = TestDb.Create();
        var loads = 0;
        var x = Make(t, watch: null, loadSteam: () =>
        {
            loads++;
            return SteamLibraryIndex.Empty;
        });
        x.Service.Start();
        x.Service.TickOnce();
        Assert.Equal(1, loads);
        x.Time.Advance(RecorderDefaults.SteamReloadInterval);
        x.Service.TickOnce();
        Assert.Equal(2, loads);
    }

    [Fact]
    public void LogsSessionOpenAndClose()
    {
        using var t = TestDb.Create();
        var x = Make(t, watch: @"E:\Games");
        x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
        x.Service.Start();
        x.Service.TickOnce();
        x.Processes.Set();
        x.Time.Advance(TimeSpan.FromSeconds(5));
        x.Service.TickOnce();
        Assert.Contains("opened Foo 2026-12-22T10:00:00Z", x.Logs);
        Assert.Contains(x.Logs, l => l.StartsWith("closed Foo", StringComparison.Ordinal));
    }

    [Fact]
    public void Defaults_UseDesignValues()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), RecorderDefaults.PollInterval);
        Assert.Equal(TimeSpan.FromMinutes(10), RecorderDefaults.SteamReloadInterval);
    }
}
