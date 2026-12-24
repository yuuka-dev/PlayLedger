using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Day;
using YuukaDev.PlayLedger.Viewer.Localization;
using YuukaDev.PlayLedger.Viewer.Settings;
using YuukaDev.PlayLedger.Viewer.Themes;
using static YuukaDev.PlayLedger.Viewer.Tests.VisualTree;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class ViewerComposerTests
{
    /// <summary>保存の代役．いつも保存できたことにして，呼ばれた内容を覚える．保存は，別のスレッドから呼ばれる．</summary>
    private sealed class OkStore : IDisplaySettingsStore
    {
        private readonly List<string> _saved = [];

        /// <summary>保存が呼ばれた内容（<c>language:en</c>，<c>theme:white</c> の形）．呼ばれた順．</summary>
        public IReadOnlyList<string> Saved
        {
            get
            {
                lock (_saved)
                {
                    return [.. _saved];
                }
            }
        }

        public bool TrySaveLanguage(string languageId) => Remember($"language:{languageId}");

        public bool TrySaveTheme(string themeId) => Remember($"theme:{themeId}");

        private bool Remember(string saved)
        {
            lock (_saved)
            {
                _saved.Add(saved);
            }

            return true;
        }
    }

    private sealed record Harness(ViewerComposer Composer, ResourceDictionary Resources, List<Localizer> CurrentTexts);

    private static Harness Make(string language = "ja", string theme = "dark")
    {
        var resources = new ResourceDictionary();
        var texts = new List<Localizer>();
        var composer = new ViewerComposer(
            resources, texts.Add, new FakeDayReportSource(), new OkStore(), TimeProvider.System, TimeZoneInfo.Utc,
            Localizer.Load(language), ThemeLoader.Find(theme));
        return new Harness(composer, resources, texts);
    }

    private static Color ColorOf(ResourceDictionary resources, string key) => ((SolidColorBrush)resources[key]).Color;

    private static Color DesignColor(string themeResource, string key) => ((SolidColorBrush)ThemeLoader.Load(themeResource)[key]).Color;

    // 最初に，「日」と「設定」を，渡された言語で並べ，渡されたテーマの色を入れ，XAML が引く文言を入れる
    [Fact]
    public void Constructor_BuildsTheScreensInTheLanguageAndLoadsTheTheme() => Sta.Run(() =>
    {
        var x = Make("en", "white");

        Assert.Equal(["Day", "Settings"], x.Composer.Shell.Screens.Select(screen => screen.Title));
        Assert.IsType<DayViewModel>(x.Composer.Shell.Screens[0].ViewModel);
        var settings = Assert.IsType<SettingsViewModel>(x.Composer.Shell.Screens[1].ViewModel);
        Assert.Equal([SettingsViewModel.DisplayKey], settings.Sections.Select(section => section.Key));
        Assert.IsType<DisplaySectionViewModel>(settings.Sections[0].ViewModel);
        Assert.Equal(("en", "white"), (x.Composer.LanguageId, x.Composer.ThemeId));
        Assert.Equal(DesignColor("White", "SurfaceBrush"), ColorOf(x.Resources, "SurfaceBrush"));
        Assert.Equal("en", Assert.Single(x.CurrentTexts).LanguageId);
    });

    // 言語を替えると，XAML が引く文言を入れ替えてから，画面を，新しい言語で作り直す
    [Fact]
    public void ApplyLanguage_RebuildsTheScreensInTheNewLanguage() => Sta.Run(() =>
    {
        var x = Make();
        var before = x.Composer.Shell.Screens.Select(screen => screen.ViewModel).ToArray();

        x.Composer.ApplyLanguage("ja-kansai");

        var kansai = Localizer.Load("ja-kansai");
        Assert.Equal([kansai["viewer.nav.day"], kansai["viewer.nav.settings"]], x.Composer.Shell.Screens.Select(screen => screen.Title));
        Assert.Equal("ja-kansai", x.Composer.LanguageId);
        Assert.Equal(["ja", "ja-kansai"], x.CurrentTexts.Select(text => text.LanguageId));
        Assert.All(x.Composer.Shell.Screens, screen => Assert.DoesNotContain(screen.ViewModel, before));
    });

    // 作り直しても，選んでいる画面，設定で見ている節，日の画面で見ている日は，そのまま
    [Fact]
    public void ApplyLanguage_KeepsTheSelectedScreenTheSectionAndTheDay() => Sta.Run(() =>
    {
        var x = Make();
        var shell = x.Composer.Shell;
        var day = Assert.IsType<DayViewModel>(shell.Screens[0].ViewModel);
        // 前の日へ移る．待つのは，このスレッドの外で行う（このスレッドで続きを待つと，止まることがあるため）．
        Task.Run(day.GoPreviousAsync).GetAwaiter().GetResult();
        var state = day.State;
        Assert.False(state.IsFollowingToday);
        shell.Selected = shell.Screens[1];

        x.Composer.ApplyLanguage("en");

        Assert.Equal(1, shell.SelectedIndex);
        Assert.Equal(state, Assert.IsType<DayViewModel>(shell.Screens[0].ViewModel).State);
        Assert.Equal(SettingsViewModel.DisplayKey, Assert.IsType<SettingsViewModel>(shell.Screens[1].ViewModel).Selected.Key);
    });

    // テーマを替えると，色の一覧を差し替えて（前の一覧は残さない），画面を作り直す
    [Fact]
    public void ApplyTheme_SwapsTheColorsAndRebuildsTheScreens() => Sta.Run(() =>
    {
        var x = Make();
        var before = x.Composer.Shell.Screens.Select(screen => screen.ViewModel).ToArray();
        Assert.Equal(DesignColor("Dark", "SurfaceBrush"), ColorOf(x.Resources, "SurfaceBrush"));

        x.Composer.ApplyTheme("menhera-pink");

        Assert.Equal("menhera-pink", x.Composer.ThemeId);
        Assert.Equal(DesignColor("MenheraPink", "SurfaceBrush"), ColorOf(x.Resources, "SurfaceBrush"));
        Assert.Equal(DesignColor("MenheraPink", "Series2Brush"), ColorOf(x.Resources, "Series2Brush"));
        Assert.Single(x.Resources.MergedDictionaries);
        Assert.All(x.Composer.Shell.Screens, screen => Assert.DoesNotContain(screen.ViewModel, before));
    });

    // 知らない ID は，既定（日本語，ダーク）として効かせる
    [Fact]
    public void Apply_UnknownId_FallsBackToTheDefault() => Sta.Run(() =>
    {
        var x = Make("en", "white");

        x.Composer.ApplyLanguage("no-such-language");
        x.Composer.ApplyTheme("no-such-theme");

        Assert.Equal(("ja", "dark"), (x.Composer.LanguageId, x.Composer.ThemeId));
        Assert.Equal(DesignColor("Dark", "SurfaceBrush"), ColorOf(x.Resources, "SurfaceBrush"));
    });

    // 作り直した表示の節は，いま効いている言語とテーマを，選んだ状態で出す（節が，この役の状態を見ている）
    [Fact]
    public void DisplaySection_AfterApplying_ShowsWhatIsInEffect() => Sta.Run(() =>
    {
        var x = Make();

        x.Composer.ApplyLanguage("en");
        x.Composer.ApplyTheme("jirai");

        var settings = Assert.IsType<SettingsViewModel>(x.Composer.Shell.Screens[1].ViewModel);
        var display = Assert.IsType<DisplaySectionViewModel>(settings.Sections[0].ViewModel);
        Assert.Equal("en", display.SelectedLanguage.Id);
        Assert.Equal("jirai", Assert.Single(display.Themes, theme => theme.IsSelected).Id);
    });

    // ウィンドウに出している日の画面も，テーマを替えると，新しい部品に作り直される（帯が，新しい色で描き直される）
    [Fact]
    public void ApplyTheme_WithTheWindow_RecreatesTheDayViewUnderTheNewColors() => Sta.Run(() =>
    {
        // 色の一覧の入れ先を，ウィンドウの Resources に取り込んでおく（製品では Application.Resources．テストでは Application を作れない）．
        var resources = new ResourceDictionary();
        var composer = new ViewerComposer(
            resources, _ => { }, new FakeDayReportSource(), new OkStore(), TimeProvider.System, TimeZoneInfo.Utc,
            Localizer.Load("ja"), ThemeLoader.Find("dark"));
        var main = new MainWindow(composer.Shell);
        main.Resources.MergedDictionaries.Add(resources);
        var before = Assert.Single(VisualTree.Descendants<DayView>(LayoutOf(main)));

        composer.ApplyTheme("white");

        var after = Assert.Single(VisualTree.Descendants<DayView>(LayoutOf(main)));
        Assert.NotSame(before, after);
        Assert.Equal(DesignColor("White", "Series2Brush"), ((SolidColorBrush)after.FindResource("Series2Brush")).Color);
    });

    // ここから下は，設定の画面から言語やテーマを選ぶ，利用者が実際に通る道を，本物の composer，本物のウィンドウ，本物の設定の画面で通す確かめ．
    // 連鎖の 1 段ずつ（裏側の流れ，枠の入れ替え，画面の作り直し）は，ほかのテストが別々に守っているので，ここは，つながったときの形を見る

    /// <summary>本物の composer と，その枠のウィンドウ（出さない）．保存の代役は，呼ばれた内容を覚える．</summary>
    private sealed record Opened(ViewerComposer Composer, OkStore Store, MainWindow Window);

    /// <summary>設定の画面の部品．利用者が見ているとおりに，ウィンドウの中から探したもの．</summary>
    private sealed record SettingsScreen(
        SettingsView View, DisplaySectionView Section, DisplaySectionViewModel Model, ComboBox Languages, RadioButton[] ThemeButtons);

    /// <summary>
    /// 本物の composer と本物のウィンドウを作る．色の一覧の入れ先は，ウィンドウの Resources に取り込む
    /// （製品では Application.Resources．テストでは Application を作れない）．
    /// </summary>
    /// <param name="screenIndex">最初に選んでおく画面の位置（0 が日，1 が設定）．</param>
    /// <param name="setCurrentText">XAML が引く文言（<c>Texts.Current</c>）を入れ替える関数．省略すると，何もしない．</param>
    private static Opened Open(int screenIndex, Action<Localizer>? setCurrentText = null)
    {
        var resources = new ResourceDictionary();
        var store = new OkStore();
        var composer = new ViewerComposer(
            resources, setCurrentText ?? (_ => { }), new FakeDayReportSource(), store, TimeProvider.System, TimeZoneInfo.Utc,
            Localizer.Load("ja"), ThemeLoader.Find("dark"));
        composer.Shell.Selected = composer.Shell.Screens[screenIndex];
        var main = new MainWindow(composer.Shell);
        main.Resources.MergedDictionaries.Add(resources);
        return new Opened(composer, store, main);
    }

    /// <summary>ウィンドウに出ている設定の画面の部品を探す．どれも 1 つだけあるはず．</summary>
    private static SettingsScreen FindSettingsScreen(FrameworkElement root)
    {
        var section = Assert.Single(Descendants<DisplaySectionView>(root));
        return new SettingsScreen(
            Assert.Single(Descendants<SettingsView>(root)),
            section,
            Assert.IsType<DisplaySectionViewModel>(section.DataContext),
            Assert.Single(Descendants<ComboBox>(root)),
            [.. Descendants<RadioButton>(root)]);
    }

    /// <summary>ナビの ListBox．設定の画面の見出しの ListBox と見分けるため，並んでいるのが画面の項目（<see cref="ScreenEntry"/>）のものを探す．</summary>
    private static ListBox FindNavigation(FrameworkElement root) =>
        Assert.Single(Descendants<ListBox>(root), list => list.Items.OfType<ScreenEntry>().Any());

    /// <summary>
    /// 保存（別のスレッド）と，そのあとの続き（この STA のスレッド）が終わって，枠の中の画面が作り直されるまで待つ．
    /// 作り直されたことは，枠の画面の並び（<see cref="ShellViewModel.Screens"/>）が入れ替わったことで見る
    /// （続きの途中で例外が出たときは，並びが替わらないので，待ちの中で，その例外が上がる）．
    /// </summary>
    private static void WaitUntilRebuilt(PumpContext pump, ShellViewModel shell)
    {
        var before = shell.Screens;
        pump.RunUntil(() => !ReferenceEquals(shell.Screens, before));
    }

    /// <summary>
    /// 設定の画面を作り直したあとの，利用者に見える形を確かめる．
    /// ナビの選択は「設定」のまま．右に出ている設定の画面と，その中の表示の節は，前とは別の実体で，別の裏側．
    /// 設定の見出しの選択は「表示」のまま．保存している最中ではなく，選ぶ部品は押せる．
    /// </summary>
    /// <param name="x">composer とウィンドウ．</param>
    /// <param name="before">作り直す前の設定の画面の部品．</param>
    /// <returns>作り直した設定の画面の部品．</returns>
    private static SettingsScreen AssertSettingsScreenRecreated(Opened x, SettingsScreen before)
    {
        var root = LayoutOf(x.Window);

        var navigation = FindNavigation(root);
        Assert.Equal(1, x.Composer.Shell.SelectedIndex);
        Assert.Equal(1, navigation.SelectedIndex);
        Assert.True(Assert.IsType<ListBoxItem>(navigation.ItemContainerGenerator.ContainerFromIndex(1)).IsSelected);

        var after = FindSettingsScreen(root);
        Assert.NotSame(before.View, after.View);
        Assert.NotSame(before.Section, after.Section);
        Assert.NotSame(before.Model, after.Model);

        var headings = Assert.Single(Descendants<ListBox>(after.View));
        Assert.Equal(0, headings.SelectedIndex);
        Assert.Equal(SettingsViewModel.DisplayKey, Assert.IsType<SettingsSection>(headings.SelectedItem).Key);
        Assert.True(Assert.IsType<ListBoxItem>(headings.ItemContainerGenerator.ContainerFromIndex(0)).IsSelected);

        Assert.False(after.Model.IsBusy);
        Assert.True(after.Languages.IsEnabled);
        Assert.All(after.ThemeButtons, button => Assert.True(button.IsEnabled));
        return after;
    }

    // 設定の画面で言語を選ぶと，保存して，効かせて，枠の中の画面が新しいものに替わる．ナビは「設定」のまま，設定の見出しは「表示」のまま．
    // 新しい画面は，選んだ言語が選ばれていて，押せる．作り直した画面の結び付けは，値を書き戻して保存を起こし直さない
    [Fact]
    public void SettingsScreen_ChoosingALanguage_SavesAppliesAndRecreatesTheScreen() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var x = Open(screenIndex: 1);
        var before = FindSettingsScreen(LayoutOf(x.Window));
        Assert.Equal("ja", Assert.IsType<LanguageChoice>(before.Languages.SelectedItem).Id);

        before.Languages.SelectedItem = before.Model.Languages.Single(language => language.Id == "en");      // 結び付けが，裏側へ入れる
        WaitUntilRebuilt(pump, x.Composer.Shell);

        Assert.Equal(["language:en"], x.Store.Saved);
        Assert.Equal("en", x.Composer.LanguageId);
        var after = AssertSettingsScreenRecreated(x, before);
        Assert.Equal("en", Assert.IsType<LanguageChoice>(after.Languages.SelectedItem).Id);

        // 結び付けをもう一度処理しても，保存を起こし直さない（起きていれば，保存している最中になり，保存の回数が増える）
        LayoutOf(x.Window);
        Assert.False(after.Model.IsBusy);
        Assert.Equal(["language:en"], x.Store.Saved);
    });

    // 設定の画面でテーマのボタンを押すと，同じ流れで，保存して，効かせて，枠の中の画面が新しいものに替わる．
    // 新しい画面は，押したテーマのボタンだけが選ばれていて，新しい色で出る．作り直した画面の結び付けは，保存を起こし直さない
    [Fact]
    public void SettingsScreen_ChoosingATheme_SavesAppliesAndRecreatesTheScreen() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var x = Open(screenIndex: 1);
        var before = FindSettingsScreen(LayoutOf(x.Window));
        Assert.Equal([true, false, false, false], before.ThemeButtons.Select(button => button.IsChecked == true));

        var white = before.Model.Themes.Single(theme => theme.Id == "white");
        Click(before.ThemeButtons.Single(button => ReferenceEquals(button.Command, white.SelectCommand)));
        WaitUntilRebuilt(pump, x.Composer.Shell);

        Assert.Equal(["theme:white"], x.Store.Saved);
        Assert.Equal("white", x.Composer.ThemeId);
        var after = AssertSettingsScreenRecreated(x, before);
        var selected = Assert.Single(after.ThemeButtons, button => button.IsChecked == true);
        Assert.Same(after.Model.Themes.Single(theme => theme.Id == "white").SelectCommand, selected.Command);
        Assert.Equal(DesignColor("White", "SurfaceBrush"), ((SolidColorBrush)after.View.FindResource("SurfaceBrush")).Color);

        LayoutOf(x.Window);
        Assert.False(after.Model.IsBusy);
        Assert.Equal(["theme:white"], x.Store.Saved);
    });

    // 言語を替えると，日の画面に XAML で直接書いた文言（{l:Text キー}）も，新しい言語になる（作り直した画面が，替えたあとの文言を引き直す）．
    // XAML の文言は Texts.Current（プロセス全体で 1 つ）を引くので，このテストだけは，composer に Texts.Current を入れ替えさせる
    [Fact]
    public void ApplyLanguage_WithTheDayScreen_ChangesTheTextsWrittenInXamlToo() => Sta.Run(() =>
    {
        // ほかのテストが違う言語を見ないよう，鍵を持っている間（Sta.Run の中）だけ替え，終わりに元へ戻す
        // （Texts.Current を読むほかのテストも，Sta.Run の中で読む）
        var original = Texts.Current;
        try
        {
            var x = Open(screenIndex: 0, current => Texts.Current = current);
            var japanese = Localizer.Load("ja")["viewer.day.today"];
            var english = Localizer.Load("en")["viewer.day.today"];
            Assert.Contains(japanese, Descendants<Button>(LayoutOf(x.Window)).Select(button => button.Content));

            x.Composer.ApplyLanguage("en");

            var contents = Descendants<Button>(LayoutOf(x.Window)).Select(button => button.Content).ToArray();
            Assert.Contains(english, contents);
            Assert.DoesNotContain(japanese, contents);
        }
        finally
        {
            Texts.Current = original;
        }
    });
}
