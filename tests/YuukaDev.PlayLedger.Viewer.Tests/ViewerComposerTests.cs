using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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

    /// <summary>
    /// 本物の composer を作る．表示の設定の保存先，記録の設定の入口，窓，記録係と自動起動への窓口，出発ロックの入口と窓口は，どれも代役
    /// （本物の窓口と窓は，ここでは作らない）．
    /// </summary>
    private static ViewerComposer Compose(
        ResourceDictionary resources, Action<Localizer> setCurrentText, OkStore store, FakeRecorderSettingsStore recorderStore,
        IRecorderControl? control, ILockControl? lockControl, string language, string theme) =>
        new(
            resources, setCurrentText, new FakeDayReportSource(), store, recorderStore, new FakeSettingsDialogs(), control,
            new FakeLockStore(), lockControl,
            SettingsTestData.Roots, TimeProvider.System, TimeZoneInfo.Utc, Localizer.Load(language), ThemeLoader.Find(theme));

    /// <summary>composer と，その入れ先．<paramref name="withControls"/> が偽なら，窓口を渡さない（<c>--database</c> を付けた起動の真似）．</summary>
    private static Harness Make(string language = "ja", string theme = "dark", bool withControls = true)
    {
        var resources = new ResourceDictionary();
        var texts = new List<Localizer>();
        var composer = Compose(
            resources, texts.Add, new OkStore(), new FakeRecorderSettingsStore(), withControls ? new FakeRecorderControl() : null,
            withControls ? new FakeLockControl() : null, language, theme);
        return new Harness(composer, resources, texts);
    }

    private static Color ColorOf(ResourceDictionary resources, string key) => ((SolidColorBrush)resources[key]).Color;

    private static Color DesignColor(string themeResource, string key) => ((SolidColorBrush)ThemeLoader.Load(themeResource)[key]).Color;

    /// <summary>設定の画面（ナビの 2 番目）の裏側．</summary>
    private static SettingsViewModel SettingsOf(ViewerComposer composer) =>
        Assert.IsType<SettingsViewModel>(composer.Shell.Screens[1].ViewModel);

    /// <summary>設定の画面の，表示の節の裏側．</summary>
    private static DisplaySectionViewModel DisplayOf(ViewerComposer composer) =>
        Assert.IsType<DisplaySectionViewModel>(SettingsOf(composer).Sections.Single(section => section.Key == SettingsViewModel.DisplayKey).ViewModel);

    // 最初に，「日」と「設定」を，渡された言語で並べ，渡されたテーマの色を入れ，XAML が引く文言を入れる
    [Fact]
    public void Constructor_BuildsTheScreensInTheLanguageAndLoadsTheTheme() => Sta.Run(() =>
    {
        var x = Make("en", "white");

        Assert.Equal(["Day", "Settings"], x.Composer.Shell.Screens.Select(screen => screen.Title));
        Assert.IsType<DayViewModel>(x.Composer.Shell.Screens[0].ViewModel);
        Assert.IsType<SettingsViewModel>(x.Composer.Shell.Screens[1].ViewModel);
        Assert.IsType<DisplaySectionViewModel>(
            Assert.Single(SettingsOf(x.Composer).Sections, section => section.Key == SettingsViewModel.DisplayKey).ViewModel);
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

    // 作り直しても，選んでいる画面，設定で見ている節，日の画面で見ている日は，そのまま（設定では，表示の節を見ている）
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
        var settings = SettingsOf(x.Composer);
        settings.Selected = settings.Sections.Single(section => section.Key == SettingsViewModel.DisplayKey);

        x.Composer.ApplyLanguage("en");

        Assert.Equal(1, shell.SelectedIndex);
        Assert.Equal(state, Assert.IsType<DayViewModel>(shell.Screens[0].ViewModel).State);
        Assert.Equal(SettingsViewModel.DisplayKey, SettingsOf(x.Composer).Selected.Key);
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

        var display = DisplayOf(x.Composer);
        Assert.Equal("en", display.SelectedLanguage.Id);
        Assert.Equal("jirai", Assert.Single(display.Themes, theme => theme.IsSelected).Id);
    });

    // ウィンドウに出している日の画面も，テーマを替えると，新しい部品に作り直される（帯が，新しい色で描き直される）
    [Fact]
    public void ApplyTheme_WithTheWindow_RecreatesTheDayViewUnderTheNewColors() => Sta.Run(() =>
    {
        // 色の一覧の入れ先を，ウィンドウの Resources に取り込んでおく（製品では Application.Resources．テストでは Application を作れない）．
        var resources = new ResourceDictionary();
        var composer = Compose(
            resources, _ => { }, new OkStore(), new FakeRecorderSettingsStore(), new FakeRecorderControl(), new FakeLockControl(), "ja", "dark");
        var main = new MainWindow(composer.Shell);
        main.Resources.MergedDictionaries.Add(resources);
        var before = Assert.Single(VisualTree.Descendants<DayView>(LayoutOf(main)));

        composer.ApplyTheme("white");

        var after = Assert.Single(VisualTree.Descendants<DayView>(LayoutOf(main)));
        Assert.NotSame(before, after);
        Assert.Equal(DesignColor("White", "Series2Brush"), ((SolidColorBrush)after.FindResource("Series2Brush")).Color);
    });

    // ここから下は，計画 2c の組み立て（Task 10）で足した確かめ．まず，composer だけ（ウィンドウなし）で，設定の画面の節の並びと引き継ぎを見る

    // 設定の画面の節は，上から，記録するもの，エミュレータ，起動，出発ロック，表示．名前は日本語．最初に見せる節は，記録するもの
    [Fact]
    public void Settings_HasTheFiveSectionsInOrder() => Sta.Run(() =>
    {
        var settings = SettingsOf(Make().Composer);

        Assert.Equal(["recording", "emulators", "startup", "lock", "display"], settings.Sections.Select(section => section.Key));
        Assert.Equal(["記録するもの", "エミュレータ", "起動", "出発ロック", "表示"], settings.Sections.Select(section => section.Title));
        Assert.IsType<RecordingSectionViewModel>(settings.Sections[0].ViewModel);
        Assert.IsType<EmulatorSectionViewModel>(settings.Sections[1].ViewModel);
        Assert.IsType<StartupSectionViewModel>(settings.Sections[2].ViewModel);
        Assert.IsType<LockSectionViewModel>(settings.Sections[3].ViewModel);
        Assert.IsType<DisplaySectionViewModel>(settings.Sections[4].ViewModel);
        Assert.Equal("recording", settings.Selected.Key);
    });

    // 出発ロックの節は「起動」の次に並ぶ．確認用のデータベースを読む起動（--database．窓口を渡さない）では，並べない
    [Fact]
    public void LockSection_IsAfterStartup_AndHiddenForCustomDatabase() => Sta.Run(() =>
    {
        var keys = SettingsOf(Make().Composer).Sections.Select(section => section.Key).ToList();
        Assert.Equal(keys.IndexOf(SettingsViewModel.StartupKey) + 1, keys.IndexOf(SettingsViewModel.LockKey));

        var custom = SettingsOf(Make(withControls: false).Composer);

        Assert.DoesNotContain(custom.Sections, section => section.Key == SettingsViewModel.LockKey);
        Assert.DoesNotContain(custom.Sections, section => section.ViewModel is LockSectionViewModel);
    });

    // 記録係の窓口がない（--database を付けた起動）ときは，起動の節を並べない．作り直しても，並べない
    [Fact]
    public void Settings_WithoutTheRecorderControl_HasNoStartupSection() => Sta.Run(() =>
    {
        var x = Make(withControls: false);

        var settings = SettingsOf(x.Composer);
        Assert.Equal(["recording", "emulators", "display"], settings.Sections.Select(section => section.Key));
        Assert.Equal(["記録するもの", "エミュレータ", "表示"], settings.Sections.Select(section => section.Title));
        Assert.DoesNotContain(settings.Sections, section => section.ViewModel is StartupSectionViewModel);

        x.Composer.ApplyLanguage("en");

        var rebuilt = SettingsOf(x.Composer);
        Assert.Equal(["recording", "emulators", "display"], rebuilt.Sections.Select(section => section.Key));
        Assert.DoesNotContain(rebuilt.Sections, section => section.ViewModel is StartupSectionViewModel);
    });

    // 言語を替えて作り直しても，見ていた節（キー）を見ている．節の名前は，新しい言語
    [Theory]
    [InlineData("emulators", "Emulators")]
    [InlineData("startup", "Startup")]
    [InlineData("lock", "Departure lock")]
    [InlineData("display", "Display")]
    public void ApplyLanguage_KeepsTheSectionBeingViewed(string key, string titleInEnglish) => Sta.Run(() =>
    {
        var x = Make();
        var settings = SettingsOf(x.Composer);
        settings.Selected = settings.Sections.Single(section => section.Key == key);

        x.Composer.ApplyLanguage("en");

        var rebuilt = SettingsOf(x.Composer);
        Assert.Equal(key, rebuilt.Selected.Key);
        Assert.Equal(titleInEnglish, rebuilt.Selected.Title);
    });

    // テーマを替えて作り直しても，同じ（言語は替わらないので，節の名前は，いまの言語のまま）
    [Theory]
    [InlineData("emulators", "エミュレータ")]
    [InlineData("startup", "起動")]
    [InlineData("lock", "出発ロック")]
    [InlineData("display", "表示")]
    public void ApplyTheme_KeepsTheSectionBeingViewed(string key, string titleInJapanese) => Sta.Run(() =>
    {
        var x = Make();
        var settings = SettingsOf(x.Composer);
        settings.Selected = settings.Sections.Single(section => section.Key == key);

        x.Composer.ApplyTheme("white");

        var rebuilt = SettingsOf(x.Composer);
        Assert.Equal(key, rebuilt.Selected.Key);
        Assert.Equal(titleInJapanese, rebuilt.Selected.Title);
    });

    /// <summary>設定の画面の 5 つの節の裏側．並べた順．</summary>
    private static object[] SectionViewModelsOf(ViewerComposer composer) =>
        [.. SettingsOf(composer).Sections.Select(section => section.ViewModel)];

    // 作り直したあとの 5 つの節の裏側は，どれも，前と別の実体．書きかけの入力（除外する exe の入力欄）も，引き継がない
    [Fact]
    public void ApplyLanguage_RebuildsEverySectionViewModel() => Sta.Run(() =>
    {
        var x = Make();
        var before = SectionViewModelsOf(x.Composer);
        Assert.Equal(5, before.Length);
        Assert.IsType<RecordingSectionViewModel>(before[0]).PatternInput = "draft*.exe";

        x.Composer.ApplyLanguage("en");

        var after = SectionViewModelsOf(x.Composer);
        Assert.Equal(before.Select(viewModel => viewModel.GetType()), after.Select(viewModel => viewModel.GetType()));
        Assert.All(after, viewModel => Assert.DoesNotContain(before, other => ReferenceEquals(other, viewModel)));
        Assert.Equal(string.Empty, Assert.IsType<RecordingSectionViewModel>(after[0]).PatternInput);
    });

    // テーマを替えて作り直したときも，5 つの節の裏側は，どれも新しい実体
    [Fact]
    public void ApplyTheme_RebuildsEverySectionViewModel() => Sta.Run(() =>
    {
        var x = Make();
        var before = SectionViewModelsOf(x.Composer);

        x.Composer.ApplyTheme("jirai");

        var after = SectionViewModelsOf(x.Composer);
        Assert.Equal(5, after.Length);
        Assert.All(after, viewModel => Assert.DoesNotContain(before, other => ReferenceEquals(other, viewModel)));
    });

    // 最初の組み立てでは，表示の節は，フォーカスをどこへも頼まない
    [Fact]
    public void Constructor_DisplaySection_AsksForNoFocus() => Sta.Run(() =>
        Assert.Equal(DisplayFocus.None, DisplayOf(Make().Composer).Focus));

    /// <summary>設定の画面を選んで，<paramref name="sectionKey"/> の節を見ている状態にする．</summary>
    private static void ViewSection(ViewerComposer composer, string sectionKey)
    {
        composer.Shell.Selected = composer.Shell.Screens[1];
        var settings = SettingsOf(composer);
        settings.Selected = settings.Sections.Single(section => section.Key == sectionKey);
    }

    // 表示の節を見ているときに，言語を替えて作り直した表示の節は，言語を選ぶ部品へのフォーカスを頼む
    [Fact]
    public void ApplyLanguage_RebuiltDisplaySection_AsksForTheLanguageFocus() => Sta.Run(() =>
    {
        var x = Make();
        ViewSection(x.Composer, SettingsViewModel.DisplayKey);

        x.Composer.ApplyLanguage("en");

        Assert.Equal(DisplayFocus.Language, DisplayOf(x.Composer).Focus);
    });

    // 表示の節を見ているときに，テーマを替えて作り直した表示の節は，選ばれているテーマのボタンへのフォーカスを頼む
    [Fact]
    public void ApplyTheme_RebuiltDisplaySection_AsksForTheThemeFocus() => Sta.Run(() =>
    {
        var x = Make();
        ViewSection(x.Composer, SettingsViewModel.DisplayKey);

        x.Composer.ApplyTheme("white");

        Assert.Equal(DisplayFocus.Theme, DisplayOf(x.Composer).Focus);
    });

    // 保存している間に，利用者が別の節や別の画面へ移っていたら（作り直すときに，表示の節を見ていなければ），作り直した表示の節は，
    // フォーカスを頼まない（あとで表示の節を開いたとき，利用者が選んだ場所から，フォーカスを奪わないように）．
    // 日の画面へ移った場合も，設定の画面で見ていた節は表示のまま
    [Theory]
    [InlineData("language", "recording")]
    [InlineData("language", "day")]
    [InlineData("theme", "recording")]
    [InlineData("theme", "day")]
    public void Apply_NotViewingTheDisplaySection_AsksForNoFocus(string what, string movedTo) => Sta.Run(() =>
    {
        var x = Make();
        ViewSection(x.Composer, SettingsViewModel.DisplayKey);
        if (movedTo == "day")
        {
            x.Composer.Shell.Selected = x.Composer.Shell.Screens[0];
        }
        else
        {
            ViewSection(x.Composer, SettingsViewModel.RecordingKey);
        }

        if (what == "language")
        {
            x.Composer.ApplyLanguage("en");
        }
        else
        {
            x.Composer.ApplyTheme("white");
        }

        Assert.Equal(DisplayFocus.None, DisplayOf(x.Composer).Focus);
    });

    // ここから下は，設定の画面から言語やテーマを選ぶ，利用者が実際に通る道を，本物の composer，本物のウィンドウ，本物の設定の画面で通す確かめ．
    // 連鎖の 1 段ずつ（裏側の流れ，枠の入れ替え，画面の作り直し）は，ほかのテストが別々に守っているので，ここは，つながったときの形を見る

    /// <summary>本物の composer と，その枠のウィンドウ（出さない）．代役は，呼ばれた内容を覚える．</summary>
    private sealed record Opened(
        ViewerComposer Composer, OkStore Store, FakeRecorderSettingsStore RecorderStore, FakeRecorderControl Control,
        FakeLockControl LockControl, MainWindow Window);

    /// <summary>設定の画面の部品．利用者が見ているとおりに，ウィンドウの中から探したもの（表示の節を見ているとき）．</summary>
    private sealed record SettingsScreen(
        SettingsView View, DisplaySectionView Section, DisplaySectionViewModel Model, ComboBox Languages, RadioButton[] ThemeButtons);

    /// <summary>
    /// 本物の composer と本物のウィンドウを作る．色の一覧の入れ先は，ウィンドウの Resources に取り込む
    /// （製品では Application.Resources．テストでは Application を作れない）．
    /// </summary>
    /// <param name="screenIndex">最初に選んでおく画面の位置（0 が日，1 が設定）．</param>
    /// <param name="setCurrentText">XAML が引く文言（<c>Texts.Current</c>）を入れ替える関数．省略すると，何もしない．</param>
    /// <param name="themeId">最初のテーマの ID．</param>
    /// <param name="sectionKey">設定の画面で，最初に見せておく節のキー．省略すると，最初の節（記録するもの）．</param>
    private static Opened Open(int screenIndex, Action<Localizer>? setCurrentText = null, string themeId = "dark", string? sectionKey = null)
    {
        var resources = new ResourceDictionary();
        var store = new OkStore();
        var recorderStore = new FakeRecorderSettingsStore();
        var control = new FakeRecorderControl();
        var lockControl = new FakeLockControl();
        var composer = Compose(resources, setCurrentText ?? (_ => { }), store, recorderStore, control, lockControl, "ja", themeId);
        composer.Shell.Selected = composer.Shell.Screens[screenIndex];
        if (sectionKey is not null)
        {
            var settings = SettingsOf(composer);
            settings.Selected = settings.Sections.Single(section => section.Key == sectionKey);
        }

        var main = new MainWindow(composer.Shell);
        main.Resources.MergedDictionaries.Add(resources);
        return new Opened(composer, store, recorderStore, control, lockControl, main);
    }

    /// <summary>ウィンドウに出ている設定の画面の部品を探す．表示の節を見ているとき．どれも 1 つだけあるはず．</summary>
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

    /// <summary>設定の画面の見出しの ListBox．並んでいるのが節（<see cref="SettingsSection"/>）のものを探す（ナビや，節の中身と見分ける）．</summary>
    private static ListBox FindHeadings(FrameworkElement root) =>
        Assert.Single(Descendants<ListBox>(root), list => list.Items.OfType<SettingsSection>().Any());

    /// <summary>設定の画面に出ている節の画面が，<typeparamref name="TView"/> だけであること（5 つの節の画面のうち，ほかは出ていない）．</summary>
    private static void AssertShowsOnly<TView>(FrameworkElement root)
        where TView : FrameworkElement
    {
        Assert.Single(Descendants<TView>(root));
        var shown = Descendants<RecordingSectionView>(root).Count() + Descendants<EmulatorSectionView>(root).Count()
            + Descendants<StartupSectionView>(root).Count() + Descendants<LockSectionView>(root).Count()
            + Descendants<DisplaySectionView>(root).Count();
        Assert.Equal(1, shown);
    }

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
    /// この STA のスレッドで，Post された続きを，しばらく動かす．非同期の続きが片づくのと，余分な呼び出しが来ないこと（来ないことは，しばらく待たないと分からない）を，見届けるために使う．
    /// </summary>
    /// <param name="pump">続きを動かす，このスレッドの同期の文脈．</param>
    /// <param name="milliseconds">動かし続ける長さ（ミリ秒）．</param>
    private static void Settle(PumpContext pump, int milliseconds = 150)
    {
        var elapsed = Stopwatch.StartNew();
        pump.RunUntil(() => elapsed.ElapsedMilliseconds >= milliseconds);
    }

    /// <summary>読み直せる節（記録するもの，起動，出発ロック）が，読み直しの結果を出すまで待つ（読み直しの続きまで済む）．</summary>
    /// <param name="pump">続きを動かす，このスレッドの同期の文脈．</param>
    /// <param name="section">節の裏側．「記録するもの」か「起動」か「出発ロック」．</param>
    private static void WaitUntilLoaded(PumpContext pump, object section) => pump.RunUntil(() => section switch
    {
        RecordingSectionViewModel recording => recording.HasNoWatchFolders,      // 既定の設定には，監視フォルダがない
        StartupSectionViewModel startup => startup.CanToggleAutostart,           // 自動起動が調べられると，スイッチが押せる
        LockSectionViewModel departure => departure.CanToggle,                   // 同じ
        _ => throw new ArgumentException("読み直しの結果を待てない節です．", nameof(section)),
    });

    /// <summary>
    /// 設定の画面を作り直したあとの，利用者に見える形を確かめる．
    /// ナビの選択は「設定」のまま．右に出ている設定の画面と，その中の表示の節は，前とは別の実体で，別の裏側．
    /// 設定の見出しの選択は「表示」（上から 5 番目）のまま．保存している最中ではなく，選ぶ部品は押せる．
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

        var headings = FindHeadings(after.View);
        Assert.Equal(4, headings.SelectedIndex);
        Assert.Equal(SettingsViewModel.DisplayKey, Assert.IsType<SettingsSection>(headings.SelectedItem).Key);
        Assert.True(Assert.IsType<ListBoxItem>(headings.ItemContainerGenerator.ContainerFromIndex(4)).IsSelected);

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
        var x = Open(screenIndex: 1, sectionKey: SettingsViewModel.DisplayKey);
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
        var x = Open(screenIndex: 1, sectionKey: SettingsViewModel.DisplayKey);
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

    // 設定の画面を，本物の composer と本物のウィンドウで出して，5 つの節を順に選ぶ（4 つのテーマで）．
    // どの節でも，その節の画面（だけ）が出て，並べ直しに例外も，結び付けの失敗も出ない．
    // 節を選ぶたびに，その節の裏側が 1 回だけ読み直される（代役の回数で見る．ほかの節には触れない．表示の節は，読み直せないので，何も読まない）
    [Theory]
    [InlineData("dark")]
    [InlineData("white")]
    [InlineData("menhera-pink")]
    [InlineData("jirai")]
    public void SettingsScreen_EverySection_BuildsUnderEveryTheme(string themeId) => Sta.Run(() =>
    {
        using var errors = new BindingErrorWatch();
        var pump = PumpContext.Attach();
        var x = Open(screenIndex: 1, themeId: themeId);
        var settings = SettingsOf(x.Composer);
        const string autostartCheck = nameof(IRecorderControl.IsAutostartInstalled);

        // 表示されたことにする．見ている節（最初は「記録するもの」）は，ウィンドウが 1 回読み直す
        RaiseLoaded(x.Window);
        var root = LayoutOf(x.Window);
        var headings = FindHeadings(root);
        AssertShowsOnly<RecordingSectionView>(root);
        pump.RunUntil(() => x.RecorderStore.Reads >= 1);
        Settle(pump);
        Assert.Equal(1, x.RecorderStore.Reads);
        Assert.Empty(x.Control.Calls);

        // 「エミュレータ」を選ぶ: 設定の入口をもう 1 回読む．自動起動には触れない
        headings.SelectedItem = settings.Sections[1];
        root = LayoutOf(x.Window);
        AssertShowsOnly<EmulatorSectionView>(root);
        pump.RunUntil(() => x.RecorderStore.Reads >= 2);
        Settle(pump);
        Assert.Equal(2, x.RecorderStore.Reads);
        Assert.Empty(x.Control.Calls);

        // 「起動」を選ぶ: 自動起動と記録係を 1 回調べる．設定の入口は読まない
        headings.SelectedItem = settings.Sections[2];
        root = LayoutOf(x.Window);
        AssertShowsOnly<StartupSectionView>(root);
        pump.RunUntil(() => x.Control.CountOf(autostartCheck) >= 1);
        Settle(pump);
        Assert.Equal(1, x.Control.CountOf(autostartCheck));
        Assert.Equal(2, x.RecorderStore.Reads);

        // 「出発ロック」を選ぶ: 止める役と自動起動を 1 回調べる．記録係の窓口と，設定の入口には触れない
        var controlCalls = x.Control.Calls.Count;
        const string lockAutostartCheck = nameof(ILockControl.IsAutostartInstalled);
        Assert.Empty(x.LockControl.Calls);
        headings.SelectedItem = settings.Sections[3];
        root = LayoutOf(x.Window);
        AssertShowsOnly<LockSectionView>(root);
        pump.RunUntil(() => x.LockControl.CountOf(lockAutostartCheck) >= 1);
        Settle(pump);
        Assert.Equal(1, x.LockControl.CountOf(lockAutostartCheck));
        Assert.Equal(2, x.RecorderStore.Reads);
        Assert.Equal(controlCalls, x.Control.Calls.Count);

        // 「表示」を選ぶ: 読み直せる節ではないので，何も読まない
        var lockCalls = x.LockControl.Calls.Count;
        headings.SelectedItem = settings.Sections[4];
        root = LayoutOf(x.Window);
        AssertShowsOnly<DisplaySectionView>(root);
        Settle(pump);
        Assert.Equal(2, x.RecorderStore.Reads);
        Assert.Equal(controlCalls, x.Control.Calls.Count);
        Assert.Equal(lockCalls, x.LockControl.Calls.Count);

        Assert.Empty(errors.Messages);
        x.Window.Close();
    });

    // 記録するものの節を見ている間に，一定の間隔の知らせ（本物のタイマー）が来ると，記録の設定は読み直されるが，起動と出発ロックの節の窓口（代役）は，1 回も呼ばれない
    [Fact]
    public void SettingsScreen_Tick_ReachesOnlyTheSectionBeingViewed() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var x = Open(screenIndex: 1);
        RaiseLoaded(x.Window);
        LayoutOf(x.Window);
        var recording = Assert.IsType<RecordingSectionViewModel>(SettingsOf(x.Composer).Selected.ViewModel);
        pump.RunUntil(() => recording.HasNoWatchFolders);      // 最初の読み直しの結果が出るまで（前の読み直しが終わっていないと，知らせは飛ばされる）
        Assert.Equal(1, x.RecorderStore.Reads);

        // 本物のタイマーを刻ませる．間隔は短くして，ディスパッチャを回して待つ
        x.Window.RefreshTimer.Interval = TimeSpan.FromMilliseconds(1);
        MainWindowTests.PumpUntil(() => x.RecorderStore.Reads > 1);

        Assert.True(x.RecorderStore.Reads > 1);
        Assert.Empty(x.Control.Calls);
        Assert.Empty(x.LockControl.Calls);
        x.Window.Close();
    });

    // 言語やテーマを替えて画面を作り直したあと，見ていた節の読み直しは，ウィンドウが配る 1 回だけ（古い設定の画面が，作り直しの途中で，余分に読み直さない）．
    // 余分な読み直しは，前の読み直しが終わっていないと，飛ばされて見えなくなる．そのため，ウィンドウが配った読み直しが終わってから，画面を作り直す（結び付けを処理する）
    [Theory]
    [InlineData("recording", true)]
    [InlineData("recording", false)]
    [InlineData("startup", true)]
    [InlineData("startup", false)]
    [InlineData("lock", true)]
    [InlineData("lock", false)]
    public void SettingsScreen_AfterApplying_RefreshesTheViewedSectionOnlyOnce(string sectionKey, bool applyLanguage) => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var x = Open(screenIndex: 1, sectionKey: sectionKey);
        int Refreshes() => sectionKey switch
        {
            SettingsViewModel.StartupKey => x.Control.CountOf(nameof(IRecorderControl.IsAutostartInstalled)),
            SettingsViewModel.LockKey => x.LockControl.CountOf(nameof(ILockControl.IsAutostartInstalled)),
            _ => x.RecorderStore.Reads,
        };

        // 表示されたことにする．見ている節を，ウィンドウが 1 回読み直す
        RaiseLoaded(x.Window);
        LayoutOf(x.Window);
        WaitUntilLoaded(pump, SettingsOf(x.Composer).Selected.ViewModel);
        Settle(pump);
        Assert.Equal(1, Refreshes());

        // 作り直す．新しい節の裏側を，ウィンドウが 1 回読み直す（この時点では，画面は，まだ古いまま）
        if (applyLanguage)
        {
            x.Composer.ApplyLanguage("en");
        }
        else
        {
            x.Composer.ApplyTheme("white");
        }

        WaitUntilLoaded(pump, SettingsOf(x.Composer).Selected.ViewModel);
        Assert.Equal(2, Refreshes());

        // 結び付けを処理して，画面を作り直す．古い設定の画面が外れて，新しい画面が出る
        LayoutOf(x.Window);
        Settle(pump);

        Assert.Equal(2, Refreshes());
        x.Window.Close();
    });

    // エミュレータの節を選んでから，ナビで「日」へ移り，「設定」へ戻ると，エミュレータの節を見ている（画面を開いている間だけ覚える）
    [Fact]
    public void SettingsScreen_ComingBackFromTheDayScreen_ShowsTheSectionSeenBefore() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var x = Open(screenIndex: 1);
        var settings = SettingsOf(x.Composer);
        var root = LayoutOf(x.Window);
        FindHeadings(root).SelectedItem = settings.Sections[1];      // 「エミュレータ」を選ぶ
        root = LayoutOf(x.Window);
        AssertShowsOnly<EmulatorSectionView>(root);
        pump.RunUntil(() => x.RecorderStore.Reads >= 1);             // 選んだときの読み直しが，片づくまで待つ
        Settle(pump);

        var navigation = FindNavigation(root);
        navigation.SelectedItem = x.Composer.Shell.Screens[0];       // ナビで「日」へ
        root = LayoutOf(x.Window);
        Assert.Single(Descendants<DayView>(root));
        Assert.Empty(Descendants<SettingsView>(root));

        navigation.SelectedItem = x.Composer.Shell.Screens[1];       // 「設定」へ戻る
        root = LayoutOf(x.Window);

        Assert.Same(settings, SettingsOf(x.Composer));
        Assert.Equal(SettingsViewModel.EmulatorsKey, settings.Selected.Key);
        AssertShowsOnly<EmulatorSectionView>(root);
        var headings = FindHeadings(root);
        Assert.Equal(1, headings.SelectedIndex);
        Assert.Equal("エミュレータ", Assert.IsType<SettingsSection>(headings.SelectedItem).Title);
    });

    /// <summary>画面が「読み込まれた」ことにする．ウィンドウを出さないテストでは，Loaded が自然には起きない（<c>IsLoaded</c> は偽のまま）ので，テストが起こす．</summary>
    private static void RaiseLoaded(FrameworkElement element) => element.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));

    // ここから下の 3 つは，作り直したあとのフォーカス．
    // ウィンドウを出さなくても，部品の Focus() を呼べば，ウィンドウの論理的なフォーカス（FocusManager.GetFocusedElement(window)）には，その部品が入る（呼ぶ前は，どこにもない）．
    // 本物のキーボードのフォーカス（Keyboard.FocusedElement）は，ウィンドウを出さないと入らない（Focus() は false を返す）ので，見ない．

    // 設定の画面の表示の節で言語を選ぶと，作り直したあとの画面は，読み込まれたとき，言語を選ぶ部品へフォーカスを入れる
    // （ウィンドウのフォーカスの相手が，新しい画面の，言語を選ぶ部品になる）
    [Fact]
    public void DisplaySection_AfterChoosingALanguage_FocusesTheLanguageBox() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var x = Open(screenIndex: 1, sectionKey: SettingsViewModel.DisplayKey);
        var before = FindSettingsScreen(LayoutOf(x.Window));
        Assert.Equal(DisplayFocus.None, before.Model.Focus);

        before.Languages.SelectedItem = before.Model.Languages.Single(language => language.Id == "en");
        WaitUntilRebuilt(pump, x.Composer.Shell);

        var after = FindSettingsScreen(LayoutOf(x.Window));
        Assert.Equal(DisplayFocus.Language, after.Model.Focus);
        Assert.Null(FocusManager.GetFocusedElement(x.Window));
        RaiseLoaded(after.Section);

        Assert.Same(after.Languages, FocusManager.GetFocusedElement(x.Window));
        Assert.Equal(DisplayFocus.None, after.Model.Focus);
    });

    // テーマのボタンを押したときも同じ．作り直したあとの画面は，読み込まれたとき，選ばれているテーマ（押したテーマ）のボタンへフォーカスを入れる
    [Fact]
    public void DisplaySection_AfterChoosingATheme_FocusesTheSelectedThemeButton() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var x = Open(screenIndex: 1, sectionKey: SettingsViewModel.DisplayKey);
        var before = FindSettingsScreen(LayoutOf(x.Window));
        var white = before.Model.Themes.Single(theme => theme.Id == "white");

        Click(before.ThemeButtons.Single(button => ReferenceEquals(button.Command, white.SelectCommand)));
        WaitUntilRebuilt(pump, x.Composer.Shell);

        var after = FindSettingsScreen(LayoutOf(x.Window));
        Assert.Equal(DisplayFocus.Theme, after.Model.Focus);
        Assert.Null(FocusManager.GetFocusedElement(x.Window));
        RaiseLoaded(after.Section);

        var selected = Assert.Single(after.ThemeButtons, button => button.IsChecked == true);
        Assert.Same(after.Model.Themes.Single(theme => theme.Id == "white").SelectCommand, selected.Command);
        Assert.Same(selected, FocusManager.GetFocusedElement(x.Window));
        Assert.Equal(DisplayFocus.None, after.Model.Focus);
    });

    // 最初の組み立て（言語もテーマも替えていない）の表示の節の画面は，読み込まれても，どこへもフォーカスを入れない
    [Fact]
    public void DisplaySection_FirstBuild_FocusesNothing() => Sta.Run(() =>
    {
        PumpContext.Attach();
        var x = Open(screenIndex: 1, sectionKey: SettingsViewModel.DisplayKey);
        var screen = FindSettingsScreen(LayoutOf(x.Window));

        RaiseLoaded(screen.Section);

        Assert.Null(FocusManager.GetFocusedElement(x.Window));
    });
}
