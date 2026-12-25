using System.Windows;
using System.Windows.Controls;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Settings;
using YuukaDev.PlayLedger.Viewer.Themes;
using static YuukaDev.PlayLedger.Viewer.Tests.SettingsTestData;
using static YuukaDev.PlayLedger.Viewer.Tests.VisualTree;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class EmulatorSectionViewTests
{
    // exe の場所は，実際の PC の場所ではなく，作りものにする
    private const string Pcsx2 = @"E:\Emu\pcsx2-qt.exe";
    private const string Dolphin = @"E:\Emu\Dolphin.exe";
    private const string Ppsspp = @"E:\Emu\PPSSPPWindows64.exe";

    /// <summary>STA のスレッドで動かす．終わったとき，結び付けの失敗が 1 つもなかったことも確かめる（<see cref="BindingErrorWatch"/>）．</summary>
    private static void RunInSta(Action body) => Sta.Run(() =>
    {
        using var errors = new BindingErrorWatch();
        body();
        Assert.Empty(errors.Messages);
    });

    /// <summary>組み立てた画面と，その裏側と代役．</summary>
    private sealed record Screen(
        EmulatorSectionView View, EmulatorSectionViewModel Vm, FakeRecorderSettingsStore Store, FakeSettingsDialogs Dialogs, PumpContext Pump);

    /// <summary>エミュレータを登録した設定．ほかは初期値．</summary>
    /// <param name="emulators">登録するエミュレータ．</param>
    private static RecorderSettings WithEmulators(params EmulatorRegistration[] emulators) =>
        RecorderSettings.Default with { Emulators = emulators };

    /// <summary>
    /// 裏側と代役を作り，（<paramref name="read"/> なら）読んでから，画面を作って並べる（ウィンドウは作らない）．
    /// この STA のスレッドを，画面のスレッドの代わりにする（保存のあとの続きは，<see cref="PumpContext.RunUntil(Func{bool})"/> を呼んだときに，このスレッドで動く）．
    /// </summary>
    private static Screen Build(
        RecorderSettings? settings = null, IReadOnlyList<SettingsWarning>? warnings = null, double width = 800, string themeResource = "Dark", bool read = true)
    {
        var pump = PumpContext.Attach();
        var store = new FakeRecorderSettingsStore(settings);
        if (warnings is not null)
        {
            store.Warnings = warnings;
        }

        var dialogs = new FakeSettingsDialogs();
        var vm = new EmulatorSectionViewModel(store, dialogs, Ja);
        if (read)
        {
            pump.RunUntil(vm.RefreshAsync());
        }

        var view = new EmulatorSectionView { DataContext = vm };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load(themeResource));
        Layout(view, width);
        return new Screen(view, vm, store, dialogs, pump);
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

    /// <summary>表の行の部品（上から数えた <paramref name="index"/> 番目の行の，種類を選ぶ部品，機種の文字，右のボタン）．</summary>
    private static (ComboBox Kind, TextBlock Platform, Button Button) RowParts(EmulatorSectionView view, int index)
    {
        var container = Assert.IsAssignableFrom<DependencyObject>(view.RowList.ItemContainerGenerator.ContainerFromIndex(index));
        var kind = Assert.Single(Descendants<ComboBox>(container));
        var button = Assert.Single(Descendants<Button>(container));

        // 機種の文字は，3 列目（0 から数えて 2）．部品の中の文字（種類の名前，ボタンの文字）は，既定の 0 列目
        var platform = Assert.Single(Descendants<TextBlock>(container), text => Grid.GetColumn(text) == 2);
        return (kind, platform, button);
    }

    /// <summary>種類を選ぶ部品の，種類の選択肢から，ID で 1 つ取る．</summary>
    private static KindChoice Choice(ComboBox box, string id) => box.Items.Cast<KindChoice>().First(kind => kind.Id == id);

    /// <summary>フォーカスの代役．いまフォーカスを持っている部品を，テストから入れる．フォーカスを入れるよう頼まれた部品を，覚える．</summary>
    private sealed class FakeFocus
    {
        /// <summary>いま，キーボードのフォーカスを持っている部品．</summary>
        public IInputElement? Focused { get; set; }

        /// <summary>フォーカスを入れるよう頼まれた部品．頼まれた順．</summary>
        public List<IInputElement> Restored { get; } = [];
    }

    /// <summary>
    /// 保存している間に押せなくする入れ物の，フォーカスの受け口を，代役にする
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

    // 1 行は，exe の場所，種類を選ぶ部品（選んでいる種類の名前が出る），機種，右にボタン．登録済みの行のボタンは「削除」，種類を選ぶ前の行は「やめる」．
    // 種類を選ぶ前の行は，種類を選ぶ部品が空（選んでいない）．ボタンは，行のボタンの見た目（RowButton）を土台にしている
    [Fact]
    public void Rows_ShowExeKindPlatformAndTheButton() => RunInSta(() =>
    {
        var x = Build(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin")));
        x.Dialogs.NextExe = Ppsspp;
        Click(x.View.AddExeButton);
        Layout(x.View, 800);
        var view = x.View;

        var texts = Descendants<TextBlock>(view.RowList).Select(text => text.Text).ToArray();
        Assert.Contains(Pcsx2, texts);
        Assert.Contains(Dolphin, texts);
        Assert.Contains(Ppsspp, texts);
        Assert.Contains("PS2", texts);
        Assert.Contains("Wii・GC", texts);

        var kinds = Descendants<ComboBox>(view.RowList).ToArray();
        Assert.Equal(3, kinds.Length);
        Assert.Equal("pcsx2-qt", Assert.IsType<KindChoice>(kinds[0].SelectedItem).Id);
        Assert.Equal("dolphin", Assert.IsType<KindChoice>(kinds[1].SelectedItem).Id);
        Assert.Null(kinds[2].SelectedItem);
        Assert.All(kinds, box => Assert.Equal(6, box.Items.Count));
        Assert.Contains(Descendants<TextBlock>(kinds[0]), text => text.Text == "PCSX2（Qt 版）");
        Assert.Contains(Descendants<TextBlock>(kinds[1]), text => text.Text == "Dolphin");

        var buttons = Descendants<Button>(view.RowList).ToArray();
        Assert.Equal(["削除", "削除", "やめる"], buttons.Select(button => button.Content as string));
        Assert.All(buttons, button => Assert.Same(view.FindResource("RowButton"), button.Style.BasedOn));
        Assert.Equal(0, x.Store.Updates);
    });

    // 種類を選ぶ部品（ComboBox）の SelectedItem に選択肢を入れると，行の SelectedKind に入って，保存される（保存と続きは，画面のスレッドの代わりの文脈で待つ）．
    // 保存のあと，行が読み直されて，その種類が出る．種類を選ぶ部品は，作り直されず，同じ部品のまま
    [Fact]
    public void KindBox_Choosing_SavesTheKind() => RunInSta(() =>
    {
        var x = Build(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        var box = Assert.Single(Descendants<ComboBox>(x.View.RowList));

        box.SelectedItem = Choice(box, "dolphin");

        Assert.True(x.Vm.IsBusy);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.Equal([new EmulatorRegistration(Pcsx2, "dolphin")], x.Store.Settings.Emulators);
        Assert.Equal(1, x.Store.Updates);
        var after = Assert.Single(Descendants<ComboBox>(x.View.RowList));
        Assert.Same(box, after);
        Assert.Equal("dolphin", Assert.IsType<KindChoice>(after.SelectedItem).Id);
        Assert.Contains(Descendants<TextBlock>(x.View.RowList), text => text.Text == "Wii・GC");
    });

    // 行の種類を選ぶ部品（登録済みの行も，種類を選ぶ前の行も）は，一覧を閉じたままでは選びを替えない仕組みが付いていて，
    // 打った文字で項目を選ぶ検索も使わない（閉じたままの文字キーで，選びが替わらないように）
    [Fact]
    public void KindBox_KeepsTheChoiceWhileClosed() => RunInSta(() =>
    {
        var x = Build(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        x.Dialogs.NextExe = Dolphin;
        Click(x.View.AddExeButton);
        Layout(x.View, 800);

        var boxes = Descendants<ComboBox>(x.View.RowList).ToArray();

        Assert.Equal(2, boxes.Length);
        Assert.All(boxes, box =>
        {
            Assert.True(ClosedChoiceGuard.GetKeepsChoiceWhileClosed(box));
            Assert.NotNull(ClosedChoiceGuard.Of(box));
            Assert.False(box.IsTextSearchEnabled);
        });
    });

    // 種類を選ぶ前の行で種類を選ぶと，登録して保存する．保存のあと，行は登録済みの行（ボタンは「削除」）になる．
    // 種類を選ぶ部品も，ボタンも，作り直されず，同じ部品のまま（ボタンの文字だけが替わる）
    [Fact]
    public void KindBox_ChoosingOnAPendingRow_RegistersIt() => RunInSta(() =>
    {
        var x = Build();
        x.Dialogs.NextExe = Pcsx2;
        Click(x.View.AddExeButton);
        Layout(x.View, 800);
        var box = Assert.Single(Descendants<ComboBox>(x.View.RowList));
        var button = Assert.Single(Descendants<Button>(x.View.RowList));
        Assert.Equal("やめる", button.Content);

        box.SelectedItem = Choice(box, "pcsx2-qt");
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.Equal([new EmulatorRegistration(Pcsx2, "pcsx2-qt")], x.Store.Settings.Emulators);
        Assert.Same(box, Assert.Single(Descendants<ComboBox>(x.View.RowList)));
        Assert.Same(button, Assert.Single(Descendants<Button>(x.View.RowList)));
        Assert.Equal("削除", button.Content);
        Assert.Contains(Descendants<TextBlock>(x.View.RowList), text => text.Text == "PS2");
    });

    // 画面を組み立てて，並べ直して，読み直しても，保存が起きない（見ているだけで保存しない）．
    // 結び付けが，いまの値を書き戻しても（同じ値），種類がない（null）値を書き戻しても，保存しない（同じ値は何もしない．null は無視する）
    [Fact]
    public void Build_AndReread_DoNotSave() => RunInSta(() =>
    {
        var x = Build(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "nope")));
        x.Dialogs.NextExe = Ppsspp;
        Click(x.View.AddExeButton);
        Layout(x.View, 800);
        Layout(x.View, 640);
        Layout(x.View, 578);
        x.Pump.RunUntil(x.Vm.TickAsync());
        x.Pump.RunUntil(x.Vm.ActivatedAsync());
        Layout(x.View, 800);

        Assert.Equal(0, x.Store.Updates);
        Assert.False(x.Vm.IsBusy);
        Assert.Null(x.Vm.Message);

        // 結び付けが，いまの値を書き戻す
        var kinds = Descendants<ComboBox>(x.View.RowList).ToArray();
        kinds[0].SelectedItem = x.Vm.Rows[0].SelectedKind;
        kinds[0].SelectedItem = null;
        kinds[1].SelectedItem = null;
        kinds[2].SelectedItem = null;
        FlushBindings();

        Assert.False(x.Vm.IsBusy);
        Assert.Equal(0, x.Store.Updates);
        Assert.Equal("pcsx2-qt", x.Vm.Rows[0].SelectedKind?.Id);
        Assert.Null(x.Vm.Rows[1].SelectedKind);
        Assert.Null(x.Vm.Rows[2].SelectedKind);
    });

    // 1 つもないときの文は，読めていて，1 つもないときだけ出る（説明の文の見た目）．読む前は出さない．種類を選ぶ前の行を足したら消え，やめたら，また出る
    [Fact]
    public void NoRows_ShowsTheNote() => RunInSta(() =>
    {
        var notRead = Build(read: false);
        Assert.False(IsShown(notRead.View.NoRowsText));

        var x = Build();
        var note = x.View.NoRowsText;
        Assert.True(IsShown(note));
        Assert.Equal("エミュレータの登録がありません．登録すると，エミュレータで動かしたゲームを，ゲームごとに記録します．", note.Text);
        Assert.Same(x.View.FindResource("NoteText"), note.Style);
        Assert.Empty(Descendants<ComboBox>(x.View.RowList));

        x.Dialogs.NextExe = Dolphin;
        Click(x.View.AddExeButton);
        Layout(x.View, 800);
        Assert.False(IsShown(note));

        Click(Assert.Single(Descendants<Button>(x.View.RowList)));
        Layout(x.View, 800);
        Assert.True(IsShown(note));
    });

    // 登録があるときは，「ない」の文は出ない
    [Fact]
    public void NoRows_WithARegistration_DoesNotShowTheNote() => RunInSta(() =>
    {
        var x = Build(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));

        Assert.False(IsShown(x.View.NoRowsText));
    });

    // 「exe を追加…」を押すと，exe を選ぶ窓を（ファイルの種類の欄「実行ファイル」で）出して，選んだ exe の，種類を選ぶ前の行（「やめる」つき）が末尾に出る．保存はしない．
    // 取り消したら，何も変わらない
    [Fact]
    public void AddExeButton_Click_AsksForAnExeAndAddsAPendingRow() => RunInSta(() =>
    {
        var x = Build(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        x.Dialogs.NextExe = null;

        Click(x.View.AddExeButton);
        Layout(x.View, 800);

        Assert.Equal(1, x.Dialogs.PickExeCalls);
        Assert.Single(Descendants<ComboBox>(x.View.RowList));

        x.Dialogs.NextExe = Dolphin;
        Click(x.View.AddExeButton);
        Layout(x.View, 800);

        Assert.Equal(2, x.Dialogs.PickExeCalls);
        Assert.Equal(["実行ファイル", "実行ファイル"], x.Dialogs.ExeFilterLabels);
        Assert.Equal(2, Descendants<ComboBox>(x.View.RowList).Count());
        Assert.Equal(["削除", "やめる"], Descendants<Button>(x.View.RowList).Select(button => button.Content as string));
        Assert.Contains(Descendants<TextBlock>(x.View.RowList), text => text.Text == Dolphin);
        Assert.Equal(0, x.Store.Updates);
        Assert.False(x.Vm.IsBusy);
    });

    // 種類を選ぶ前の行の「やめる」を押すと，保存せずに，その行が消える．登録済みの行の「削除」を押すと，保存して，その行が消える（確認は挟まない）
    [Fact]
    public void RowButtons_Click_CancelThePendingRowAndRemoveTheRegisteredOne() => RunInSta(() =>
    {
        var x = Build(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin")));
        x.Dialogs.NextExe = Ppsspp;
        Click(x.View.AddExeButton);
        Layout(x.View, 800);

        Click(RowParts(x.View, 2).Button);
        Layout(x.View, 800);

        Assert.Equal(0, x.Store.Updates);
        Assert.Equal(2, Descendants<ComboBox>(x.View.RowList).Count());
        Assert.DoesNotContain(Descendants<TextBlock>(x.View.RowList), text => text.Text == Ppsspp);

        Click(RowParts(x.View, 0).Button);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.Equal([new EmulatorRegistration(Dolphin, "dolphin")], x.Store.Settings.Emulators);
        Assert.Equal(1, x.Store.Updates);
        Assert.Equal(0, x.Dialogs.ConfirmCalls);
        var box = Assert.Single(Descendants<ComboBox>(x.View.RowList));
        Assert.Equal("dolphin", Assert.IsType<KindChoice>(box.SelectedItem).Id);
        Assert.DoesNotContain(Descendants<TextBlock>(x.View.RowList), text => text.Text == Pcsx2);
    });

    // 種類を選んでいない行の，種類を選ぶ部品には，選ぶまで「種類を選んでください」と出る（選んでいる行には出ない）．選ぶと，保存している間から消える
    [Fact]
    public void KindBox_WithNoSelection_ShowsThePlaceholderUntilAKindIsChosen() => RunInSta(() =>
    {
        var x = Build(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        x.Dialogs.NextExe = Dolphin;
        Click(x.View.AddExeButton);
        Layout(x.View, 800);
        const string Placeholder = "種類を選んでください";

        var placeholders = Descendants<TextBlock>(x.View.RowList).Where(text => text.Text == Placeholder).ToArray();
        Assert.Equal(2, placeholders.Length);
        Assert.False(IsShown(placeholders[0]));
        var shown = placeholders[1];
        Assert.True(IsShown(shown));

        // 部品の上に重なる（部品の中，部品の押せる所には，マウスの操作が通る）
        var pendingBox = RowParts(x.View, 1).Kind;
        Assert.False(shown.IsHitTestVisible);
        Assert.True(PositionOf(shown, x.View).X >= PositionOf(pendingBox, x.View).X);
        Assert.InRange(PositionOf(shown, x.View).Y, PositionOf(pendingBox, x.View).Y, PositionOf(pendingBox, x.View).Y + pendingBox.ActualHeight);

        // 選ぶと（保存している間から），文字は消える
        using var gate = new ManualResetEventSlim();
        x.Store.Gate = gate;
        pendingBox.SelectedItem = Choice(pendingBox, "dolphin");
        FlushBindings();
        Assert.True(x.Vm.IsBusy);
        Assert.False(IsShown(shown));
        gate.Set();
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
    });

    // 注意は，その行の下（次の行の上）に，「⚠ 」で始まる，注意の色の文で出る．ほかの行には出ない．1 行に 2 つあれば 2 つ出る
    [Fact]
    public void Rows_ShowTheWarningsUnderTheRow() => RunInSta(() =>
    {
        var x = Build(
            WithEmulators(new EmulatorRegistration(Pcsx2, "nope"), new EmulatorRegistration(Dolphin, "dolphin")),
            warnings:
            [
                new SettingsWarning(SettingsWarningKind.EmulatorExeNotFound, Pcsx2),
                new SettingsWarning(SettingsWarningKind.UnknownEmulatorKind, "nope"),
            ]);
        var view = x.View;

        var warnings = Descendants<TextBlock>(view.RowList).Where(text => text.Text.StartsWith("⚠ ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, warnings.Length);
        Assert.Equal($"⚠ エミュレータの exe が見つかりません: {Pcsx2}", warnings[0].Text);
        Assert.StartsWith("⚠ エミュレータの種類「nope」がありません", warnings[1].Text, StringComparison.Ordinal);
        Assert.All(warnings, warning =>
        {
            Assert.Same(view.FindResource("DangerBrush"), warning.Foreground);
            Assert.Equal(12, warning.FontSize);
            Assert.Same(view.FindResource("WarningText"), warning.Style.BasedOn);
        });

        // 1 行目の下に 2 つ並び，2 行目の上に収まる
        var firstRow = RowParts(view, 0);
        var secondRow = RowParts(view, 1);
        Assert.True(PositionOf(warnings[0], view).Y >= PositionOf(firstRow.Kind, view).Y + firstRow.Kind.ActualHeight - 0.5, "注意が，その行より上にあります．");
        Assert.True(PositionOf(warnings[1], view).Y >= PositionOf(warnings[0], view).Y + warnings[0].ActualHeight - 0.5, "2 つ目の注意が，1 つ目より上にあります．");
        Assert.True(PositionOf(secondRow.Kind, view).Y >= PositionOf(warnings[1], view).Y + warnings[1].ActualHeight - 0.5, "次の行が，注意より上にあります．");
    });

    // 注意がないときは，注意の部品が（余白も）出ない．注意が消えたら（見つかるようになったら），読み直しで消える
    [Fact]
    public void Rows_WithoutWarnings_ShowNoWarningText() => RunInSta(() =>
    {
        var x = Build(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")), warnings: [new SettingsWarning(SettingsWarningKind.EmulatorExeNotFound, Pcsx2)]);
        Assert.Single(Descendants<TextBlock>(x.View.RowList), text => text.Text.StartsWith("⚠ ", StringComparison.Ordinal));

        x.Store.Warnings = [];
        x.Pump.RunUntil(x.Vm.TickAsync());
        Layout(x.View, 800);

        Assert.DoesNotContain(Descendants<TextBlock>(x.View.RowList), text => text.Text.StartsWith("⚠ ", StringComparison.Ordinal));
    });

    // 列の幅は，行をまたいでそろう: 種類を選ぶ部品，機種の文字，右のボタンは，どの行でも，同じ左端・同じ幅（「削除」と「やめる」でも）．
    // 列の名前は，その列の真上に並ぶ．右のボタンは，行の右端に付く
    [Fact]
    public void Columns_AreAlignedAcrossTheRowsAndTheHeader() => RunInSta(() =>
    {
        var x = Build(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin")));
        x.Dialogs.NextExe = Ppsspp;
        Click(x.View.AddExeButton);
        Layout(x.View, 800);
        var view = x.View;

        var rows = new[] { RowParts(view, 0), RowParts(view, 1), RowParts(view, 2) };
        foreach (var row in rows)
        {
            Assert.Equal(PositionOf(rows[0].Kind, view).X, PositionOf(row.Kind, view).X, 0.5);
            Assert.Equal(rows[0].Kind.ActualWidth, row.Kind.ActualWidth, 0.5);
            Assert.Equal(PositionOf(rows[0].Platform, view).X, PositionOf(row.Platform, view).X, 0.5);
            Assert.Equal(PositionOf(rows[0].Button, view).X, PositionOf(row.Button, view).X, 0.5);
            Assert.Equal(rows[0].Button.ActualWidth, row.Button.ActualWidth, 0.5);
        }

        // 「削除」と「やめる」は，文字の長さが違うが，同じ列なので，同じ幅
        Assert.Equal("削除", rows[0].Button.Content);
        Assert.Equal("やめる", rows[2].Button.Content);

        // 列の名前は，行の同じ列の上に並ぶ（種類は部品の左端，機種は文字の左端）
        var headers = view.Header.Children.OfType<TextBlock>().ToArray();
        Assert.Equal(["exe", "種類", "機種"], headers.Select(header => header.Text));
        Assert.Equal(PositionOf(rows[0].Kind, view).X, PositionOf(headers[1], view).X, 0.5);
        Assert.Equal(PositionOf(rows[0].Platform, view).X, PositionOf(headers[2], view).X, 0.5);
        Assert.True(PositionOf(headers[0], view).Y < PositionOf(rows[0].Kind, view).Y);

        // 右のボタンは，行の一覧の右端に付く
        Assert.Equal(view.RowList.ActualWidth, PositionOf(rows[0].Button, view.RowList).X + rows[0].Button.ActualWidth, 0.5);
    });

    // 行が 1 つもないときも，列の名前の位置は，行が出たあとと同じ（行が出たとき，列の名前が動かない）．
    // 「削除」だけの行に，文字の長い「やめる」の行が足されたときも，動かない
    [Fact]
    public void Columns_DoNotMoveWhenRowsAppear() => RunInSta(() =>
    {
        var x = Build();
        var headers = x.View.Header.Children.OfType<TextBlock>().ToArray();
        var kindWithout = PositionOf(headers[1], x.View).X;
        var platformWithout = PositionOf(headers[2], x.View).X;

        x.Dialogs.NextExe = Dolphin;
        Click(x.View.AddExeButton);
        Layout(x.View, 800);
        var row = RowParts(x.View, 0);

        Assert.Equal(kindWithout, PositionOf(headers[1], x.View).X, 0.5);
        Assert.Equal(platformWithout, PositionOf(headers[2], x.View).X, 0.5);
        Assert.Equal(PositionOf(row.Kind, x.View).X, PositionOf(headers[1], x.View).X, 0.5);

        var registered = Build(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        var registeredHeaders = registered.View.Header.Children.OfType<TextBlock>().ToArray();
        var kindBefore = PositionOf(registeredHeaders[1], registered.View).X;
        Assert.Equal(kindWithout, kindBefore, 0.5);

        registered.Dialogs.NextExe = Dolphin;
        Click(registered.View.AddExeButton);
        Layout(registered.View, 800);

        Assert.Equal(kindBefore, PositionOf(registeredHeaders[1], registered.View).X, 0.5);
        Assert.Equal(kindBefore, PositionOf(RowParts(registered.View, 1).Kind, registered.View).X, 0.5);
    });

    // 長い場所は，途中を切らずに折り返す（行の中に収まり，種類を選ぶ部品とも，右のボタンとも重ならない）
    [Fact]
    public void Rows_LongExePath_WrapsWithinTheRow() => RunInSta(() =>
    {
        var longPath = @"E:\" + string.Join(@"\", Enumerable.Repeat("VeryLongFolderNameForTheWrapTest", 6)) + @"\emu.exe";
        var x = Build(WithEmulators(new EmulatorRegistration(longPath, "pcsx2-qt")), width: 578);
        var view = x.View;

        var path = Assert.Single(Descendants<TextBlock>(view.RowList), text => text.Text == longPath);
        var row = RowParts(view, 0);
        var probe = new TextBlock { Text = "X", FontFamily = path.FontFamily, FontSize = path.FontSize };
        PinDpi(probe);
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        Assert.Equal(TextTrimming.None, path.TextTrimming);
        Assert.True(path.ActualHeight > probe.DesiredSize.Height * 1.5, $"折り返されていません（高さ {path.ActualHeight}）．");
        Assert.True(PositionOf(path, view).X + path.ActualWidth <= PositionOf(row.Kind, view).X + 0.5, "場所の文字と，種類を選ぶ部品が重なっています．");
        Assert.True(PositionOf(row.Button, view).X + row.Button.ActualWidth <= view.ActualWidth, "右のボタンが，画面からはみ出しています．");
    });

    // 保存している間は，この節の部品（種類を選ぶ部品，ボタン）を，すべて押せなくする．保存が終われば，押せるようになる
    [Fact]
    public void WhileSaving_TheControlsAreDisabled() => RunInSta(() =>
    {
        var x = Build(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin")));
        x.Dialogs.NextExe = Ppsspp;
        Click(x.View.AddExeButton);
        Layout(x.View, 800);
        using var gate = new ManualResetEventSlim();
        x.Store.Gate = gate;
        var boxes = Descendants<ComboBox>(x.View).ToArray();
        var buttons = Descendants<Button>(x.View).ToArray();
        Assert.Equal(3, boxes.Length);
        Assert.Equal(4, buttons.Length);
        Assert.All(boxes, box => Assert.True(box.IsEnabled));
        Assert.All(buttons, button => Assert.True(button.IsEnabled));

        boxes[0].SelectedItem = Choice(boxes[0], "ppsspp");
        FlushBindings();

        Assert.True(x.Vm.IsBusy);
        Assert.False(x.View.Body.IsEnabled);
        Assert.All(boxes, box => Assert.False(box.IsEnabled));
        Assert.All(buttons, button => Assert.False(button.IsEnabled));

        gate.Set();
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.Equal([new EmulatorRegistration(Pcsx2, "ppsspp"), new EmulatorRegistration(Dolphin, "dolphin")], x.Store.Settings.Emulators);
        Assert.All(Descendants<ComboBox>(x.View), box => Assert.True(box.IsEnabled));
        Assert.All(Descendants<Button>(x.View), button => Assert.True(button.IsEnabled));
    });

    // 保存している間に押せなくする入れ物には，フォーカスを戻す仕組みが付いている
    [Fact]
    public void Body_RestoresFocus() => RunInSta(() =>
    {
        var x = Build();

        Assert.True(FocusRestorer.GetRestoresFocus(x.View.Body));
        Assert.NotNull(FocusRestorer.Of(x.View.Body));
        Assert.All(Descendants<Button>(x.View), button => Assert.True(IsInside(button, x.View.Body)));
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

    // 種類を選んで，保存できなかったとき: 種類を選ぶ部品の選択が，前の種類へ戻る（部品も行も作り直されないので，同じ部品へ）．
    // 押せるように戻ったあと，操作していた種類を選ぶ部品へ，フォーカスを戻す．保存している間は，戻さない
    [Fact]
    public void WhileSaving_SaveFails_PutsTheKindBoxBackAndReturnsTheFocusToIt() => RunInSta(() =>
    {
        var x = Build(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        var focus = UseFakeFocus(x);
        var box = Assert.Single(Descendants<ComboBox>(x.View.RowList));
        focus.Focused = box;
        x.Store.FailNextUpdate = true;

        box.SelectedItem = Choice(box, "dolphin");
        FlushBindings();
        FlushInput();

        Assert.True(x.Vm.IsBusy);
        Assert.False(box.IsEnabled);
        Assert.Empty(focus.Restored);

        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);
        FlushInput();

        Assert.Same(box, Assert.Single(Descendants<ComboBox>(x.View.RowList)));
        Assert.Equal("pcsx2-qt", Assert.IsType<KindChoice>(box.SelectedItem).Id);
        Assert.True(box.IsEnabled);
        Assert.Same(box, Assert.Single(focus.Restored));
        Assert.Equal([new EmulatorRegistration(Pcsx2, "pcsx2-qt")], x.Store.Settings.Emulators);
    });

    // 種類を選んで，保存できたとき: 種類を選ぶ部品は，読み直しで作り直されず，同じ部品が残る．押せるように戻ったあと，その部品へフォーカスを戻す
    // （キーボードだけの操作が，1 回替えるたびに，窓の先頭からのやり直しにならない）．保存している間は，戻さない
    [Fact]
    public void WhileSaving_Saved_KeepsTheKindBoxAndReturnsTheFocusToIt() => RunInSta(() =>
    {
        var x = Build(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        var focus = UseFakeFocus(x);
        var box = Assert.Single(Descendants<ComboBox>(x.View.RowList));
        focus.Focused = box;

        box.SelectedItem = Choice(box, "dolphin");
        FlushBindings();
        FlushInput();

        Assert.True(x.Vm.IsBusy);
        Assert.False(box.IsEnabled);
        Assert.Empty(focus.Restored);

        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);
        FlushInput();

        Assert.Equal([new EmulatorRegistration(Pcsx2, "dolphin")], x.Store.Settings.Emulators);
        Assert.Same(box, Assert.Single(focus.Restored));
        Assert.Same(box, Assert.Single(Descendants<ComboBox>(x.View.RowList)));
        Assert.Equal("dolphin", Assert.IsType<KindChoice>(box.SelectedItem).Id);
        Assert.True(box.IsEnabled);
        Assert.Contains(Descendants<TextBlock>(x.View.RowList), text => text.Text == "Wii・GC");
    });

    // 種類を選ぶ前の行で，種類を選んで，登録できたとき: 同じ種類を選ぶ部品が残り，フォーカスが戻り，ボタンの文字が「削除」に替わる（ボタンも同じ部品のまま）
    [Fact]
    public void WhileSaving_SavedOnAPendingRow_KeepsTheKindBoxAndReturnsTheFocusToIt() => RunInSta(() =>
    {
        var x = Build();
        x.Dialogs.NextExe = Pcsx2;
        Click(x.View.AddExeButton);
        Layout(x.View, 800);
        var focus = UseFakeFocus(x);
        var box = Assert.Single(Descendants<ComboBox>(x.View.RowList));
        var button = Assert.Single(Descendants<Button>(x.View.RowList));
        Assert.Equal("やめる", button.Content);
        focus.Focused = box;

        box.SelectedItem = Choice(box, "pcsx2-qt");
        FlushBindings();
        FlushInput();

        Assert.True(x.Vm.IsBusy);
        Assert.Empty(focus.Restored);

        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);
        FlushInput();

        Assert.Equal([new EmulatorRegistration(Pcsx2, "pcsx2-qt")], x.Store.Settings.Emulators);
        Assert.Same(box, Assert.Single(focus.Restored));
        Assert.Same(box, Assert.Single(Descendants<ComboBox>(x.View.RowList)));
        Assert.Same(button, Assert.Single(Descendants<Button>(x.View.RowList)));
        Assert.Equal("削除", button.Content);
        Assert.Equal("pcsx2-qt", Assert.IsType<KindChoice>(box.SelectedItem).Id);
        Assert.True(box.IsEnabled);
    });

    // 別の入口から，行の中身だけが替わったとき（種類，機種，注意）: 行の部品は，作り直されず，同じ部品のまま，表示だけが替わる．保存は起きない
    [Fact]
    public void Reread_ContentChangedElsewhere_KeepsTheSameControls() => RunInSta(() =>
    {
        var x = Build(
            WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin")),
            warnings: [new SettingsWarning(SettingsWarningKind.EmulatorExeNotFound, Pcsx2)]);
        var boxes = Descendants<ComboBox>(x.View.RowList).ToArray();
        var buttons = Descendants<Button>(x.View.RowList).ToArray();
        Assert.Contains(Descendants<TextBlock>(x.View.RowList), text => text.Text.StartsWith("⚠ ", StringComparison.Ordinal));

        x.Store.Settings = WithEmulators(new EmulatorRegistration(Pcsx2, "ppsspp"), new EmulatorRegistration(Dolphin, "dolphin"));
        x.Store.Warnings = [];
        x.Pump.RunUntil(x.Vm.TickAsync());
        Layout(x.View, 800);

        Assert.Equal(boxes, Descendants<ComboBox>(x.View.RowList));
        Assert.Equal(buttons, Descendants<Button>(x.View.RowList));
        Assert.Equal("ppsspp", Assert.IsType<KindChoice>(boxes[0].SelectedItem).Id);
        Assert.Equal("dolphin", Assert.IsType<KindChoice>(boxes[1].SelectedItem).Id);
        Assert.Contains(Descendants<TextBlock>(x.View.RowList), text => text.Text == "PSP");
        Assert.DoesNotContain(Descendants<TextBlock>(x.View.RowList), text => text.Text == "PS2");
        Assert.DoesNotContain(Descendants<TextBlock>(x.View.RowList), text => text.Text.StartsWith("⚠ ", StringComparison.Ordinal));
        Assert.Equal(0, x.Store.Updates);
        Assert.False(x.Vm.IsBusy);
    });

    // 別の入口から，種類を選ぶ前の行の exe が登録されたとき: 同じ部品のまま，選んでいる種類と，ボタンの文字（「削除」）が出る．保存は起きない
    [Fact]
    public void Reread_PendingExeRegisteredElsewhere_KeepsTheSameControls() => RunInSta(() =>
    {
        var x = Build();
        x.Dialogs.NextExe = Dolphin;
        Click(x.View.AddExeButton);
        Layout(x.View, 800);
        var box = Assert.Single(Descendants<ComboBox>(x.View.RowList));
        var button = Assert.Single(Descendants<Button>(x.View.RowList));
        var placeholder = Assert.Single(Descendants<TextBlock>(x.View.RowList), text => text.Text == "種類を選んでください");
        Assert.True(IsShown(placeholder));

        x.Store.Settings = WithEmulators(new EmulatorRegistration(Dolphin, "dolphin"));
        x.Pump.RunUntil(x.Vm.TickAsync());
        Layout(x.View, 800);

        Assert.Same(box, Assert.Single(Descendants<ComboBox>(x.View.RowList)));
        Assert.Same(button, Assert.Single(Descendants<Button>(x.View.RowList)));
        Assert.Equal("dolphin", Assert.IsType<KindChoice>(box.SelectedItem).Id);
        Assert.Equal("削除", button.Content);
        Assert.False(IsShown(placeholder));
        Assert.Equal(0, x.Store.Updates);
    });

    // 別の入口から，自作の種類が増えて，選択肢が替わったとき: 同じ部品のまま，選択肢が増え，選んでいる種類は外れない．選択肢の入れ替えで，保存は起きない
    // （選択肢を替えると，部品が選択を外して，null を書き戻すのではないか，を確かめるテスト．ウィンドウなしで確かめたところ，外れず，保存も起きなかった．
    // 選択肢を，選んでいる種類を含まないものに差し替えても，この環境では外れなかったので，「外れたら落ちる」テストにはできていない．
    // 本物のウィンドウでの動きは，確かめられていない）
    [Fact]
    public void Reread_ChoicesChangedElsewhere_KeepsTheSelectionAndDoesNotSave() => RunInSta(() =>
    {
        var x = Build(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        x.Dialogs.NextExe = Dolphin;
        Click(x.View.AddExeButton);
        Layout(x.View, 800);
        var boxes = Descendants<ComboBox>(x.View.RowList).ToArray();
        Assert.All(boxes, box => Assert.Equal(6, box.Items.Count));

        x.Store.Settings = x.Store.Settings with
        {
            CustomEmulatorKinds = [new EmulatorKind("my-emu", "自作エミュレータ", "Switch", "^(?<title>.+)$")],
        };
        x.Pump.RunUntil(x.Vm.TickAsync());
        Layout(x.View, 800);

        Assert.Equal(boxes, Descendants<ComboBox>(x.View.RowList));
        Assert.All(boxes, box => Assert.Equal(7, box.Items.Count));
        Assert.Equal("pcsx2-qt", Assert.IsType<KindChoice>(boxes[0].SelectedItem).Id);
        Assert.Null(boxes[1].SelectedItem);
        Assert.Equal("pcsx2-qt", x.Vm.Rows[0].SelectedKind?.Id);
        Assert.Null(x.Vm.Rows[1].SelectedKind);
        Assert.Equal(0, x.Store.Updates);
        Assert.False(x.Vm.IsBusy);
        Assert.Null(x.Vm.Message);
    });

    // 種類を選ぶ前の行で，保存できなかったとき: 種類を選ぶ部品は空（選んでいない）に戻り，「種類を選んでください」がまた出る．行は残る
    [Fact]
    public void WhileSaving_SaveFailsOnAPendingRow_PutsTheKindBoxBackToEmpty() => RunInSta(() =>
    {
        var x = Build();
        x.Dialogs.NextExe = Dolphin;
        Click(x.View.AddExeButton);
        Layout(x.View, 800);
        var box = Assert.Single(Descendants<ComboBox>(x.View.RowList));
        var placeholder = Assert.Single(Descendants<TextBlock>(x.View.RowList), text => text.Text == "種類を選んでください");
        x.Store.FailNextUpdate = true;

        box.SelectedItem = Choice(box, "dolphin");
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.Same(box, Assert.Single(Descendants<ComboBox>(x.View.RowList)));
        Assert.Null(box.SelectedItem);
        Assert.True(IsShown(placeholder));
        Assert.Empty(x.Store.Settings.Emulators);
        Assert.Equal(Ja["viewer.settings.save_failed"], x.Vm.Message);
        Assert.Equal("やめる", Assert.Single(Descendants<Button>(x.View.RowList)).Content);
    });

    // 行の一覧と，行の下の注意の一覧（部品を入れるだけの入れ物）は，Tab の止まり所にしない（注意のない行の，高さ 0 の一覧も）
    [Fact]
    public void Containers_AreNotTabStops() => RunInSta(() =>
    {
        var x = Build(
            WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin")),
            warnings: [new SettingsWarning(SettingsWarningKind.EmulatorExeNotFound, Pcsx2)]);

        var containers = PlainContainers(x.View).ToArray();

        // 行の一覧と，2 つの行の注意の一覧
        Assert.Equal(3, containers.Length);
        Assert.All(containers, container => Assert.False(container.Focusable && container.IsTabStop));
    });

    // 部品の見た目は，共有の見た目（枠，選ぶ部品，行のボタン，列の名前，説明の文，注意の文，「exe を追加…」は操作の行のボタン）
    [Fact]
    public void Controls_UseTheSharedStyles() => RunInSta(() =>
    {
        var x = Build(
            WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")),
            warnings: [new SettingsWarning(SettingsWarningKind.EmulatorExeNotFound, Pcsx2)]);
        var view = x.View;

        Assert.Same(view.FindResource("Pane"), view.TablePane.Style);
        Assert.Same(view.FindResource("BarButton"), view.AddExeButton.Style);
        Assert.Equal("exe を追加…", view.AddExeButton.Content);
        Assert.Same(view.FindResource("NoteText"), view.NoRowsText.Style);
        Assert.Same(view.FindResource("ChoiceBox"), Assert.Single(Descendants<ComboBox>(view.RowList)).Style);
        Assert.Same(view.FindResource("RowButton"), Assert.Single(Descendants<Button>(view.RowList)).Style.BasedOn);
        var headers = view.Header.Children.OfType<TextBlock>().ToArray();
        Assert.Equal(3, headers.Length);
        Assert.All(headers, header => Assert.Same(view.FindResource("TableHeaderText"), header.Style));
        Assert.Equal(["exe", "種類", "機種"], headers.Select(header => header.Text));
    });

    // 設定の画面に，この節の裏側を並べると，この節の画面が出る（裏側の型に当てた画面）．4 つのテーマのそれぞれで，組み立てと並べ直し（広い → 狭い → 広い）で例外が出ない．
    // 登録済みの行，種類がない行，注意のある行，種類を選ぶ前の行が，そろって並ぶ
    [Theory]
    [InlineData("Dark")]
    [InlineData("White")]
    [InlineData("MenheraPink")]
    [InlineData("Jirai")]
    public void SettingsView_WithTheEmulatorSection_ShowsTheEmulatorView(string themeResource) => RunInSta(() =>
    {
        var pump = PumpContext.Attach();
        var store = new FakeRecorderSettingsStore(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "nope")))
        {
            Warnings =
            [
                new SettingsWarning(SettingsWarningKind.EmulatorExeNotFound, Pcsx2),
                new SettingsWarning(SettingsWarningKind.UnknownEmulatorKind, "nope"),
            ],
        };
        var dialogs = new FakeSettingsDialogs { NextExe = Ppsspp };
        var vm = new EmulatorSectionViewModel(store, dialogs, Ja);
        pump.RunUntil(vm.RefreshAsync());
        pump.RunUntil(vm.AddExeAsync());
        var settings = new SettingsViewModel([new SettingsSection(SettingsViewModel.EmulatorsKey, Ja["viewer.settings.section.emulators"], vm)]);
        var view = new SettingsView { DataContext = settings };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load(themeResource));

        Layout(view, 968);

        var section = Assert.Single(Descendants<EmulatorSectionView>(view));
        Assert.Same(vm, section.DataContext);
        Assert.Equal("エミュレータ", view.SectionTitle.Text);
        Assert.Equal(3, Descendants<ComboBox>(section.RowList).Count());

        Layout(view, 700);
        Layout(view, 578);
        Layout(view, 968);

        Assert.Equal(3, Descendants<ComboBox>(section.RowList).Count());
        Assert.Equal(0, store.Updates);
    });

    // 保存できなかった知らせは，設定の画面の枠の，節の名前の下に出る（この節の画面の中には，知らせの部品がない）．
    // 種類を選ぶ部品は，前の種類へ戻っている（結び付けを通して，部品へ届いている）
    [Fact]
    public void SettingsView_SaveFails_TellsInTheFrameAndPutsTheKindBoxBack() => RunInSta(() =>
    {
        var pump = PumpContext.Attach();
        var store = new FakeRecorderSettingsStore(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        var vm = new EmulatorSectionViewModel(store, new FakeSettingsDialogs(), Ja);
        pump.RunUntil(vm.RefreshAsync());
        var settings = new SettingsViewModel([new SettingsSection(SettingsViewModel.EmulatorsKey, "エミュレータ", vm)]);
        var view = new SettingsView { DataContext = settings };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load("Dark"));
        Layout(view, 968);
        var section = Assert.Single(Descendants<EmulatorSectionView>(view));
        var box = Assert.Single(Descendants<ComboBox>(section.RowList));
        Assert.False(IsShown(view.SectionMessage));
        store.FailNextUpdate = true;

        box.SelectedItem = Choice(box, "dolphin");
        pump.RunUntil(() => !vm.IsBusy);
        Layout(view, 968);

        Assert.True(IsShown(view.SectionMessage));
        Assert.Equal("⚠ " + Ja["viewer.settings.save_failed"], view.SectionMessage.Text);
        Assert.Equal("pcsx2-qt", Assert.IsType<KindChoice>(box.SelectedItem).Id);
        Assert.DoesNotContain(
            Descendants<TextBlock>(section),
            text => text.Text.Contains(Ja["viewer.settings.save_failed"], StringComparison.Ordinal));
    });

    // もう登録されている exe を選んだときの知らせも，設定の画面の枠の，節の名前の下に出る．行は増えない
    [Fact]
    public void SettingsView_AlreadyRegistered_TellsInTheFrame() => RunInSta(() =>
    {
        var pump = PumpContext.Attach();
        var store = new FakeRecorderSettingsStore(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        var dialogs = new FakeSettingsDialogs { NextExe = @"e:\emu\PCSX2-QT.EXE" };
        var vm = new EmulatorSectionViewModel(store, dialogs, Ja);
        pump.RunUntil(vm.RefreshAsync());
        var settings = new SettingsViewModel([new SettingsSection(SettingsViewModel.EmulatorsKey, "エミュレータ", vm)]);
        var view = new SettingsView { DataContext = settings };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load("Dark"));
        Layout(view, 968);
        var section = Assert.Single(Descendants<EmulatorSectionView>(view));

        Click(section.AddExeButton);
        Layout(view, 968);

        Assert.True(IsShown(view.SectionMessage));
        Assert.Equal("⚠ その exe は，もう登録されています．", view.SectionMessage.Text);
        Assert.Single(Descendants<ComboBox>(section.RowList));
        Assert.Equal(0, store.Updates);
    });
}
