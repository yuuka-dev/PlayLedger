using YuukaDev.PlayLedger.Core.DepartureLock;
using static YuukaDev.PlayLedger.Core.Tests.LockEngineFixture;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>
/// 1 周期ぶんの実行のテスト．データベースと状態と依頼は一時フォルダの本物で，プロセスまわりは代役．
/// データベースには，監視フォルダ D:\Games の記録の設定と，設定 W（水曜 20:00．2026-12-23 の回は 11:00Z〜12:00Z，締め切り 08:00Z）を入れる．
/// </summary>
public sealed class LockServiceTests : IDisposable
{
    private const string FooExe = @"D:\Games\Foo\foo.exe";
    private const string BarExe = @"D:\Games\Bar\bar.exe";

    private readonly TestDb _db = TestDb.Create();
    private readonly TempFolder _temp = new();
    private readonly FakeTimeProvider _time = new(At("00:00:00"));
    private readonly FakeProcesses _processes = new();
    private readonly FakeTitles _titles = new();
    private readonly FakeProbe _probe = new();
    private readonly FakeController _controller;
    private readonly FakeFullscreen _fullscreen = new();
    private readonly FakeMarks _marks = new();
    private readonly List<string> _logs = [];

    public LockServiceTests()
    {
        _controller = new FakeController(_probe);
        var settings = new SettingsRepository(_db.Db);
        settings.SaveRecorderSettings(RecorderSettings.Default with { WatchFolders = [@"D:\Games"] }, At("00:00:00"));
        settings.UpdateLockSettings(_ => LockTestSettings.W(), At("00:00:00"));
    }

    private string StatePath => _temp.File("lock-state.json");

    private string RequestPath => _temp.File("lock-request.json");

    private string DeclarePath => _temp.File("lock-declare.json");

    public void Dispose()
    {
        _db.Dispose();
        _temp.Dispose();
    }

    // 始まりの周期で，動いているゲームを止める．台帳は，止める前に書いてある
    [Fact]
    public void Tick_AtStart_SuspendsTheGame_AndTheStateFileHasTheLedger()
    {
        var service = Service();
        Running(FooProcess());
        IReadOnlyList<LedgerEntry>? ledgerBeforeSuspend = null;
        _controller.OnSuspend = _ => ledgerBeforeSuspend = Saved().Ledger;
        SetNow("11:00:00");

        var result = service.Tick();

        Assert.Equal(["suspend 1"], _controller.Calls);
        Assert.Equal(LedgerStage.BeforeSuspend, Assert.Single(ledgerBeforeSuspend!).Stage);
        var entry = Assert.Single(Saved().Ledger);
        Assert.Equal((LedgerStage.Suspended, 1, Foo), (entry.Stage, entry.SuspendCount, entry.Group));
        Assert.Equal(DialogMode.Locked, result.View.Mode);
        Assert.Equal("Tokyo Standard Time", result.TimeZoneId);
        Assert.Equal("ja", service.LanguageId);
    }

    // 台帳を書けなければ止めない．書けるようになった周期で，台帳に書いてから止める
    [Fact]
    public void Tick_StateCannotBeSaved_DoesNotSuspend_ThenSuspendsWhenItCan()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("10:59:58");
        service.Tick();

        IReadOnlyList<LedgerEntry>? ledgerBeforeSuspend = null;
        _controller.OnSuspend = _ => ledgerBeforeSuspend = Saved().Ledger;
        using (new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            SetNow("11:00:00");
            service.Tick();
        }

        Assert.Empty(_controller.Calls);
        Assert.Contains(_logs, line => line.Contains("could not save the state", StringComparison.Ordinal));

        Advance(2);
        service.Tick();

        Assert.Equal(["suspend 1"], _controller.Calls);
        Assert.Equal(Foo, Assert.Single(ledgerBeforeSuspend!).Group);
        Assert.Equal(LedgerStage.Suspended, Assert.Single(Saved().Ledger).Stage);
    }

    // 台帳を書けなかったまとまりでは，止めるのだけを見送る（終了は行う）
    [Fact]
    public void Tick_StateCannotBeSaved_StillTerminates_ButDoesNotSuspend()
    {
        var service = Service();
        SetNow("10:59:58");
        service.Tick();

        using var held = new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.None);
        SetNow("11:00:05");
        Running(new ProcessInfo(2, BarExe, At("10:00:00")), FooProcess(start: "11:00:03"));
        service.Tick();

        Assert.Equal(["terminate 1"], _controller.Calls);
    }

    // 状態を読めなければ，空として始めて，台帳を読めなかった印を立てて保存する
    [Fact]
    public void Tick_BrokenStateFile_StartsEmpty_AndMarksLedgerUnreadable()
    {
        File.WriteAllText(StatePath, "x");
        SetNow("01:00:00");

        Service().Tick();

        var state = Saved();
        Assert.True(state.LedgerUnreadable);
        Assert.Empty(state.Ledger);
        Assert.Contains(_logs, line => line.Contains("could not read the state", StringComparison.Ordinal));
    }

    // データベースを読めないときは，状態に持っている出発ロックの設定の写しで動く．
    // 記録の設定の写しはないので，データベースなしで見分けられる，Steam のゲームで確かめる
    [Fact]
    public void Tick_DatabaseUnreadable_UsesLastGoodSettings()
    {
        var exe = InstallSteamGame();
        SetNow("07:00:00");
        Service(loadSteam: () => SteamLibraryIndex.Load(_temp.Path)).Tick();
        Assert.Empty(Saved().Rounds); // 締め切りの前なので，まだ確定していない
        Assert.NotNull(Saved().LastGoodSettings);

        var service = Service(openDatabase: () => null, loadSteam: () => SteamLibraryIndex.Load(_temp.Path));
        Running(new ProcessInfo(1, exe, At("10:00:00")));
        SetNow("11:00:00");
        service.Tick();

        Assert.Equal(["suspend 1"], _controller.Calls);
    }

    // 動いている間にデータベースを読めなくなっても，最後に読めた記録の設定と，出発ロックの設定の写しで動き続ける
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tick_DatabaseBecomesUnreadable_KeepsUsingWhatWasRead(bool throws)
    {
        var broken = false;
        var service = Service(openDatabase: () =>
        {
            if (broken && throws)
            {
                throw new InvalidOperationException("boom");
            }

            return broken ? null : OpenDatabase();
        });
        SetNow("07:00:00");
        service.Tick();

        broken = true;
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();

        Assert.Equal(["suspend 1"], _controller.Calls);
        Assert.Equal(throws, _logs.Any(line => line.Contains("could not read the database", StringComparison.Ordinal)));
    }

    // 出発ロックの設定が壊れていたら，写しで動く
    [Fact]
    public void Tick_BrokenLockSettings_UsesTheCopy()
    {
        var service = Service();
        SetNow("07:00:00");
        service.Tick();
        Exec(_db.Db, "UPDATE settings SET value = 'x' WHERE key = 'lock'");
        new SettingsRepository(_db.Db).SetLanguage("ja", _time.GetUtcNow()); // 版の番号を進めて，読み直させる

        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();

        Assert.Equal(["suspend 1"], _controller.Calls);
        Assert.Contains(_logs, line => line.Contains("lock settings", StringComparison.Ordinal));
    }

    // 出発ロックの設定が一度も保存されていなければ，回を決めない
    [Fact]
    public void Tick_NoSettingsEver_DoesNothing()
    {
        Exec(_db.Db, "DELETE FROM settings WHERE key = 'lock'");
        Running(FooProcess());
        SetNow("11:00:00");

        var result = Service().Tick();

        Assert.Empty(_controller.Calls);
        Assert.Empty(Saved().Rounds);
        Assert.Equal(DialogMode.None, result.View.Mode);
    }

    // games 表を一度も読めていなければ，回を確定しない（触らないゲームの写しには，あとから足せないため）
    [Fact]
    public void Tick_GamesTableUnreadable_DoesNotConfirmWithoutACopy()
    {
        Exec(_db.Db, "DROP TABLE games");
        Running(FooProcess());
        SetNow("11:00:00");

        Service().Tick();

        Assert.Empty(_controller.Calls);
        Assert.Empty(Saved().Rounds);
        Assert.Null(Saved().LastGoodSettings);
    }

    // 設定の変更は，5 秒以内に読み直す（4 秒では，まだ読まない）
    [Fact]
    public void Tick_SettingsChanged_IsReadWithin5Seconds()
    {
        var service = Service();
        SetNow("07:00:00");
        service.Tick();
        ChangeLockSettings(s => s with
        {
            Weekly = new Dictionary<DayOfWeek, TimeOnly> { [DayOfWeek.Wednesday] = new(21, 0) },
        });

        Advance(4);
        service.Tick();
        Assert.Equal(new TimeOnly(20, 0), Saved().LastGoodSettings!.Weekly[DayOfWeek.Wednesday]);

        Advance(1);
        service.Tick();
        Assert.Equal(new TimeOnly(21, 0), Saved().LastGoodSettings!.Weekly[DayOfWeek.Wednesday]);

        SetNow("09:00:00"); // 21:00 の回の締め切り
        service.Tick();
        Assert.Equal(At("12:00:00"), Assert.Single(Saved().Rounds).StartUtc);
    }

    // 「今後記録しない」にしたゲームは，止めない
    [Fact]
    public void Tick_GameIgnoredInGamesTable_IsNotStopped()
    {
        var games = new GameRepository(_db.Db);
        games.SetIgnored(games.GetOrCreate(Foo, "Foo", null, At("00:00:00")).Id, true);
        Running(FooProcess(), new ProcessInfo(2, BarExe, At("10:00:00")));
        SetNow("11:00:00");

        Service().Tick();

        Assert.Equal(["suspend 2"], _controller.Calls);
    }

    // 締め切りのあとに足した AI 用の印は，その回には効かない
    [Fact]
    public void Tick_AiGame_AddedAfterConfirmation_IsStillStopped()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("09:00:00");
        service.Tick();
        Assert.Single(Saved().Rounds);
        ChangeLockSettings(s => s with { AiGames = [Foo] });

        SetNow("11:00:00");
        service.Tick();

        Assert.Contains(Foo, Saved().LastGoodUntouched.AiKeys);
        Assert.Equal(["suspend 1"], _controller.Calls);
    }

    // 自分たちの exe は，監視フォルダの下にあっても，相手にしない
    [Fact]
    public void Tick_OwnExe_IsNeverATarget()
    {
        const string Own = @"D:\Games\PlayLedger\YuukaDev.PlayLedger.Lock.exe";
        Running(FooProcess(), new ProcessInfo(2, Own, At("10:00:00")));
        SetNow("11:00:00");

        Service(ownExePaths: [Own]).Tick();

        Assert.Equal(["suspend 1"], _controller.Calls);
    }

    // 依頼のファイルの「外す」を取り込んで，戻して，ファイルを消す
    [Fact]
    public void Tick_ReleaseRequestFile_IsApplied_AndDeleted()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();

        Advance(1);
        WriteRequest(LockRequestKind.Release);
        service.Tick();

        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.False(File.Exists(RequestPath));
        var state = Saved();
        Assert.Contains("r1", state.HandledRequests);
        Assert.True(Assert.Single(state.Rounds).Released);

        Advance(1);
        service.Tick();
        Assert.Equal(2, _controller.Calls.Count); // 外した回は，もう止めない
    }

    // 作られてから 60 秒を超えた依頼は，取り込まずに消す．60 秒ちょうどは，効く
    [Theory]
    [InlineData(61, false)]
    [InlineData(60, true)]
    public void Tick_StaleQuitRequest_IsDiscarded(int ageSeconds, bool exits)
    {
        SetNow("07:00:00");
        WriteRequest(LockRequestKind.Quit, age: TimeSpan.FromSeconds(ageSeconds));

        var result = Service().Tick();

        Assert.Equal(exits, result.Exit);
        Assert.False(File.Exists(RequestPath));
    }

    // 回がなければ，「終わる」の依頼で終わる
    [Fact]
    public void Tick_QuitRequest_OutsideRound_ReturnsExit()
    {
        SetNow("07:00:00");
        WriteRequest(LockRequestKind.Quit);

        Assert.True(Service().Tick().Exit);
    }

    // 「終わる」で戻す操作があっても，戻したあとの反映で，終わることを忘れない
    [Fact]
    public void Tick_QuitRequest_WithStoppedGames_ResumesThemAndStillExits()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();
        SetNow("12:00:00");
        WriteRequest(LockRequestKind.Quit);

        var result = service.Tick();

        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.True(result.Exit);
    }

    // 回の最中でなければ，まだ決めていないエミュレータは，止めも終了もさせない
    [Fact]
    public void Tick_OutsideTheRound_DoesNotStopAnUndecidedEmulator()
    {
        const string Emulator = @"E:\Emu\pcsx2-qt.exe";
        new SettingsRepository(_db.Db).SaveRecorderSettings(
            RecorderSettings.Default with { Emulators = [new EmulatorRegistration(Emulator, "pcsx2-qt")] }, At("00:00:00"));
        _titles.Set(5, "Some Game");
        var service = Service();

        Running(new ProcessInfo(5, Emulator, At("09:59:50")));
        SetNow("10:00:00"); // 回は確定しているが，まだ始まっていない
        service.Tick();
        Running(new ProcessInfo(5, Emulator, At("11:59:59")));
        SetNow("12:00:00"); // 回が終わった
        service.Tick();

        Assert.Empty(_controller.Calls);
        Assert.Empty(Assert.Single(Saved().Rounds).EmulatorDecisions);
    }

    // 周期が例外で終わったら，依頼は消さずに，次の周期でもう一度読む
    [Fact]
    public void Tick_Fails_KeepsTheReleaseRequest_ForTheNextTick()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();

        Advance(1);
        WriteRequest(LockRequestKind.Release);
        _processes.ThrowOnce = new IOException("boom");
        service.Tick();
        Assert.True(File.Exists(RequestPath));

        Advance(5);
        service.Tick();

        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.False(File.Exists(RequestPath));
    }

    // 状態を保存できなかった周期には，依頼を消さない（外したことがメモリにしかないので）．保存できた周期に消す．二度は効かない
    [Fact]
    public void Tick_StateCannotBeSaved_KeepsTheRequest_UntilItIsSaved()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();

        Advance(1);
        WriteRequest(LockRequestKind.Release);
        using (new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            service.Tick();
        }

        Assert.True(File.Exists(RequestPath));

        Advance(1);
        service.Tick();

        Assert.False(File.Exists(RequestPath));
        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.Contains("r1", Saved().HandledRequests);
    }

    // 取り込んだ依頼を消す前に，別の依頼が置かれたら，残して次の周期で読む
    [Fact]
    public void Tick_NewRequestWhileWorking_IsNotDeleted()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();

        Advance(1);
        WriteRequest(LockRequestKind.Release, "r1");
        _controller.OnResume = _ => WriteRequest(LockRequestKind.Release, "r2");
        service.Tick();
        Assert.True(File.Exists(RequestPath));

        _controller.OnResume = null;
        Advance(1);
        service.Tick();

        Assert.False(File.Exists(RequestPath));
        Assert.Equal(["r1", "r2"], Saved().HandledRequests);
    }

    // 落ちて起き直したら，台帳を実際のプロセスに突き合わせる: 消えていれば外し，止まったままなら残す
    [Fact]
    public void Tick_Restart_ReconcilesTheLedger()
    {
        Running(FooProcess(), new ProcessInfo(2, BarExe, At("10:00:00")));
        SetNow("11:00:00");
        Service().Tick();
        Assert.Equal(2, Saved().Ledger.Count);

        Running(new ProcessInfo(2, BarExe, At("10:00:00")));
        Advance(5);
        Service().Tick();

        Assert.Equal(Bar, Assert.Single(Saved().Ledger).Group);
        Assert.Equal(["suspend 1", "suspend 2"], _controller.Calls);
    }

    // エミュレータを触るかは，回で初めて見たときに決めて覚え，起き直しても変えない
    [Fact]
    public void Tick_EmulatorDecision_IsSaved_AndKeptAfterRestart()
    {
        const string Emulator = @"E:\Emu\pcsx2-qt.exe";
        new SettingsRepository(_db.Db).SaveRecorderSettings(
            RecorderSettings.Default with { Emulators = [new EmulatorRegistration(Emulator, "pcsx2-qt")] }, At("00:00:00"));
        ChangeLockSettings(s => s with { AiGames = [new GameKey(GameKind.Emulator, "PS2|AI Game")] });
        Running(new ProcessInfo(5, Emulator, At("10:00:00")));
        _titles.Set(5, "AI Game");
        SetNow("11:00:00");

        Service().Tick();
        Assert.Equal(
            new EmulatorDecision(Id(5), Exempt: true), Assert.Single(Assert.Single(Saved().Rounds).EmulatorDecisions));

        _titles.Set(5, "Other Game");
        Advance(5);
        Service().Tick();

        Assert.Empty(_controller.Calls);
    }

    // 操作が例外になっても，周期は落ちずにログに残し，次の周期でやり直す
    [Fact]
    public void Tick_ControllerThrows_IsLogged_AndNextTickStillRuns()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        _controller.ThrowOnce = new InvalidOperationException("boom");

        var result = service.Tick();

        Assert.Equal(TimeSpan.FromSeconds(5), result.NextInterval);
        Assert.Contains("boom", Assert.Single(_logs));

        Advance(5);
        service.Tick();

        Assert.Equal(["suspend 1"], _controller.Calls);
        Assert.Equal(LedgerStage.Suspended, Assert.Single(Saved().Ledger).Stage);
    }

    // 同じ理由で保存に失敗し続けても，ログには 1 回だけ書き，直ったら 1 行書く
    [Fact]
    public void Tick_SaveKeepsFailing_LogsOnce_AndSaysWhenItRecovers()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("10:59:58");
        service.Tick();
        using (new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            SetNow("11:00:00");
            service.Tick();
            Advance(2);
            service.Tick();
        }

        Advance(2);
        service.Tick();

        Assert.Single(_logs, line => line.Contains("could not save the state", StringComparison.Ordinal));
        Assert.Single(_logs, line => line.Contains("saved again", StringComparison.Ordinal));
    }

    // 同じ例外が周期ごとに続いても，1 回だけ書き，直ったら 1 行書く
    [Fact]
    public void Tick_SameExceptionRepeats_LogsOnce_AndSaysWhenItRecovers()
    {
        var service = Service();
        SetNow("11:00:00");
        service.Tick();
        for (var i = 0; i < 3; i++)
        {
            Advance(1);
            _processes.ThrowOnce = new IOException("boom");
            service.Tick();
        }

        Advance(1);
        service.Tick();

        Assert.Single(_logs, line => line.Contains("boom", StringComparison.Ordinal));
        Assert.Single(_logs, line => line.Contains("cycle works again", StringComparison.Ordinal));
    }

    // Steam の索引を読み直して空になったら（読めなかったとき），前の索引を使い続ける
    [Fact]
    public void Tick_SteamIndexBecomesEmpty_KeepsTheLastOne()
    {
        var exe = InstallSteamGame();
        var unreadable = false;
        var service = Service(loadSteam: () => unreadable ? SteamLibraryIndex.Empty : SteamLibraryIndex.Load(_temp.Path));
        SetNow("10:00:00");
        service.Tick();

        unreadable = true;
        Running(new ProcessInfo(1, exe, At("10:00:00")));
        SetNow("11:00:00"); // 10 分より後なので，読み直す
        service.Tick();

        Assert.Equal(["suspend 1"], _controller.Calls);
        Assert.Contains(_logs, line => line.Contains("Steam", StringComparison.Ordinal));
    }

    // 回の外は 5 秒，回の最中は 0.5 秒
    [Fact]
    public void Tick_IdleInterval_Is5Seconds_AndRoundInterval_IsHalfSecond()
    {
        var service = Service();
        SetNow("01:00:00");
        Assert.Equal(TimeSpan.FromSeconds(5), service.Tick().NextInterval);

        SetNow("11:00:00");
        Assert.Equal(TimeSpan.FromMilliseconds(500), service.Tick().NextInterval);
    }

    // ほかに変化がなければ，心拍は 30 秒ごとに書く
    [Fact]
    public void Tick_WritesHeartbeat_Every30Seconds_WhenIdle()
    {
        var service = Service();
        SetNow("01:00:00");
        service.Tick();
        Assert.Equal(At("01:00:00"), Saved().HeartbeatUtc);

        Advance(29);
        service.Tick();
        Assert.Equal(At("01:00:00"), Saved().HeartbeatUtc);

        Advance(1);
        service.Tick();
        Assert.Equal(At("01:00:30"), Saved().HeartbeatUtc);
    }

    // 知らせは，結果に載る
    [Fact]
    public void Tick_30MinutesBefore_ReturnsTheDepartureNotice()
    {
        SetNow("10:30:00");

        var result = Service().Tick();

        var notice = Assert.IsType<LockNotice.Departure>(Assert.Single(result.Notices));
        Assert.Equal((false, 30, At("11:00:00")), (notice.Final, notice.MinutesLeft, notice.StartUtc));
    }

    // 排他の全画面かは，始まりの 31 分前から調べる．全画面の間は，止めずに待つ
    [Fact]
    public void Tick_ExclusiveFullscreen_IsAskedOnlyNearARound_AndHoldsBackTheStop()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("10:28:59");
        service.Tick();
        Assert.Equal(0, _fullscreen.Calls);

        SetNow("10:29:00");
        service.Tick();
        Assert.Equal(1, _fullscreen.Calls);

        _fullscreen.Exclusive = true;
        SetNow("11:00:00");
        var result = service.Tick();

        Assert.Empty(_controller.Calls);
        Assert.Equal(FullscreenWait.Waiting, result.View.Fullscreen);
    }

    // 排他の全画面で待っている間に，起動したゲームを終了させても，待っているゲームは，様子に残る
    [Fact]
    public void Tick_TerminatesWhileWaitingForFullscreen_KeepsTheWaitingGameInTheView()
    {
        var service = Service();
        Running(FooProcess());
        _fullscreen.Exclusive = true;
        SetNow("11:00:00");
        service.Tick();

        Advance(1);
        Running(FooProcess(), new ProcessInfo(2, BarExe, At("11:00:00")));
        var result = service.Tick();

        Assert.Equal(["terminate 2"], _controller.Calls);
        Assert.Equal([Foo], result.View.Games.Select(game => game.Group));
        Assert.Equal(DialogMode.Locked, result.View.Mode);
    }

    // 止められないプロセスがあった組は，同じ周期の中で，止めた分を戻して，知らせる
    [Fact]
    public void Tick_SuspendFails_RollsBackTheGroup_InTheSameTick()
    {
        var service = Service();
        Running(FooProcess(1), FooProcess(2));
        _controller.Outcomes[2] = OperationOutcome.Failed;
        SetNow("11:00:00");

        var result = service.Tick();

        Assert.Equal(["suspend 1", "suspend 2", "resume 1 x1"], _controller.Calls);
        Assert.Equal(new LockNotice.Skipped("Foo", HandsOffReason.OpenFailed), Assert.Single(result.Notices));
        Assert.Empty(Saved().Ledger);
    }

    // 台帳を読めなかった間は，「止める」と，印の調べが済んでいないプロセスも，止まっているかを調べる
    [Fact]
    public void Tick_LedgerUnreadable_AlsoChecksStopAndPendingTargets()
    {
        File.WriteAllText(StatePath, "x");
        _marks.Set(@"D:\Games\Bar", MarkState.Unknown);
        _marks.Set(@"D:\Games\Baz", MarkState.Marked);
        Running(
            FooProcess(),
            new ProcessInfo(2, BarExe, At("10:00:00")),
            new ProcessInfo(3, @"D:\Games\Baz\baz.exe", At("10:00:00")));
        SetNow("11:00:00");

        Service().Tick();

        Assert.Equal([1, 2], Assert.Single(_probe.Asked).Order());
    }

    // 台帳を読めなかった間は，印の調べに失敗した組のプロセスも，止まっているかを調べる（非常口の印を下ろさないように）
    [Fact]
    public void Tick_LedgerUnreadable_AlsoChecksMarkFailedTargets()
    {
        File.WriteAllText(StatePath, "x");
        _marks.Set(@"D:\Games\Foo", MarkState.Failed);
        Running(FooProcess());
        SetNow("11:00:00");

        Service().Tick();

        Assert.Equal([1], Assert.Single(_probe.Asked));
    }

    // PC の終了の合図は，周期を待たずに，その場で全部戻す
    [Fact]
    public void SessionEnding_ResumesAll_AtOnce()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();

        service.SessionEnding();

        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.Empty(Saved().Ledger);
    }

    // 台帳を書けなくても，戻すのは行う
    [Fact]
    public void SessionEnding_StateCannotBeSaved_StillResumes()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();

        using var held = new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.None);
        service.SessionEnding();

        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
    }

    // 終了の合図は 1 回きりなので，スレッドの調べが失敗しても，台帳の分は戻す
    [Fact]
    public void SessionEnding_ThreadCheckFails_StillResumesTheLedger()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();
        _probe.ThrowOnce = new InvalidOperationException("probe failed");

        service.SessionEnding();

        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.Contains(_logs, line => line.Contains("probe failed", StringComparison.Ordinal));
    }

    // 台帳を読めなかったときは，PC の終了でも，前の実行が止めたゲーム（台帳にない）を，一覧から探して戻す
    [Fact]
    public void SessionEnding_LedgerUnreadable_ResumesFullySuspendedStopTargets()
    {
        File.WriteAllText(StatePath, "x");
        Running(FooProcess());
        _probe.Suspended.Add(1);
        SetNow("01:00:00");
        var service = Service();
        service.Tick();

        service.SessionEnding();

        Assert.Equal(["resume 1 x1"], _controller.Calls);
        Assert.False(Saved().LedgerUnreadable);
    }

    // 台帳を読めなかったときの終了の合図で，一覧を取れなくても，台帳の分は戻す
    [Fact]
    public void SessionEnding_LedgerUnreadable_ListFails_StillResumesTheLedger()
    {
        File.WriteAllText(StatePath, "x");
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();
        _processes.ThrowOnce = new InvalidOperationException("list failed");

        service.SessionEnding();

        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.Contains(_logs, line => line.Contains("list failed", StringComparison.Ordinal));
    }

    // 終了が取り消されても，60 秒は止め直さない
    [Fact]
    public void SessionEnding_ThenTick_DoesNotSuspendFor60Seconds()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();
        service.SessionEnding();

        Advance(59);
        service.Tick();
        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);

        Advance(1);
        service.Tick();
        Assert.Equal(["suspend 1", "resume 1 x1", "suspend 1"], _controller.Calls);
    }

    // 「1 分」は，次の周期で効いて，止めたゲームを全部戻し，回数を数える
    [Fact]
    public void RequestMinute_ThenTick_ResumesAll_AndCounts()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();

        service.RequestMinute();
        Assert.Single(_controller.Calls); // 次の周期まで，何もしない

        Advance(1);
        var result = service.Tick();

        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.Equal(1, Assert.Single(Saved().Rounds).MinutesUsed);
        Assert.Equal(DialogMode.MinuteGrace, result.View.Mode);
    }

    // 周期が例外で終わったら，窓の命令は，次の周期に持ち越す
    [Fact]
    public void RequestMinute_TickFails_IsKeptForTheNextTick()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();

        service.RequestMinute();
        _processes.ThrowOnce = new IOException("boom");
        Advance(1);
        service.Tick();
        Advance(5);
        service.Tick();

        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.Equal(1, Assert.Single(Saved().Rounds).MinutesUsed);
    }

    // 窓の操作は，周期の最中に呼んでも，待たずに戻り，次の周期で効く（画面が固まらないように）
    [Fact]
    public void RequestMinute_DuringTick_ReturnsAtOnce_AndWorksOnTheNextTick()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        bool? returnedWithoutWaiting = null;
        // スレッドプールが詰まっていても動くように，専用のスレッドで呼ぶ．
        _controller.OnSuspend = _ =>
        {
            var caller = new Thread(service.RequestMinute) { IsBackground = true };
            caller.Start();
            returnedWithoutWaiting = caller.Join(TimeSpan.FromSeconds(5));
        };

        service.Tick();

        Assert.True(returnedWithoutWaiting);
        Assert.Equal(["suspend 1"], _controller.Calls);

        Advance(1);
        service.Tick();

        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.Equal(1, Assert.Single(Saved().Rounds).MinutesUsed);
    }

    // 「再開する」は，回が終わったあと，そのゲームを戻す
    [Fact]
    public void RequestResume_AfterTheRound_ResumesTheGame()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();
        SetNow("12:00:00");
        Assert.Equal(DialogMode.Ended, service.Tick().View.Mode);

        service.RequestResume(Foo);
        Advance(1);
        service.Tick();

        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.Empty(Saved().Ledger);
    }

    // 非常口が自分で戻す: 全部戻して，回を外す
    [Fact]
    public void ReleaseNow_ResumesAll_AndMarksTheRoundReleased()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();

        service.ReleaseNow("r1");

        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        var state = Saved();
        Assert.True(Assert.Single(state.Rounds).Released);
        Assert.Contains("r1", state.HandledRequests);
        Assert.Empty(state.Ledger);
    }

    // 止める役が，依頼を取り込んだ直後（戻す前）に固まっても，非常口が同じ ID で回せば，戻る
    [Fact]
    public void ReleaseNow_AlreadyHandledRequest_StillResumesBeforeResumeRows()
    {
        var stuck = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        stuck.Tick();
        WriteRequest(LockRequestKind.Release, "r1");
        _controller.ThrowOnce = new InvalidOperationException("stuck");
        Advance(1);
        stuck.Tick();
        Assert.Contains("r1", Saved().HandledRequests);
        Assert.Equal(LedgerStage.BeforeResume, Assert.Single(Saved().Ledger).Stage);

        Service().ReleaseNow("r1");

        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.Empty(Saved().Ledger);
    }

    // 固まった役の代わりに戻す: 全部戻して回を外し，状態に書けたら成功
    [Fact]
    public void TakeOver_ResumesEverything_ReturnsTrue()
    {
        Running(FooProcess());
        SetNow("11:00:00");
        Service().Tick();

        var done = Service().TakeOver("r1");

        Assert.True(done);
        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.True(Assert.Single(Saved().Rounds).Released);
        Assert.Empty(Saved().Ledger);
    }

    // 戻せないプロセスがあれば，0.5 秒おきに 5 回まで回し直して，それでも台帳に残れば失敗
    [Fact]
    public void TakeOver_ResumeKeepsFailing_RetriesThenReturnsFalse()
    {
        Running(FooProcess());
        SetNow("11:00:00");
        Service().Tick();
        _controller.Outcomes[1] = OperationOutcome.Failed;
        var waits = new List<TimeSpan>();

        var done = Service(sleep: waits.Add).TakeOver("r1");

        Assert.False(done);
        Assert.Equal(6, _controller.Calls.Count(call => call == "resume 1 x1"));
        Assert.Equal(Enumerable.Repeat(TimeSpan.FromSeconds(0.5), 5), waits);
        Assert.Single(Saved().Ledger);
    }

    // 回し直して戻せれば，成功
    [Fact]
    public void TakeOver_ResumeSucceedsOnRetry_ReturnsTrue()
    {
        Running(FooProcess());
        SetNow("11:00:00");
        Service().Tick();
        _controller.Outcomes[1] = OperationOutcome.Failed;

        var done = Service(sleep: _ => _controller.Outcomes.Remove(1)).TakeOver("r1");

        Assert.True(done);
        Assert.Equal(["suspend 1", "resume 1 x1", "resume 1 x1"], _controller.Calls);
    }

    // 印の調べが終わらず，台帳を読めなかった印が残れば，失敗
    [Fact]
    public void TakeOver_LedgerUnreadableWithPendingMarks_ReturnsFalse()
    {
        File.WriteAllText(StatePath, "x");
        Running(FooProcess());
        _probe.Suspended.Add(1);
        _marks.Set(@"D:\Games\Foo", MarkState.Unknown);
        SetNow("11:00:00");

        var done = Service(sleep: _ => { }).TakeOver("r1");

        Assert.False(done);
        Assert.Empty(_controller.Calls);
    }

    // 状態に書けなければ，失敗（起こし直された止める役が，古い状態で止め直すため）
    [Fact]
    public void TakeOver_StateCannotBeSaved_ReturnsFalse()
    {
        Running(FooProcess());
        SetNow("11:00:00");
        Service().Tick();
        var service = Service(sleep: _ => { });

        using var held = new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.None);
        var done = service.TakeOver("r1");

        Assert.False(done);
    }

    // 自分で戻すときも，状態に書けなければ，依頼は残す
    [Fact]
    public void TakeOver_StateCannotBeSaved_KeepsTheRequest()
    {
        Running(FooProcess());
        SetNow("11:00:00");
        Service().Tick();
        var service = Service(sleep: _ => { });
        WriteRequest(LockRequestKind.Release);

        using var held = new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.None);
        service.TakeOver("r1");

        Assert.True(File.Exists(RequestPath));
    }

    // 記録の設定を起きてから一度も読めていなければ，監視フォルダのゲームを見分けられないので，非常口でも印を下ろさない
    [Fact]
    public void ReleaseNow_DatabaseNeverRead_KeepsTheLedgerUnreadableMark()
    {
        File.WriteAllText(StatePath, "x");
        Running(FooProcess());
        _probe.Suspended.Add(1);
        SetNow("11:00:00");

        Service(openDatabase: () => null).ReleaseNow("r1");

        Assert.True(Saved().LedgerUnreadable);
    }

    // 戻すための周期では，新しく止めない（外す命令が取り込み済みで，回が外れていなくても）．台帳の分は，全部戻す命令で戻る
    [Fact]
    public void TakeOver_NeverSuspends()
    {
        Running(FooProcess());
        SetNow("11:00:00");
        Service().Tick();
        Assert.True(new LockStateFile(StatePath).TrySave(Saved() with { HandledRequests = ["r1"] }));
        Running(FooProcess(), new ProcessInfo(2, BarExe, At("10:00:00")));

        var done = Service(sleep: _ => { }).TakeOver("r1");

        Assert.True(done);
        Assert.False(Assert.Single(Saved().Rounds).Released);
        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
    }

    // 台帳を読めなかったときは，止まっている「止める」ゲームを，1 回戻す
    [Fact]
    public void ReleaseNow_LedgerUnreadable_ResumesFullySuspendedStopTargets()
    {
        File.WriteAllText(StatePath, "x");
        Running(FooProcess());
        _probe.Suspended.Add(1);
        SetNow("11:00:00");

        Service().ReleaseNow("r1");

        Assert.Equal(["resume 1 x1"], _controller.Calls);
        Assert.False(Saved().LedgerUnreadable);
    }

    // 印の調べが済んでいないものが止まっていれば，0.2 秒おきに，済むのを待ってから戻す
    [Fact]
    public void ReleaseNow_LedgerUnreadable_WaitsForPendingMarks()
    {
        File.WriteAllText(StatePath, "x");
        Running(FooProcess());
        _probe.Suspended.Add(1);
        _marks.Set(@"D:\Games\Foo", MarkState.Unknown);
        var waits = new List<TimeSpan>();
        var service = Service(sleep: wait =>
        {
            waits.Add(wait);
            if (waits.Count == 2)
            {
                _marks.Set(@"D:\Games\Foo", MarkState.Clean);
            }
        });
        SetNow("11:00:00");

        service.ReleaseNow("r1");

        Assert.Equal([TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(200)], waits);
        Assert.Equal(["resume 1 x1"], _controller.Calls);
        Assert.False(Saved().LedgerUnreadable);
    }

    // 印の調べが 5 秒で済まなければ，待つのをやめて回を外す．印は下ろさず，次の非常口で戻せるようにする
    [Fact]
    public void ReleaseNow_LedgerUnreadable_GivesUpAfter5Seconds()
    {
        File.WriteAllText(StatePath, "x");
        Running(FooProcess());
        _probe.Suspended.Add(1);
        _marks.Set(@"D:\Games\Foo", MarkState.Unknown);
        var waited = TimeSpan.Zero;
        SetNow("11:00:00");

        Service(sleep: wait => waited += wait).ReleaseNow("r1");

        Assert.Equal(TimeSpan.FromSeconds(5), waited);
        Assert.Empty(_controller.Calls);
        Assert.True(Saved().LedgerUnreadable);
        Assert.True(Assert.Single(Saved().Rounds).Released);
    }

    // 印の調べが済んでいなくても，止まっていなければ，待たない
    [Fact]
    public void ReleaseNow_PendingButRunning_DoesNotWait()
    {
        File.WriteAllText(StatePath, "x");
        Running(FooProcess());
        _marks.Set(@"D:\Games\Foo", MarkState.Unknown);
        var waits = 0;
        SetNow("11:00:00");

        Service(sleep: _ => waits++).ReleaseNow("r1");

        Assert.Equal(0, waits);
    }

    // 宣言のファイルを取り込んで，宣言の回ができ，ファイルは消える
    [Fact]
    public void Declare_IsTaken_RoundAppears_FileIsRemoved()
    {
        DeclaredGames(Foo);
        SetNow("01:00:00");
        WriteDeclare();

        Service().Tick();

        var round = DeclaredRoundSaved();
        Assert.Equal((At("01:00:00"), At("02:00:00"), At("03:00:00")), (round.StartUtc, round.DepartureUtc, round.EndUtc));
        Assert.Equal([Foo], round.Declared.Games);
        Assert.Equal(new DeclareResult("d1", DeclareOutcome.Accepted), Saved().LastDeclare);
        Assert.False(File.Exists(DeclarePath));
    }

    // 置いてから 60 秒ちょうどの宣言は，取り込む
    [Fact]
    public void Declare_Exactly60SecondsOld_IsTaken()
    {
        DeclaredGames(Foo);
        SetNow("01:00:00");
        WriteDeclare(age: TimeSpan.FromSeconds(60));

        Service().Tick();

        DeclaredRoundSaved();
        Assert.False(File.Exists(DeclarePath));
    }

    // 置いてから 60 秒を超えた宣言は，取り込まずに消す
    [Fact]
    public void Declare_61SecondsOld_IsRemoved_WithoutRound()
    {
        DeclaredGames(Foo);
        SetNow("01:00:00");
        WriteDeclare(age: TimeSpan.FromSeconds(61));

        Service().Tick();

        Assert.Empty(Saved().Rounds);
        Assert.Empty(Saved().HandledRequests);
        Assert.Null(Saved().LastDeclare);
        Assert.False(File.Exists(DeclarePath));
    }

    // 置いた時刻が先の宣言は，取り込まずに消す
    [Fact]
    public void Declare_CreatedInFuture_IsRemoved_WithoutRound()
    {
        DeclaredGames(Foo);
        SetNow("01:00:00");
        WriteDeclare(age: TimeSpan.FromSeconds(-1));

        Service().Tick();

        Assert.Empty(Saved().Rounds);
        Assert.Empty(Saved().HandledRequests);
        Assert.False(File.Exists(DeclarePath));
    }

    // 出発の時刻のない宣言は，取り込まずに消す
    [Fact]
    public void Declare_WithoutDeparture_IsRemoved_WithoutRound()
    {
        DeclaredGames(Foo);
        SetNow("01:00:00");
        Assert.True(new LockRequestFile(DeclarePath).TryWrite(new LockRequest("d1", LockRequestKind.Declare, At("01:00:00"))));

        Service().Tick();

        Assert.Empty(Saved().Rounds);
        Assert.Empty(Saved().HandledRequests);
        Assert.False(File.Exists(DeclarePath));
    }

    // 依頼のファイルに置かれた宣言は，取り込まずに消す（終了の依頼とも，取り違えない）
    [Fact]
    public void Declare_InRequestFile_IsRemoved_AndStopperDoesNotQuit()
    {
        DeclaredGames(Foo);
        SetNow("01:00:00");
        Assert.True(new LockRequestFile(RequestPath).TryWrite(
            new LockRequest("d1", LockRequestKind.Declare, At("01:00:00"), At("02:00:00"))));

        var result = Service().Tick();

        Assert.False(result.Exit);
        Assert.Empty(Saved().Rounds);
        Assert.Empty(Saved().HandledRequests);
        Assert.False(File.Exists(RequestPath));
    }

    // 宣言のファイルに置かれた「外す」は，取り込まずに消す
    [Fact]
    public void ReleaseInDeclareFile_IsRemoved_AndNothingIsReleased()
    {
        var service = Service();
        Running(FooProcess());
        SetNow("11:00:00");
        service.Tick();

        Advance(1);
        Assert.True(new LockRequestFile(DeclarePath).TryWrite(
            new LockRequest("r1", LockRequestKind.Release, _time.GetUtcNow(), At("12:00:00"))));
        service.Tick();

        Assert.Equal(["suspend 1"], _controller.Calls);
        Assert.False(Assert.Single(Saved().Rounds).Released);
        Assert.Empty(Saved().HandledRequests);
        Assert.False(File.Exists(DeclarePath));
    }

    // 選んだゲームを足した直後の宣言は，読み直しの間隔を待たずに，新しい一覧を使う
    [Fact]
    public void Declare_RightAfterSettingsChange_UsesNewDeclaredGames()
    {
        DeclaredGames(Foo);
        var service = Service();
        SetNow("01:00:00");
        service.Tick();

        DeclaredGames(Foo, Bar);
        WriteDeclare();
        service.Tick();

        Assert.Equal([Foo, Bar], DeclaredRoundSaved().Declared.Games);
    }

    // データベースを読めなくても，最後に読めた，選んだゲームで宣言を受け取る
    [Fact]
    public void Declare_DatabaseUnreadable_UsesLastGoodDeclared()
    {
        DeclaredGames(Foo);
        var broken = false;
        var service = Service(openDatabase: () => broken ? throw new InvalidOperationException("boom") : OpenDatabase());
        SetNow("01:00:00");
        service.Tick();

        broken = true;
        WriteDeclare();
        service.Tick();

        Assert.Equal([Foo], DeclaredRoundSaved().Declared.Games);
    }

    // 選んだゲームが変わらなければ，読み直しても，状態を書き直さない
    [Fact]
    public void Tick_DeclaredGamesUnchanged_DoesNotRewriteState()
    {
        DeclaredGames(Foo);
        var service = Service();
        SetNow("01:00:00");
        service.Tick();

        new SettingsRepository(_db.Db).SetLanguage("en", _time.GetUtcNow()); // 版の番号を進めて，読み直させる
        Advance(5);
        service.Tick();

        Assert.Equal([Foo], Saved().LastGoodDeclared.Games);
        Assert.Equal(At("01:00:00"), Saved().HeartbeatUtc);
    }

    // 断った宣言は，理由を状態に残して，ファイルを消す
    [Fact]
    public void Declare_Refused_OutcomeIsSaved_AndFileIsRemoved()
    {
        Running(Early(1, FooExe));
        SetNow("01:00:00");
        WriteDeclare();

        var result = Service().Tick();

        Assert.Equal(new DeclareResult("d1", DeclareOutcome.NoGames), Saved().LastDeclare);
        Assert.Empty(Saved().Rounds);
        Assert.Empty(_controller.Calls);
        Assert.Equal(TimeSpan.FromSeconds(5), result.NextInterval);
        Assert.False(File.Exists(DeclarePath));
    }

    // 宣言を受け取った周期に，動いている選んだゲームを止める（選んでいないゲームは止めない）．次の周期は 1 秒後
    [Fact]
    public void Declare_ThenTicks_SuspendsDeclaredGame_NotOthers()
    {
        DeclaredGames(Foo);
        var service = Service();
        Running(Early(1, FooExe), Early(2, BarExe));
        SetNow("01:00:00");
        WriteDeclare();

        var first = service.Tick();

        Assert.Equal(["suspend 1"], _controller.Calls);
        Assert.Equal(DialogMode.Locked, first.View.Mode);
        Assert.Equal(TimeSpan.FromSeconds(1), first.NextInterval);

        Advance(1);
        Assert.Equal(TimeSpan.FromSeconds(1), service.Tick().NextInterval);
        Assert.Equal(["suspend 1"], _controller.Calls);
    }

    // 宣言を受け取る周期に排他の全画面なら，回がまだなくても調べて，止めずに待つ
    [Fact]
    public void Declare_ExclusiveFullscreen_DoesNotSuspendUntilItIsLeft()
    {
        DeclaredGames(Foo);
        var service = Service();
        Running(Early(1, FooExe));
        _fullscreen.Exclusive = true;
        SetNow("01:00:00");
        WriteDeclare();

        service.Tick();
        Assert.Empty(_controller.Calls);

        _fullscreen.Exclusive = false;
        Advance(1);
        service.Tick();
        Assert.Equal(["suspend 1"], _controller.Calls);
    }

    // 状態に書けなければ，宣言は残す（受け取ったことがメモリにしかないので）．書けた周期に消す
    [Fact]
    public void Declare_StateCannotBeSaved_KeepsTheFile_UntilItIsSaved()
    {
        DeclaredGames(Foo);
        var service = Service();
        Running(Early(1, FooExe));
        SetNow("01:00:00");
        service.Tick();

        Advance(1);
        WriteDeclare();
        using (new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            service.Tick();
        }

        Assert.Empty(_controller.Calls);
        Assert.True(File.Exists(DeclarePath));

        Advance(1);
        service.Tick();

        Assert.Equal(["suspend 1"], _controller.Calls);
        DeclaredRoundSaved();
        Assert.False(File.Exists(DeclarePath));
    }

    // 取り込んだ宣言を消す前に，別の宣言が置かれたら，残して次の周期で読む
    [Fact]
    public void Declare_NewFileWhileWorking_IsNotDeleted()
    {
        DeclaredGames(Foo);
        var service = Service();
        Running(Early(1, FooExe));
        SetNow("01:00:00");
        WriteDeclare("d1");
        _controller.OnSuspend = _ => WriteDeclare("d2");

        service.Tick();
        Assert.True(File.Exists(DeclarePath));

        _controller.OnSuspend = null;
        Advance(1);
        service.Tick();

        Assert.False(File.Exists(DeclarePath));
        Assert.Equal(new DeclareResult("d2", DeclareOutcome.AlreadyDeclared), Saved().LastDeclare);
    }

    // 宣言のあとに足したゲームは，その回でも止める
    [Fact]
    public void DeclaredGameAddedAfterDeclare_IsSuspendedInSameRound()
    {
        DeclaredGames(Foo);
        var service = Service();
        Running(Early(1, FooExe), Early(2, BarExe));
        SetNow("01:00:00");
        WriteDeclare();
        service.Tick();

        DeclaredGames(Foo, Bar);
        Advance(5);
        service.Tick();

        Assert.Equal(["suspend 1", "suspend 2"], _controller.Calls);
        Assert.Equal([Foo], DeclaredRoundSaved().Declared.Games); // 写しは，宣言のときのまま
    }

    // 宣言のあとに外したゲームは，その回の相手のまま
    [Fact]
    public void DeclaredGameRemovedAfterDeclare_StaysTarget()
    {
        DeclaredGames(Foo, Bar);
        var service = Service();
        SetNow("01:00:00");
        WriteDeclare();
        service.Tick();

        DeclaredGames(Foo);
        Advance(5);
        Running(Early(2, BarExe));
        service.Tick();

        Assert.Equal(["suspend 2"], _controller.Calls);
    }

    // 起き直しても，宣言の回は続き，そのあと起動した選んだゲームは終了させる
    [Fact]
    public void DeclaredRound_SurvivesRestart_AndTerminatesLaunch()
    {
        DeclaredGames(Foo);
        SetNow("01:00:00");
        WriteDeclare();
        Service().Tick();

        var restarted = Service();
        SetNow("01:10:00");
        Running(FooProcess(start: "01:09:59"), new ProcessInfo(2, BarExe, At("01:09:59")));
        restarted.Tick();

        Assert.Equal(["terminate 1"], _controller.Calls);
    }

    // 宣言の回があっても，曜日の回は，AI 用の印と「今後記録しない」のゲームを止めない
    [Fact]
    public void DeclaredRoundActive_WeeklyStillRespectsAiMarkAndIgnored()
    {
        const string BazExe = @"D:\Games\Baz\baz.exe";
        var games = new GameRepository(_db.Db);
        games.SetIgnored(games.GetOrCreate(new GameKey(GameKind.Folder, "Baz"), "Baz", null, At("00:00:00")).Id, true);
        ChangeLockSettings(s => s with { AiGames = [Bar], DeclaredGames = [Foo] });
        var service = Service();
        SetNow("10:00:00"); // 宣言の回のほうが，曜日の回より先に始まる
        WriteDeclare(departure: "11:30:00");
        service.Tick();

        Running(Early(1, FooExe), Early(2, BarExe), Early(3, BazExe));
        SetNow("11:00:00");
        service.Tick();

        Assert.Equal(["suspend 1"], _controller.Calls);
    }

    // 宣言の回があっても，エミュレータの判断は，曜日の回で行い，曜日の回に書く
    [Fact]
    public void DeclaredRoundActive_EmulatorDecision_IsWrittenToWeeklyRound()
    {
        const string Emulator = @"E:\Emu\pcsx2-qt.exe";
        new SettingsRepository(_db.Db).SaveRecorderSettings(
            RecorderSettings.Default with { Emulators = [new EmulatorRegistration(Emulator, "pcsx2-qt")] }, At("00:00:00"));
        ChangeLockSettings(s => s with { AiGames = [new GameKey(GameKind.Emulator, "PS2|AI Game")], DeclaredGames = [Foo] });
        _titles.Set(5, "AI Game");
        var service = Service();
        SetNow("10:00:00");
        WriteDeclare(departure: "11:30:00");
        service.Tick();

        Running(Early(5, Emulator));
        SetNow("11:00:00");
        service.Tick();

        Assert.Empty(_controller.Calls);
        var weekly = Assert.Single(Saved().Rounds, round => round.Kind == RoundKind.Weekly);
        Assert.Equal(new EmulatorDecision(Id(5, "00:00:00"), Exempt: true), Assert.Single(weekly.EmulatorDecisions));
        Assert.Empty(DeclaredRoundSaved().EmulatorDecisions);
    }

    // 固まった役の代わりに戻すと，宣言の回の相手も戻る．宣言の回は残り，起き直した役が止め直す
    [Fact]
    public void TakeOver_ResumesAll_KeepsDeclaredRound_ThenNextTickSuspendsAgain()
    {
        DeclaredGames(Foo);
        Running(Early(1, FooExe), Early(2, BarExe));
        SetNow("11:00:00");
        WriteDeclare(departure: "11:30:00");
        Service().Tick();

        var done = Service().TakeOver("r1");

        Assert.True(done);
        AssertSet(_controller.Calls, "suspend 1", "suspend 2", "resume 1 x1", "resume 2 x1");
        Assert.Empty(Saved().Ledger);
        Assert.True(Assert.Single(Saved().Rounds, round => round.Kind == RoundKind.Weekly).Released);
        Assert.False(DeclaredRoundSaved().Released);

        Advance(5);
        Service().Tick();

        Assert.Equal("suspend 1", _controller.Calls[^1]); // 宣言の回の相手だけを止め直す
        Assert.Equal(5, _controller.Calls.Count);
    }

    // 固まった役が外す依頼を取り込んだあとでも，代わりに戻すときは，宣言の回の相手も戻す
    [Fact]
    public void TakeOver_ReleaseAlreadyHandled_StillResumesDeclaredRows()
    {
        DeclaredGames(Foo);
        Running(Early(1, FooExe));
        SetNow("01:00:00");
        WriteDeclare();
        var stopper = Service();
        stopper.Tick();
        stopper.ReleaseNow("r1");
        Assert.Single(Saved().Ledger);

        var done = Service(sleep: _ => { }).TakeOver("r1");

        Assert.True(done);
        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.Empty(Saved().Ledger);
    }

    // 宣言の回が持つ行を戻せなければ，代わりに戻すのは失敗
    [Fact]
    public void TakeOver_DeclaredRowResumeFails_ReturnsFalse()
    {
        DeclaredGames(Foo);
        Running(Early(1, FooExe));
        SetNow("01:00:00");
        WriteDeclare();
        Service().Tick();
        _controller.Outcomes[1] = OperationOutcome.Failed;

        var done = Service(sleep: _ => { }).TakeOver("r1");

        Assert.False(done);
        Assert.Single(Saved().Ledger);
    }

    // 非常口は，宣言の回が持つ行を残して，戻し終えたことになる（持ち主のいない行がない）
    [Fact]
    public void ReleaseNow_WithGameHeldByDeclared_ReportsDone_AndGameStaysSuspended()
    {
        DeclaredGames(Foo);
        Running(Early(1, FooExe), Early(2, BarExe));
        SetNow("11:00:00");
        WriteDeclare(departure: "11:30:00");
        var service = Service();
        service.Tick();

        var result = service.ReleaseNow("r1");

        Assert.Equal(["suspend 1", "suspend 2", "resume 2 x1"], _controller.Calls);
        Assert.Contains("r1", Saved().HandledRequests);
        Assert.False(Saved().LedgerUnreadable);
        Assert.Empty(LockHolds.FreeRows(Saved(), _time.GetUtcNow()));
        Assert.Equal(Foo, Assert.Single(Saved().Ledger).Group);
        Assert.False(Assert.Single(result.View.Games).CanResume);
    }

    // 宣言の回が「今後記録しない」のゲームを止めたあとで状態を失っても，非常口で戻せる
    [Fact]
    public void StateBroken_DeclaredOnlyGameSuspended_ReleaseResumesIt()
    {
        IgnoredDeclaredFooIsSuspended();
        File.WriteAllText(StatePath, "x");
        WriteRequest(LockRequestKind.Release);

        Service().Tick();

        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.False(Saved().LedgerUnreadable);
    }

    // そのゲームの印の調べが済んでいなければ，非常口は，済むのを待ってから戻す
    [Fact]
    public void ReleaseNow_LedgerUnreadable_WaitsForPendingMarks_OfDeclaredOnlyGame()
    {
        IgnoredDeclaredFooIsSuspended();
        File.WriteAllText(StatePath, "x");
        _marks.Set(@"D:\Games\Foo", MarkState.Unknown);
        var waits = 0;
        var service = Service(sleep: _ =>
        {
            if (++waits == 2)
            {
                _marks.Set(@"D:\Games\Foo", MarkState.Clean);
            }
        });

        service.ReleaseNow("r1");

        Assert.Equal(2, waits);
        Assert.Equal(["suspend 1", "resume 1 x1"], _controller.Calls);
        Assert.False(Saved().LedgerUnreadable);
    }

    // 「今後記録しない」にした，選んだゲーム Foo を，宣言の回が止めた状態にする（曜日の回からは，触らないゲーム）．
    private void IgnoredDeclaredFooIsSuspended()
    {
        var games = new GameRepository(_db.Db);
        games.SetIgnored(games.GetOrCreate(Foo, "Foo", null, At("00:00:00")).Id, true);
        DeclaredGames(Foo);
        Running(Early(1, FooExe));
        SetNow("01:00:00");
        WriteDeclare();
        Service().Tick();
        Assert.Equal(["suspend 1"], _controller.Calls);
    }

    private static ProcessInfo FooProcess(int pid = 1, string start = "10:00:00") => new(pid, FooExe, At(start));

    private LockService Service(
        Func<PlayLedgerDatabase?>? openDatabase = null,
        Func<SteamLibraryIndex>? loadSteam = null,
        IReadOnlyList<string>? ownExePaths = null,
        Action<TimeSpan>? sleep = null) =>
        new(
            _processes, _titles, _controller, _probe, _fullscreen, _marks,
            openDatabase ?? OpenDatabase,
            loadSteam ?? (() => SteamLibraryIndex.Empty),
            new LockServiceOptions(StatePath, RequestPath, ownExePaths ?? [], DeclarePath),
            _time, _logs.Add, sleep);

    private PlayLedgerDatabase? OpenDatabase() => PlayLedgerDatabase.OpenReadOnly(_db.Path);

    private void SetNow(string hms) => _time.SetUtcNow(At(hms));

    private void Advance(double seconds) => _time.Advance(TimeSpan.FromSeconds(seconds));

    private void Running(params ProcessInfo[] processes) => _processes.Set(processes);

    private LockState Saved() => Assert.IsType<LockStateRead.Loaded>(new LockStateFile(StatePath).Load()).State;

    private void WriteRequest(LockRequestKind kind, string id = "r1", TimeSpan? age = null) => Assert.True(
        new LockRequestFile(RequestPath).TryWrite(new LockRequest(id, kind, _time.GetUtcNow() - (age ?? TimeSpan.Zero))));

    private void WriteDeclare(string id = "d1", string departure = "02:00:00", TimeSpan? age = null) => Assert.True(
        new LockRequestFile(DeclarePath).TryWrite(new LockRequest(
            id, LockRequestKind.Declare, _time.GetUtcNow() - (age ?? TimeSpan.Zero), At(departure))));

    private void DeclaredGames(params GameKey[] games) => ChangeLockSettings(s => s with { DeclaredGames = games });

    // 宣言の回より前から動いているプロセス（宣言の回は，01:00 などに始める）．
    private static ProcessInfo Early(int pid, string exe) => new(pid, exe, At("00:00:00"));

    private ConfirmedRound DeclaredRoundSaved() => Assert.Single(Saved().Rounds, round => round.Kind == RoundKind.Declared);

    private void ChangeLockSettings(Func<LockSettings, LockSettings> change) => Assert.True(
        new SettingsRepository(_db.Db).UpdateLockSettings(current => change(current!), _time.GetUtcNow()));

    /// <summary>一時フォルダに，ゲーム 1 本の Steam のライブラリを作り，そのゲームの exe の場所を返す．</summary>
    private string InstallSteamGame()
    {
        var apps = Path.Combine(_temp.Path, "steamapps");
        Directory.CreateDirectory(apps);
        File.WriteAllText(
            Path.Combine(apps, "libraryfolders.vdf"),
            $$"""
            "libraryfolders"
            {
                "0" { "path" "{{_temp.Path.Replace(@"\", @"\\", StringComparison.Ordinal)}}" }
            }
            """);
        File.WriteAllText(
            Path.Combine(apps, "appmanifest_100.acf"),
            """
            "AppState"
            {
                "appid" "100"
                "name" "Foo Game"
                "installdir" "Foo"
            }
            """);
        return Path.Combine(apps, "common", "Foo", "foo.exe");
    }
}
