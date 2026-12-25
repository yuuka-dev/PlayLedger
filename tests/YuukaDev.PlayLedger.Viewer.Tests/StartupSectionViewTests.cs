using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using YuukaDev.PlayLedger.Viewer.Settings;
using YuukaDev.PlayLedger.Viewer.Themes;
using static YuukaDev.PlayLedger.Viewer.Tests.SettingsTestData;
using static YuukaDev.PlayLedger.Viewer.Tests.VisualTree;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class StartupSectionViewTests
{
    // 窓口の操作の名前（代役が覚える名前と同じ）
    private const string InstallOp = nameof(IRecorderControl.TryInstallAutostart);
    private const string UninstallOp = nameof(IRecorderControl.TryUninstallAutostart);
    private const string StartOp = nameof(IRecorderControl.TryStartRecorder);

    /// <summary>STA のスレッドで動かす．終わったとき，結び付けの失敗が 1 つもなかったことも確かめる（<see cref="BindingErrorWatch"/>）．</summary>
    private static void RunInSta(Action body) => Sta.Run(() =>
    {
        using var errors = new BindingErrorWatch();
        body();
        Assert.Empty(errors.Messages);
    });

    /// <summary>組み立てた画面と，その裏側と代役．</summary>
    private sealed record Screen(StartupSectionView View, StartupSectionViewModel Vm, FakeRecorderControl Control, PumpContext Pump);

    /// <summary>
    /// 裏側と代役を作り，（<paramref name="read"/> なら）調べてから，画面を作って並べる（ウィンドウは作らない）．
    /// この STA のスレッドを，画面のスレッドの代わりにする（操作のあとの続きは，<see cref="PumpContext.RunUntil(Func{bool})"/> を呼んだときに，このスレッドで動く）．
    /// </summary>
    private static Screen Build(FakeRecorderControl? control = null, double width = 800, string themeResource = "Dark", bool read = true)
    {
        var pump = PumpContext.Attach();
        control ??= new FakeRecorderControl();
        var vm = new StartupSectionViewModel(control, Ja);
        if (read)
        {
            pump.RunUntil(vm.RefreshAsync());
        }

        var view = new StartupSectionView { DataContext = vm };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load(themeResource));
        Layout(view, width);
        return new Screen(view, vm, control, pump);
    }

    /// <summary>画面を，指定した幅で並べる（結び付けも働かせる）．</summary>
    private static void Layout(FrameworkElement root, double width, double height = 900)
    {
        FlushBindings();
        PinDpi(root);
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        FlushBindings();
        root.UpdateLayout();
    }

    /// <summary>部品の左上の，<paramref name="relativeTo"/> の中での位置．</summary>
    private static Point PositionOf(UIElement element, UIElement relativeTo) => element.TranslatePoint(new Point(0, 0), relativeTo);

    /// <summary>フォーカスの代役．いまフォーカスを持っている部品を，テストから入れる．フォーカスを入れるよう頼まれた部品を，覚える．</summary>
    private sealed class FakeFocus
    {
        /// <summary>いま，キーボードのフォーカスを持っている部品．</summary>
        public IInputElement? Focused { get; set; }

        /// <summary>フォーカスを入れるよう頼まれた部品．頼まれた順．</summary>
        public List<IInputElement> Restored { get; } = [];
    }

    /// <summary>
    /// 処理している間に押せなくする入れ物の，フォーカスの受け口を，代役にする
    /// （本物のキーボードのフォーカスは，ウィンドウを出さないと入らない）．入れ物に，フォーカスを戻す仕組みが付いていることも確かめる．
    /// </summary>
    private static FakeFocus UseFakeFocus(Screen screen)
    {
        var restorer = FocusRestorer.Of(screen.View.Body);
        Assert.NotNull(restorer);
        var focus = new FakeFocus();
        restorer.FocusedElement = () => focus.Focused;
        restorer.Focus = element =>
        {
            focus.Restored.Add(element);
            return true;
        };
        return focus;
    }

    // スイッチを押すと，登録の操作が代役に届き，終わると，スイッチが入る．もう一度押すと，解除の操作が届き，切れる
    [Fact]
    public void Switch_Clicked_TogglesTheAutostart() => RunInSta(() =>
    {
        var x = Build();
        var toggle = x.View.AutostartSwitch;
        Assert.True(toggle.IsEnabled);
        Assert.False(toggle.IsChecked);
        Assert.Equal(0, x.Control.CountOf(InstallOp));

        Click(toggle);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.Equal(1, x.Control.CountOf(InstallOp));
        Assert.True(x.Control.AutostartInstalled);
        Assert.True(x.Vm.IsAutostartOn);
        Assert.True(toggle.IsChecked);
        Assert.True(toggle.IsEnabled);

        Click(toggle);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.Equal(1, x.Control.CountOf(UninstallOp));
        Assert.False(x.Control.AutostartInstalled);
        Assert.False(x.Vm.IsAutostartOn);
        Assert.False(toggle.IsChecked);
    });

    // 登録できなかったとき: 押した間は，押したあとの向き（入っている）．終わると，元の向き（切れている）に戻る
    [Fact]
    public void Switch_InstallFails_TurnsBackOff() => RunInSta(() =>
    {
        var x = Build(new FakeRecorderControl { InstallSucceeds = false });
        var toggle = x.View.AutostartSwitch;

        Click(toggle);
        FlushBindings();

        Assert.True(x.Vm.IsBusy);
        Assert.True(toggle.IsChecked);

        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.Equal(1, x.Control.CountOf(InstallOp));
        Assert.False(x.Vm.IsAutostartOn);
        Assert.False(toggle.IsChecked);
        Assert.True(toggle.IsEnabled);
    });

    // スイッチの向きは，裏側の IsAutostartOn に，片方向で結び付ける．スイッチが自分で向きを替えても，裏側の値は変わらない（押した結果は，裏側が決める）
    [Fact]
    public void Switch_IsCheckedBinding_IsOneWay() => RunInSta(() =>
    {
        var x = Build();
        var toggle = x.View.AutostartSwitch;

        var expression = BindingOperations.GetBindingExpression(toggle, ToggleButton.IsCheckedProperty);

        Assert.NotNull(expression);
        Assert.Equal(BindingMode.OneWay, expression.ParentBinding.Mode);
        Assert.Equal(nameof(StartupSectionViewModel.IsAutostartOn), expression.ParentBinding.Path.Path);

        toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        FlushBindings();

        Assert.True(toggle.IsChecked);
        Assert.False(x.Vm.IsAutostartOn);
        Assert.Equal(0, x.Control.CountOf(InstallOp));
    });

    // スイッチが押せるかは，裏側の CanToggleAutostart に結び付ける．まだ調べていない間は，切れていて，押せない
    [Fact]
    public void NotRead_ShowsNothingToDo() => RunInSta(() =>
    {
        var x = Build(new FakeRecorderControl { AutostartInstalled = true, BuildOutput = true, RecorderRunning = true }, read: false);

        Assert.False(x.View.AutostartSwitch.IsChecked);
        Assert.False(x.View.AutostartSwitch.IsEnabled);
        Assert.Equal("止まっています", x.View.StateText.Text);
        Assert.False(IsShown(x.View.StartRecorderButton));
        Assert.False(IsShown(x.View.AutostartWarningText));
        Assert.False(IsShown(x.View.RecorderMissingText));
        Assert.Empty(x.Control.Calls);
    });

    // 記録係の exe がないとき: 「記録係が，画面と同じフォルダにありません．」を，「⚠ 」つきで，注意の色の文で出す．
    // 切れているスイッチは押せない．「記録を始める」も出さない．入っているスイッチは，押せる（切れる）
    [Fact]
    public void RecorderMissing_ShowsTheNoteAndDisablesTheSwitchOnlyWhenOff() => RunInSta(() =>
    {
        var off = Build(new FakeRecorderControl { ExeExists = false });
        var note = off.View.RecorderMissingText;

        Assert.True(IsShown(note));
        Assert.Equal("⚠ " + Ja["viewer.settings.startup.recorder_missing"], note.Text);
        Assert.Equal("⚠ 記録係が，画面と同じフォルダにありません．", note.Text);
        Assert.Same(off.View.FindResource("DangerBrush"), note.Foreground);
        Assert.Equal(12, note.FontSize);
        Assert.False(off.View.AutostartSwitch.IsEnabled);
        Assert.False(off.View.AutostartSwitch.IsChecked);
        Assert.False(IsShown(off.View.StartRecorderButton));
        Assert.True(PositionOf(note, off.View).Y >= PositionOf(off.View.AutostartNoteText, off.View).Y + off.View.AutostartNoteText.ActualHeight);

        var on = Build(new FakeRecorderControl { ExeExists = false, AutostartInstalled = true });

        Assert.True(IsShown(on.View.RecorderMissingText));
        Assert.True(on.View.AutostartSwitch.IsEnabled);
        Assert.True(on.View.AutostartSwitch.IsChecked);

        Click(on.View.AutostartSwitch);
        on.Pump.RunUntil(() => !on.Vm.IsBusy);
        Layout(on.View, 800);

        Assert.Equal(1, on.Control.CountOf(UninstallOp));
        Assert.False(on.View.AutostartSwitch.IsChecked);
        Assert.False(on.View.AutostartSwitch.IsEnabled);
    });

    // 入っていて，exe がビルドの出力先にあるとき: 注意を，説明の文の下に，「⚠ 」つきで，注意の色の文で出す．切れているときは出ない．登録すると出て，解除すると消える
    [Fact]
    public void AutostartWarning_ShownOnlyWhileRegisteredFromTheBuildOutput() => RunInSta(() =>
    {
        var warned = Build(new FakeRecorderControl { AutostartInstalled = true, BuildOutput = true });
        var warning = warned.View.AutostartWarningText;

        Assert.True(IsShown(warning));
        Assert.Equal("⚠ " + Ja["autostart.warning.build_output"], warning.Text);
        Assert.Same(warned.View.FindResource("DangerBrush"), warning.Foreground);
        Assert.Equal(12, warning.FontSize);
        Assert.True(PositionOf(warning, warned.View).Y >= PositionOf(warned.View.AutostartNoteText, warned.View).Y + warned.View.AutostartNoteText.ActualHeight);
        Assert.False(IsShown(warned.View.RecorderMissingText));

        var off = Build(new FakeRecorderControl { AutostartInstalled = false, BuildOutput = true });
        Assert.False(IsShown(off.View.AutostartWarningText));

        Click(off.View.AutostartSwitch);
        off.Pump.RunUntil(() => !off.Vm.IsBusy);
        Layout(off.View, 800);

        Assert.True(IsShown(off.View.AutostartWarningText));

        Click(off.View.AutostartSwitch);
        off.Pump.RunUntil(() => !off.Vm.IsBusy);
        Layout(off.View, 800);

        Assert.False(IsShown(off.View.AutostartWarningText));
    });

    // 記録係が止まっているとき: 「止まっています」と，「記録を始める」（操作の行のボタンの見た目）を出す．押すと，記録係を起こす
    // （動いているかは，次の 5 秒ごとの調べで替わる．そのとき，ボタンは消える）
    [Fact]
    public void RecorderStopped_ShowsTheStartButton() => RunInSta(() =>
    {
        var x = Build(new FakeRecorderControl { RecorderRunning = false });
        var button = x.View.StartRecorderButton;

        Assert.True(IsShown(button));
        Assert.True(button.IsEnabled);
        Assert.Equal("記録を始める", button.Content);
        Assert.Same(x.View.FindResource("BarButton"), button.Style);
        Assert.Equal("止まっています", x.View.StateText.Text);

        Click(button);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.Equal(1, x.Control.CountOf(StartOp));
        Assert.Equal("止まっています", x.View.StateText.Text);

        x.Pump.RunUntil(x.Vm.TickAsync());
        Layout(x.View, 800);

        Assert.Equal("動いています", x.View.StateText.Text);
        Assert.False(IsShown(button));
    });

    // 記録係が動いているとき: 「動いています」を出し，「記録を始める」は出さない
    [Fact]
    public void RecorderRunning_HidesTheStartButton() => RunInSta(() =>
    {
        var x = Build(new FakeRecorderControl { RecorderRunning = true });

        Assert.Equal("動いています", x.View.StateText.Text);
        Assert.False(IsShown(x.View.StartRecorderButton));

        x.Control.RecorderRunning = false;
        x.Pump.RunUntil(x.Vm.TickAsync());
        Layout(x.View, 800);

        Assert.Equal("止まっています", x.View.StateText.Text);
        Assert.True(IsShown(x.View.StartRecorderButton));
    });

    // 起こせなかったとき: 知らせは，設定の画面の枠が出す（この節の画面の中には，知らせの部品がない）．ボタンは残る
    [Fact]
    public void StartButton_StartFails_StaysAndTheViewHasNoMessage() => RunInSta(() =>
    {
        var x = Build(new FakeRecorderControl { StartSucceeds = false });

        Click(x.View.StartRecorderButton);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.Equal(Ja["viewer.settings.startup.start_failed"], x.Vm.Message);
        Assert.True(IsShown(x.View.StartRecorderButton));
        Assert.DoesNotContain(
            Descendants<TextBlock>(x.View),
            text => text.Text.Contains(Ja["viewer.settings.startup.start_failed"], StringComparison.Ordinal));
    });

    // 処理している間は，この節の部品を，入れ物ごと押せなくする（スイッチは，押したあとの向きで，薄くなる．「記録を始める」は，出たまま，押せない．
    // そのため，行の高さは変わらない）．終われば，押せる
    [Fact]
    public void WhileWorking_TheControlsAreDisabled() => RunInSta(() =>
    {
        var x = Build();
        using var gate = new ManualResetEventSlim();
        x.Control.HoldNext(InstallOp, gate);
        Assert.True(x.View.Body.IsEnabled);
        Assert.True(x.View.AutostartSwitch.IsEnabled);
        Assert.True(IsShown(x.View.StartRecorderButton));
        var height = x.View.Body.ActualHeight;

        Click(x.View.AutostartSwitch);
        FlushBindings();
        Layout(x.View, 800);

        Assert.True(x.Vm.IsBusy);
        Assert.False(x.View.Body.IsEnabled);
        Assert.False(x.View.AutostartSwitch.IsEnabled);
        Assert.True(x.View.AutostartSwitch.IsChecked);
        Assert.Equal(Visibility.Visible, x.View.StartRecorderButton.Visibility);
        Assert.False(x.View.StartRecorderButton.IsEnabled);
        Assert.Equal(height, x.View.Body.ActualHeight);

        gate.Set();
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.True(x.View.Body.IsEnabled);
        Assert.True(x.View.AutostartSwitch.IsEnabled);
        Assert.True(x.View.AutostartSwitch.IsChecked);
        Assert.True(IsShown(x.View.StartRecorderButton));
        Assert.True(x.View.StartRecorderButton.IsEnabled);
    });

    // 処理している間に押せなくする入れ物には，フォーカスを戻す仕組みが付いていて，スイッチも「記録を始める」も，その中にある
    [Fact]
    public void Body_RestoresFocus() => RunInSta(() =>
    {
        var x = Build();

        Assert.True(FocusRestorer.GetRestoresFocus(x.View.Body));
        Assert.NotNull(FocusRestorer.Of(x.View.Body));
        Assert.True(IsInside(x.View.AutostartSwitch, x.View.Body));
        Assert.True(IsInside(x.View.StartRecorderButton, x.View.Body));
    });

    /// <summary>部品は，入れ物の中にあるか．見た目の木の親をたどって調べる．</summary>
    private static bool IsInside(DependencyObject element, DependencyObject container)
    {
        for (DependencyObject? current = element; current is not null; current = System.Windows.Media.VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, container))
            {
                return true;
            }
        }

        return false;
    }

    // スイッチを押して，登録できたとき・できなかったとき，どちらも，押せるように戻ったあと，操作していた同じスイッチへ，フォーカスを戻す．処理している間は，戻さない
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhileWorking_FocusReturnsToTheSwitch(bool succeeds) => RunInSta(() =>
    {
        var x = Build(new FakeRecorderControl { InstallSucceeds = succeeds });
        var focus = UseFakeFocus(x);
        var toggle = x.View.AutostartSwitch;
        focus.Focused = toggle;

        Click(toggle);
        FlushBindings();
        FlushInput();

        Assert.True(x.Vm.IsBusy);
        Assert.False(x.View.Body.IsEnabled);
        Assert.False(toggle.IsEnabled);
        Assert.Empty(focus.Restored);

        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);
        FlushInput();

        Assert.True(toggle.IsEnabled);
        Assert.Equal(succeeds, toggle.IsChecked);
        Assert.Same(toggle, Assert.Single(focus.Restored));
    });

    // 切るときも，同じスイッチへフォーカスを戻す（入っているスイッチを押して，切れたとき）
    [Fact]
    public void WhileWorking_UninstallDone_FocusReturnsToTheSwitch() => RunInSta(() =>
    {
        var x = Build(new FakeRecorderControl { AutostartInstalled = true });
        var focus = UseFakeFocus(x);
        var toggle = x.View.AutostartSwitch;
        focus.Focused = toggle;

        Click(toggle);
        FlushBindings();
        FlushInput();

        Assert.Empty(focus.Restored);

        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);
        FlushInput();

        Assert.False(toggle.IsChecked);
        Assert.Same(toggle, Assert.Single(focus.Restored));
    });

    // 「記録を始める」を押して，起こせなかったとき: ボタンが残るので，同じボタンへフォーカスを戻す．処理している間は，戻さない
    [Fact]
    public void WhileStarting_StartFails_FocusReturnsToTheStartButton() => RunInSta(() =>
    {
        var x = Build(new FakeRecorderControl { StartSucceeds = false });
        var focus = UseFakeFocus(x);
        var button = x.View.StartRecorderButton;
        focus.Focused = button;

        Click(button);
        FlushBindings();
        FlushInput();

        Assert.True(x.Vm.IsBusy);
        Assert.False(x.View.Body.IsEnabled);
        Assert.Empty(focus.Restored);

        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);
        FlushInput();

        Assert.True(IsShown(button));
        Assert.True(button.IsEnabled);
        Assert.Same(button, Assert.Single(focus.Restored));
    });

    // フォーカスが，この節の外にあるとき（別の所を選んでいた）に操作しても，何も戻さない
    [Fact]
    public void WhileWorking_FocusOutsideTheSection_IsNotTaken() => RunInSta(() =>
    {
        var x = Build();
        var focus = UseFakeFocus(x);
        focus.Focused = new Button();

        Click(x.View.AutostartSwitch);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);
        FlushInput();

        Assert.True(x.Control.AutostartInstalled);
        Assert.Empty(focus.Restored);
    });

    // 部品を入れるだけの入れ物は，Tab の止まり所にしない（いまは，この節に，そういう入れ物はない．足したときに守る）
    [Fact]
    public void Containers_AreNotTabStops() => RunInSta(() =>
    {
        var x = Build();

        Assert.All(PlainContainers(x.View), container => Assert.False(container.Focusable && container.IsTabStop));
    });

    // 部品の見た目は，共有の見た目（枠，スイッチ，項目の名前，説明の文，「記録を始める」は操作の行のボタン）．文言と，読み上げのための名前
    [Fact]
    public void Controls_UseTheSharedStyles() => RunInSta(() =>
    {
        var x = Build();
        var view = x.View;

        Assert.Same(view.FindResource("Pane"), view.StartupPane.Style);
        Assert.Same(view.FindResource("Switch"), view.AutostartSwitch.Style);
        Assert.Same(view.FindResource("BarButton"), view.StartRecorderButton.Style);
        Assert.Same(view.FindResource("FieldLabelText"), view.AutostartLabel.Style);
        Assert.Same(view.FindResource("FieldLabelText"), view.RecorderLabel.Style);
        Assert.Same(view.FindResource("NoteText"), view.AutostartNoteText.Style);
        Assert.Equal("自動起動", view.AutostartLabel.Text);
        Assert.Equal("記録係", view.RecorderLabel.Text);
        Assert.Equal("Windows にサインインしたときに，記録を始めます．落ちたときは，1 分以内に起動し直します．", view.AutostartNoteText.Text);
        Assert.Equal("自動起動", AutomationProperties.GetName(view.AutostartSwitch));

        // スイッチの大きさは，スタイルが決める（置く側で変えない．フォーカスの枠が，台に合わなくなる）
        Assert.Equal(36, view.AutostartSwitch.ActualWidth);
        Assert.Equal(20, view.AutostartSwitch.ActualHeight);
    });

    // 並び: 1 行目は，名前，スイッチ，説明（右）．注意は，説明の下．2 行目は，名前，状態．名前は左にそろう．
    // スイッチのフォーカスの枠（外へ 3 出る）が，左の名前にも，右の説明にも重ならない
    [Fact]
    public void Layout_PutsTheRowsInOrderAndLeavesRoomForTheFocusFrame() => RunInSta(() =>
    {
        var x = Build(new FakeRecorderControl { AutostartInstalled = true, BuildOutput = true });
        var view = x.View;
        var toggle = PositionOf(view.AutostartSwitch, view);
        var label = PositionOf(view.AutostartLabel, view);
        var note = PositionOf(view.AutostartNoteText, view);
        var warning = PositionOf(view.AutostartWarningText, view);
        var recorderLabel = PositionOf(view.RecorderLabel, view);
        var state = PositionOf(view.StateText, view);

        Assert.True(toggle.X >= label.X + view.AutostartLabel.ActualWidth + 3, "スイッチのフォーカスの枠が，名前に重なります．");
        Assert.True(note.X >= toggle.X + view.AutostartSwitch.ActualWidth + 3, "スイッチのフォーカスの枠が，説明に重なります．");
        Assert.True(warning.Y >= note.Y + view.AutostartNoteText.ActualHeight);
        Assert.True(recorderLabel.Y >= warning.Y + view.AutostartWarningText.ActualHeight);
        Assert.Equal(label.X, recorderLabel.X, 0.5);
        Assert.True(state.X >= recorderLabel.X + view.RecorderLabel.ActualWidth);
        Assert.True(state.Y >= note.Y + view.AutostartNoteText.ActualHeight);
    });

    // 幅が狭くても（設計書の最小のウィンドウでの 578），説明の文と注意は，折り返して，画面の幅に収まる
    [Theory]
    [InlineData(800.0)]
    [InlineData(578.0)]
    public void Layout_Width_KeepsTheTextsInside(double width) => RunInSta(() =>
    {
        var x = Build(new FakeRecorderControl { AutostartInstalled = true, BuildOutput = true }, width: width);
        var view = x.View;
        var note = view.AutostartNoteText;
        var warning = view.AutostartWarningText;
        var probe = new TextBlock { Text = "X", FontFamily = note.FontFamily, FontSize = note.FontSize };
        PinDpi(probe);
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        Assert.Equal(width, view.ActualWidth);
        Assert.True(PositionOf(note, view).X + note.ActualWidth <= width + 0.5, "説明の文が，画面からはみ出しています．");
        Assert.True(PositionOf(warning, view).X + warning.ActualWidth <= width + 0.5, "注意が，画面からはみ出しています．");
        Assert.True(warning.ActualHeight > probe.DesiredSize.Height * 1.5, $"注意が折り返されていません（高さ {warning.ActualHeight}）．");
    });

    // 設定の画面に，この節の裏側を並べると，この節の画面が出る（裏側の型に当てた画面）．4 つのテーマのそれぞれで，組み立てと並べ直しで例外が出ない
    [Theory]
    [InlineData("Dark")]
    [InlineData("White")]
    [InlineData("MenheraPink")]
    [InlineData("Jirai")]
    public void SettingsView_WithTheStartupSection_ShowsTheStartupView(string themeResource) => RunInSta(() =>
    {
        var pump = PumpContext.Attach();
        var control = new FakeRecorderControl { AutostartInstalled = true, BuildOutput = true };
        var vm = new StartupSectionViewModel(control, Ja);
        pump.RunUntil(vm.RefreshAsync());
        var settings = new SettingsViewModel([new SettingsSection(SettingsViewModel.StartupKey, Ja["viewer.settings.section.startup"], vm)]);
        var view = new SettingsView { DataContext = settings };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load(themeResource));

        Layout(view, 968);

        var section = Assert.Single(Descendants<StartupSectionView>(view));
        Assert.Same(vm, section.DataContext);
        Assert.Equal("起動", view.SectionTitle.Text);
        Assert.True(section.AutostartSwitch.IsChecked);
        Assert.Equal("止まっています", section.StateText.Text);

        Layout(view, 700);
        Assert.True(IsShown(section.AutostartWarningText));

        Layout(view, 968);
        Assert.Equal(36, section.AutostartSwitch.ActualWidth);
    });

    // 登録できなかった知らせは，設定の画面の枠の，節の名前の下に出る（この節の画面の中には，知らせの部品がない）
    [Fact]
    public void SettingsView_InstallFails_TellsInTheFrame() => RunInSta(() =>
    {
        var pump = PumpContext.Attach();
        var control = new FakeRecorderControl { InstallSucceeds = false };
        var vm = new StartupSectionViewModel(control, Ja);
        pump.RunUntil(vm.RefreshAsync());
        var settings = new SettingsViewModel([new SettingsSection(SettingsViewModel.StartupKey, "起動", vm)]);
        var view = new SettingsView { DataContext = settings };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load("Dark"));
        Layout(view, 968);
        var section = Assert.Single(Descendants<StartupSectionView>(view));
        Assert.False(IsShown(view.SectionMessage));

        Click(section.AutostartSwitch);
        pump.RunUntil(() => !vm.IsBusy);
        Layout(view, 968);

        Assert.True(IsShown(view.SectionMessage));
        Assert.Equal("⚠ " + Ja["viewer.settings.startup.install_failed"], view.SectionMessage.Text);
        Assert.False(section.AutostartSwitch.IsChecked);
        Assert.DoesNotContain(
            Descendants<TextBlock>(section),
            text => text.Text.Contains(Ja["viewer.settings.startup.install_failed"], StringComparison.Ordinal));
    });

    // 自動起動が登録されているかを調べられなかった知らせも，設定の画面の枠の，節の名前の下に出る（この節の画面の中には，知らせの部品がない）．
    // 最初の調べで調べられなかったときは，スイッチは切れていて，押せない．次に調べられたら，知らせが消えて，スイッチの向きが決まり，押せる
    [Fact]
    public void SettingsView_AutostartCheckFails_TellsInTheFrame() => RunInSta(() =>
    {
        var pump = PumpContext.Attach();
        var control = new FakeRecorderControl { AutostartInstalled = true, AutostartCheckFails = true };
        var vm = new StartupSectionViewModel(control, Ja);
        pump.RunUntil(vm.RefreshAsync());
        var settings = new SettingsViewModel([new SettingsSection(SettingsViewModel.StartupKey, "起動", vm)]);
        var view = new SettingsView { DataContext = settings };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load("Dark"));
        Layout(view, 968);
        var section = Assert.Single(Descendants<StartupSectionView>(view));

        Assert.True(IsShown(view.SectionMessage));
        Assert.Equal("⚠ " + Ja["viewer.settings.read_failed"], view.SectionMessage.Text);
        Assert.False(section.AutostartSwitch.IsChecked);
        Assert.False(section.AutostartSwitch.IsEnabled);
        Assert.DoesNotContain(
            Descendants<TextBlock>(section),
            text => text.Text.Contains(Ja["viewer.settings.read_failed"], StringComparison.Ordinal));

        control.AutostartCheckFails = false;
        pump.RunUntil(vm.RefreshAsync());
        Layout(view, 968);

        Assert.False(IsShown(view.SectionMessage));
        Assert.True(section.AutostartSwitch.IsChecked);
        Assert.True(section.AutostartSwitch.IsEnabled);
    });
}
