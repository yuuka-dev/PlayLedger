using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Day;
using YuukaDev.PlayLedger.Viewer.Declare;
using YuukaDev.PlayLedger.Viewer.Highlights;
using YuukaDev.PlayLedger.Viewer.Periods;
using YuukaDev.PlayLedger.Viewer.Settings;
using YuukaDev.PlayLedger.Viewer.Themes;
using static YuukaDev.PlayLedger.Viewer.Tests.VisualTree;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class MainWindowTests
{
    /// <summary>読み直しの知らせが呼ばれた回数を，知らせの種類ごとに別々に数える画面（何も出さない）．</summary>
    private sealed class CountingScreen : IRefreshable
    {
        /// <summary>読み直し（<see cref="RefreshAsync"/>）が呼ばれた回数．</summary>
        public int Refreshes { get; private set; }

        /// <summary>一定の間隔の知らせ（<see cref="TickAsync"/>）が呼ばれた回数．</summary>
        public int Ticks { get; private set; }

        /// <summary>ウィンドウが前に出たときの知らせ（<see cref="ActivatedAsync"/>）が呼ばれた回数．</summary>
        public int Activations { get; private set; }

        /// <summary>3 つの回数（読み直し，一定の間隔，前に出たとき）をまとめて返す．比べるときに使う．</summary>
        public (int Refreshes, int Ticks, int Activations) Counts => (Refreshes, Ticks, Activations);

        public Task RefreshAsync()
        {
            Refreshes++;
            return Task.CompletedTask;
        }

        public Task TickAsync()
        {
            Ticks++;
            return Task.CompletedTask;
        }

        public Task ActivatedAsync()
        {
            Activations++;
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// 「前に出た」（<see cref="Window.Activated"/>）を，ウィンドウを出さずに起こす．ウィンドウを出さずに前に出すことはできないので，
    /// <see cref="Window"/> が出来事を起こす入口（<c>protected virtual OnActivated(EventArgs)</c>）を呼ぶ．
    /// （<see cref="MainWindow"/> を継いだ型では代わりにできない．XAML の部品を，継いだ型のアセンブリから探してしまうため．）
    /// </summary>
    private static void RaiseActivated(Window window)
    {
        var method = typeof(Window).GetMethod("OnActivated", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(EventArgs)]);
        Assert.NotNull(method);
        method.Invoke(window, [EventArgs.Empty]);
    }

    /// <summary>
    /// 条件がそろうまで，このスレッドのディスパッチャを回して待つ（本物のタイマーが刻むのを待つため）．上限は 10 秒．
    /// 本物の composer と組み合わせたテスト（<see cref="ViewerComposerTests"/>）も使う．
    /// </summary>
    internal static void PumpUntil(Func<bool> condition)
    {
        var frame = new DispatcherFrame();
        var elapsed = Stopwatch.StartNew();

        // 条件を 5 ミリ秒ごとに見て，そろったか，上限が来たら回すのをやめる（このコンストラクタで作ったタイマーは，作ってすぐ動く）．
        var watcher = new DispatcherTimer(
            TimeSpan.FromMilliseconds(5),
            DispatcherPriority.Normal,
            (_, _) =>
            {
                if (condition() || elapsed.Elapsed > TimeSpan.FromSeconds(10))
                {
                    frame.Continue = false;
                }
            },
            Dispatcher.CurrentDispatcher);

        Dispatcher.PushFrame(frame);
        watcher.Stop();
    }

    /// <summary>日の画面の裏側．読み元は何も返さない（データベースがない）．画面の枠を確かめるためだけに使う．</summary>
    private static DayViewModel SampleDayViewModel()
    {
        var text = Localizer.Load(Languages.Japanese);
        return new DayViewModel(new FakeDayReportSource(), new DisplayFormat(text), text, TimeProvider.System, TimeZoneInfo.Utc);
    }

    /// <summary>週・月の画面の裏側．読み元は何も返さない（データベースがない）．画面の枠を確かめるためだけに使う．</summary>
    private static PeriodViewModel SamplePeriodViewModel()
    {
        var text = Localizer.Load(Languages.Japanese);
        return new PeriodViewModel(
            new FakePeriodReportSource(), new DisplayFormat(text), text, TimeProvider.System, TimeZoneInfo.Utc, _ => { });
    }

    /// <summary>年間ハイライトの画面の裏側．読み元は何も返さない（データベースがない）．画面の枠を確かめるためだけに使う．</summary>
    private static HighlightViewModel SampleHighlightViewModel()
    {
        var text = Localizer.Load(Languages.Japanese);
        return new HighlightViewModel(
            new FakeHighlightReportSource(), new DisplayFormat(text), text, TimeProvider.System, TimeZoneInfo.Utc, _ => { });
    }

    /// <summary>「日」と「設定」の 2 つ．呼ぶたびに，新しい画面の裏側で作る．設定の節の中身は，何も出さない．</summary>
    private static ScreenEntry[] SampleScreens() =>
    [
        new ScreenEntry("日", SampleDayViewModel()),
        new ScreenEntry("設定", new SettingsViewModel([new SettingsSection(SettingsViewModel.DisplayKey, "表示", new object())])),
    ];

    /// <summary>論理の木をたどって，指定した型の部品をすべて返す（木の順）．</summary>
    private static IEnumerable<T> LogicalDescendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            // 中身が画面の裏側（部品ではないもの）のときもある．
            if (child is not DependencyObject element)
            {
                continue;
            }

            if (element is T match)
            {
                yield return match;
            }

            foreach (var descendant in LogicalDescendants<T>(element))
            {
                yield return descendant;
            }
        }
    }

    /// <summary>「表示された」ことにする．ウィンドウを出さずに，Loaded を起こす．</summary>
    private static void RaiseLoaded(Window window) => window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));

    // ウィンドウを作るだけ（出さない）．XAML の誤りは，ここで例外になる
    [Fact]
    public void Constructor_SetsTheFontTheSizeAndTheNavigation() => Sta.Run(() =>
    {
        var shell = new ShellViewModel([new ScreenEntry("日", SampleDayViewModel())]);
        var window = new MainWindow(shell);
        FlushBindings();

        Assert.Equal("PlayLedger", window.Title);
        Assert.Equal("Meiryo UI", window.FontFamily.Source);
        Assert.Equal(13, window.FontSize);
        Assert.Equal((1100.0, 720.0, 860.0, 520.0), (window.Width, window.Height, window.MinWidth, window.MinHeight));
        Assert.Same(shell, window.DataContext);
        var navigation = Assert.Single(LogicalDescendants<ListBox>(window));
        Assert.Single(navigation.Items);
        Assert.NotNull(window.TryFindResource(new DataTemplateKey(typeof(DayViewModel))));   // 日の画面を当てる決まりがある
    });

    // 組み立てて並べると，左に「PlayLedger」と並んだ画面の名前（選んだものは太字と背景つき），右に日の画面が出る．色は，テーマの名前で引かれる
    [Fact]
    public void Layout_WithTheDayScreen_ShowsTheNavigationAndTheDayView() => Sta.Run(() =>
    {
        var day = SampleDayViewModel();
        var shell = new ShellViewModel([new ScreenEntry("日", day), new ScreenEntry("週・月", new object())]);
        var window = new MainWindow(shell);
        var theme = ThemeLoader.Load(ThemeLoader.Dark);
        window.Resources.MergedDictionaries.Add(theme);

        var root = LayoutOf(window);

        // 右: 日の画面．画面の裏側が渡っていて，ナビの右の領域いっぱいに広がる（広がらないと，行が多いときのスクロールが効かない）
        var dayView = Assert.Single(Descendants<DayView>(root));
        Assert.Same(day, dayView.DataContext);
        Assert.Equal((1100.0 - 132.0, 720.0), (dayView.ActualWidth, dayView.ActualHeight));

        // 左: 上に名前，下に画面の名前．最初の「日」が選ばれている
        Assert.Contains(Descendants<TextBlock>(root), t => t.Text == "PlayLedger");
        var navigation = Assert.Single(LogicalDescendants<ListBox>(window));
        Assert.Same(shell.Selected, navigation.SelectedItem);
        var items = new[] { 0, 1 }.Select(i => Assert.IsType<ListBoxItem>(navigation.ItemContainerGenerator.ContainerFromIndex(i))).ToArray();
        Assert.Equal(["日", "週・月"], items.Select(item => Assert.Single(Descendants<TextBlock>(item)).Text));
        Assert.Equal([true, false], items.Select(item => item.IsSelected));

        // 選んだ項目は，背景が「ナビの選択中」で太字．選んでいない項目は，背景なしで太字ではない．どちらも文字は「文字（弱）」
        Assert.Same(theme["NavSelectedBrush"], Assert.Single(Descendants<Border>(items[0])).Background);
        Assert.Equal(FontWeights.Bold, items[0].FontWeight);
        Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(Assert.Single(Descendants<Border>(items[1])).Background).Color);
        Assert.Equal(FontWeights.Normal, items[1].FontWeight);
        Assert.All(items, item => Assert.Same(theme["Ink2Brush"], item.Foreground));

        // 色: ウィンドウの背景と文字，ナビの背景，画面の中身の背景
        Assert.Same(theme["PlaneBrush"], window.Background);
        Assert.Same(theme["InkBrush"], window.Foreground);
        var navigationBorder = Assert.Single(Descendants<Border>(root), b => ReferenceEquals(b.Background, theme["NavBackgroundBrush"]));
        Assert.Single(Descendants<Border>(root), b => ReferenceEquals(b.Background, theme["SurfaceBrush"]));

        // 幅: ナビは 132
        Assert.Equal(132, navigationBorder.ActualWidth);
    });

    // 設定の画面を選ぶと，右の中身に設定の画面が出る（設定の裏側に当てた画面）．ナビの右の領域いっぱいに広がり，日の画面は出ない
    [Fact]
    public void Layout_WithTheSettingsScreen_ShowsTheSettingsView() => Sta.Run(() =>
    {
        var settings = new SettingsViewModel([new SettingsSection(SettingsViewModel.DisplayKey, "表示", new object())]);
        var shell = new ShellViewModel([new ScreenEntry("日", SampleDayViewModel()), new ScreenEntry("設定", settings)]);
        shell.Selected = shell.Screens[1];
        var window = new MainWindow(shell);
        window.Resources.MergedDictionaries.Add(ThemeLoader.Load(ThemeLoader.Dark));

        var root = LayoutOf(window);

        Assert.NotNull(window.TryFindResource(new DataTemplateKey(typeof(SettingsViewModel))));   // 設定の画面を当てる決まりがある
        var settingsView = Assert.Single(Descendants<SettingsView>(root));
        Assert.Same(settings, settingsView.DataContext);
        Assert.Equal((1100.0 - 132.0, 720.0), (settingsView.ActualWidth, settingsView.ActualHeight));
        Assert.Empty(Descendants<DayView>(root));
    });

    // 週・月の画面を選ぶと，右の中身に週・月の画面が出る（週・月の裏側に当てた画面）．ナビの右の領域いっぱいに広がり，日の画面は出ない
    [Fact]
    public void Layout_WithThePeriodScreen_ShowsThePeriodView() => Sta.Run(() =>
    {
        using var errors = new BindingErrorWatch();
        var period = SamplePeriodViewModel();
        var shell = new ShellViewModel([new ScreenEntry("日", SampleDayViewModel()), new ScreenEntry("週・月", period)]);
        shell.Selected = shell.Screens[1];
        var window = new MainWindow(shell);
        window.Resources.MergedDictionaries.Add(ThemeLoader.Load(ThemeLoader.Dark));

        var root = LayoutOf(window);

        Assert.NotNull(window.TryFindResource(new DataTemplateKey(typeof(PeriodViewModel))));   // 週・月の画面を当てる決まりがある
        var periodView = Assert.Single(Descendants<PeriodView>(root));
        Assert.Same(period, periodView.DataContext);
        Assert.Equal((1100.0 - 132.0, 720.0), (periodView.ActualWidth, periodView.ActualHeight));
        Assert.Empty(Descendants<DayView>(root));
        Assert.Empty(errors.Messages);
    });

    // 年間ハイライトの画面を選ぶと，右の中身に年間ハイライトの画面が出る．ナビの右の領域いっぱいに広がり，日の画面は出ない
    [Fact]
    public void Layout_WithTheHighlightScreen_ShowsTheHighlightView() => Sta.Run(() =>
    {
        using var errors = new BindingErrorWatch();
        var highlight = SampleHighlightViewModel();
        var shell = new ShellViewModel([new ScreenEntry("日", SampleDayViewModel()), new ScreenEntry("年間ハイライト", highlight)]);
        shell.Selected = shell.Screens[1];
        var window = new MainWindow(shell);
        window.Resources.MergedDictionaries.Add(ThemeLoader.Load(ThemeLoader.Dark));

        var root = LayoutOf(window);

        Assert.NotNull(window.TryFindResource(new DataTemplateKey(typeof(HighlightViewModel))));   // 年間ハイライトを当てる決まりがある
        var highlightView = Assert.Single(Descendants<HighlightView>(root));
        Assert.Same(highlight, highlightView.DataContext);
        Assert.Equal((1100.0 - 132.0, 720.0), (highlightView.ActualWidth, highlightView.ActualHeight));
        Assert.Empty(Descendants<DayView>(root));
        Assert.Empty(errors.Messages);
    });

    // ナビで別の画面を選ぶと，選んでいる画面が変わり，右の中身も入れ替わる
    [Fact]
    public void Navigation_ChoosingAnotherScreen_ChangesTheSelectedScreenAndTheContent() => Sta.Run(() =>
    {
        var second = new ScreenEntry("週・月", new object());
        var shell = new ShellViewModel([new ScreenEntry("日", SampleDayViewModel()), second]);
        var window = new MainWindow(shell);
        var root = LayoutOf(window);
        Assert.Single(Descendants<DayView>(root));
        var navigation = Assert.Single(LogicalDescendants<ListBox>(window));

        navigation.SelectedItem = second;
        LayoutOf(window);

        Assert.Same(second, shell.Selected);
        Assert.Empty(Descendants<DayView>(root));
    });

    // 項目を Ctrl を押しながらクリックすると，選んでいた項目の選択が外れる．そのときも，選んでいた画面を選び直す（ナビの見た目は選んだままで，画面は空にならない）
    [Fact]
    public void Navigation_SelectionCleared_SelectsTheScreenAgain() => Sta.Run(() =>
    {
        var first = new ScreenEntry("日", new object());
        var shell = new ShellViewModel([first]);
        var window = new MainWindow(shell);
        var navigation = Assert.Single(LogicalDescendants<ListBox>(window));
        LayoutOf(window);
        var item = Assert.IsType<ListBoxItem>(navigation.ItemContainerGenerator.ContainerFromIndex(0));
        Assert.True(item.IsSelected);

        // Ctrl を押しながらのクリックは，項目の IsSelected を false にする（ListBox の中のクリックの処理と同じ経路）
        item.SetCurrentValue(ListBoxItem.IsSelectedProperty, false);

        Assert.True(item.IsSelected);
        Assert.Equal(0, navigation.SelectedIndex);
        Assert.Same(first, shell.Selected);
    });

    // 表示されたとき，選んでいる画面の RefreshAsync だけを 1 回呼ぶ（TickAsync や ActivatedAsync は呼ばない）．表示される前は何も呼ばない
    [Fact]
    public void Loaded_RefreshesOnlyTheSelectedScreenOnce() => Sta.Run(() =>
    {
        var first = new CountingScreen();
        var second = new CountingScreen();
        var window = new MainWindow(new ShellViewModel([new ScreenEntry("日", first), new ScreenEntry("週・月", second)]));
        Assert.Equal((0, 0, 0), first.Counts);

        RaiseLoaded(window);

        Assert.Equal((1, 0, 0), first.Counts);
        Assert.Equal((0, 0, 0), second.Counts);
    });

    // タイマーの間隔は ViewerDefaults.RefreshInterval．表示される前は止まっていて，表示されたら動き，閉じたら止まる
    [Fact]
    public void Timer_FollowsTheWindowFromLoadedToClosedWithTheDefaultInterval() => Sta.Run(() =>
    {
        var window = new MainWindow(new ShellViewModel([new ScreenEntry("日", new CountingScreen())]));
        Assert.Equal(ViewerDefaults.RefreshInterval, window.RefreshTimer.Interval);
        Assert.False(window.RefreshTimer.IsEnabled);

        RaiseLoaded(window);
        Assert.True(window.RefreshTimer.IsEnabled);
        Assert.Equal(ViewerDefaults.RefreshInterval, window.RefreshTimer.Interval);

        window.Close();
        Assert.False(window.RefreshTimer.IsEnabled);
    });

    // タイマーが刻んだとき，選んでいる画面の TickAsync だけを呼ぶ（RefreshAsync や ActivatedAsync は呼ばない）．
    // 前の日を見ている間は 5 秒ごとには読まない，という決まりは，TickAsync の側が守る．ここでは，タイマーの刻みが TickAsync につながっていることを，本物のタイマーで確かめる
    [Fact]
    public void TimerTick_CallsOnlyTickAsyncOfTheSelectedScreen() => Sta.Run(() =>
    {
        var first = new CountingScreen();
        var second = new CountingScreen();
        var window = new MainWindow(new ShellViewModel([new ScreenEntry("日", first), new ScreenEntry("週・月", second)]));
        RaiseLoaded(window);
        Assert.Equal((1, 0, 0), first.Counts);

        // 本物のタイマーを刻ませる．間隔は短くして，ディスパッチャを回して待つ．
        window.RefreshTimer.Interval = TimeSpan.FromMilliseconds(1);
        PumpUntil(() => first.Ticks > 0);

        Assert.True(first.Ticks > 0);
        Assert.Equal(1, first.Refreshes);
        Assert.Equal(0, first.Activations);
        Assert.Equal((0, 0, 0), second.Counts);
        window.Close();
    });

    // ウィンドウが前に出たとき，選んでいる画面の ActivatedAsync だけを呼ぶ（RefreshAsync や TickAsync は呼ばない）．表示される前は呼ばない
    [Fact]
    public void Activated_CallsOnlyActivatedAsyncOfTheSelectedScreen() => Sta.Run(() =>
    {
        var first = new CountingScreen();
        var second = new CountingScreen();
        var window = new MainWindow(new ShellViewModel([new ScreenEntry("日", first), new ScreenEntry("週・月", second)]));

        RaiseActivated(window);
        Assert.Equal((0, 0, 0), first.Counts);

        RaiseLoaded(window);
        RaiseActivated(window);

        Assert.Equal((1, 0, 1), first.Counts);      // 読み直しの 1 回は，表示されたときのもの
        Assert.Equal((0, 0, 0), second.Counts);
    });

    // 閉じたあとは，前に出ても呼ばない
    [Fact]
    public void Closed_StopsNotifyingWhenTheWindowIsActivated() => Sta.Run(() =>
    {
        var screen = new CountingScreen();
        var window = new MainWindow(new ShellViewModel([new ScreenEntry("日", screen)]));
        RaiseLoaded(window);

        window.Close();
        RaiseActivated(window);

        Assert.Equal((1, 0, 0), screen.Counts);
    });

    // 表示されたあとで選ぶ画面が変わると，新しく選んだ画面を読み直す
    [Fact]
    public void Selected_ChangedAfterLoaded_RefreshesTheNewScreen() => Sta.Run(() =>
    {
        var first = new CountingScreen();
        var second = new CountingScreen();
        var secondEntry = new ScreenEntry("週・月", second);
        var shell = new ShellViewModel([new ScreenEntry("日", first), secondEntry]);
        var window = new MainWindow(shell);
        RaiseLoaded(window);

        shell.Selected = secondEntry;

        Assert.Equal(1, first.Refreshes);
        Assert.Equal(1, second.Refreshes);
    });

    // 画面の並びを入れ替えると，ナビと中身が新しい画面になり，新しい画面が 1 回読み直される．古い画面には，もう知らせが届かない
    [Fact]
    public void Replace_AfterLoaded_ShowsAndFollowsOnlyTheNewScreens() => Sta.Run(() =>
    {
        var oldScreen = new CountingScreen();
        var newScreen = new CountingScreen();
        var shell = new ShellViewModel([new ScreenEntry("日", new object()), new ScreenEntry("設定", oldScreen)]);
        shell.Selected = shell.Screens[1];
        var window = new MainWindow(shell);
        RaiseLoaded(window);
        LayoutOf(window);
        var replaced = new ScreenEntry("Settings", newScreen);

        shell.Replace([new ScreenEntry("Day", new object()), replaced], selectedIndex: 1);
        LayoutOf(window);
        RaiseActivated(window);

        var navigation = Assert.Single(LogicalDescendants<ListBox>(window));
        Assert.Equal(["Day", "Settings"], navigation.Items.Cast<ScreenEntry>().Select(screen => screen.Title));
        Assert.Same(replaced, navigation.SelectedItem);
        Assert.Same(replaced, shell.Selected);
        Assert.Equal((1, 0, 1), newScreen.Counts);   // 入れ替えの読み直し 1 回と，前に出たときの 1 回
        Assert.Equal((1, 0, 0), oldScreen.Counts);   // 最初の読み直しだけ．入れ替えのあとは届かない
    });

    // 画面の並びを入れ替えると，ナビは，新しい並びの中の，選んでいる画面の項目を選ぶ（選択の位置と，項目の選択まで合う．選択が空にならない）
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    public void Replace_AfterLoaded_SelectsTheNavigationItemOfTheNewSelectedScreen(int before, int after) => Sta.Run(() =>
    {
        var shell = new ShellViewModel([new ScreenEntry("日", new object()), new ScreenEntry("設定", new object())]);
        shell.Selected = shell.Screens[before];
        var window = new MainWindow(shell);
        RaiseLoaded(window);
        LayoutOf(window);

        shell.Replace([new ScreenEntry("Day", new object()), new ScreenEntry("Settings", new object())], after);
        LayoutOf(window);

        var navigation = Assert.Single(LogicalDescendants<ListBox>(window));
        Assert.Equal(after, navigation.SelectedIndex);
        Assert.Same(shell.Selected, navigation.SelectedItem);
        var items = new[] { 0, 1 }.Select(i => Assert.IsType<ListBoxItem>(navigation.ItemContainerGenerator.ContainerFromIndex(i))).ToArray();
        Assert.Equal([after == 0, after == 1], items.Select(item => item.IsSelected));
    });

    // 画面の並びを入れ替えると，同じ種類の画面（日 → 日，設定 → 設定）でも，画面の部品は新しく作り直される
    // （部品を使い回すと，XAML に直接書いた文言が，前の言語のまま残る）．入れ替えずに並べ直しただけでは，作り直さない
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Replace_WithTheSameKindOfScreens_RecreatesTheViewOnlyWhenReplaced(int selected) => Sta.Run(() =>
    {
        var shell = new ShellViewModel(SampleScreens());
        shell.Selected = shell.Screens[selected];
        var window = new MainWindow(shell);
        window.Resources.MergedDictionaries.Add(ThemeLoader.Load(ThemeLoader.Dark));
        var root = LayoutOf(window);
        FrameworkElement CurrentView() =>
            selected == 0 ? Assert.Single(Descendants<DayView>(root)) : Assert.Single(Descendants<SettingsView>(root));
        var before = CurrentView();

        LayoutOf(window);

        Assert.Same(before, CurrentView());

        var replacement = SampleScreens();
        shell.Replace(replacement, selected);
        LayoutOf(window);

        var after = CurrentView();
        Assert.NotSame(before, after);
        Assert.Same(replacement[selected].ViewModel, after.DataContext);
    });

    // 画面の裏側に当てる DataTemplate は，どれも x:Shared="False"（探すたびに新しいものができる）．
    // 画面を足すときに付け忘れると，その画面だけ，並びを入れ替えても部品が使い回される
    [Fact]
    public void ScreenTemplates_AreAllNotShared() => Sta.Run(() =>
    {
        var window = new MainWindow(new ShellViewModel([new ScreenEntry("日", SampleDayViewModel())]));

        var keys = window.Resources.Keys.OfType<DataTemplateKey>().ToArray();

        Assert.NotEmpty(keys);
        Assert.All(keys, key => Assert.NotSame(window.Resources[key], window.Resources[key]));
    });

    /// <summary>
    /// ナビの下のボタンの裏側．止める役は動いていて，監視フォルダのゲームを 1 本選んである（窓口と窓は代役．本物には触らない）．
    /// </summary>
    private static (DeclareButtonViewModel Vm, FakeLockStore Store, FakeLockControl Control) SampleDeclare()
    {
        var text = Localizer.Load(Languages.Japanese);
        var store = new FakeLockStore
        {
            Settings = LockSettings.Empty("Tokyo Standard Time") with { DeclaredGames = [new GameKey(GameKind.Folder, "Foo")] },
        };
        var control = new FakeLockControl { Running = true };
        var vm = new DeclareButtonViewModel(
            store, control, new FakeDeclareDialog(), text, new DisplayFormat(text), TimeProvider.System);
        return (vm, store, control);
    }

    /// <summary>ナビの下の枠（宣言のボタンと，直前の結果）．</summary>
    private static FrameworkElement DeclarePanelOf(MainWindow window) =>
        Assert.IsAssignableFrom<FrameworkElement>(window.FindName("DeclarePanel"));

    // 宣言の裏側があれば，ナビの下（画面の名前より下）にボタンが出る．読み直す前は押せず，押せる状態になれば押せる．理由は，押せないときもツールチップで読める
    [Fact]
    public void Nav_ShowsDeclareButton_WhenShellHasDeclare() => Sta.Run(() =>
    {
        using var errors = new BindingErrorWatch();
        // 読み直しの続き（ボタンを押せるようにする知らせ）も，このスレッドのディスパッチャで動かす（製品と同じ）．
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        void Refresh(DeclareButtonViewModel vm)
        {
            var refresh = vm.RefreshAsync();
            PumpUntil(() => refresh.IsCompleted);
        }

        var (declare, _, control) = SampleDeclare();
        control.Running = false;
        var shell = new ShellViewModel([new ScreenEntry("日", new object())], declare);
        var window = new MainWindow(shell);
        window.Resources.MergedDictionaries.Add(ThemeLoader.Load(ThemeLoader.Dark));
        Refresh(declare);

        var root = LayoutOf(window);

        var panel = DeclarePanelOf(window);
        Assert.Equal(Visibility.Visible, panel.Visibility);
        var button = Assert.Single(Descendants<Button>(panel));
        Assert.Same(declare.DeclareCommand, button.Command);
        Assert.Equal("今日は出発する", Assert.Single(Descendants<TextBlock>(button)).Text);
        Assert.False(button.IsEnabled);
        Assert.Equal("出発ロックが動いていません（設定 → 出発ロック）．", button.ToolTip);
        Assert.True(ToolTipService.GetShowOnDisabled(button));
        var navigation = Assert.Single(LogicalDescendants<ListBox>(window));
        Assert.True(panel.TranslatePoint(new Point(0, 0), root).Y > 600, "ボタンが，ナビのいちばん下にありません．");
        Assert.True(panel.ActualWidth <= 132);
        Assert.True(navigation.ActualHeight > 0);

        control.Running = true;
        Refresh(declare);
        LayoutOf(window);

        Assert.True(button.IsEnabled);
        Assert.Null(button.ToolTip);
        Assert.Empty(errors.Messages);
    });

    // 宣言の裏側がなければ（--database を付けた起動），ボタンも結果も出さない
    [Fact]
    public void Nav_HidesDeclareButton_WhenNull() => Sta.Run(() =>
    {
        using var errors = new BindingErrorWatch();
        var window = new MainWindow(new ShellViewModel([new ScreenEntry("日", new object())]));
        window.Resources.MergedDictionaries.Add(ThemeLoader.Load(ThemeLoader.Dark));

        LayoutOf(window);

        var panel = DeclarePanelOf(window);
        Assert.Equal(Visibility.Collapsed, panel.Visibility);
        Assert.Equal(0, panel.ActualHeight);
        Assert.Empty(errors.Messages);
    });

    // 表示されたときと，タイマーが刻むたびに，選んでいる画面に加えて，ボタンも読み直す
    [Fact]
    public void Tick_RefreshesDeclareButton() => Sta.Run(() =>
    {
        // 読み直しの続き（await のあと）も，このスレッドのディスパッチャで動かす（製品と同じ）．
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var (declare, _, control) = SampleDeclare();
        var screen = new CountingScreen();
        var window = new MainWindow(new ShellViewModel([new ScreenEntry("日", screen)], declare));

        RaiseLoaded(window);
        PumpUntil(() => declare.CanDeclare);
        Assert.True(declare.CanDeclare);

        control.Running = false;
        window.RefreshTimer.Interval = TimeSpan.FromMilliseconds(1);
        PumpUntil(() => !declare.CanDeclare);

        Assert.False(declare.CanDeclare);
        Assert.True(screen.Ticks > 0);
        window.Close();
    });

    // ウィンドウが前に出たときも，ボタンを読み直す
    [Fact]
    public void Activated_RefreshesDeclareButton() => Sta.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var (declare, _, control) = SampleDeclare();
        var window = new MainWindow(new ShellViewModel([new ScreenEntry("日", new object())], declare));
        RaiseLoaded(window);
        PumpUntil(() => declare.CanDeclare);

        control.Running = false;
        RaiseActivated(window);
        PumpUntil(() => !declare.CanDeclare);

        Assert.False(declare.CanDeclare);
        window.Close();
    });

    // 画面を作り直してボタンの裏側が替わったら，新しい裏側を，すぐ読み直す（次のタイマーまで，押せないままにしない）
    [Fact]
    public void Replace_AfterLoaded_RefreshesTheNewDeclareButton() => Sta.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var shell = new ShellViewModel([new ScreenEntry("日", new object())]);
        var window = new MainWindow(shell);
        RaiseLoaded(window);
        var (declare, _, _) = SampleDeclare();

        shell.Replace([new ScreenEntry("Day", new object())], 0, declare);
        PumpUntil(() => declare.CanDeclare);

        Assert.Same(declare, shell.Declare);
        Assert.True(declare.CanDeclare);
        shell.Replace([new ScreenEntry("Day", new object())], 0);
        Assert.Null(shell.Declare);
        window.Close();
    });

    // 閉じたあとは，選ぶ画面が変わっても読み直さない
    [Fact]
    public void Closed_StopsFollowingTheSelectedScreen() => Sta.Run(() =>
    {
        var second = new CountingScreen();
        var secondEntry = new ScreenEntry("週・月", second);
        var shell = new ShellViewModel([new ScreenEntry("日", new CountingScreen()), secondEntry]);
        var window = new MainWindow(shell);
        RaiseLoaded(window);

        window.Close();
        shell.Selected = secondEntry;

        Assert.Equal(0, second.Refreshes);
    });

    // 最小化していたウィンドウは，元の大きさに戻る．最前面の指定は残らない
    [Fact]
    public void BringToFront_Minimized_RestoresTheWindowAndLeavesTopmostOff() => Sta.Run(() =>
    {
        var window = new MainWindow(new ShellViewModel([new ScreenEntry("日", new object())])) { WindowState = WindowState.Minimized };

        window.BringToFront();

        Assert.Equal(WindowState.Normal, window.WindowState);
        Assert.False(window.Topmost);
    });
}
