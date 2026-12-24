using System.Windows;
using System.Windows.Media;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Day;
using YuukaDev.PlayLedger.Viewer.Settings;
using YuukaDev.PlayLedger.Viewer.Themes;
using static YuukaDev.PlayLedger.Viewer.Tests.VisualTree;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class ViewerComposerTests
{
    /// <summary>保存の代役．いつも保存できたことにする．</summary>
    private sealed class OkStore : IDisplaySettingsStore
    {
        public bool TrySaveLanguage(string languageId) => true;

        public bool TrySaveTheme(string themeId) => true;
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
}
