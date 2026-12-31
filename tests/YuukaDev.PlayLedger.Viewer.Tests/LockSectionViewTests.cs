using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Settings;
using YuukaDev.PlayLedger.Viewer.Themes;
using static YuukaDev.PlayLedger.Viewer.Tests.SettingsTestData;
using static YuukaDev.PlayLedger.Viewer.Tests.VisualTree;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 「出発ロック」の節の画面のテスト．裏側は本物で，読み書きと止める役への窓口は代役．時刻は日本時間（2026-12-23（水）の 18:00 から）．
/// </summary>
public sealed class LockSectionViewTests
{
    // 窓口の操作の名前（代役が覚える名前と同じ）
    private const string InstallOp = nameof(ILockControl.TryInstallAutostart);
    private const string StartOp = nameof(ILockControl.TryStart);
    private const string ReleaseOp = nameof(ILockControl.TryStartRelease);

    private static readonly TimeZoneInfo Tokyo = TimeZoneInfo.FindSystemTimeZoneById("Tokyo Standard Time");

    private sealed record Screen(
        LockSectionView View, LockSectionViewModel Vm, FakeLockStore Store, FakeLockControl Control, PumpContext Pump);

    /// <summary>STA のスレッドで動かす．終わったとき，結び付けの失敗が 1 つもなかったことも確かめる．</summary>
    private static void RunInSta(Action body) => Sta.Run(() =>
    {
        using var errors = new BindingErrorWatch();
        body();
        Assert.Empty(errors.Messages);
    });

    private static DateTimeOffset Jst(int day, int hour, int minute) =>
        new DateTimeOffset(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(9)).ToUniversalTime();

    private static LockSettings W() => LockSettings.Empty("Tokyo Standard Time") with
    {
        Weekly = new Dictionary<DayOfWeek, TimeOnly> { [DayOfWeek.Wednesday] = new(20, 0) },
    };

    private static LockSectionViewModel MakeViewModel(FakeLockStore store, FakeLockControl control)
    {
        var clock = new FakeTimeProvider(Jst(23, 18, 0));
        clock.SetLocalTimeZone(Tokyo);
        return new LockSectionViewModel(store, control, new FakeSettingsDialogs(), Ja, new DisplayFormat(Ja), clock);
    }

    /// <summary>裏側を作って調べてから，画面を作って並べる（ウィンドウは作らない）．修飾キーは，押していないことにする．</summary>
    private static Screen Build(FakeLockStore? store = null, FakeLockControl? control = null)
    {
        var pump = PumpContext.Attach();
        store ??= new FakeLockStore { Settings = W() };
        control ??= new FakeLockControl();
        var vm = MakeViewModel(store, control);
        pump.RunUntil(vm.RefreshAsync());
        var view = new LockSectionView { DataContext = vm, ModifiersOf = _ => ModifierKeys.None };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load("Dark"));
        Layout(view, 800);
        return new Screen(view, vm, store, control, pump);
    }

    private static void Layout(FrameworkElement root, double width)
    {
        FlushBindings();
        PinDpi(root);
        root.Measure(new Size(width, 1600));
        root.Arrange(new Rect(0, 0, width, 1600));
        root.UpdateLayout();
        FlushBindings();
        root.UpdateLayout();
    }

    /// <summary>曜日の時刻の欄（月曜から順）．</summary>
    private static TextBox[] WeekdayBoxes(LockSectionView view) => [.. Descendants<TextBox>(view.WeekdayList)];

    /// <summary>全部の一覧に行があり，隠れている部品も出る状態（休み，AI のゲーム，候補，止めているゲーム，exe がない）．</summary>
    private static FakeLockStore FullStore()
    {
        var state = LockConfirmation.Apply(LockState.Empty, W(), UntouchedSet.Empty, Jst(23, 17, 0));
        var stopped = new LedgerEntry(
            new ProcessIdentity(10, Jst(23, 17, 30)), @"D:\Games\Foo\Foo.exe", new GameKey(GameKind.Folder, "Foo"), "Foo", 1,
            LedgerStage.Suspended, []);
        return new FakeLockStore
        {
            Settings = W() with
            {
                Overrides = [new(new DateOnly(2026, 12, 27), null), new(new DateOnly(2026, 12, 30), new(19, 0))],
                AiGames = [new GameKey(GameKind.Folder, "Bar")],
            },
            Games =
            [
                new Game(1, new GameKey(GameKind.Folder, "Bar"), "バー", null, false, null, null),
                new Game(2, new GameKey(GameKind.Emulator, "PS2|SLPS-12345"), "エミュレータのゲーム", "PS2", false, null, null),
            ],
            State = new LockStateRead.Loaded(state with
            {
                Rounds = [state.Rounds[0] with { MinutesUsed = 1 }],
                Ledger = [stopped],
            }),
        };
    }

    // 一覧に行があり，隠れている部品も出る状態で，結び付けの誤りが 0（4 つのテーマ）
    [Theory]
    [InlineData("Dark")]
    [InlineData("White")]
    [InlineData("MenheraPink")]
    [InlineData("Jirai")]
    public void LockSectionView_BindsWithoutErrors(string themeResource) => RunInSta(() =>
    {
        var x = Build(FullStore(), new FakeLockControl { AutostartInstalled = true, ExeExists = false });
        x.View.Resources.MergedDictionaries.Add(ThemeLoader.Load(themeResource));
        x.Vm.SelectedCandidate = Assert.Single(x.Vm.Candidates);
        Layout(x.View, 800);

        Assert.Equal(7, WeekdayBoxes(x.View).Length);
        Assert.Equal("20:00", WeekdayBoxes(x.View)[2].Text);
        Assert.True(IsShown(x.View.ExeMissingText));
        Assert.Equal("⚠ 止める役が，画面と同じフォルダにありません．", x.View.ExeMissingText.Text);
        Assert.True(IsShown(x.View.NextRoundText));
        Assert.True(IsShown(x.View.MinutesUsedText));
        Assert.True(IsShown(x.View.StoppedText));
        Assert.True(IsShown(x.View.EmulatorNoteText));
        Assert.True(IsShown(x.View.ReleaseButton));
        Assert.False(IsShown(x.View.CandidateHintText));
        Assert.Contains(Descendants<TextBlock>(x.View.OverrideList), text => text.Text == "休み");
        Assert.Contains(Descendants<TextBlock>(x.View.AiGameList), text => text.Text == "バー");
    });

    /// <summary>宣言のロックの欄の，全部の部品が出る状態（選んだゲームとエミュレータ，AI のエミュレータのゲーム，候補，いまの宣言）．</summary>
    private static FakeLockStore DeclaredStore()
    {
        var round = new ConfirmedRound(
            "D20261223T010000Z", new DateOnly(2026, 12, 23), Jst(23, 10, 0), Jst(23, 18, 30), UntouchedSet.Empty,
            [], [], [], 0, null, null, null, [], false, RoundKind.Declared, Jst(23, 17, 30),
            new DeclaredSet([new GameKey(GameKind.Folder, "Foo")], []));
        return new FakeLockStore
        {
            Settings = W() with
            {
                AiGames = [new GameKey(GameKind.Emulator, "PS2|SLPS-12345")],
                DefaultDeparture = new(17, 30),
                DeclaredGames = [new GameKey(GameKind.Folder, "Foo")],
                DeclaredEmulators = [@"E:\Emu\pcsx2-qt.exe"],
            },
            Games =
            [
                new Game(1, new GameKey(GameKind.Folder, "Foo"), "フー", null, false, null, null),
                new Game(2, new GameKey(GameKind.Folder, "Bar"), "バー", null, false, null, null),
            ],
            Emulators = [new EmulatorRegistration(@"E:\Emu\pcsx2-qt.exe", "pcsx2-qt")],
            State = new LockStateRead.Loaded(LockState.Empty with { Rounds = [round], HeartbeatUtc = Jst(23, 18, 0) }),
        };
    }

    // 宣言のロックの欄が，裏側につながっている（4 つのテーマで，結び付けの誤りが 0）
    [Theory]
    [InlineData("Dark")]
    [InlineData("White")]
    [InlineData("MenheraPink")]
    [InlineData("Jirai")]
    public void DeclaredPart_BindsToTheViewModel(string themeResource) => RunInSta(() =>
    {
        var x = Build(DeclaredStore());
        x.View.Resources.MergedDictionaries.Add(ThemeLoader.Load(themeResource));
        Layout(x.View, 800);

        Assert.Equal("17:30", x.View.DefaultDepartureBox.Text);
        Assert.Equal(
            ["フー", "PCSX2（Qt 版）（pcsx2-qt.exe）"],
            Descendants<TextBlock>(x.View.DeclaredList).Select(text => text.Text).Where(text => text is not ("・" or "外す")));
        Assert.True(IsShown(x.View.DeclaredCandidateHintText));
        Assert.True(IsShown(x.View.DeclaredEmulatorNoteText));
        Assert.True(IsShown(x.View.DeclaredOnlineNoteText));
        Assert.Equal(Ja["viewer.settings.lock.declared.onlineNote"], x.View.DeclaredOnlineNoteText.Text);
        Assert.True(IsShown(x.View.DeclaredRoundText));
        Assert.Equal("いまの宣言: 2026-12-23（水） 18:30 まで（残り 0:30）", x.View.DeclaredRoundText.Text);

        x.View.DeclaredCandidateBox.SelectedItem = Assert.Single(x.Vm.DeclaredCandidates);
        Layout(x.View, 800);

        Assert.Equal("バー", x.Vm.SelectedDeclaredCandidate?.DisplayName);
        Assert.False(IsShown(x.View.DeclaredCandidateHintText));
    });

    // 選んでいないとき，宣言がないときは，注意（エミュレータ）と「いまの宣言」を出さない
    [Fact]
    public void DeclaredPart_Empty_HidesTheConditionalTexts() => RunInSta(() =>
    {
        var x = Build();

        Assert.False(IsShown(x.View.DeclaredEmulatorNoteText));
        Assert.False(IsShown(x.View.DeclaredRoundText));
        Assert.True(IsShown(x.View.DeclaredOnlineNoteText));
        Assert.True(IsShown(x.View.DefaultDepartureHint));
    });

    // 候補を選んで「足す」を押すと足し，行の「外す」を押すと外す
    [Fact]
    public void DeclaredPart_AddAndRemoveButtons() => RunInSta(() =>
    {
        var store = new FakeLockStore
        {
            Settings = W(),
            Games = [new Game(1, new GameKey(GameKind.Folder, "Foo"), "フー", null, false, null, null)],
        };
        var x = Build(store);

        x.View.DeclaredCandidateBox.SelectedItem = Assert.Single(x.Vm.DeclaredCandidates);
        Click(x.View.AddDeclaredButton);
        x.Pump.RunUntil(() => x.Store.Updates == 1 && !x.Vm.IsBusy);
        Layout(x.View, 800);
        Assert.Single(x.Store.Settings!.DeclaredGames);

        Click(Assert.Single(Descendants<Button>(x.View.DeclaredList)));
        x.Pump.RunUntil(() => x.Store.Updates == 2 && !x.Vm.IsBusy);
        Assert.Empty(x.Store.Settings!.DeclaredGames);
    });

    // 既定の出発の時刻の欄は，Enter と，フォーカスが外れたときに確定する．日本語入力の Enter では確定しない
    [Fact]
    public void DefaultDepartureBox_Enter_AndLostFocus_Commit() => RunInSta(() =>
    {
        var x = Build();
        var box = x.View.DefaultDepartureBox;

        box.Text = "１７：３０";
        PressKeyWhileComposing(box, Key.Enter);
        Assert.Equal(0, x.Store.Updates);

        PressKey(box, Key.Enter);
        x.Pump.RunUntil(() => x.Store.Updates == 1 && !x.Vm.IsBusy);
        Layout(x.View, 800);
        Assert.Equal(new TimeOnly(17, 30), x.Store.Settings!.DefaultDeparture);
        Assert.Equal("17:30", box.Text);

        box.Text = "18:00";
        box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent, box));
        x.Pump.RunUntil(() => x.Store.Updates == 2 && !x.Vm.IsBusy);
        Assert.Equal(new TimeOnly(18, 0), x.Store.Settings!.DefaultDeparture);
    });

    // 切ってあるときは「次の回」を出さない．入れると出る
    [Fact]
    public void NextRound_IsHiddenWhenOff() => RunInSta(() =>
    {
        var x = Build();

        Assert.False(x.View.UseSwitch.IsChecked);
        Assert.False(IsShown(x.View.NextRoundText));
        Assert.False(IsShown(x.View.MinutesUsedText));
        Assert.False(IsShown(x.View.StoppedText));
        Assert.False(IsShown(x.View.ReleaseButton));

        Click(x.View.UseSwitch);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.Equal(1, x.Control.CountOf(InstallOp));
        Assert.True(x.View.UseSwitch.IsChecked);
        Assert.True(IsShown(x.View.NextRoundText));
    });

    // 曜日の時刻の欄は，Enter と，フォーカスが外れたときに確定する．打った文字は，打つたびに裏側へ入る
    [Fact]
    public void WeekdayBox_Enter_AndLostFocus_Commit() => RunInSta(() =>
    {
        var x = Build();
        var monday = WeekdayBoxes(x.View)[0];
        var tuesday = WeekdayBoxes(x.View)[1];

        monday.Text = "１７：３０";
        Assert.Equal("１７：３０", x.Vm.Weekdays[0].TimeText);
        PressKey(monday, Key.Enter);
        x.Pump.RunUntil(() => x.Store.Updates == 1 && !x.Vm.IsBusy);

        tuesday.Text = "18:00";
        tuesday.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent, tuesday));
        x.Pump.RunUntil(() => x.Store.Updates == 2 && !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.Equal(new TimeOnly(17, 30), x.Store.Settings!.Weekly[DayOfWeek.Monday]);
        Assert.Equal(new TimeOnly(18, 0), x.Store.Settings.Weekly[DayOfWeek.Tuesday]);
        Assert.Equal("17:30", monday.Text);
    });

    // 日本語入力の変換を確定する Enter と，Shift などを押した Enter では，確定しない
    [Fact]
    public void WeekdayBox_ImeEnter_OrModifiedEnter_DoesNotCommit() => RunInSta(() =>
    {
        var x = Build();
        var monday = WeekdayBoxes(x.View)[0];
        monday.Text = "17:30";

        PressKeyWhileComposing(monday, Key.Enter);
        x.View.ModifiersOf = _ => ModifierKeys.Shift;
        PressKey(monday, Key.Enter);

        Assert.False(x.Vm.IsBusy);
        Assert.Equal(0, x.Store.Updates);
        Assert.Equal("17:30", monday.Text);
    });

    // 空の欄には「--」の手がかりを重ねる（打つと消える）
    [Fact]
    public void WeekdayBox_Empty_ShowsTheHint() => RunInSta(() =>
    {
        var x = Build();
        var hints = Descendants<TextBlock>(x.View.WeekdayList).Where(text => text.Text == "--").ToArray();

        Assert.Equal(7, hints.Length);
        Assert.True(IsShown(hints[0]));
        Assert.False(IsShown(hints[2]));

        WeekdayBoxes(x.View)[0].Text = "1";
        Layout(x.View, 800);

        Assert.False(IsShown(hints[0]));
    });

    // 「その日だけ」の日付の欄の Enter でも足せる．休みのときは，時刻の欄は使えない
    [Fact]
    public void NewOverride_EnterAdds_AndHolidayDisablesTheTimeBox() => RunInSta(() =>
    {
        var x = Build();
        Assert.True(x.View.NewTimeBox.IsEnabled);

        x.View.NewHolidaySwitch.IsChecked = true;
        x.View.NewDateBox.Text = "2026-12-27";
        Layout(x.View, 800);
        Assert.True(x.Vm.NewIsHoliday);
        Assert.False(x.View.NewTimeBox.IsEnabled);
        Assert.False(IsShown(x.View.NewTimeHint));

        PressKey(x.View.NewDateBox, Key.Enter);
        x.Pump.RunUntil(() => x.Store.Updates == 1 && !x.Vm.IsBusy);

        Assert.Equal(new DateOverride(new DateOnly(2026, 12, 27), null), Assert.Single(x.Store.Settings!.Overrides));
        Assert.Equal(string.Empty, x.View.NewDateBox.Text);
    });

    // 使っていて止まっていれば「起こす」を出し，押すと起こす
    [Fact]
    public void StartButton_Clicked_StartsTheLock() => RunInSta(() =>
    {
        var x = Build(control: new FakeLockControl { AutostartInstalled = true });
        Assert.True(IsShown(x.View.StartButton));
        Assert.True(x.View.StartButton.IsEnabled);
        Assert.Equal("止まっています", x.View.StateText.Text);

        Click(x.View.StartButton);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);

        Assert.Equal(1, x.Control.CountOf(StartOp));
    });

    // 止める役の exe がなければ，スイッチと「起こす」は押せない
    [Fact]
    public void ExeMissing_DisablesTheSwitchAndStart() => RunInSta(() =>
    {
        var x = Build(control: new FakeLockControl { AutostartInstalled = true, ExeExists = false });

        Assert.False(x.View.UseSwitch.IsEnabled);
        Assert.False(x.View.StartButton.IsEnabled);
        Assert.True(WeekdayBoxes(x.View)[0].IsEnabled);
    });

    // 非常口を押すと，非常口を起こす
    [Fact]
    public void ReleaseButton_Clicked_StartsTheRelease() => RunInSta(() =>
    {
        var x = Build(FullStore(), new FakeLockControl { AutostartInstalled = true });

        Click(x.View.ReleaseButton);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);

        Assert.Equal(1, x.Control.CountOf(ReleaseOp));
    });

    // 処理している間は，この節の部品を，入れ物ごと押せなくする．終われば押せる
    [Fact]
    public void WhileWorking_TheControlsAreDisabled() => RunInSta(() =>
    {
        var x = Build();
        using var gate = new ManualResetEventSlim();
        x.Control.HoldNext(InstallOp, gate);
        Assert.True(FocusRestorer.GetRestoresFocus(x.View.Body));

        Click(x.View.UseSwitch);
        FlushBindings();

        Assert.False(x.View.Body.IsEnabled);
        Assert.True(x.View.UseSwitch.IsChecked);

        gate.Set();
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.True(x.View.Body.IsEnabled);
        Assert.True(x.View.UseSwitch.IsChecked);
    });

    // 狭い幅（最小のウィンドウでの 578）でも，曜日は折り返して，画面の幅に収まる
    [Fact]
    public void Layout_NarrowWidth_WrapsTheWeekdays() => RunInSta(() =>
    {
        var x = Build(FullStore());
        Layout(x.View, 578);

        var boxes = WeekdayBoxes(x.View);
        Assert.All(boxes, box => Assert.True(
            box.TranslatePoint(new Point(box.ActualWidth, 0), x.View).X <= 578.5, "曜日の欄が，画面からはみ出しています．"));
        Assert.True(boxes[6].TranslatePoint(new Point(0, 0), x.View).Y > boxes[0].TranslatePoint(new Point(0, 0), x.View).Y);
    });

    // 設定の画面に，この節の裏側を並べると，この節の画面が出る．知らせは，設定の画面の枠が出す
    [Fact]
    public void SettingsView_WithTheLockSection_ShowsTheLockView() => RunInSta(() =>
    {
        var pump = PumpContext.Attach();
        var vm = MakeViewModel(new FakeLockStore { DatabaseUnreadable = true }, new FakeLockControl());
        pump.RunUntil(vm.RefreshAsync());
        var settings = new SettingsViewModel([new SettingsSection(SettingsViewModel.LockKey, Ja["viewer.settings.section.lock"], vm)]);
        var view = new SettingsView { DataContext = settings };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load("Dark"));

        Layout(view, 968);

        var section = Assert.Single(Descendants<LockSectionView>(view));
        Assert.Same(vm, section.DataContext);
        Assert.Equal("出発ロック", view.SectionTitle.Text);
        Assert.True(IsShown(view.SectionMessage));
        Assert.Equal("⚠ " + Ja["viewer.settings.read_failed"], view.SectionMessage.Text);
    });
}
