using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Settings;
using YuukaDev.PlayLedger.Viewer.Themes;
using static YuukaDev.PlayLedger.Viewer.Tests.VisualTree;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class RecordingSectionViewTests
{
    /// <summary>日本語の文言．画面の文言（<c>{l:Text キー}</c>）は，既定の日本語から引かれる．</summary>
    private static readonly Localizer Ja = Localizer.Load("ja");

    /// <summary>広すぎる場所の判定に渡す，PC ごとの場所（作りもの）．</summary>
    private static readonly BroadFolderRoots Roots = new(@"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)", @"C:\Users\someone");

    /// <summary>2 つの枠のあいだのあき．</summary>
    private const double PaneGap = 16;

    /// <summary>
    /// 画面の結び付けの失敗（名前の打ち間違いなど）を覚える．WPF は，結び付けに失敗しても例外にせず，診断の出力に書くだけなので，ここで拾う．
    /// 診断の設定はプロセス全体のものなので，変える前の値を覚えておき，閉じるときに戻す．
    /// 作ったスレッドで出た知らせだけを覚える（同時に動くほかのテストの失敗を，このテストの失敗にしない）．
    /// </summary>
    private sealed class BindingErrorWatch : TraceListener
    {
        private readonly List<string> _messages = [];
        private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;
        private readonly SourceLevels _originalLevel;

        public BindingErrorWatch()
        {
            PresentationTraceSources.Refresh();
            _originalLevel = PresentationTraceSources.DataBindingSource.Switch.Level;
            PresentationTraceSources.DataBindingSource.Listeners.Add(this);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        }

        /// <summary>これまでに（作ったスレッドで）出た，結び付けの失敗の知らせ．</summary>
        public string[] Messages
        {
            get
            {
                lock (_messages)
                {
                    return [.. _messages];
                }
            }
        }

        public override void Write(string? message)
        {
            if (Environment.CurrentManagedThreadId != _ownerThreadId)
            {
                return;
            }

            lock (_messages)
            {
                _messages.Add(message ?? string.Empty);
            }
        }

        public override void WriteLine(string? message) => Write(message);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                PresentationTraceSources.DataBindingSource.Listeners.Remove(this);
                PresentationTraceSources.DataBindingSource.Switch.Level = _originalLevel;
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>STA のスレッドで動かす．終わったとき，結び付けの失敗が 1 つもなかったことも確かめる．</summary>
    private static void RunInSta(Action body) => Sta.Run(() =>
    {
        using var errors = new BindingErrorWatch();
        body();
        Assert.Empty(errors.Messages);
    });

    /// <summary>組み立てた画面と，その裏側と代役．</summary>
    private sealed record Screen(
        RecordingSectionView View, RecordingSectionViewModel Vm, FakeRecorderSettingsStore Store, FakeSettingsDialogs Dialogs, PumpContext Pump);

    /// <summary>監視フォルダと除外フォルダを指定した設定．除外する exe は初期値のまま．</summary>
    private static RecorderSettings Settings(string[]? watch = null, string[]? excluded = null) =>
        RecorderSettings.Default with { WatchFolders = watch ?? [], ExcludedFolders = excluded ?? [] };

    /// <summary>監視フォルダが見つからない，という注意．</summary>
    private static SettingsWarning NotFound(string folder) => new(SettingsWarningKind.WatchFolderNotFound, folder);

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
        var vm = new RecordingSectionViewModel(store, dialogs, Ja, Roots);
        if (read)
        {
            pump.RunUntil(vm.RefreshAsync());
        }

        var view = new RecordingSectionView { DataContext = vm };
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

    /// <summary>その部品と，見た目の木の上のすべての親が，Collapsed や Hidden になっていない（ウィンドウがなくても調べられる）．</summary>
    private static bool IsShown(UIElement element)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is UIElement { Visibility: not Visibility.Visible })
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>「削除」のボタン（木の順）．</summary>
    private static Button[] RemoveButtons(DependencyObject root) =>
        [.. Descendants<Button>(root).Where(button => Equals(button.Content, "削除"))];

    // 中身の幅が 640 ちょうどなら，枠を横に 2 列に並べる（上端がそろい，右の枠は左の枠の右にあって，幅いっぱいに収まる）
    [Fact]
    public void Layout_WideContent_PutsThePanesSideBySide() => RunInSta(() =>
    {
        Assert.Equal(640, ViewerDefaults.TwoColumnMinWidth);
        var x = Build(width: 640);

        var first = PositionOf(x.View.FirstPane, x.View);
        var second = PositionOf(x.View.SecondPane, x.View);

        Assert.Equal(640, x.View.ActualWidth);
        Assert.Equal(0, first.X, 0.5);
        Assert.Equal(first.Y, second.Y, 0.5);
        Assert.Equal(first.X + x.View.FirstPane.ActualWidth + PaneGap, second.X, 0.5);
        Assert.Equal(640, second.X + x.View.SecondPane.ActualWidth, 0.5);
        Assert.Equal(x.View.FirstPane.ActualWidth, x.View.SecondPane.ActualWidth, 1.0);
    });

    // 中身の幅が 640 より狭ければ（639，設計書の最小のウィンドウでの 578），枠を縦に 1 列に重ねる（左がそろい，どちらも幅いっぱい，あいだをあける）
    [Theory]
    [InlineData(639.0)]
    [InlineData(578.0)]
    public void Layout_NarrowContent_StacksThePanes(double width) => RunInSta(() =>
    {
        var x = Build(width: width);

        var first = PositionOf(x.View.FirstPane, x.View);
        var second = PositionOf(x.View.SecondPane, x.View);

        Assert.Equal(width, x.View.ActualWidth);
        Assert.Equal(0, first.X, 0.5);
        Assert.Equal(0, second.X, 0.5);
        Assert.Equal(width, x.View.FirstPane.ActualWidth, 0.5);
        Assert.Equal(width, x.View.SecondPane.ActualWidth, 0.5);
        Assert.Equal(first.Y + x.View.FirstPane.ActualHeight + PaneGap, second.Y, 0.5);
    });

    // 幅が変わったら，並べ直す（同じ画面のまま，広い → 狭い → ちょうど 640 の順に変えると，2 列 → 1 列 → 2 列になる）
    [Fact]
    public void Layout_WidthChanges_RearrangesThePanes() => RunInSta(() =>
    {
        var x = Build(width: 800);
        Assert.True(PositionOf(x.View.SecondPane, x.View).X > PositionOf(x.View.FirstPane, x.View).X);

        Layout(x.View, 600);
        Assert.Equal(PositionOf(x.View.FirstPane, x.View).X, PositionOf(x.View.SecondPane, x.View).X, 0.5);
        Assert.True(PositionOf(x.View.SecondPane, x.View).Y > PositionOf(x.View.FirstPane, x.View).Y);

        Layout(x.View, 640);
        Assert.True(PositionOf(x.View.SecondPane, x.View).X > PositionOf(x.View.FirstPane, x.View).X);
        Assert.Equal(PositionOf(x.View.FirstPane, x.View).Y, PositionOf(x.View.SecondPane, x.View).Y, 0.5);
    });

    // 一覧の行は，場所，右に「削除」．見つからない場所の行には，その行の下（次の行の上）に，「⚠ 」で始まる注意．ほかの行には出ない．
    // 押すと，その行が消える（代役に保存される）
    [Fact]
    public void Rows_ShowThePathTheWarningAndARemoveButton() => RunInSta(() =>
    {
        var x = Build(Settings(watch: [@"D:\Games", @"E:\Games"], excluded: [@"D:\Games\Old"]), warnings: [NotFound(@"D:\Games")]);
        var view = x.View;

        var firstPath = Assert.Single(Descendants<TextBlock>(view.WatchFolderList), text => text.Text == @"D:\Games");
        var secondPath = Assert.Single(Descendants<TextBlock>(view.WatchFolderList), text => text.Text == @"E:\Games");
        Assert.Single(Descendants<TextBlock>(view.ExcludedFolderList), text => text.Text == @"D:\Games\Old");
        var warning = Assert.Single(Descendants<TextBlock>(view).Where(IsShown), text => text.Text.StartsWith("⚠ ", StringComparison.Ordinal));
        Assert.Equal(@"⚠ 監視フォルダが見つかりません: D:\Games", warning.Text);
        Assert.Same(view.FindResource("DangerBrush"), warning.Foreground);
        Assert.Equal(12, warning.FontSize);
        Assert.True(PositionOf(warning, view).Y >= PositionOf(firstPath, view).Y + firstPath.ActualHeight, "注意が，その行の場所より上にあります．");
        Assert.True(PositionOf(secondPath, view).Y >= PositionOf(warning, view).Y + warning.ActualHeight, "次の行が，注意より上にあります．");

        // 各行に「削除」（監視フォルダ 2，除外フォルダ 1，パターン 6）．行のボタンの見た目で，行の右端に置く
        var buttons = RemoveButtons(view);
        Assert.Equal(9, buttons.Length);
        Assert.All(buttons, button => Assert.Same(view.FindResource("RowButton"), button.Style));
        Assert.True(PositionOf(buttons[0], view).X > PositionOf(firstPath, view).X + firstPath.ActualWidth - 0.5);

        // 「削除」を押すと，その行が消える（確認は挟まない）
        Click(buttons[0]);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(view, 800);

        Assert.Equal([@"E:\Games"], x.Store.Settings.WatchFolders);
        Assert.DoesNotContain(Descendants<TextBlock>(view.WatchFolderList), text => text.Text == @"D:\Games");
        Assert.Single(Descendants<TextBlock>(view.WatchFolderList), text => text.Text == @"E:\Games");
        Assert.Equal(8, RemoveButtons(view).Length);
        Assert.Equal(0, x.Dialogs.ConfirmCalls);
        Assert.DoesNotContain(Descendants<TextBlock>(view).Where(IsShown), text => text.Text.StartsWith("⚠ ", StringComparison.Ordinal));
    });

    // 長い場所は，途中を切らずに折り返す（行の中に収まり，「削除」とも重ならない）
    [Fact]
    public void Rows_LongPath_WrapsWithinTheRow() => RunInSta(() =>
    {
        var longPath = @"D:\" + string.Join(@"\", Enumerable.Repeat("VeryLongFolderNameForTheWrapTest", 8));
        var x = Build(Settings(watch: [longPath]), width: 578);
        var view = x.View;

        var path = Assert.Single(Descendants<TextBlock>(view.WatchFolderList), text => text.Text == longPath);
        var remove = Assert.Single(RemoveButtons(view.WatchFolderList));
        var probe = new TextBlock { Text = "X", FontFamily = path.FontFamily, FontSize = path.FontSize };
        PinDpi(probe);
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        Assert.Equal(TextTrimming.None, path.TextTrimming);
        Assert.True(path.ActualHeight > probe.DesiredSize.Height * 1.5, $"折り返されていません（高さ {path.ActualHeight}）．");
        Assert.True(PositionOf(path, view).X + path.ActualWidth <= PositionOf(remove, view).X + 0.5, "場所の文字と「削除」が重なっています．");
        Assert.True(PositionOf(remove, view).X + remove.ActualWidth <= view.ActualWidth, "「削除」が，画面からはみ出しています．");
    });

    /// <summary>
    /// 実機のキーボードで，Shift，Ctrl，Alt などを押していないことを前提にするテストの頭で呼ぶ．押しながら動かしたときは，確かめられないので，飛ばす
    /// （本物のキーの知らせは，実機の修飾キーの状態が見える）．
    /// </summary>
    private static void RequireNoModifierKeys() =>
        Assert.SkipUnless(Keyboard.Modifiers == ModifierKeys.None, "Shift，Ctrl，Alt などを押しながらは，確かめられません．");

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
        var restorer = FocusRestorer.Of(screen.View.Panes);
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

    // 入力欄に書いたものは，打つたびに裏側へ入る．Enter を押すと（入力欄のキーの受け口が受ける），足せて，入力欄が空になる．受け口が，そのキーを処理した（Handled）と答える
    [Fact]
    public void PatternInput_Enter_AddsThePattern() => RunInSta(() =>
    {
        RequireNoModifierKeys();
        var x = Build();
        var box = x.View.PatternBox;

        box.Text = "*Launcher*.exe";
        FlushBindings();

        Assert.Equal("*Launcher*.exe", x.Vm.PatternInput);

        var key = PressKey(box, Key.Enter);
        Assert.True(key.Handled);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.Equal("*Launcher*.exe", x.Store.Settings.ExcludedExePatterns[^1]);
        Assert.Equal(string.Empty, box.Text);
        Assert.Equal(string.Empty, x.Vm.PatternInput);
        Assert.Contains(Descendants<TextBlock>(x.View.PatternList), text => text.Text == "*Launcher*.exe");
    });

    // 足すキーは，修飾キーを押していない Enter だけ．日本語入力（IME）が処理しているキー（Key が ImeProcessed），Shift・Ctrl・Alt・Windows つきの Enter，ほかのキーでは足さない
    [Theory]
    [InlineData(Key.Enter, ModifierKeys.None, true)]
    [InlineData(Key.ImeProcessed, ModifierKeys.None, false)]
    [InlineData(Key.ImeProcessed, ModifierKeys.Shift, false)]
    [InlineData(Key.Enter, ModifierKeys.Shift, false)]
    [InlineData(Key.Enter, ModifierKeys.Control, false)]
    [InlineData(Key.Enter, ModifierKeys.Alt, false)]
    [InlineData(Key.Enter, ModifierKeys.Windows, false)]
    [InlineData(Key.Enter, ModifierKeys.Control | ModifierKeys.Shift, false)]
    [InlineData(Key.Tab, ModifierKeys.None, false)]
    [InlineData(Key.Space, ModifierKeys.None, false)]
    [InlineData(Key.Escape, ModifierKeys.None, false)]
    [InlineData(Key.A, ModifierKeys.None, false)]
    [InlineData(Key.None, ModifierKeys.None, false)]
    public void IsAddPatternKey_DecidesByTheKeyAndTheModifiers(Key key, ModifierKeys modifiers, bool expected) =>
        Assert.Equal(expected, RecordingSectionView.IsAddPatternKey(key, modifiers));

    // 日本語入力が処理しているとき（変換を確定する Enter）は，Key が ImeProcessed になる．このときは足さず，キーを処理した（Handled）とも答えない（日本語入力へ任せる）
    [Fact]
    public void PatternInput_EnterWhileComposing_DoesNotAddThePattern() => RunInSta(() =>
    {
        var x = Build();
        x.View.PatternBox.Text = "ら";
        FlushBindings();

        var key = PressKeyWhileComposing(x.View.PatternBox, Key.Enter);

        Assert.False(key.Handled);
        Assert.False(x.Vm.IsBusy);
        Assert.Equal(0, x.Store.Updates);
        Assert.Equal("ら", x.Vm.PatternInput);
        Assert.Equal("ら", x.View.PatternBox.Text);
    });

    // 入力欄に KeyBinding は付けない（Windows の KeyBinding は，日本語入力が処理したキーでも，もとのキー（Enter）で照合するので，変換を確定する Enter で足してしまう）
    [Fact]
    public void PatternBox_HasNoKeyBinding() => RunInSta(() =>
    {
        var x = Build();

        Assert.Empty(x.View.PatternBox.InputBindings);
        Assert.Empty(x.View.InputBindings);
    });

    // 画面に裏側がまだ渡っていないとき（DataContext がない）は，Enter を押しても，何も起きない（処理したとも答えない）
    [Fact]
    public void PatternInput_EnterWithoutAViewModel_DoesNothing() => RunInSta(() =>
    {
        RequireNoModifierKeys();
        var view = new RecordingSectionView();
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load("Dark"));
        Layout(view, 800);

        var key = PressKey(view.PatternBox, Key.Enter);

        Assert.False(key.Handled);
    });

    // 保存している間は部品が押せなくなるが，押せるように戻ったとき，その前にフォーカスを持っていた部品へ，フォーカスを戻す
    // （入力欄で Enter を押して足したあと，続けて打てる．足せなかった入力のときも同じ）．保存している間は，戻さない
    [Theory]
    [InlineData("*Launcher*.exe")]
    [InlineData("UNINS*.EXE")]
    public void WhileSaving_FocusReturnsToThePatternBox(string input) => RunInSta(() =>
    {
        RequireNoModifierKeys();
        var x = Build();
        var focus = UseFakeFocus(x);
        focus.Focused = x.View.PatternBox;
        x.View.PatternBox.Text = input;
        FlushBindings();

        PressKey(x.View.PatternBox, Key.Enter);
        FlushBindings();
        FlushInput();

        Assert.True(x.Vm.IsBusy);
        Assert.False(x.View.PatternBox.IsEnabled);
        Assert.Empty(focus.Restored);

        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);
        FlushInput();

        Assert.True(x.View.PatternBox.IsEnabled);
        Assert.Same(x.View.PatternBox, Assert.Single(focus.Restored));
    });

    // ボタンを押して（Tab で行って Space を押しても同じ）保存したときも，そのボタンへフォーカスを戻す（ボタンは，保存のあとも，木の中に残る）
    [Fact]
    public void WhileSaving_FocusReturnsToTheButtonThatWasPressed() => RunInSta(() =>
    {
        var x = Build();
        var focus = UseFakeFocus(x);
        focus.Focused = x.View.AddWatchFolderButton;
        x.Dialogs.NextFolder = @"F:\Games";

        Click(x.View.AddWatchFolderButton);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);
        FlushInput();

        Assert.Equal([@"F:\Games"], x.Store.Settings.WatchFolders);
        Assert.Same(x.View.AddWatchFolderButton, Assert.Single(focus.Restored));
    });

    // 行の「削除」を押して，その行が消えたときは，フォーカスを戻さない（もう木の中にない部品へは，入れられない）
    [Fact]
    public void WhileSaving_RemovedRow_DoesNotGetTheFocusBack() => RunInSta(() =>
    {
        var x = Build(Settings(watch: [@"D:\Games", @"E:\Games"]));
        var focus = UseFakeFocus(x);
        var remove = RemoveButtons(x.View.WatchFolderList)[0];
        focus.Focused = remove;

        Click(remove);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);
        FlushInput();

        Assert.Equal([@"E:\Games"], x.Store.Settings.WatchFolders);
        Assert.Empty(focus.Restored);
    });

    // フォーカスが，この節の外にあるとき（別の所を選んでいた）に保存しても，何も戻さない
    [Fact]
    public void WhileSaving_FocusOutsideTheSection_IsNotTaken() => RunInSta(() =>
    {
        var x = Build();
        var focus = UseFakeFocus(x);
        focus.Focused = new Button();
        x.Dialogs.NextFolder = @"F:\Games";

        Click(x.View.AddWatchFolderButton);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);
        FlushInput();

        Assert.Equal([@"F:\Games"], x.Store.Settings.WatchFolders);
        Assert.Empty(focus.Restored);
    });

    // 「追加」を押しても足せる（入力欄に書いたものが，そのまま渡る）
    [Fact]
    public void AddPatternButton_Click_AddsThePattern() => RunInSta(() =>
    {
        var x = Build();
        x.View.PatternBox.Text = "a.exe";
        FlushBindings();

        Click(x.View.AddPatternButton);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);

        Assert.Equal("a.exe", x.Store.Settings.ExcludedExePatterns[^1]);
        Assert.Equal(string.Empty, x.Vm.PatternInput);
    });

    // 足せない理由は，入力欄の下に，「⚠ 」つきで，注意の色の文で出る（ないときは出ない）．入力を書き換えると消える．入力は残る．説明の文は，その下
    [Fact]
    public void PatternError_Shown_UnderTheInput() => RunInSta(() =>
    {
        var x = Build();
        var view = x.View;
        Assert.False(IsShown(view.PatternErrorText));

        Click(view.AddPatternButton);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(view, 800);

        var error = view.PatternErrorText;
        Assert.True(IsShown(error));
        Assert.Equal("⚠ " + Ja["viewer.settings.recording.pattern_empty"], error.Text);
        Assert.Equal("⚠ パターンを入力してください．", error.Text);
        Assert.Same(view.FindResource("DangerBrush"), error.Foreground);
        Assert.Equal(12, error.FontSize);
        var boxBottom = PositionOf(view.PatternBox, view).Y + view.PatternBox.ActualHeight;
        Assert.True(PositionOf(error, view).Y >= boxBottom, "理由が，入力欄より上にあります．");
        var hint = Assert.Single(Descendants<TextBlock>(view), text => text.Text == "* と ? が使えます．例: *Launcher*.exe");
        Assert.True(PositionOf(hint, view).Y >= PositionOf(error, view).Y + error.ActualHeight, "説明の文が，理由より上にあります．");

        // 入力を書き換えると，理由は消える
        view.PatternBox.Text = "a";
        Layout(view, 800);

        Assert.False(IsShown(error));
    });

    // 足せなかったときは，入力欄の文字が残る（もうあるパターン）
    [Fact]
    public void PatternError_Rejected_KeepsTheTextInTheBox() => RunInSta(() =>
    {
        var x = Build();
        x.View.PatternBox.Text = "UNINS*.EXE";
        FlushBindings();

        Click(x.View.AddPatternButton);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.Equal("UNINS*.EXE", x.View.PatternBox.Text);
        Assert.Equal("⚠ " + Ja["viewer.settings.recording.pattern_exists"], x.View.PatternErrorText.Text);
        Assert.True(IsShown(x.View.PatternErrorText));
    });

    // 保存している間は，この節の部品（ボタン，入力欄）を，すべて押せなくする．保存が終われば，押せるようになる
    [Fact]
    public void WhileSaving_TheControlsAreDisabled() => RunInSta(() =>
    {
        var x = Build(Settings(watch: [@"D:\Games"], excluded: [@"D:\Games\Old"]));
        using var gate = new ManualResetEventSlim();
        x.Store.Gate = gate;
        x.Dialogs.NextFolder = @"F:\Games";
        var buttons = Descendants<Button>(x.View).ToArray();
        Assert.True(buttons.Length >= 9, $"ボタンが少なすぎます（{buttons.Length}）．");
        Assert.All(buttons, button => Assert.True(button.IsEnabled));
        Assert.True(x.View.PatternBox.IsEnabled);

        Click(x.View.AddWatchFolderButton);
        FlushBindings();

        Assert.True(x.Vm.IsBusy);
        Assert.All(buttons, button => Assert.False(button.IsEnabled));
        Assert.False(x.View.PatternBox.IsEnabled);

        gate.Set();
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.Equal([@"D:\Games", @"F:\Games"], x.Store.Settings.WatchFolders);
        Assert.All(Descendants<Button>(x.View), button => Assert.True(button.IsEnabled));
        Assert.True(x.View.PatternBox.IsEnabled);
    });

    // 監視フォルダが 1 つもないときの文は，読めていて，1 つもないときだけ出る．説明の文の見た目．読む前は出さない．足したら消える
    [Fact]
    public void NoWatchFoldersNote_ShownOnlyWhenThereAreNone() => RunInSta(() =>
    {
        var notRead = Build(read: false);
        Assert.False(IsShown(notRead.View.NoWatchFoldersText));

        var x = Build();
        var note = x.View.NoWatchFoldersText;
        Assert.True(IsShown(note));
        Assert.Equal("監視フォルダがありません．フォルダに置いたゲームは記録されません（Steam のゲームは記録されます）．", note.Text);
        Assert.Same(x.View.FindResource("NoteText"), note.Style);

        x.Dialogs.NextFolder = @"D:\Games";
        Click(x.View.AddWatchFolderButton);
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        Layout(x.View, 800);

        Assert.False(IsShown(note));
    });

    // 部品の見た目は，共有の見た目（「追加」は主のボタン，ほかのボタンは操作の行のボタン，入力欄，枠，説明の文）
    [Fact]
    public void Controls_UseTheSharedStyles() => RunInSta(() =>
    {
        var x = Build();
        var view = x.View;

        Assert.Same(view.FindResource("PrimaryButton"), view.AddPatternButton.Style);
        Assert.Same(view.FindResource("BarButton"), view.AddWatchFolderButton.Style);
        Assert.Same(view.FindResource("BarButton"), view.AddExcludedFolderButton.Style);
        Assert.Same(view.FindResource("BarButton"), view.ResetPatternsButton.Style);
        Assert.Same(view.FindResource("InputBox"), view.PatternBox.Style);
        Assert.Same(view.FindResource("Pane"), view.FirstPane.Style);
        Assert.Same(view.FindResource("Pane"), view.SecondPane.Style);
        var hint = Assert.Single(Descendants<TextBlock>(view), text => text.Text == "* と ? が使えます．例: *Launcher*.exe");
        Assert.Same(view.FindResource("NoteText"), hint.Style);
        Assert.Equal("追加", view.AddPatternButton.Content);
        Assert.Equal("フォルダを追加…", view.AddWatchFolderButton.Content);
        Assert.Equal("フォルダを追加…", view.AddExcludedFolderButton.Content);
        Assert.Equal("初期値に戻す", view.ResetPatternsButton.Content);
        Assert.Contains(Descendants<TextBlock>(view), text => text.Text == "監視フォルダ");
        Assert.Contains(Descendants<TextBlock>(view), text => text.Text == "除外フォルダ");
        Assert.Contains(Descendants<TextBlock>(view), text => text.Text == "除外する exe");
    });

    // 設定の画面に，この節の裏側を並べると，この節の画面が出る（裏側の型に当てた画面）．4 つのテーマのそれぞれで，組み立てと並べ直し（2 列 → 1 列 → 2 列）で例外が出ない
    [Theory]
    [InlineData("Dark")]
    [InlineData("White")]
    [InlineData("MenheraPink")]
    [InlineData("Jirai")]
    public void SettingsView_WithTheRecordingSection_ShowsTheRecordingView(string themeResource) => RunInSta(() =>
    {
        var pump = PumpContext.Attach();
        var store = new FakeRecorderSettingsStore(Settings(watch: [@"D:\Games", @"E:\Games"], excluded: [@"D:\Games\Old"]))
        {
            Warnings = [NotFound(@"E:\Games")],
        };
        var vm = new RecordingSectionViewModel(store, new FakeSettingsDialogs(), Ja, Roots);
        pump.RunUntil(vm.RefreshAsync());
        var settings = new SettingsViewModel([new SettingsSection(SettingsViewModel.RecordingKey, Ja["viewer.settings.section.recording"], vm)]);
        var view = new SettingsView { DataContext = settings };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load(themeResource));

        Layout(view, 968);

        var section = Assert.Single(Descendants<RecordingSectionView>(view));
        Assert.Same(vm, section.DataContext);
        Assert.Equal("記録するもの", view.SectionTitle.Text);
        Assert.True(PositionOf(section.SecondPane, section).X > PositionOf(section.FirstPane, section).X);

        Layout(view, 700);
        Assert.Equal(PositionOf(section.FirstPane, section).X, PositionOf(section.SecondPane, section).X, 0.5);
        Assert.True(PositionOf(section.SecondPane, section).Y > PositionOf(section.FirstPane, section).Y);

        Layout(view, 968);
        Assert.True(PositionOf(section.SecondPane, section).X > PositionOf(section.FirstPane, section).X);
    });

    // 保存できなかった知らせは，設定の画面の枠の，節の名前の下に出る（この節の画面の中には，知らせの部品がない）
    [Fact]
    public void SettingsView_SaveFails_TellsInTheFrame() => RunInSta(() =>
    {
        var pump = PumpContext.Attach();
        var store = new FakeRecorderSettingsStore();
        var dialogs = new FakeSettingsDialogs { NextFolder = @"D:\Games" };
        var vm = new RecordingSectionViewModel(store, dialogs, Ja, Roots);
        pump.RunUntil(vm.RefreshAsync());
        var settings = new SettingsViewModel([new SettingsSection(SettingsViewModel.RecordingKey, "記録するもの", vm)]);
        var view = new SettingsView { DataContext = settings };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load("Dark"));
        Layout(view, 968);
        var section = Assert.Single(Descendants<RecordingSectionView>(view));
        Assert.False(IsShown(view.SectionMessage));
        store.FailNextUpdate = true;

        Click(section.AddWatchFolderButton);
        pump.RunUntil(() => !vm.IsBusy);
        Layout(view, 968);

        Assert.True(IsShown(view.SectionMessage));
        Assert.Equal("⚠ " + Ja["viewer.settings.save_failed"], view.SectionMessage.Text);
        Assert.DoesNotContain(
            Descendants<TextBlock>(section),
            text => text.Text.Contains(Ja["viewer.settings.save_failed"], StringComparison.Ordinal));
    });
}
