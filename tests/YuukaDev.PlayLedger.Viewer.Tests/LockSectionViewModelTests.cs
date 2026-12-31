using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Settings;
using static YuukaDev.PlayLedger.Viewer.Tests.SettingsTestData;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 「出発ロック」の節の裏側のテスト．時刻は日本時間（<c>Jst</c>）で書き，時計のタイムゾーン（PC のタイムゾーンの代わり）も日本にする．
/// 2026-12-21 は月曜，23 は水曜，24 は木曜．設定 W は，水曜の 20:00 に出発（ロック 60 分，締め切り 3 時間前）．
/// </summary>
public sealed class LockSectionViewModelTests
{
    // 窓口の操作の名前（代役が覚える名前と同じ）
    private const string ExeExistsOp = nameof(ILockControl.LockExeExists);
    private const string InstalledOp = nameof(ILockControl.IsAutostartInstalled);
    private const string RunningOp = nameof(ILockControl.IsRunning);
    private const string InstallOp = nameof(ILockControl.TryInstallAutostart);
    private const string UninstallOp = nameof(ILockControl.TryUninstallAutostart);
    private const string StartOp = nameof(ILockControl.TryStart);
    private const string QuitOp = nameof(ILockControl.TryRequestQuit);
    private const string ReleaseOp = nameof(ILockControl.TryStartRelease);

    private static readonly TimeZoneInfo Tokyo = TimeZoneInfo.FindSystemTimeZoneById("Tokyo Standard Time");

    private static readonly DateTimeOffset MondayNoon = Jst(21, 12, 0);
    private static readonly DateTimeOffset WednesdayEvening = Jst(23, 18, 0);
    private static readonly DateTimeOffset ThursdayEvening = Jst(24, 18, 0);

    private sealed record Harness(
        LockSectionViewModel Vm, FakeLockStore Store, FakeLockControl Control, FakeSettingsDialogs Dialogs, FakeTimeProvider Clock);

    private static DateTimeOffset Jst(int day, int hour, int minute) =>
        new DateTimeOffset(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(9)).ToUniversalTime();

    private static LockSettings W() => LockSettings.Empty("Tokyo Standard Time") with
    {
        Weekly = new Dictionary<DayOfWeek, TimeOnly> { [DayOfWeek.Wednesday] = new(20, 0) },
    };

    /// <summary>設定 W の水曜の回を，締め切り（17:00）に確定した状態．</summary>
    private static LockState ConfirmedState() =>
        LockConfirmation.Apply(LockState.Empty, W(), UntouchedSet.Empty, Jst(23, 17, 0));

    private static LockStateRead Confirmed() => new LockStateRead.Loaded(ConfirmedState());

    /// <summary>状態のファイルがあるのに読めない（ほかのソフトがつかんでいる，壊れている）．</summary>
    private static LockStateRead Broken() => new LockStateRead.Broken("読めない");

    private static GameKey Folder(string value) => new(GameKind.Folder, value);

    private static Game Stored(
        long id, string value, string? name = null, GameKind kind = GameKind.Folder, string? platform = null) =>
        new(id, new GameKey(kind, value), name ?? value, platform, false, null, null);

    private static LedgerEntry Stopped(int pid, string name) => new(
        new ProcessIdentity(pid, Jst(23, 19, 0)), $@"D:\Games\{name}\{name}.exe", Folder(name), name, 1, LedgerStage.Suspended, []);

    /// <summary>節の裏側と，代役を作る（日本語．設定は W）．まだ何も読まない．</summary>
    private static Harness Make(DateTimeOffset? now = null)
    {
        var clock = new FakeTimeProvider(now ?? MondayNoon);
        clock.SetLocalTimeZone(Tokyo);
        var store = new FakeLockStore { Settings = W() };
        var control = new FakeLockControl();
        var dialogs = new FakeSettingsDialogs();
        var vm = new LockSectionViewModel(store, control, dialogs, Ja, new DisplayFormat(Ja), clock);
        return new Harness(vm, store, control, dialogs, clock);
    }

    private static WeekdayRow Row(Harness h, DayOfWeek day) => h.Vm.Weekdays.Single(row => row.Day == day);

    /// <summary>曜日の欄に打って，確定する．</summary>
    private static Task Commit(Harness h, DayOfWeek day, string text)
    {
        var row = Row(h, day);
        row.TimeText = text;
        return h.Vm.CommitWeekdayAsync(row);
    }

    /// <summary>条件がそろうまで待つ（上限 10 秒）．別のスレッドの呼び出しが，代役に入ったことを待つのに使う．</summary>
    private static void WaitUntil(Func<bool> condition) =>
        Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10)), "上限の 10 秒までに，条件がそろいませんでした．");

    // ---- 作っただけ，読み直し ----

    // 作っただけでは，何も調べない．曜日の欄は 7 つ（月曜から）で空
    [Fact]
    public void Constructor_ReadsNothing()
    {
        var h = Make();

        Assert.Equal(0, h.Store.Reads);
        Assert.Empty(h.Control.Calls);
        Assert.Equal(["月", "火", "水", "木", "金", "土", "日"], h.Vm.Weekdays.Select(row => row.Label));
        Assert.All(h.Vm.Weekdays, row => Assert.Equal(string.Empty, row.TimeText));
        Assert.False(h.Vm.IsOn);
        Assert.False(h.Vm.CanToggle);
        Assert.False(h.Vm.ShowsStart);
        Assert.False(h.Vm.ShowsRelease);
        Assert.False(h.Vm.ShowsEmulatorNote);
        Assert.Equal("止まっています", h.Vm.StateText);
        Assert.Equal(string.Empty, h.Vm.NextRoundText);
        Assert.Null(h.Vm.ExeMissingNote);
        Assert.Null(h.Vm.MinutesUsedText);
        Assert.Null(h.Vm.StoppedText);
        Assert.Null(h.Vm.Message);
        Assert.False(h.Vm.IsBusy);
    }

    // 曜日の時刻，その日だけ（日付の順），AI に遊ばせるゲーム（保存してある順）と，まだ選んでいないゲームの候補が出る
    [Fact]
    public async Task Refresh_ShowsWeeklyTimes_Overrides_AndAiGames()
    {
        var h = Make();
        h.Store.Settings = W() with
        {
            Overrides = [new(new DateOnly(2026, 12, 30), new(19, 0)), new(new DateOnly(2026, 12, 27), null)],
            AiGames = [Folder("Foo"), Folder("Gone")],
        };
        h.Store.Games = [Stored(1, "Foo", "フー"), Stored(2, "Bar", "バー")];

        await h.Vm.RefreshAsync();

        Assert.Equal(["", "", "20:00", "", "", "", ""], h.Vm.Weekdays.Select(row => row.TimeText));
        Assert.Equal(
            [("2026-12-27（日）", "休み"), ("2026-12-30（水）", "19:00")],
            h.Vm.Overrides.Select(row => (row.DateText, row.KindText)));
        // games 表にない鍵の印は，鍵の値で出す
        Assert.Equal(["フー", "Gone"], h.Vm.AiGames.Select(row => row.Name));
        Assert.Equal(["バー"], h.Vm.Candidates.Select(candidate => candidate.DisplayName));
        Assert.Null(h.Vm.Message);
    }

    // データベースも状態のファイルも読めなければ，非常口のほかは何も出さず，知らせる．読めるようになれば，知らせは消える
    [Fact]
    public async Task NothingReadable_ShowsOnlyRelease_AndDoesNotThrow()
    {
        var h = Make();
        h.Store.DatabaseUnreadable = true;
        h.Store.State = Broken();

        await h.Vm.RefreshAsync();

        Assert.All(h.Vm.Weekdays, row => Assert.Equal(string.Empty, row.TimeText));
        Assert.Empty(h.Vm.Overrides);
        Assert.Empty(h.Vm.AiGames);
        Assert.Empty(h.Vm.Candidates);
        Assert.Equal(string.Empty, h.Vm.NextRoundText);
        Assert.Null(h.Vm.StoppedText);
        Assert.True(h.Vm.ShowsRelease);
        Assert.Equal(Ja["viewer.settings.read_failed"], h.Vm.Message);

        h.Store.DatabaseUnreadable = false;
        h.Store.State = new LockStateRead.Missing();
        await h.Vm.TickAsync();

        Assert.Null(h.Vm.Message);
        Assert.Equal("20:00", Row(h, DayOfWeek.Wednesday).TimeText);
        Assert.False(h.Vm.ShowsRelease);
    }

    // 状態のファイルを読めないときは，回や止めたゲームは分からないので，表示は前のまま．知らせて，非常口は出す
    [Fact]
    public async Task StateUnreadable_KeepsTheStateDisplay_AndTells()
    {
        var h = Make(Jst(23, 20, 30));
        var state = ConfirmedState();
        h.Store.State = new LockStateRead.Loaded(state with
        {
            Rounds = [state.Rounds[0] with { MinutesUsed = 1 }],
            Ledger = [Stopped(10, "Foo")],
        });
        await h.Vm.RefreshAsync();

        h.Store.State = Broken();
        await h.Vm.TickAsync();

        Assert.Equal("次の回: 2026-12-23（水） 20:00〜21:00（確定）", h.Vm.NextRoundText);
        Assert.Equal("止めているゲーム: Foo", h.Vm.StoppedText);
        Assert.Equal("「1 分」: 1 回使いました（3 回まで）", h.Vm.MinutesUsedText);
        Assert.True(h.Vm.ShowsRelease);
        Assert.Equal(Ja["viewer.settings.read_failed"], h.Vm.Message);
    }

    // 状態のファイルを読めなくても，非常口と「起こす」は出て，押せる（止めたゲームを戻す道をなくさない）
    [Fact]
    public async Task StateUnreadable_ReleaseAndStartStillWork()
    {
        var h = Make(WednesdayEvening);
        h.Store.State = Broken();
        h.Control.AutostartInstalled = true;
        await h.Vm.RefreshAsync();
        h.Control.ClearCalls();

        Assert.True(h.Vm.ShowsRelease);
        Assert.True(h.Vm.ShowsStart);
        Assert.True(h.Vm.StartCommand.CanExecute(null));
        await h.Vm.ReleaseAsync();
        await h.Vm.StartAsync();

        Assert.Equal([ReleaseOp, StartOp], h.Control.Calls);
    }

    // 節を開いた直後の調べが終わる前に保存しても，スイッチは使えるようになる（保存のあとに全部を調べる）
    [Fact]
    public async Task SaveBeforeTheFirstCheckEnds_StillChecksEverything()
    {
        var h = Make();
        h.Control.AutostartInstalled = true;
        using var gate = new ManualResetEventSlim();
        h.Control.HoldNext(ExeExistsOp, gate);
        var refresh = h.Vm.RefreshAsync();
        WaitUntil(() => h.Control.CountOf(ExeExistsOp) == 1);

        await Commit(h, DayOfWeek.Monday, "17:30");
        gate.Set();
        await refresh;

        Assert.Equal(1, h.Store.Updates);
        Assert.True(h.Vm.CanToggle);
        Assert.True(h.Vm.IsOn);
        Assert.Equal("17:30", Row(h, DayOfWeek.Monday).TimeText);
    }

    // データベースを読めなくても，状態に止めたゲームがあれば，非常口と止めているゲームと「1 分」の回数を出す．
    // 設定の欄（曜日，その日だけ，AI のゲーム，候補）と次の回は，前の表示のまま
    [Fact]
    public async Task DatabaseUnreadable_StillShowsRelease_AndKeepsTheSettingFields()
    {
        var h = Make(Jst(23, 20, 30));
        h.Store.Settings = W() with
        {
            Overrides = [new(new DateOnly(2026, 12, 27), null)],
            AiGames = [Folder("Bar")],
        };
        h.Store.Games = [Stored(1, "Foo"), Stored(2, "Bar")];
        await h.Vm.RefreshAsync();
        var nextRound = h.Vm.NextRoundText;
        Assert.False(h.Vm.ShowsRelease);

        var state = ConfirmedState();
        h.Store.State = new LockStateRead.Loaded(state with
        {
            Rounds = [state.Rounds[0] with { MinutesUsed = 1 }],
            Ledger = [Stopped(10, "Foo")],
        });
        h.Store.DatabaseUnreadable = true;
        await h.Vm.TickAsync();

        Assert.True(h.Vm.ShowsRelease);
        Assert.Equal("止めているゲーム: Foo", h.Vm.StoppedText);
        Assert.Equal("「1 分」: 1 回使いました（3 回まで）", h.Vm.MinutesUsedText);
        Assert.Equal("20:00", Row(h, DayOfWeek.Wednesday).TimeText);
        Assert.Equal(["2026-12-27（日）"], h.Vm.Overrides.Select(row => row.DateText));
        Assert.Equal(["Bar"], h.Vm.AiGames.Select(row => row.Name));
        Assert.Equal(["Foo"], h.Vm.Candidates.Select(candidate => candidate.DisplayName));
        Assert.Equal(nextRound, h.Vm.NextRoundText);
        Assert.Equal(Ja["viewer.settings.read_failed"], h.Vm.Message);

        h.Store.DatabaseUnreadable = false;
        await h.Vm.TickAsync();
        Assert.Null(h.Vm.Message);
    }

    // はじめの読みからデータベースを読めなくても，非常口は出る
    [Fact]
    public async Task DatabaseUnreadable_FromTheStart_ShowsRelease()
    {
        var h = Make(WednesdayEvening);
        h.Store.State = new LockStateRead.Loaded(ConfirmedState() with { Ledger = [Stopped(10, "Foo")] });
        h.Store.DatabaseUnreadable = true;

        await h.Vm.RefreshAsync();

        Assert.True(h.Vm.ShowsRelease);
        Assert.Equal("止めているゲーム: Foo", h.Vm.StoppedText);
        Assert.All(h.Vm.Weekdays, row => Assert.Equal(string.Empty, row.TimeText));
        Assert.Equal(string.Empty, h.Vm.NextRoundText);
        Assert.Equal(Ja["viewer.settings.read_failed"], h.Vm.Message);
    }

    // 保存の直前にデータベースを読めなくても，保存は試みる．できなければ，いまの知らせ
    [Fact]
    public async Task Edit_DatabaseUnreadable_SaveFails_ShowsMessage()
    {
        var h = Make();
        await h.Vm.RefreshAsync();
        h.Store.DatabaseUnreadable = true;
        h.Store.FailNextUpdate = true;

        await Commit(h, DayOfWeek.Wednesday, "19:00");

        Assert.Equal(1, h.Store.Updates);
        Assert.Equal(Ja["viewer.settings.lock.save_failed"], h.Vm.Message);
        Assert.Equal("20:00", Row(h, DayOfWeek.Wednesday).TimeText);
    }

    // 保存の直前にデータベースを読めないときは，前に読めた設定で効き方を見る（空の設定では見ない）．
    // ここでは，今日の休みを消すと，締め切りを過ぎた今日の回ができるので，確かめる
    [Fact]
    public async Task Edit_DatabaseUnreadable_ChecksTheEffectWithTheLastReadSettings()
    {
        var h = Make(ThursdayEvening);
        h.Store.Settings = W() with
        {
            Weekly = new Dictionary<DayOfWeek, TimeOnly> { [DayOfWeek.Thursday] = new(19, 0) },
            Overrides = [new(new DateOnly(2026, 12, 24), null)],
        };
        await h.Vm.RefreshAsync();
        h.Store.DatabaseUnreadable = true;
        h.Dialogs.ConfirmAnswer = false;

        await h.Vm.RemoveOverrideAsync(new DateOnly(2026, 12, 24));

        Assert.Equal([Ja["viewer.settings.lock.confirm_now"]], h.Dialogs.Confirmations);
        Assert.Equal(0, h.Store.Updates);
    }

    // 一定の間隔の読み直しは，状態と動いているかを調べる（自動起動は，Windows のプログラムを起こすので，調べない）
    [Fact]
    public async Task Tick_UpdatesState_WithoutCheckingAutostart()
    {
        var h = Make(WednesdayEvening);
        h.Control.AutostartInstalled = true;
        await h.Vm.RefreshAsync();
        h.Control.ClearCalls();
        h.Control.Running = true;
        h.Store.State = Confirmed();

        await h.Vm.TickAsync();

        Assert.Equal([RunningOp], h.Control.Calls);
        Assert.Equal(Ja["viewer.settings.lock.running"], h.Vm.StateText);
        Assert.Equal("次の回: 2026-12-23（水） 20:00〜21:00（確定）", h.Vm.NextRoundText);
        Assert.True(h.Vm.ShowsRelease);
    }

    // 打ちかけの欄は，読み直しで上書きしない（ほかの欄は，新しい値になる）．打ちかけの欄を戻すときは，いまの値へ戻る
    [Fact]
    public async Task Tick_DoesNotOverwriteAFieldBeingEdited()
    {
        var h = Make();
        await h.Vm.RefreshAsync();
        var wednesday = Row(h, DayOfWeek.Wednesday);
        wednesday.TimeText = "21:0";
        h.Store.Settings = W() with
        {
            Weekly = new Dictionary<DayOfWeek, TimeOnly> { [DayOfWeek.Monday] = new(17, 0), [DayOfWeek.Wednesday] = new(19, 0) },
        };

        await h.Vm.TickAsync();

        Assert.Equal("21:0", wednesday.TimeText);
        Assert.Equal("17:00", Row(h, DayOfWeek.Monday).TimeText);

        await h.Vm.CommitWeekdayAsync(wednesday);
        Assert.Equal("19:00", wednesday.TimeText);
    }

    // ---- 曜日の時刻 ----

    // 時刻を入れると，その場で保存し，保存のタイムゾーンは PC のものになる
    [Fact]
    public async Task CommitWeekday_ValidTime_Saves_WithLocalTimeZone()
    {
        var h = Make();
        h.Store.Settings = W() with { TimeZoneId = "UTC" };
        await h.Vm.RefreshAsync();

        await Commit(h, DayOfWeek.Monday, "17:30");

        Assert.Equal(new TimeOnly(17, 30), h.Store.Settings!.Weekly[DayOfWeek.Monday]);
        Assert.Equal("Tokyo Standard Time", h.Store.Settings.TimeZoneId);
        Assert.Equal("17:30", Row(h, DayOfWeek.Monday).TimeText);
        Assert.Equal(1, h.Store.Updates);
        Assert.Equal(0, h.Dialogs.ConfirmCalls);
        Assert.Null(h.Vm.Message);
        Assert.False(h.Vm.IsBusy);
    }

    // 全角で打っても保存でき，欄は半角にそろう
    [Fact]
    public async Task CommitWeekday_FullWidthTime_Saves()
    {
        var h = Make();
        await h.Vm.RefreshAsync();

        await Commit(h, DayOfWeek.Monday, "１７：３０");

        Assert.Equal(new TimeOnly(17, 30), h.Store.Settings!.Weekly[DayOfWeek.Monday]);
        Assert.Equal("17:30", Row(h, DayOfWeek.Monday).TimeText);
    }

    // 空にすると，その曜日の時刻を消す
    [Fact]
    public async Task CommitWeekday_Empty_RemovesTheTime()
    {
        var h = Make();
        await h.Vm.RefreshAsync();

        await Commit(h, DayOfWeek.Wednesday, "");

        Assert.Empty(h.Store.Settings!.Weekly);
        Assert.Equal(string.Empty, Row(h, DayOfWeek.Wednesday).TimeText);
        Assert.Equal("次の回は，ありません", h.Vm.NextRoundText);
    }

    // 変わっていなければ保存しない（書き方が違うだけなら，欄を整える）
    [Theory]
    [InlineData("20:00")]
    [InlineData("２０：００")]
    public async Task CommitWeekday_Unchanged_DoesNotSave(string text)
    {
        var h = Make();
        await h.Vm.RefreshAsync();

        await Commit(h, DayOfWeek.Wednesday, text);

        Assert.Equal(0, h.Store.Updates);
        Assert.Equal("20:00", Row(h, DayOfWeek.Wednesday).TimeText);
    }

    // 変えていない欄を確定しただけ（通り過ぎただけ）では，前の知らせは消さない
    [Fact]
    public async Task CommitWeekday_Unchanged_KeepsTheNotice()
    {
        var h = Make();
        await h.Vm.RefreshAsync();
        await Commit(h, DayOfWeek.Monday, "abc");

        await Commit(h, DayOfWeek.Wednesday, "20:00");

        Assert.Equal(Ja["viewer.settings.lock.bad_time"], h.Vm.Message);
    }

    // 読めない文字は，知らせて，保存せず，欄を元に戻す．次の操作を始めると，知らせは消える
    [Fact]
    public async Task CommitWeekday_Garbage_ShowsMessage_SavesNothing_AndRestoresTheField()
    {
        var h = Make();
        await h.Vm.RefreshAsync();

        await Commit(h, DayOfWeek.Wednesday, "abc");

        Assert.Equal("時刻は，17:30 のように書いてください．", h.Vm.Message);
        Assert.Equal(0, h.Store.Updates);
        Assert.Equal("20:00", Row(h, DayOfWeek.Wednesday).TimeText);

        await Commit(h, DayOfWeek.Wednesday, "19:00");

        Assert.Null(h.Vm.Message);
        Assert.Equal(new TimeOnly(19, 0), h.Store.Settings!.Weekly[DayOfWeek.Wednesday]);
    }

    // 保存できなかったら，知らせて，欄を元に戻す
    [Fact]
    public async Task SaveFailed_ShowsMessage_AndRestores()
    {
        var h = Make();
        await h.Vm.RefreshAsync();
        h.Store.FailNextUpdate = true;

        await Commit(h, DayOfWeek.Wednesday, "19:00");

        Assert.Equal("保存できませんでした．もう一度，操作してください．", h.Vm.Message);
        Assert.Equal("20:00", Row(h, DayOfWeek.Wednesday).TimeText);
        Assert.Equal(new TimeOnly(20, 0), h.Store.Settings!.Weekly[DayOfWeek.Wednesday]);
        Assert.False(h.Vm.IsBusy);
    }

    // 状態のファイルを読めないときは，今日の回への効き方が分からないので，どの変更も保存しない（聞かない．知らせて，欄は元に戻す）
    [Fact]
    public async Task Edit_StateUnreadable_SavesNothing()
    {
        var h = Make();
        h.Store.Games = [Stored(1, "Foo")];
        await h.Vm.RefreshAsync();
        h.Store.State = Broken();

        await Commit(h, DayOfWeek.Wednesday, "19:00");

        Assert.Equal(Ja["viewer.settings.read_failed"], h.Vm.Message);
        Assert.Equal("20:00", Row(h, DayOfWeek.Wednesday).TimeText);

        h.Vm.NewDateText = "2026-12-23";
        h.Vm.NewIsHoliday = true;
        await h.Vm.AddOverrideAsync();
        h.Vm.SelectedCandidate = h.Vm.Candidates[0];
        await h.Vm.AddAiGameAsync();

        Assert.Equal(0, h.Store.Updates);
        Assert.Equal(0, h.Dialogs.ConfirmCalls);
        Assert.Equal("2026-12-23", h.Vm.NewDateText);
        Assert.Equal("Foo", h.Vm.SelectedCandidate?.DisplayName);
    }

    // 設定がまだなければ，空の設定から作る
    [Fact]
    public async Task Edit_NoSettingsYet_StartsFromEmpty()
    {
        var h = Make();
        h.Store.Settings = null;
        await h.Vm.RefreshAsync();

        await Commit(h, DayOfWeek.Friday, "17:30");

        Assert.Equal(new TimeOnly(17, 30), Assert.Single(h.Store.Settings!.Weekly).Value);
        Assert.Equal(LockDefaults.LockMinutes, h.Store.Settings.LockMinutes);
        Assert.Equal(LockDefaults.CutoffMinutes, h.Store.Settings.CutoffMinutes);
        Assert.Equal("Tokyo Standard Time", h.Store.Settings.TimeZoneId);
    }

    // ---- 確かめる窓 ----

    // 確定した今日の回に効かない変更は，確かめてから保存する
    [Fact]
    public async Task Edit_NotForToday_AsksFirst_SavesWhenAccepted()
    {
        var h = Make(WednesdayEvening);
        h.Store.State = Confirmed();
        h.Dialogs.ConfirmAnswer = true;
        await h.Vm.RefreshAsync();

        await Commit(h, DayOfWeek.Wednesday, "20:30");

        Assert.Equal([Ja["viewer.settings.lock.confirm_not_today"]], h.Dialogs.Confirmations);
        Assert.Equal("今日の回には効きません（次の回から）．保存しますか？", h.Dialogs.Confirmations[0]);
        Assert.Equal(new TimeOnly(20, 30), h.Store.Settings!.Weekly[DayOfWeek.Wednesday]);
        Assert.Equal("20:30", Row(h, DayOfWeek.Wednesday).TimeText);
        Assert.Equal("次の回: 2026-12-23（水） 20:00〜21:00（確定）", h.Vm.NextRoundText);
    }

    // 断られたら，保存せず，欄を元に戻す
    [Fact]
    public async Task Edit_NotForToday_Declined_SavesNothing()
    {
        var h = Make(WednesdayEvening);
        h.Store.State = Confirmed();
        h.Dialogs.ConfirmAnswer = false;
        await h.Vm.RefreshAsync();

        await Commit(h, DayOfWeek.Wednesday, "20:30");

        Assert.Equal([Ja["viewer.settings.lock.confirm_not_today"]], h.Dialogs.Confirmations);
        Assert.Equal(0, h.Store.Updates);
        Assert.Equal("20:00", Row(h, DayOfWeek.Wednesday).TimeText);
        Assert.Null(h.Vm.Message);
        Assert.False(h.Vm.IsBusy);
    }

    // すぐ確定する変更は，そのことを確かめてから保存する
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task Edit_ConfirmsNow_AsksFirst(bool answer, int updates)
    {
        var h = Make(ThursdayEvening);
        h.Dialogs.ConfirmAnswer = answer;
        await h.Vm.RefreshAsync();

        await Commit(h, DayOfWeek.Thursday, "19:00");

        Assert.Equal([Ja["viewer.settings.lock.confirm_now"]], h.Dialogs.Confirmations);
        Assert.Equal("今日の回として，すぐ決まります．取り消すには，非常口を使います．保存しますか？", h.Dialogs.Confirmations[0]);
        Assert.Equal(updates, h.Store.Updates);
        Assert.Equal(answer ? "19:00" : string.Empty, Row(h, DayOfWeek.Thursday).TimeText);
    }

    // 効き方は，画面が前に読んだ状態ではなく，保存の直前に読んだ状態で見る
    [Fact]
    public async Task Edit_RoundConfirmedAfterLastRefresh_AsksFirst()
    {
        var h = Make(WednesdayEvening);
        h.Dialogs.ConfirmAnswer = false;
        await h.Vm.RefreshAsync();
        h.Store.State = Confirmed();

        await Commit(h, DayOfWeek.Wednesday, "20:30");

        Assert.Equal([Ja["viewer.settings.lock.confirm_not_today"]], h.Dialogs.Confirmations);
    }

    // ---- 宣言のロックの欄 ----

    private const string Pcsx2 = @"E:\Emu\pcsx2-qt.exe";

    private static GameKey EmulatorGame { get; } = new(GameKind.Emulator, "PS2|SLPS-12345");

    /// <summary>10:00 に宣言して，出発 17:30，終わり 18:30 の宣言の回（2026-12-23）．止めるのは Foo とエミュレータ．</summary>
    private static ConfirmedRound DeclaredRound() => new(
        "D20261223T010000Z", new DateOnly(2026, 12, 23), Jst(23, 10, 0), Jst(23, 18, 30), UntouchedSet.Empty,
        [], [], [], 0, null, null, null, [], false, RoundKind.Declared, Jst(23, 17, 30),
        new DeclaredSet([Folder("Foo")], [Pcsx2]));

    /// <summary>宣言の回だけがある状態．<paramref name="heartbeat"/> は，止める役の最後の心拍．</summary>
    private static LockStateRead Declared(DateTimeOffset heartbeat, params LedgerEntry[] ledger) => new LockStateRead.Loaded(
        LockState.Empty with { Rounds = [DeclaredRound()], Ledger = ledger, HeartbeatUtc = heartbeat });

    private static LedgerEntry HeldByDeclared() => Stopped(10, "Foo") with { Holders = ["D20261223T010000Z"] };

    private static LockSettings Declaring() => W() with { DeclaredGames = [Folder("Foo")] };

    // ゲームを選んで足すと保存し，一覧に出て，候補から消える
    [Fact]
    public async Task AddDeclared_Game_SavesAndListsIt_AndRemovesFromCandidates()
    {
        var h = Make();
        h.Store.Games = [Stored(1, "Foo", "フー"), Stored(2, "Bar", "バー")];
        await h.Vm.RefreshAsync();
        h.Vm.SelectedDeclaredCandidate = h.Vm.DeclaredCandidates.Single(candidate => candidate.DisplayName == "フー");

        await h.Vm.AddDeclaredAsync();

        Assert.Equal([Folder("Foo")], h.Store.Settings!.DeclaredGames);
        Assert.Equal("フー", Assert.Single(h.Vm.DeclaredGames).Name);
        Assert.Equal(["バー"], h.Vm.DeclaredCandidates.Select(candidate => candidate.DisplayName));
        Assert.Null(h.Vm.SelectedDeclaredCandidate);
        Assert.Equal(0, h.Dialogs.ConfirmCalls);
    }

    // エミュレータは，そろえた exe の場所で保存し，種類の名前と exe の名前で出す
    [Fact]
    public async Task AddDeclared_Emulator_SavesNormalizedExe()
    {
        var h = Make();
        h.Store.Emulators = [new EmulatorRegistration("E:/Emu/pcsx2-qt.exe", "pcsx2-qt")];
        await h.Vm.RefreshAsync();
        h.Vm.SelectedDeclaredCandidate = Assert.Single(h.Vm.DeclaredCandidates);

        await h.Vm.AddDeclaredAsync();

        Assert.Equal([Pcsx2], h.Store.Settings!.DeclaredEmulators);
        Assert.Empty(h.Store.Settings.DeclaredGames);
        Assert.Equal("PCSX2（Qt 版）（pcsx2-qt.exe）", Assert.Single(h.Vm.DeclaredGames).Name);
        Assert.Empty(h.Vm.DeclaredCandidates);
    }

    // 選んでいなければ，何もしない
    [Fact]
    public async Task AddDeclared_NothingSelected_DoesNothing()
    {
        var h = Make();
        await h.Vm.RefreshAsync();

        await h.Vm.AddDeclaredAsync();

        Assert.Equal(0, h.Store.Updates);
    }

    // games 表にないゲームは鍵の値で，登録を消したエミュレータは exe の場所で出す
    [Fact]
    public async Task DeclaredRows_UnknownGameAndUnregisteredEmulator_ShowTheStoredValue()
    {
        var h = Make();
        h.Store.Settings = W() with { DeclaredGames = [Folder("Gone")], DeclaredEmulators = [Pcsx2] };

        await h.Vm.RefreshAsync();

        Assert.Equal(["Gone", Pcsx2], h.Vm.DeclaredGames.Select(row => row.Name));
    }

    // 中身が変わらなければ，行は入れ替えない（画面の部品と，フォーカスを残すため）
    [Fact]
    public async Task DeclaredRows_Unchanged_KeepTheSameInstances()
    {
        var h = Make();
        h.Store.Settings = Declaring();
        await h.Vm.RefreshAsync();
        var row = Assert.Single(h.Vm.DeclaredGames);

        await h.Vm.TickAsync();

        Assert.Same(row, Assert.Single(h.Vm.DeclaredGames));
    }

    // 宣言の回がなければ，外すのは，聞かずに保存する
    [Fact]
    public async Task RemoveDeclared_NoRound_SavesWithoutConfirm()
    {
        var h = Make(WednesdayEvening);
        h.Store.Settings = Declaring() with { DeclaredEmulators = ["E:/EMU/pcsx2-qt.exe"] };
        await h.Vm.RefreshAsync();

        await h.Vm.RemoveDeclaredAsync(h.Vm.DeclaredGames[0]);
        await h.Vm.RemoveDeclaredAsync(Assert.Single(h.Vm.DeclaredGames));

        Assert.Equal(0, h.Dialogs.ConfirmCalls);
        Assert.Empty(h.Store.Settings!.DeclaredGames);
        Assert.Empty(h.Store.Settings.DeclaredEmulators);
        Assert.Empty(h.Vm.DeclaredGames);
    }

    // 宣言の回の相手を外すのは，いまの宣言には効かないことを確かめてから保存する．断られたら，そのまま
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemoveDeclared_DuringDeclaredRound_AsksConfirm_AndKeepsWhenDeclined(bool answer)
    {
        var h = Make(Jst(23, 12, 0));
        h.Store.Settings = Declaring();
        h.Store.State = Declared(Jst(23, 12, 0));
        h.Dialogs.ConfirmAnswer = answer;
        await h.Vm.RefreshAsync();

        await h.Vm.RemoveDeclaredAsync(Assert.Single(h.Vm.DeclaredGames));

        Assert.Equal(["いまの宣言には効きません（次の宣言から効きます）．保存しますか？"], h.Dialogs.Confirmations);
        Assert.Equal(answer ? 1 : 0, h.Store.Updates);
        Assert.Equal(answer ? 0 : 1, h.Store.Settings!.DeclaredGames.Count);
        Assert.Equal(answer ? 0 : 1, h.Vm.DeclaredGames.Count);
    }

    // 宣言のあとに足して止まったゲームを外すときは，統合でつながった行でも，いまの宣言に効かないと確かめる
    [Fact]
    public async Task RemoveDeclared_AddedAfterDeclare_HeldThroughMerge_AsksConfirm()
    {
        var h = Make(Jst(23, 12, 0));
        h.Store.Settings = W() with { DeclaredGames = [Folder("Bar")] };
        h.Store.Games = [Stored(1, "Bar", "バー"), new Game(2, Folder("BarOld"), "昔のバー", null, false, 1, null)];
        h.Store.State = Declared(Jst(23, 12, 0), Stopped(10, "BarOld") with { Holders = ["D20261223T010000Z"] });
        await h.Vm.RefreshAsync();

        await h.Vm.RemoveDeclaredAsync(Assert.Single(h.Vm.DeclaredGames));

        Assert.Equal([Ja["viewer.settings.lock.confirm.notForDeclared"]], h.Dialogs.Confirmations);
        Assert.Single(h.Store.Settings!.DeclaredGames);
    }

    // 宣言で止めるゲームは，AI 用の候補に出ない
    [Fact]
    public async Task DeclaredGame_IsNotInAiCandidates()
    {
        var h = Make();
        h.Store.Settings = Declaring();
        h.Store.Games = [Stored(1, "Foo"), Stored(2, "Bar")];

        await h.Vm.RefreshAsync();

        Assert.Equal(["Bar"], h.Vm.Candidates.Select(candidate => candidate.DisplayName));
    }

    // AI 用の印があるゲームは，宣言の候補に出ない
    [Fact]
    public async Task AiMarkedGame_IsNotInDeclaredCandidates()
    {
        var h = Make();
        h.Store.Settings = W() with { AiGames = [Folder("Foo")] };
        h.Store.Games = [Stored(1, "Foo"), Stored(2, "Bar")];

        await h.Vm.RefreshAsync();

        Assert.Equal(["Bar"], h.Vm.DeclaredCandidates.Select(candidate => candidate.DisplayName));
    }

    // 候補を出したあとで，別の入口から AI 用の印が付いたゲームは，足さない（両方は付けられない．例外にもしない）
    [Fact]
    public async Task AddDeclared_MarkedForAiAfterTheCandidatesWereShown_KeepsTheMark()
    {
        var h = Make();
        h.Store.Games = [Stored(1, "Foo")];
        await h.Vm.RefreshAsync();
        h.Vm.SelectedDeclaredCandidate = Assert.Single(h.Vm.DeclaredCandidates);
        h.Store.Settings = W() with { AiGames = [Folder("Foo")] };

        await h.Vm.AddDeclaredAsync();

        Assert.Empty(h.Store.Settings!.DeclaredGames);
        Assert.Equal([Folder("Foo")], h.Store.Settings.AiGames);
        Assert.Empty(h.Vm.DeclaredGames);
    }

    // 逆も同じ: 候補を出したあとで宣言に入ったゲームに，AI 用の印は足さない
    [Fact]
    public async Task AddAiGame_DeclaredAfterTheCandidatesWereShown_KeepsTheDeclaration()
    {
        var h = Make();
        h.Store.Games = [Stored(1, "Foo")];
        await h.Vm.RefreshAsync();
        h.Vm.SelectedCandidate = Assert.Single(h.Vm.Candidates);
        h.Store.Settings = Declaring();

        await h.Vm.AddAiGameAsync();

        Assert.Empty(h.Store.Settings!.AiGames);
        Assert.Equal([Folder("Foo")], h.Store.Settings.DeclaredGames);
    }

    // 保存している間は，次の操作を受け付けない
    [Fact]
    public async Task RemoveDeclared_WhileBusy_DoesNothing()
    {
        var h = Make();
        h.Store.Settings = Declaring();
        await h.Vm.RefreshAsync();
        var row = Assert.Single(h.Vm.DeclaredGames);
        using var gate = new ManualResetEventSlim();
        h.Control.HoldNext(RunningOp, gate);
        var first = Commit(h, DayOfWeek.Monday, "17:30");
        WaitUntil(() => h.Store.Updates == 1);

        await h.Vm.RemoveDeclaredAsync(row);

        Assert.Equal(1, h.Store.Updates);
        gate.Set();
        await first;
        Assert.Equal([Folder("Foo")], h.Store.Settings!.DeclaredGames);
    }

    // ---- 既定の出発の時刻 ----

    private static Task CommitDefault(Harness h, string text)
    {
        h.Vm.DefaultDepartureText = text;
        return h.Vm.CommitDefaultDepartureAsync();
    }

    // 全角で打っても保存でき，欄は半角にそろう
    [Fact]
    public async Task CommitDefaultDeparture_FullWidth_Saves1730()
    {
        var h = Make();
        await h.Vm.RefreshAsync();

        await CommitDefault(h, "１７：３０");

        Assert.Equal(new TimeOnly(17, 30), h.Store.Settings!.DefaultDeparture);
        Assert.Equal("17:30", h.Vm.DefaultDepartureText);
        Assert.Null(h.Vm.Message);
    }

    // 空にすると，なしにする
    [Fact]
    public async Task CommitDefaultDeparture_Empty_SavesNull()
    {
        var h = Make();
        h.Store.Settings = W() with { DefaultDeparture = new(17, 30) };
        await h.Vm.RefreshAsync();
        Assert.Equal("17:30", h.Vm.DefaultDepartureText);

        await CommitDefault(h, "");

        Assert.Null(h.Store.Settings!.DefaultDeparture);
        Assert.Equal(1, h.Store.Updates);
    }

    // 読めない文字は，知らせて，保存せず，欄を元に戻す
    [Fact]
    public async Task CommitDefaultDeparture_Unreadable_DoesNotSave_ShowsMessage()
    {
        var h = Make();
        h.Store.Settings = W() with { DefaultDeparture = new(17, 30) };
        await h.Vm.RefreshAsync();

        await CommitDefault(h, "25:00");

        Assert.Equal(0, h.Store.Updates);
        Assert.Equal("17:30", h.Vm.DefaultDepartureText);
        Assert.Equal(Ja["viewer.settings.lock.bad_time"], h.Vm.Message);
    }

    // 変わっていなければ保存しない（書き方だけを整える）
    [Fact]
    public async Task CommitDefaultDeparture_Unchanged_DoesNotSave()
    {
        var h = Make();
        h.Store.Settings = W() with { DefaultDeparture = new(17, 30) };
        await h.Vm.RefreshAsync();

        await CommitDefault(h, " 17:30 ");

        Assert.Equal(0, h.Store.Updates);
        Assert.Equal("17:30", h.Vm.DefaultDepartureText);
    }

    // 打ちかけの欄は，読み直しで上書きしない．保存できなかったら，元に戻す
    [Fact]
    public async Task CommitDefaultDeparture_EditingKept_AndSaveFailedRestores()
    {
        var h = Make();
        h.Store.Settings = W() with { DefaultDeparture = new(17, 30) };
        await h.Vm.RefreshAsync();
        h.Vm.DefaultDepartureText = "18:";

        await h.Vm.TickAsync();

        Assert.Equal("18:", h.Vm.DefaultDepartureText);

        h.Store.FailNextUpdate = true;
        await CommitDefault(h, "18:00");

        Assert.Equal("17:30", h.Vm.DefaultDepartureText);
        Assert.Equal(Ja["viewer.settings.lock.save_failed"], h.Vm.Message);
    }

    // 状態のファイルを読めないときは，足した欄の変更も保存しない
    [Fact]
    public async Task StateUnreadable_DoesNotSaveDeclaredChanges()
    {
        var h = Make();
        h.Store.Settings = Declaring();
        h.Store.Games = [Stored(1, "Foo"), Stored(2, "Bar")];
        await h.Vm.RefreshAsync();
        h.Store.State = Broken();

        await h.Vm.RemoveDeclaredAsync(Assert.Single(h.Vm.DeclaredGames));
        h.Vm.SelectedDeclaredCandidate = Assert.Single(h.Vm.DeclaredCandidates);
        await h.Vm.AddDeclaredAsync();
        await CommitDefault(h, "17:30");

        Assert.Equal(0, h.Store.Updates);
        Assert.Equal(string.Empty, h.Vm.DefaultDepartureText);
        Assert.Equal(Ja["viewer.settings.read_failed"], h.Vm.Message);
    }

    // ---- いまの宣言 ----

    // 宣言の回が続いている間は，終わり（日付つき）と残り（分は切り上げ）を出し，読み直しで更新する
    [Fact]
    public async Task DeclaredRoundText_ShowsEndAndRemaining_WhenDeclaredRoundUnfinished()
    {
        var h = Make(Jst(23, 9, 10));
        h.Store.State = Declared(Jst(23, 9, 10));
        h.Clock.SetUtcNow(Jst(23, 10, 0));

        await h.Vm.RefreshAsync();

        Assert.Equal("いまの宣言: 2026-12-23（水） 18:30 まで（残り 8:30）", h.Vm.DeclaredRoundText);

        h.Clock.Advance(new TimeSpan(8, 29, 30));
        await h.Vm.TickAsync();

        Assert.Equal("いまの宣言: 2026-12-23（水） 18:30 まで（残り 0:01）", h.Vm.DeclaredRoundText);
    }

    // 終われば消える
    [Fact]
    public async Task DeclaredRoundText_IsNull_AfterRoundEnds()
    {
        var h = Make(Jst(23, 18, 29));
        h.Store.State = Declared(Jst(23, 18, 29));
        await h.Vm.RefreshAsync();
        Assert.NotNull(h.Vm.DeclaredRoundText);

        h.Clock.Advance(TimeSpan.FromMinutes(1));
        await h.Vm.TickAsync();

        Assert.Null(h.Vm.DeclaredRoundText);
    }

    // データベースを読めなくても，状態の宣言の回は出す
    [Fact]
    public async Task DeclaredRoundText_DatabaseUnreadable_IsStillShown()
    {
        var h = Make(Jst(23, 10, 0));
        h.Store.State = Declared(Jst(23, 10, 0));
        h.Store.DatabaseUnreadable = true;

        await h.Vm.RefreshAsync();

        Assert.Equal("いまの宣言: 2026-12-23（水） 18:30 まで（残り 8:30）", h.Vm.DeclaredRoundText);
    }

    // ---- エミュレータの注意 ----

    // エミュレータを選んであって，AI 用の印のあるエミュレータのゲームがあれば，注意を出す
    [Fact]
    public async Task ShowsDeclaredEmulatorNote_EmulatorDeclared_AndAiEmulatorGameExists_IsTrue()
    {
        var h = Make();
        h.Store.Settings = W() with { AiGames = [EmulatorGame], DeclaredEmulators = [Pcsx2] };

        await h.Vm.RefreshAsync();

        Assert.True(h.Vm.ShowsDeclaredEmulatorNote);
    }

    [Fact]
    public async Task ShowsDeclaredEmulatorNote_EmulatorDeclared_NoAiEmulatorGame_IsFalse()
    {
        var h = Make();
        h.Store.Settings = W() with { AiGames = [Folder("Foo")], DeclaredEmulators = [Pcsx2] };

        await h.Vm.RefreshAsync();

        Assert.False(h.Vm.ShowsDeclaredEmulatorNote);
    }

    // 選んでいる候補がエミュレータのときも出す．ゲームを選んでいるだけなら出さない
    [Fact]
    public async Task ShowsDeclaredEmulatorNote_FollowsTheSelectedCandidate()
    {
        var h = Make();
        h.Store.Settings = W() with { AiGames = [EmulatorGame] };
        h.Store.Games = [Stored(1, "Foo")];
        h.Store.Emulators = [new EmulatorRegistration(Pcsx2, "pcsx2-qt")];
        await h.Vm.RefreshAsync();
        Assert.False(h.Vm.ShowsDeclaredEmulatorNote);

        h.Vm.SelectedDeclaredCandidate = h.Vm.DeclaredCandidates.Single(candidate => candidate.Game is not null);
        Assert.False(h.Vm.ShowsDeclaredEmulatorNote);

        h.Vm.SelectedDeclaredCandidate = h.Vm.DeclaredCandidates.Single(candidate => candidate.EmulatorExe is not null);
        Assert.True(h.Vm.ShowsDeclaredEmulatorNote);
    }

    // ---- 非常口（宣言の回） ----

    // 宣言の回だけが正常に続いている間は，非常口を出さない（心拍がちょうど 90 秒前でも）
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public async Task ShowsRelease_OnlyDeclaredRound_IsFalse(int heartbeatAgeSeconds)
    {
        var now = Jst(23, 12, 0);
        var h = Make(now);
        h.Store.State = Declared(now - TimeSpan.FromSeconds(heartbeatAgeSeconds), HeldByDeclared());
        h.Control.Running = true;

        await h.Vm.RefreshAsync();

        Assert.False(h.Vm.ShowsRelease);
    }

    // 心拍が 90 秒を超えて古いか，止める役が動いていなくて，台帳に行があれば，非常口を出す
    [Theory]
    [InlineData(true, 91)]
    [InlineData(false, 0)]
    public async Task ShowsRelease_StopperStale_WithRows_IsTrue(bool running, int heartbeatAgeSeconds)
    {
        var now = Jst(23, 12, 0);
        var h = Make(now);
        h.Store.State = Declared(now - TimeSpan.FromSeconds(heartbeatAgeSeconds), HeldByDeclared());
        h.Control.Running = running;

        await h.Vm.RefreshAsync();

        Assert.True(h.Vm.ShowsRelease);
    }

    // 宣言の回が終わっていなければ，出発ロックは切れない．知らせは，今日の回ではなく，宣言のロックのことを言う
    [Fact]
    public async Task TurnOff_DuringDeclaredRound_IsRefused()
    {
        var h = Make(Jst(23, 12, 0));
        h.Store.State = Declared(Jst(23, 12, 0));
        h.Control.AutostartInstalled = true;
        await h.Vm.RefreshAsync();

        await h.Vm.ToggleAsync();

        Assert.Equal(0, h.Control.CountOf(UninstallOp));
        Assert.Equal("宣言のロックが終わるまで，切れません", h.Vm.Message);
    }

    // 曜日の回と宣言の回の両方が終わっていなければ，今日の回の知らせのまま
    [Fact]
    public async Task TurnOff_DuringWeeklyAndDeclaredRounds_TellsTodaysRound()
    {
        var h = Make(WednesdayEvening);
        h.Store.State = new LockStateRead.Loaded(
            ConfirmedState() with { Rounds = [.. ConfirmedState().Rounds, DeclaredRound()] });
        h.Control.AutostartInstalled = true;
        await h.Vm.RefreshAsync();

        await h.Vm.ToggleAsync();

        Assert.Equal(0, h.Control.CountOf(UninstallOp));
        Assert.Equal("今日の回が終わるまで，切れません", h.Vm.Message);
    }

    // ---- その日だけ ----

    // 休みを足すと保存し，入力の欄は空になる（休みのチェックは残す）
    [Fact]
    public async Task AddOverride_Holiday_Saves()
    {
        var h = Make();
        await h.Vm.RefreshAsync();
        h.Vm.NewDateText = "２０２６／１２／２７";
        h.Vm.NewIsHoliday = true;
        h.Vm.NewTimeText = "abc";  // 休みなら，時刻は見ない

        await h.Vm.AddOverrideAsync();

        Assert.Equal(new DateOverride(new DateOnly(2026, 12, 27), null), Assert.Single(h.Store.Settings!.Overrides));
        Assert.Equal([("2026-12-27（日）", "休み")], h.Vm.Overrides.Select(row => (row.DateText, row.KindText)));
        Assert.Equal(string.Empty, h.Vm.NewDateText);
        Assert.Equal(string.Empty, h.Vm.NewTimeText);
        Assert.True(h.Vm.NewIsHoliday);
        Assert.Null(h.Vm.Message);
    }

    [Fact]
    public async Task AddOverride_Time_Saves()
    {
        var h = Make();
        await h.Vm.RefreshAsync();
        h.Vm.NewDateText = "2026-12-27";
        h.Vm.NewTimeText = "１８：００";

        await h.Vm.AddOverrideAsync();

        Assert.Equal(new DateOverride(new DateOnly(2026, 12, 27), new(18, 0)), Assert.Single(h.Store.Settings!.Overrides));
        Assert.Equal("18:00", Assert.Single(h.Vm.Overrides).KindText);
    }

    // 同じ日付があれば，置き換える
    [Fact]
    public async Task AddOverride_SameDate_Replaces()
    {
        var h = Make();
        h.Store.Settings = W() with { Overrides = [new(new DateOnly(2026, 12, 27), null)] };
        await h.Vm.RefreshAsync();
        h.Vm.NewDateText = "2026-12-27";
        h.Vm.NewTimeText = "18:00";

        await h.Vm.AddOverrideAsync();

        Assert.Equal(new DateOverride(new DateOnly(2026, 12, 27), new(18, 0)), Assert.Single(h.Store.Settings!.Overrides));
    }

    // 過ぎた日付は足せない．今日は足せる
    [Fact]
    public async Task AddOverride_PastDate_IsRejected()
    {
        var h = Make();
        await h.Vm.RefreshAsync();
        h.Vm.NewDateText = "2026-12-20";
        h.Vm.NewIsHoliday = true;

        await h.Vm.AddOverrideAsync();

        Assert.Equal("過ぎた日付は，足せません．", h.Vm.Message);
        Assert.Equal(0, h.Store.Updates);
        Assert.Equal("2026-12-20", h.Vm.NewDateText);

        h.Vm.NewDateText = "2026-12-21";
        await h.Vm.AddOverrideAsync();

        Assert.Null(h.Vm.Message);
        Assert.Equal(new DateOnly(2026, 12, 21), Assert.Single(h.Store.Settings!.Overrides).Date);
    }

    // 「今日」は PC のタイムゾーンの日付（UTC では 21 日でも，日本の 22 日の 0:30 には，21 日は過ぎている）
    [Fact]
    public async Task AddOverride_PastDate_UsesTheLocalDate()
    {
        var h = Make(Jst(22, 0, 30));
        await h.Vm.RefreshAsync();
        h.Vm.NewDateText = "2026-12-21";
        h.Vm.NewIsHoliday = true;

        await h.Vm.AddOverrideAsync();

        Assert.Equal(Ja["viewer.settings.lock.past_date"], h.Vm.Message);
        Assert.Equal(0, h.Store.Updates);
    }

    // 読めない日付と時刻は，知らせて，保存しない
    [Theory]
    [InlineData("12/27", "18:00", "viewer.settings.lock.bad_date")]
    [InlineData("", "18:00", "viewer.settings.lock.bad_date")]
    [InlineData("2026-12-27", "abc", "viewer.settings.lock.bad_time")]
    [InlineData("2026-12-27", "", "viewer.settings.lock.bad_time")]
    public async Task AddOverride_Invalid_ShowsMessage_SavesNothing(string date, string time, string key)
    {
        var h = Make();
        await h.Vm.RefreshAsync();
        h.Vm.NewDateText = date;
        h.Vm.NewTimeText = time;

        await h.Vm.AddOverrideAsync();

        Assert.Equal(Ja[key], h.Vm.Message);
        Assert.Equal(0, h.Store.Updates);
        Assert.Equal(date, h.Vm.NewDateText);
        Assert.Equal(time, h.Vm.NewTimeText);
    }

    // 行の「消す」で，その日の上書きを消す
    [Fact]
    public async Task RemoveOverride_Saves()
    {
        var h = Make();
        h.Store.Settings = W() with
        {
            Overrides = [new(new DateOnly(2026, 12, 27), null), new(new DateOnly(2026, 12, 30), new(19, 0))],
        };
        await h.Vm.RefreshAsync();

        await h.Vm.RemoveOverrideAsync(new DateOnly(2026, 12, 27));

        Assert.Equal(new DateOnly(2026, 12, 30), Assert.Single(h.Store.Settings!.Overrides).Date);
        Assert.Equal(["2026-12-30（水）"], h.Vm.Overrides.Select(row => row.DateText));
    }

    // ---- AI に遊ばせるゲーム ----

    // 選んで足すと保存し，候補から消えて，一覧に出る．選びは外れる
    [Fact]
    public async Task AddAiGame_Saves_AndLeavesTheCandidates()
    {
        var h = Make();
        h.Store.Games = [Stored(1, "Foo"), Stored(2, "Bar")];
        await h.Vm.RefreshAsync();
        h.Vm.SelectedCandidate = h.Vm.Candidates.Single(candidate => candidate.DisplayName == "Bar");

        await h.Vm.AddAiGameAsync();

        Assert.Equal([Folder("Bar")], h.Store.Settings!.AiGames);
        Assert.Equal(["Foo"], h.Vm.Candidates.Select(candidate => candidate.DisplayName));
        Assert.Equal(["Bar"], h.Vm.AiGames.Select(row => row.Name));
        Assert.Null(h.Vm.SelectedCandidate);
    }

    // 外すのは，すぐ効くので，確かめない（確定した回があっても）
    [Fact]
    public async Task RemoveAiGame_Saves_WithoutAsking()
    {
        var h = Make(WednesdayEvening);
        h.Store.State = Confirmed();
        h.Store.Settings = W() with { AiGames = [Folder("Foo"), Folder("Bar")] };
        h.Store.Games = [Stored(1, "Foo"), Stored(2, "Bar")];
        await h.Vm.RefreshAsync();

        await h.Vm.RemoveAiGameAsync(Folder("Foo"));

        Assert.Equal(0, h.Dialogs.ConfirmCalls);
        Assert.Equal([Folder("Bar")], h.Store.Settings!.AiGames);
        Assert.Equal(["Bar"], h.Vm.AiGames.Select(row => row.Name));
        Assert.Equal(["Foo"], h.Vm.Candidates.Select(candidate => candidate.DisplayName));
    }

    // 選んだ候補がエミュレータのゲームのときだけ，起動しておく注意を出す
    [Fact]
    public async Task EmulatorCandidate_ShowsTheNote()
    {
        var h = Make();
        h.Store.Games = [Stored(1, "Foo"), Stored(2, "PS2|SLPS-12345", "Game", GameKind.Emulator, "PS2")];
        await h.Vm.RefreshAsync();

        h.Vm.SelectedCandidate = h.Vm.Candidates.Single(candidate => candidate.IsEmulator);
        Assert.True(h.Vm.ShowsEmulatorNote);

        h.Vm.SelectedCandidate = h.Vm.Candidates.Single(candidate => !candidate.IsEmulator);
        Assert.False(h.Vm.ShowsEmulatorNote);

        h.Vm.SelectedCandidate = null;
        Assert.False(h.Vm.ShowsEmulatorNote);
    }

    // 読み直しで候補の一覧が変わっても，選んでいた候補は，選んだままにする
    [Fact]
    public async Task Tick_KeepsTheSelectedCandidate()
    {
        var h = Make();
        h.Store.Games = [Stored(1, "Foo")];
        await h.Vm.RefreshAsync();
        h.Vm.SelectedCandidate = h.Vm.Candidates[0];
        h.Store.Games = [Stored(1, "Foo"), Stored(2, "Bar")];

        await h.Vm.TickAsync();

        var selected = h.Vm.SelectedCandidate;
        Assert.NotNull(selected);
        Assert.Equal("Foo", selected.DisplayName);
        Assert.Contains(selected, h.Vm.Candidates);
    }

    // ---- 出発ロックを使う ----

    [Fact]
    public async Task ToggleOn_InstallsAutostart_ThenStarts()
    {
        var h = Make();
        await h.Vm.RefreshAsync();
        Assert.False(h.Vm.IsOn);
        Assert.True(h.Vm.CanToggle);
        h.Control.ClearCalls();

        await h.Vm.ToggleAsync();

        Assert.Equal([InstallOp, StartOp, ExeExistsOp, InstalledOp, RunningOp], h.Control.Calls);
        Assert.True(h.Vm.IsOn);
        Assert.True(h.Vm.CanToggle);
        Assert.False(h.Vm.ShowsStart);
        Assert.Equal("動いています", h.Vm.StateText);
        Assert.Null(h.Vm.Message);
        Assert.False(h.Vm.IsBusy);
    }

    [Fact]
    public async Task ToggleOn_InstallFails_ShowsMessage_AndDoesNotStart()
    {
        var h = Make();
        h.Control.InstallSucceeds = false;
        await h.Vm.RefreshAsync();
        h.Control.ClearCalls();

        await h.Vm.ToggleAsync();

        Assert.Equal(0, h.Control.CountOf(StartOp));
        Assert.Equal("自動起動を変えられませんでした．ログを確かめてください．", h.Vm.Message);
        Assert.False(h.Vm.IsOn);
    }

    // 登録できて起こせなかったときは，入ったまま知らせて，「起こす」を出す
    [Fact]
    public async Task ToggleOn_StartFails_ShowsMessage_AndOffersStart()
    {
        var h = Make();
        h.Control.StartSucceeds = false;
        await h.Vm.RefreshAsync();

        await h.Vm.ToggleAsync();

        Assert.Equal("止める役を起動できませんでした．ログを確かめてください．", h.Vm.Message);
        Assert.True(h.Vm.IsOn);
        Assert.True(h.Vm.ShowsStart);
    }

    [Fact]
    public async Task ToggleOff_Uninstalls_ThenRequestsQuit()
    {
        var h = Make();
        h.Control.AutostartInstalled = true;
        h.Control.Running = true;
        await h.Vm.RefreshAsync();
        h.Control.ClearCalls();

        await h.Vm.ToggleAsync();

        Assert.Equal([UninstallOp, RunningOp, QuitOp, ExeExistsOp, InstalledOp, RunningOp], h.Control.Calls);
        Assert.False(h.Vm.IsOn);
        Assert.False(h.Vm.ShowsStart);
        Assert.Null(h.Vm.Message);
    }

    // 確定した回が終わっていないあいだは，切れない．スイッチは入ったまま（画面に向きを読み直させる）
    [Fact]
    public async Task ToggleOff_WhileRoundUnfinished_IsRefused()
    {
        var h = Make(WednesdayEvening);
        h.Control.AutostartInstalled = true;
        h.Control.Running = true;
        await h.Vm.RefreshAsync();
        h.Store.State = Confirmed();  // 画面が前に読んだあとで確定しても，断る
        h.Control.ClearCalls();
        var raised = new List<string?>();
        h.Vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await h.Vm.ToggleAsync();

        Assert.Empty(h.Control.Calls);
        Assert.Equal("今日の回が終わるまで，切れません", h.Vm.Message);
        Assert.True(h.Vm.IsOn);
        Assert.Contains(nameof(LockSectionViewModel.IsOn), raised);
        Assert.False(h.Vm.IsBusy);
    }

    // 状態のファイルを読めないときは，回が確定しているかが分からないので，切らない．窓口は何も呼ばない
    [Fact]
    public async Task ToggleOff_StateUnreadable_IsRefused()
    {
        var h = Make();
        h.Control.AutostartInstalled = true;
        h.Control.Running = true;
        await h.Vm.RefreshAsync();
        h.Store.State = Broken();
        h.Control.ClearCalls();

        await h.Vm.ToggleAsync();

        Assert.Empty(h.Control.Calls);
        Assert.True(h.Vm.IsOn);
        Assert.Equal(Ja["viewer.settings.read_failed"], h.Vm.Message);
    }

    // 止める役が動いていなければ，終わるようには頼まない（古い依頼が残ると，次に起こした止める役が，すぐ終わってしまう）
    [Fact]
    public async Task ToggleOff_NotRunning_DoesNotRequestQuit()
    {
        var h = Make();
        h.Control.AutostartInstalled = true;
        await h.Vm.RefreshAsync();

        await h.Vm.ToggleAsync();

        Assert.Equal(0, h.Control.CountOf(QuitOp));
        Assert.False(h.Vm.IsOn);
        Assert.Null(h.Vm.Message);
    }

    // 解除できなければ，終わるようには頼まず，入ったまま知らせる
    [Fact]
    public async Task ToggleOff_UninstallFails_DoesNotRequestQuit()
    {
        var h = Make();
        h.Control.AutostartInstalled = true;
        h.Control.UninstallSucceeds = false;
        await h.Vm.RefreshAsync();

        await h.Vm.ToggleAsync();

        Assert.Equal(0, h.Control.CountOf(QuitOp));
        Assert.Equal(Ja["viewer.settings.lock.autostart_failed"], h.Vm.Message);
        Assert.True(h.Vm.IsOn);
    }

    // 解除できて，終わるよう頼めなかったときは，切れたまま知らせる
    [Fact]
    public async Task ToggleOff_QuitFails_ShowsMessage()
    {
        var h = Make();
        h.Control.AutostartInstalled = true;
        h.Control.Running = true;
        h.Control.QuitSucceeds = false;
        await h.Vm.RefreshAsync();

        await h.Vm.ToggleAsync();

        Assert.Equal(Ja["viewer.settings.lock.quit_failed"], h.Vm.Message);
        Assert.False(h.Vm.IsOn);
    }

    // 自動起動を調べられないときは，スイッチは押せず，知らせる
    [Fact]
    public async Task AutostartUnreadable_DisablesToggle_AndTells()
    {
        var h = Make();
        h.Control.AutostartCheckFails = true;

        await h.Vm.RefreshAsync();

        Assert.False(h.Vm.CanToggle);
        Assert.Equal(Ja["viewer.settings.read_failed"], h.Vm.Message);
    }

    // 処理している間は，スイッチは押したあとの向きで，ほかの操作は受け付けない
    [Fact]
    public async Task Busy_WhileOperating_IgnoresOtherActions()
    {
        var h = Make();
        await h.Vm.RefreshAsync();
        using var gate = new ManualResetEventSlim();
        h.Control.HoldNext(InstallOp, gate);

        var toggle = h.Vm.ToggleAsync();
        WaitUntil(() => h.Control.CountOf(InstallOp) == 1);

        Assert.True(h.Vm.IsBusy);
        Assert.True(h.Vm.IsOn);
        Assert.False(h.Vm.CanToggle);
        await h.Vm.ToggleAsync();
        await Commit(h, DayOfWeek.Monday, "17:30");
        await h.Vm.TickAsync();
        Assert.Equal(0, h.Store.Updates);
        Assert.Equal(1, h.Control.CountOf(InstallOp));
        Assert.Equal(1, h.Control.CountOf(RunningOp));  // 読み直しは飛ばす（調べたのは，はじめの 1 回だけ）

        gate.Set();
        await toggle;
        Assert.False(h.Vm.IsBusy);
    }

    // 止める役がなければ，節の頭に出し，スイッチと「起こす」は押せない．時刻の編集はできる
    [Fact]
    public async Task ExeMissing_DisablesToggleAndStart_ButEditingWorks()
    {
        var h = Make();
        h.Control.ExeExists = false;
        h.Control.AutostartInstalled = true;
        await h.Vm.RefreshAsync();
        h.Control.ClearCalls();

        Assert.Equal("止める役が，画面と同じフォルダにありません．", h.Vm.ExeMissingNote);
        Assert.False(h.Vm.CanToggle);
        Assert.True(h.Vm.ShowsStart);
        Assert.False(h.Vm.StartCommand.CanExecute(null));
        await h.Vm.ToggleAsync();
        await h.Vm.StartAsync();
        Assert.Empty(h.Control.Calls);

        await Commit(h, DayOfWeek.Monday, "17:30");
        Assert.Equal(new TimeOnly(17, 30), h.Store.Settings!.Weekly[DayOfWeek.Monday]);
    }

    [Fact]
    public async Task NotRunning_ButOn_ShowsStart()
    {
        var h = Make();
        h.Control.AutostartInstalled = true;

        await h.Vm.RefreshAsync();

        Assert.True(h.Vm.ShowsStart);
        Assert.True(h.Vm.StartCommand.CanExecute(null));
        Assert.Equal("止まっています", h.Vm.StateText);
        Assert.Null(h.Vm.ExeMissingNote);
    }

    // 切ってあるとき，動いているときは，「起こす」を出さない
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task OffOrRunning_HidesStart(bool installed, bool running)
    {
        var h = Make();
        h.Control.AutostartInstalled = installed;
        h.Control.Running = running;

        await h.Vm.RefreshAsync();

        Assert.False(h.Vm.ShowsStart);
    }

    [Fact]
    public async Task Start_CallsTryStart()
    {
        var h = Make();
        h.Control.AutostartInstalled = true;
        await h.Vm.RefreshAsync();
        h.Control.ClearCalls();

        await h.Vm.StartAsync();

        Assert.Equal([StartOp], h.Control.Calls);
        Assert.Null(h.Vm.Message);

        await h.Vm.TickAsync();
        Assert.False(h.Vm.ShowsStart);
    }

    // ---- 非常口 ----

    [Fact]
    public async Task Release_IsShown_WhileConfirmedRoundIsUnfinished()
    {
        var h = Make(WednesdayEvening);
        h.Store.State = Confirmed();

        await h.Vm.RefreshAsync();
        Assert.True(h.Vm.ShowsRelease);

        h.Clock.SetUtcNow(Jst(23, 21, 0));
        await h.Vm.TickAsync();
        Assert.False(h.Vm.ShowsRelease);
    }

    [Fact]
    public async Task Release_CallsTryStartRelease()
    {
        var h = Make(WednesdayEvening);
        h.Store.State = Confirmed();
        await h.Vm.RefreshAsync();
        h.Control.ClearCalls();

        await h.Vm.ReleaseAsync();

        Assert.Equal([ReleaseOp], h.Control.Calls);
        Assert.Null(h.Vm.Message);

        h.Control.ReleaseSucceeds = false;
        await h.Vm.ReleaseAsync();

        Assert.Equal("非常口を起動できませんでした．ログを確かめてください．", h.Vm.Message);
    }

    // ---- 次の回，使った回数，止めているゲーム ----

    [Fact]
    public async Task NextRoundText_Unconfirmed_ShowsCutoff()
    {
        var h = Make();

        await h.Vm.RefreshAsync();

        Assert.Equal("次の回: 2026-12-23（水） 20:00〜21:00（変更は 17:00 まで）", h.Vm.NextRoundText);
    }

    [Fact]
    public async Task NextRoundText_Confirmed_SaysConfirmed()
    {
        var h = Make(WednesdayEvening);
        h.Store.State = Confirmed();

        await h.Vm.RefreshAsync();

        Assert.Equal("次の回: 2026-12-23（水） 20:00〜21:00（確定）", h.Vm.NextRoundText);
    }

    [Fact]
    public async Task NextRoundText_None()
    {
        var h = Make();
        h.Store.Settings = null;

        await h.Vm.RefreshAsync();

        Assert.Equal("次の回は，ありません", h.Vm.NextRoundText);
    }

    // 締め切りが前の日になる回は，締め切りに日付も出す（「21:30 まで」だけでは，出発の日の夜と読める）
    [Fact]
    public async Task NextRoundText_CutoffOnPreviousDay_ShowsTheDate()
    {
        var h = Make();
        h.Store.Settings = W() with { Weekly = new Dictionary<DayOfWeek, TimeOnly> { [DayOfWeek.Thursday] = new(0, 30) } };

        await h.Vm.RefreshAsync();

        Assert.Equal("次の回: 2026-12-24（木） 00:30〜01:30（変更は 2026-12-23（水） 21:30 まで）", h.Vm.NextRoundText);
    }

    // 時刻は，PC ではなく，設定のタイムゾーンで出す
    [Fact]
    public async Task NextRoundText_UsesTheSettingsTimeZone()
    {
        var h = Make();
        h.Store.Settings = W() with { TimeZoneId = "UTC" };

        await h.Vm.RefreshAsync();

        Assert.Equal("次の回: 2026-12-23（水） 20:00〜21:00（変更は 17:00 まで）", h.Vm.NextRoundText);
    }

    // 使った「1 分」の回数と，止めているゲームを出す．なければ出さない
    [Fact]
    public async Task Refresh_ShowsMinutesUsed_AndStoppedGames()
    {
        var h = Make(Jst(23, 20, 30));
        await h.Vm.RefreshAsync();
        Assert.Null(h.Vm.MinutesUsedText);
        Assert.Null(h.Vm.StoppedText);

        var state = ConfirmedState();
        h.Store.State = new LockStateRead.Loaded(state with
        {
            Rounds = [state.Rounds[0] with { MinutesUsed = 1 }],
            Ledger = [Stopped(10, "Foo"), Stopped(11, "Bar")],
        });
        await h.Vm.TickAsync();

        Assert.Equal("「1 分」: 1 回使いました（3 回まで）", h.Vm.MinutesUsedText);
        Assert.Equal("止めているゲーム: Foo，Bar", h.Vm.StoppedText);
    }

    // ---- 画面のスレッドと命令 ----

    // 窓口の呼び出しは画面のスレッドの外で，確かめる窓は画面のスレッドで
    [Fact]
    public void Operations_RunOffTheUiThread_AndConfirmOnIt()
    {
        var previous = SynchronizationContext.Current;
        var pump = PumpContext.Attach();
        try
        {
            var ui = Environment.CurrentManagedThreadId;
            var clock = new FakeTimeProvider(WednesdayEvening);
            clock.SetLocalTimeZone(Tokyo);
            var store = new FakeLockStore { Settings = W(), State = Confirmed() };
            var control = new FakeLockControl();
            var dialogs = new ThreadRecordingDialogs();
            var vm = new LockSectionViewModel(store, control, dialogs, Ja, new DisplayFormat(Ja), clock);

            pump.RunUntil(vm.RefreshAsync());
            pump.RunUntil(vm.ToggleAsync());
            var wednesday = vm.Weekdays.Single(row => row.Day == DayOfWeek.Wednesday);
            wednesday.TimeText = "20:30";
            pump.RunUntil(vm.CommitWeekdayAsync(wednesday));

            Assert.NotEmpty(control.ThreadIds);
            Assert.DoesNotContain(ui, control.ThreadIds);
            Assert.Equal([ui], dialogs.ThreadIds);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    // 画面の部品に結び付ける命令は，それぞれの操作を呼ぶ
    [Fact]
    public void Commands_RunTheMatchingActions()
    {
        var previous = SynchronizationContext.Current;
        var pump = PumpContext.Attach();
        try
        {
            var h = Make();
            h.Store.Games = [Stored(1, "Foo")];
            h.Control.AutostartInstalled = true;
            pump.RunUntil(h.Vm.RefreshAsync());

            Row(h, DayOfWeek.Monday).TimeText = "17:30";
            Row(h, DayOfWeek.Monday).CommitCommand.Execute(null);
            pump.RunUntil(() => h.Store.Updates == 1 && !h.Vm.IsBusy);

            h.Vm.NewDateText = "2026-12-27";
            h.Vm.NewIsHoliday = true;
            h.Vm.AddOverrideCommand.Execute(null);
            pump.RunUntil(() => h.Store.Updates == 2 && !h.Vm.IsBusy);

            h.Vm.Overrides[0].RemoveCommand.Execute(null);
            pump.RunUntil(() => h.Store.Updates == 3 && !h.Vm.IsBusy);

            h.Vm.SelectedCandidate = h.Vm.Candidates[0];
            h.Vm.AddAiGameCommand.Execute(null);
            pump.RunUntil(() => h.Store.Updates == 4 && !h.Vm.IsBusy);

            h.Vm.AiGames[0].RemoveCommand.Execute(null);
            pump.RunUntil(() => h.Store.Updates == 5 && !h.Vm.IsBusy);

            h.Vm.StartCommand.Execute(null);
            pump.RunUntil(() => h.Control.CountOf(StartOp) == 1 && !h.Vm.IsBusy);

            h.Vm.ReleaseCommand.Execute(null);
            h.Vm.ToggleCommand.Execute(null);
            pump.RunUntil(() => h.Control.CountOf(UninstallOp) == 1 && !h.Vm.IsBusy);

            Assert.Empty(h.Store.Settings!.Overrides);
            Assert.Empty(h.Store.Settings.AiGames);
            Assert.False(h.Vm.IsOn);
            // 非常口を出していないときは，非常口は起こさない
            Assert.Equal(0, h.Control.CountOf(ReleaseOp));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>確かめる窓が呼ばれたスレッドを覚える代役（いつも「いいえ」）．</summary>
    private sealed class ThreadRecordingDialogs : ISettingsDialogs
    {
        public List<int> ThreadIds { get; } = [];

        public string? PickFolder() => null;

        public string? PickExe(string filterLabel) => null;

        public bool Confirm(string message)
        {
            ThreadIds.Add(Environment.CurrentManagedThreadId);
            return false;
        }
    }
}
