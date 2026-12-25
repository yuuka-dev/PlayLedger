using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Mvvm;
using YuukaDev.PlayLedger.Viewer.Settings;
using YuukaDev.PlayLedger.Viewer.Themes;
using static YuukaDev.PlayLedger.Viewer.Tests.VisualTree;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class SettingsViewTests
{
    /// <summary>保存の代役．どちらも true（保存できた）を返す．</summary>
    private sealed class NoStore : IDisplaySettingsStore
    {
        public bool TrySaveLanguage(string languageId) => true;

        public bool TrySaveTheme(string themeId) => true;
    }

    /// <summary>効かせる役の代役．効いているのは日本語とダーク．効かせても，何もしない．</summary>
    private sealed class NoSwitcher : IAppearanceSwitcher
    {
        public string LanguageId => "ja";

        public string ThemeId => "dark";

        public void ApplyLanguage(string languageId)
        {
        }

        public void ApplyTheme(string themeId)
        {
        }
    }

    // 設定の画面を，4 つのテーマと，日本語・英語で組み立てて，読み込みで例外が出ない．見出しは「表示」1 つ，言語の選択肢は 5 つ，テーマのボタンは 4 つ
    [Theory]
    [InlineData("Dark", "ja")]
    [InlineData("White", "en")]
    [InlineData("MenheraPink", "ja-menhera")]
    [InlineData("Jirai", "ja")]
    public void Layout_ShowsTheDisplaySection(string themeResource, string language) => Sta.Run(() =>
    {
        var text = Localizer.Load(language);
        var display = new DisplaySectionViewModel(new NoStore(), new NoSwitcher(), text);
        var view = new SettingsView
        {
            DataContext = new SettingsViewModel([new SettingsSection(SettingsViewModel.DisplayKey, text["viewer.settings.section.display"], display)]),
        };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load(themeResource));

        view.Measure(new Size(968, 720));
        view.Arrange(new Rect(0, 0, 968, 720));
        view.UpdateLayout();

        var headings = Assert.Single(VisualTree.Descendants<ListBox>(view));
        // 見出しの列は幅 150（右の線 1 本ぶんは，列の内か外か，作り方で変わるので，幅を持たせて確かめる）
        Assert.InRange(headings.ActualWidth, 148, 150);
        Assert.Equal([text["viewer.settings.section.display"]], headings.Items.Cast<SettingsSection>().Select(section => section.Title));
        Assert.Equal(5, Assert.Single(VisualTree.Descendants<ComboBox>(view)).Items.Count);
        Assert.Equal(4, VisualTree.Descendants<RadioButton>(view).Count());
    });

    // ここから下は，計画のテストに足した確かめ

    /// <summary>保存の代役．結果と，途中で止めるための門を，差し替えられる．呼ばれた順を覚える．</summary>
    private sealed class HeldStore : IDisplaySettingsStore
    {
        public bool Result { get; set; } = true;

        public ManualResetEventSlim? Gate { get; set; }

        public List<string> Saved { get; } = [];

        /// <summary>保存が呼ばれたスレッド．</summary>
        public int? SaveThreadId { get; private set; }

        public bool TrySaveLanguage(string languageId) => Save($"language:{languageId}");

        public bool TrySaveTheme(string themeId) => Save($"theme:{themeId}");

        private bool Save(string what)
        {
            SaveThreadId = Environment.CurrentManagedThreadId;
            Gate?.Wait(TimeSpan.FromSeconds(10));
            lock (Saved)
            {
                Saved.Add(what);
            }

            return Result;
        }
    }

    /// <summary>効かせる役の代役．効かせた順を覚え，効いているものも書き換える．最初に効いているものは，渡せる（渡さなければ，日本語とダーク）．</summary>
    /// <param name="languageId">最初に効いている言語の ID．</param>
    /// <param name="themeId">最初に効いているテーマの ID．</param>
    private sealed class RecordingSwitcher(string languageId = "ja", string themeId = "dark") : IAppearanceSwitcher
    {
        public string LanguageId { get; private set; } = languageId;

        public string ThemeId { get; private set; } = themeId;

        public List<string> Applied { get; } = [];

        /// <summary>効かせるのが呼ばれたスレッド．</summary>
        public int? ApplyThreadId { get; private set; }

        public void ApplyLanguage(string languageId)
        {
            ApplyThreadId = Environment.CurrentManagedThreadId;
            LanguageId = languageId;
            Applied.Add($"language:{languageId}");
        }

        public void ApplyTheme(string themeId)
        {
            ApplyThreadId = Environment.CurrentManagedThreadId;
            ThemeId = themeId;
            Applied.Add($"theme:{themeId}");
        }
    }

    /// <summary>画面を出さずに並べる（結び付けも働かせる）．設定の画面も，表示の節の画面だけも，並べられる．</summary>
    private static void Layout(FrameworkElement view, double height = 720)
    {
        FlushBindings();
        PinDpi(view);
        view.Measure(new Size(968, height));
        view.Arrange(new Rect(0, 0, 968, height));
        view.UpdateLayout();
        FlushBindings();
        view.UpdateLayout();
    }

    /// <summary>設定の画面を作って並べる（ウィンドウは作らない）．節は「表示」だけ．</summary>
    private static (SettingsView View, SettingsViewModel Settings, DisplaySectionViewModel Display) BuildDisplay(
        IDisplaySettingsStore store, IAppearanceSwitcher switcher, string themeResource = "Dark", string language = "ja", double height = 720)
    {
        var text = Localizer.Load(language);
        var display = new DisplaySectionViewModel(store, switcher, text);
        var settings = new SettingsViewModel([new SettingsSection(SettingsViewModel.DisplayKey, text["viewer.settings.section.display"], display)]);
        var view = new SettingsView { DataContext = settings };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load(themeResource));
        Layout(view, height);
        return (view, settings, display);
    }

    // 右には，選んだ節の名前（16，太め）と，その中身（表示の節）が出る．見出しの列は，右の領域とは別
    [Fact]
    public void Layout_ShowsTheTitleAndTheContentOfTheSelectedSection() => Sta.Run(() =>
    {
        var (view, _, display) = BuildDisplay(new NoStore(), new NoSwitcher());

        Assert.Equal("表示", view.SectionTitle.Text);
        Assert.Equal(16, view.SectionTitle.FontSize);
        Assert.Same(display, Assert.Single(Descendants<DisplaySectionView>(view)).DataContext);
        Assert.Empty(Descendants<ListBox>(view.ContentScroll));
    });

    // 言語を選ぶ部品は，幅の下限が 180（選んでいる項目の幅に縮まない）．効いている言語の名前を出す．
    // テーマのボタンは，名前を出し，効いているテーマが選ばれていて，それぞれ命令につながる
    [Fact]
    public void Layout_ChoiceBoxAndButtons_ShowTheNamesAndWhatIsInEffect() => Sta.Run(() =>
    {
        var (view, _, display) = BuildDisplay(new NoStore(), new NoSwitcher(), language: "en");

        var box = Assert.Single(Descendants<ComboBox>(view));
        Assert.Equal(180, box.MinWidth);
        Assert.True(box.ActualWidth >= 180, $"選ぶ部品の幅が 180 に届いていません（{box.ActualWidth}）．");
        Assert.Same(display.SelectedLanguage, box.SelectedItem);
        Assert.Equal("日本語（標準語）", Assert.Single(Descendants<TextBlock>(box)).Text);

        var buttons = Descendants<RadioButton>(view).ToArray();
        Assert.Equal(["Dark", "White", "Menhera Pink", "Jirai"], buttons.Select(button => button.Content));
        Assert.Equal([true, false, false, false], buttons.Select(button => button.IsChecked == true));
        Assert.Equal(display.Themes.Select(theme => theme.SelectCommand), buttons.Select(button => button.Command));
    });

    // 設定の画面の枠と，表示の節の画面の，部品を入れるだけの入れ物は，Tab の止まり所にしない（見えないフォーカスが止まらないように）
    [Fact]
    public void Containers_AreNotTabStops() => Sta.Run(() =>
    {
        var (view, _, _) = BuildDisplay(new NoStore(), new NoSwitcher());

        var containers = PlainContainers(view).ToArray();

        // 枠の，節の中身の入れ物と，表示の節の，テーマのボタンの並び
        Assert.Equal(2, containers.Length);
        Assert.All(containers, container => Assert.False(container.Focusable && container.IsTabStop));
    });

    // 別の見出しを選ぶと，見ている節が変わり，右の名前と中身が入れ替わる
    [Fact]
    public void Headings_ChoosingAnotherSection_ChangesTheTitleAndTheContent() => Sta.Run(() =>
    {
        var other = new SettingsSection("other", "別の節", new object());
        var text = Localizer.Load("ja");
        var display = new DisplaySectionViewModel(new NoStore(), new NoSwitcher(), text);
        var settings = new SettingsViewModel(
            [other, new SettingsSection(SettingsViewModel.DisplayKey, text["viewer.settings.section.display"], display)]);
        var view = new SettingsView { DataContext = settings };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load("Dark"));
        Layout(view);
        Assert.Equal("別の節", view.SectionTitle.Text);
        Assert.Empty(Descendants<DisplaySectionView>(view));

        Assert.Single(Descendants<ListBox>(view)).SelectedItem = settings.Sections[1];
        Layout(view);

        Assert.Same(settings.Sections[1], settings.Selected);
        Assert.Equal("表示", view.SectionTitle.Text);
        Assert.Single(Descendants<DisplaySectionView>(view));
    });

    // 見出しを Ctrl を押しながらクリックすると，選んでいた見出しの選択が外れる．そのときも，見ていた節を選び直す（見出しの見た目は選んだままで，中身は空にならない）
    [Fact]
    public void Headings_SelectionCleared_SelectsTheSectionAgain() => Sta.Run(() =>
    {
        var settings = new SettingsViewModel([new SettingsSection("a", "A", new object()), new SettingsSection("b", "B", new object())], "b");
        var view = new SettingsView { DataContext = settings };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load("Dark"));
        Layout(view);
        var headings = Assert.Single(Descendants<ListBox>(view));
        var item = Assert.IsType<ListBoxItem>(headings.ItemContainerGenerator.ContainerFromIndex(1));
        Assert.True(item.IsSelected);

        // Ctrl を押しながらのクリックは，項目の IsSelected を false にする（ListBox の中のクリックの処理と同じ経路）
        item.SetCurrentValue(ListBoxItem.IsSelectedProperty, false);

        Assert.True(item.IsSelected);
        Assert.Equal(1, headings.SelectedIndex);
        Assert.Equal("b", settings.Selected.Key);
    });

    // 中身が縦に収まらないときは，右側だけが縦にスクロールする（見出しの列は，スクロールの中に入っていない）
    [Fact]
    public void Layout_WhenTheContentDoesNotFit_ScrollsOnlyTheRightSide() => Sta.Run(() =>
    {
        var (view, _, _) = BuildDisplay(new NoStore(), new NoSwitcher(), height: 60);

        Assert.True(view.ContentScroll.ScrollableHeight > 0);
        Assert.Equal(Visibility.Visible, view.ContentScroll.ComputedVerticalScrollBarVisibility);
        Assert.Equal(Visibility.Collapsed, view.ContentScroll.ComputedHorizontalScrollBarVisibility);
        Assert.Empty(Descendants<ListBox>(view.ContentScroll));
    });

    /// <summary>
    /// 保存の代役を取り付けた設定の画面を作って並べる．この STA のスレッドを，画面のスレッドの代わりにする
    /// （保存が終わったあとの続きは，<see cref="PumpContext.RunUntil"/> を呼んだときに，このスレッドで動く）．
    /// </summary>
    private static (SettingsView View, DisplaySectionViewModel Vm, HeldStore Store, RecordingSwitcher Switcher, PumpContext Pump) StartSaving(
        bool saves, ManualResetEventSlim? gate)
    {
        var pump = PumpContext.Attach();
        var store = new HeldStore { Result = saves, Gate = gate };
        var switcher = new RecordingSwitcher();
        var (view, _, vm) = BuildDisplay(store, switcher);
        return (view, vm, store, switcher, pump);
    }

    // 画面を組み立てて，結び付けを処理しただけ（何も選んでいない）では，保存も，効かせることも起きない（見ているだけで，設定は書き換わらない）．
    // 効いている言語とテーマは，どちらも先頭の選択肢ではないものにして，選ばれた状態が，効いているものに合うことも見る
    [Fact]
    public void Layout_OnlyShowing_NeitherSavesNorApplies() => Sta.Run(() =>
    {
        // 保存が始まっていれば，その続きは，ここへ溜まるだけで動かない（保存している間のまま残る）ので，IsBusy で確かめられる
        PumpContext.Attach();
        var store = new HeldStore();
        var switcher = new RecordingSwitcher("ja-menhera", "jirai");

        var (view, _, vm) = BuildDisplay(store, switcher, themeResource: "Jirai", language: "ja-menhera");

        Assert.False(vm.IsBusy);
        Assert.Empty(store.Saved);
        Assert.Empty(switcher.Applied);
        Assert.Equal("ja-menhera", Assert.IsType<LanguageChoice>(Assert.Single(Descendants<ComboBox>(view)).SelectedItem).Id);
        Assert.Equal([false, false, false, true], Descendants<RadioButton>(view).Select(button => button.IsChecked == true));
    });

    // 言語を選んで，保存できたとき: 保存している間は，選んだ言語が見えて，選ぶ部品とボタンは押せない．保存できたら，効かせる．知らせは出ない
    [Fact]
    public void ChoosingALanguage_Saved_AppliesItAfterSaving() => Sta.Run(() =>
    {
        using var gate = new ManualResetEventSlim();
        var x = StartSaving(saves: true, gate);
        var box = Assert.Single(Descendants<ComboBox>(x.View));

        box.SelectedItem = x.Vm.Languages[2];      // 「English」を選ぶ（結び付けが，裏側へ入れる）
        FlushBindings();

        Assert.True(x.Vm.IsBusy);
        Assert.Equal("en", x.Vm.SelectedLanguage.Id);
        Assert.False(box.IsEnabled);
        Assert.All(Descendants<RadioButton>(x.View), button => Assert.False(button.IsEnabled));
        Assert.Empty(x.Switcher.Applied);

        gate.Set();
        x.Pump.RunUntil(() => x.Switcher.Applied.Count > 0);
        FlushBindings();

        Assert.Equal(["language:en"], x.Store.Saved);
        Assert.Equal(["language:en"], x.Switcher.Applied);
        Assert.Equal(Visibility.Collapsed, x.View.SectionMessage.Visibility);

        // 保存は，画面のスレッドの外で行い，効かせるのは，画面のスレッドに戻ってから
        // （この STA のスレッドは専用のもので，スレッドプールのスレッドではない．保存が同じスレッドで動けば，ID が一致してしまう）
        Assert.NotEqual(Environment.CurrentManagedThreadId, x.Store.SaveThreadId);
        Assert.Equal(Environment.CurrentManagedThreadId, x.Switcher.ApplyThreadId);
    });

    // 言語を選んで，保存できなかったとき: 効かせず，選択が効いている言語へ戻り，選ぶ部品とボタンが押せるようになり，「⚠ 」つきの知らせが，節の上の知らせの欄に出る
    [Fact]
    public void ChoosingALanguage_NotSaved_RevertsTheChoiceAndShowsTheWarning() => Sta.Run(() =>
    {
        using var gate = new ManualResetEventSlim();
        var x = StartSaving(saves: false, gate);
        var box = Assert.Single(Descendants<ComboBox>(x.View));
        var message = x.View.SectionMessage;
        Assert.Equal(Visibility.Collapsed, message.Visibility);      // 知らせは，あるときだけ

        box.SelectedItem = x.Vm.Languages[2];
        FlushBindings();
        gate.Set();
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        FlushBindings();

        Assert.Empty(x.Switcher.Applied);
        Assert.Same(x.Vm.Languages[0], box.SelectedItem);
        Assert.True(box.IsEnabled);
        Assert.All(Descendants<RadioButton>(x.View), button => Assert.True(button.IsEnabled));
        Assert.Equal(Visibility.Visible, message.Visibility);
        Assert.Equal("⚠ " + Localizer.Load("ja")["viewer.settings.save_failed"], message.Text);
    });

    // テーマのボタンを押して，保存できたとき: 保存している間は，押したテーマが選ばれた状態で見えて，選ぶ部品とボタンは押せない．保存できたら，効かせる
    [Fact]
    public void ChoosingATheme_Saved_AppliesItAfterSaving() => Sta.Run(() =>
    {
        using var gate = new ManualResetEventSlim();
        var x = StartSaving(saves: true, gate);
        var buttons = Descendants<RadioButton>(x.View).ToArray();

        Click(buttons[3]);                         // 「地雷系」を押す
        FlushBindings();

        Assert.True(x.Vm.IsBusy);
        Assert.Equal([false, false, false, true], buttons.Select(button => button.IsChecked == true));
        Assert.All(buttons, button => Assert.False(button.IsEnabled));
        Assert.False(Assert.Single(Descendants<ComboBox>(x.View)).IsEnabled);
        Assert.Empty(x.Switcher.Applied);

        gate.Set();
        x.Pump.RunUntil(() => x.Switcher.Applied.Count > 0);

        Assert.Equal(["theme:jirai"], x.Store.Saved);
        Assert.Equal(["theme:jirai"], x.Switcher.Applied);
        Assert.NotEqual(Environment.CurrentManagedThreadId, x.Store.SaveThreadId);
        Assert.Equal(Environment.CurrentManagedThreadId, x.Switcher.ApplyThreadId);
    });

    // テーマのボタンを押して，保存できなかったとき: 効かせず，効いているテーマのボタンが選ばれた状態に戻り，ボタンが押せるようになり，「⚠ 」つきの知らせが，節の上の知らせの欄に出る
    [Fact]
    public void ChoosingATheme_NotSaved_ChecksTheThemeInEffectAgainAndShowsTheWarning() => Sta.Run(() =>
    {
        using var gate = new ManualResetEventSlim();
        var x = StartSaving(saves: false, gate);
        var buttons = Descendants<RadioButton>(x.View).ToArray();
        var message = x.View.SectionMessage;
        Assert.Equal([true, false, false, false], buttons.Select(button => button.IsChecked == true));

        Click(buttons[1]);                         // 「白」を押す
        FlushBindings();
        Assert.Equal([false, true, false, false], buttons.Select(button => button.IsChecked == true));

        gate.Set();
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        FlushBindings();

        Assert.Empty(x.Switcher.Applied);
        Assert.Equal([true, false, false, false], buttons.Select(button => button.IsChecked == true));
        Assert.All(buttons, button => Assert.True(button.IsEnabled));
        Assert.Equal(Visibility.Visible, message.Visibility);
        Assert.StartsWith("⚠ ", message.Text, StringComparison.Ordinal);
    });

    // ここから下は，計画 2c で足した確かめ（見ている節への読み直しと，節の上の知らせの欄）

    /// <summary>読み直しの知らせが呼ばれた回数を，知らせの種類ごとに別々に数える節の裏側（読み直せる節の代役）．</summary>
    private sealed class CountingSection : IRefreshable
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

    /// <summary>読み直しが，いつも指定した例外で失敗する節の裏側（代役）．</summary>
    /// <param name="failure">読み直しで投げる（失敗として返す）例外．</param>
    private sealed class FailingSection(Exception failure) : IRefreshable
    {
        public Task RefreshAsync() => Task.FromException(failure);

        public Task TickAsync() => Task.CompletedTask;

        public Task ActivatedAsync() => Task.CompletedTask;
    }

    /// <summary>節の上の知らせを持つ節の裏側（代役）．知らせは，あとから入れ替えられる．変わったら通知する．</summary>
    private sealed class MessageSection : ObservableObject, ISectionMessage
    {
        private string? _message;

        public string? Message
        {
            get => _message;
            set => Set(ref _message, value);
        }
    }

    /// <summary>節を並べて，設定の画面を作って並べる（ウィンドウは作らない）．最初に見せるのは，先頭の節．</summary>
    /// <param name="sections">並べる節．</param>
    private static (SettingsView View, SettingsViewModel Settings) BuildSections(params SettingsSection[] sections)
    {
        var settings = new SettingsViewModel(sections);
        var view = new SettingsView { DataContext = settings };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load("Dark"));
        Layout(view);
        return (view, settings);
    }

    /// <summary>部品の上端の，設定の画面の中での縦の位置（下へ行くほど大きい）．</summary>
    private static double TopOf(SettingsView view, UIElement element) => element.TranslatePoint(new Point(0, 0), view).Y;

    /// <summary>
    /// 知らせの欄が出ていないことを確かめる．欄は畳まれて高さがなく，節の中身は，節の名前の下の余白（節の名前自身の Margin）のすぐ下に始まる
    /// （欄が，空の行や余白を残していない）．
    /// </summary>
    private static void AssertMessageIsGone(SettingsView view)
    {
        Assert.Equal(Visibility.Collapsed, view.SectionMessage.Visibility);
        Assert.Equal(0, view.SectionMessage.ActualHeight);
        var titleBottom = TopOf(view, view.SectionTitle) + view.SectionTitle.ActualHeight;
        Assert.Equal(titleBottom + view.SectionTitle.Margin.Bottom, TopOf(view, view.SectionContent), 3);
    }

    // 見出しで，前の節から別の節へ替えたとき，新しい節だけを 1 回読み直す．画面を組み立てただけ（最初の選択）では，どの節も読み直さない
    [Fact]
    public void Headings_SwitchingTheSection_RefreshesTheNewSectionOnce() => Sta.Run(() =>
    {
        var first = new CountingSection();
        var second = new CountingSection();
        var (view, settings) = BuildSections(new SettingsSection("a", "A", first), new SettingsSection("b", "B", second));
        Assert.Equal((0, 0, 0), first.Counts);
        Assert.Equal((0, 0, 0), second.Counts);

        Assert.Single(Descendants<ListBox>(view)).SelectedItem = settings.Sections[1];
        Layout(view);

        Assert.Same(settings.Sections[1], settings.Selected);
        Assert.Equal((1, 0, 0), second.Counts);      // 読み直しだけ．一定の間隔や前に出たときの知らせは，ここでは配らない
        Assert.Equal((0, 0, 0), first.Counts);
    });

    // 見出しを Ctrl を押しながらクリックして選択が外れ，同じ節を選び直す往復では，読み直さない（読み直すのは，別の節へ替わったときだけ）
    [Fact]
    public void Headings_SelectionCleared_DoesNotRefreshAnySection() => Sta.Run(() =>
    {
        var first = new CountingSection();
        var second = new CountingSection();
        var settings = new SettingsViewModel([new SettingsSection("a", "A", first), new SettingsSection("b", "B", second)], "b");
        var view = new SettingsView { DataContext = settings };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load("Dark"));
        Layout(view);
        var item = Assert.IsType<ListBoxItem>(Assert.Single(Descendants<ListBox>(view)).ItemContainerGenerator.ContainerFromIndex(1));
        Assert.True(item.IsSelected);

        item.SetCurrentValue(ListBoxItem.IsSelectedProperty, false);

        Assert.True(item.IsSelected);      // 選び直している（いまある処理は，そのまま働く）
        Assert.Equal((0, 0, 0), first.Counts);
        Assert.Equal((0, 0, 0), second.Counts);
    });

    // 別の節へ替えたときの読み直しで例外が起きたら，握りつぶさず，画面のスレッドの文脈へ流す（起動時に仕掛けた，予期しない例外の受け口に届く）
    [Fact]
    public void Headings_RefreshFailsAfterSwitching_ReachesTheUiContext() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var failure = new InvalidOperationException("読み直しの失敗");
        var (view, settings) = BuildSections(new SettingsSection("a", "A", new CountingSection()), new SettingsSection("b", "B", new FailingSection(failure)));

        Assert.Single(Descendants<ListBox>(view)).SelectedItem = settings.Sections[1];

        var thrown = Assert.Throws<InvalidOperationException>(() => pump.RunUntil(() => false));
        Assert.Same(failure, thrown);
    });

    // 節の裏側の Message に文を入れると，節の名前の下・節の中身の上に，知らせの欄が出る．文は「⚠ 」で始まり，見た目は注意の文（12，「注意」の色）．
    // null に戻すと欄は出なくなり，余白も残らない
    [Fact]
    public void SectionMessage_SectionHasAMessage_ShowsItBetweenTheTitleAndTheContent() => Sta.Run(() =>
    {
        var section = new MessageSection();
        var (view, _) = BuildSections(new SettingsSection("a", "A", section));
        AssertMessageIsGone(view);      // 知らせがないうちは，出ない
        var titleBottom = TopOf(view, view.SectionTitle) + view.SectionTitle.ActualHeight;

        section.Message = "保存できませんでした．";
        Layout(view);

        Assert.Equal(Visibility.Visible, view.SectionMessage.Visibility);
        Assert.Equal("⚠ 保存できませんでした．", view.SectionMessage.Text);
        Assert.Equal(12, view.SectionMessage.FontSize);
        Assert.Same(view.FindResource("DangerBrush"), view.SectionMessage.Foreground);
        Assert.True(view.SectionMessage.ActualHeight > 0);
        var messageTop = TopOf(view, view.SectionMessage);
        var messageBottom = messageTop + view.SectionMessage.ActualHeight;
        Assert.True(messageTop >= titleBottom, $"知らせの欄（上端 {messageTop}）が，節の名前の下端（{titleBottom}）より上にあります．");
        var contentTop = TopOf(view, view.SectionContent);
        Assert.True(contentTop >= messageBottom, $"節の中身（上端 {contentTop}）が，知らせの欄の下端（{messageBottom}）より上にあります．");

        // 別の文に替えると，替わる
        section.Message = "読めませんでした．";
        Layout(view);
        Assert.Equal("⚠ 読めませんでした．", view.SectionMessage.Text);

        section.Message = null;
        Layout(view);

        AssertMessageIsGone(view);
    });

    // 節の裏側が Message を持たない（ただの object）ときは，知らせの欄は出ず，余白も残らない
    [Fact]
    public void SectionMessage_SectionHasNoMessageProperty_IsCollapsed() => Sta.Run(() =>
    {
        var (view, _) = BuildSections(new SettingsSection("a", "A", new object()));

        AssertMessageIsGone(view);
    });

    // 知らせを出している節から，知らせを持たない節（ただの object）へ見出しで替えると，欄は消える（前の節の知らせが，残らない）．
    // 知らせを持つ節へ戻ると，その節の知らせがまた出る
    [Fact]
    public void SectionMessage_SwitchingToASectionWithoutAMessage_HidesTheMessage() => Sta.Run(() =>
    {
        var withMessage = new MessageSection { Message = "保存できませんでした．" };
        var (view, settings) = BuildSections(new SettingsSection("a", "A", withMessage), new SettingsSection("b", "B", new object()));
        Assert.Equal(Visibility.Visible, view.SectionMessage.Visibility);
        var headings = Assert.Single(Descendants<ListBox>(view));

        headings.SelectedItem = settings.Sections[1];
        Layout(view);

        AssertMessageIsGone(view);

        headings.SelectedItem = settings.Sections[0];
        Layout(view);

        Assert.Equal(Visibility.Visible, view.SectionMessage.Visibility);
        Assert.Equal("⚠ 保存できませんでした．", view.SectionMessage.Text);
    });

    // 表示の節（本物の裏側）で保存できなかったとき，「⚠ 」と知らせの文は，設定の画面の知らせの欄に出る．表示の節の画面の中には，知らせの部品がない
    [Fact]
    public void DisplaySection_SaveFails_TellsInTheFrame() => Sta.Run(() =>
    {
        using var gate = new ManualResetEventSlim();
        var x = StartSaving(saves: false, gate);
        var display = Assert.Single(Descendants<DisplaySectionView>(x.View));
        var sentence = Localizer.Load("ja")["viewer.settings.save_failed"];
        AssertMessageIsGone(x.View);

        Assert.Single(Descendants<ComboBox>(x.View)).SelectedItem = x.Vm.Languages[2];      // 「English」を選ぶ
        FlushBindings();
        gate.Set();
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        FlushBindings();

        Assert.Equal(sentence, x.Vm.Message);
        Assert.Equal(Visibility.Visible, x.View.SectionMessage.Visibility);
        Assert.Equal("⚠ " + sentence, x.View.SectionMessage.Text);
        Assert.Null(display.FindName("MessageText"));
        Assert.DoesNotContain(
            Descendants<TextBlock>(display),
            text => text.Text.Contains("⚠", StringComparison.Ordinal) || text.Text.Contains(sentence, StringComparison.Ordinal));
    });

    // ここから下は，計画 2c の組み立て（Task 10）で足した確かめ（表示の節のフォーカス，作り直しの途中の読み直し）

    /// <summary>画面が「読み込まれた」ことにする．ウィンドウを出さずに，Loaded を起こす．</summary>
    private static void RaiseLoaded(FrameworkElement element) => element.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));

    /// <summary>
    /// 表示の節の画面だけを作って並べる（設定の画面の枠なし）．読み込まれる（Loaded）のは，テストが起こしたとき．
    /// ウィンドウの代わりに，この画面を，フォーカスの範囲にする（論理的なフォーカスは，フォーカスの範囲ごとに 1 つ持つ．
    /// 本物のキーボードのフォーカスは，ウィンドウを出さないと入らないが，<c>Focus()</c> を呼ぶと，論理的なフォーカスは入る）．
    /// 入った部品は，<c>FocusManager.GetFocusedElement(section)</c> で見る．
    /// </summary>
    /// <param name="focus">裏側が頼む，フォーカスの先．</param>
    /// <param name="themeId">効いているテーマの ID．</param>
    private static (DisplaySectionView Section, DisplaySectionViewModel Vm) BuildDisplaySection(DisplayFocus focus, string themeId = "dark")
    {
        var vm = new DisplaySectionViewModel(new NoStore(), new RecordingSwitcher(themeId: themeId), Localizer.Load("ja"), focus);
        var section = new DisplaySectionView { DataContext = vm };
        section.Resources.MergedDictionaries.Add(ThemeLoader.Load("Dark"));
        FocusManager.SetIsFocusScope(section, true);
        Layout(section);
        return (section, vm);
    }

    // 読み込まれたとき，裏側が「言語」を頼んでいれば，言語を選ぶ部品へフォーカスを入れる．並べただけ（読み込まれる前）では，入れない
    [Fact]
    public void Loaded_AskedForTheLanguage_FocusesTheLanguageBox() => Sta.Run(() =>
    {
        var (section, _) = BuildDisplaySection(DisplayFocus.Language);
        Assert.Null(FocusManager.GetFocusedElement(section));

        RaiseLoaded(section);

        Assert.Same(section.LanguageBox, FocusManager.GetFocusedElement(section));
    });

    // 「テーマ」を頼んでいれば，選ばれているテーマのボタンへ入れる（効いているテーマが地雷系なら，4 つ目のボタン）
    [Fact]
    public void Loaded_AskedForTheTheme_FocusesTheSelectedThemeButton() => Sta.Run(() =>
    {
        var (section, _) = BuildDisplaySection(DisplayFocus.Theme, themeId: "jirai");
        var buttons = Descendants<RadioButton>(section).ToArray();
        Assert.Equal([false, false, false, true], buttons.Select(button => button.IsChecked == true));
        Assert.Null(FocusManager.GetFocusedElement(section));

        RaiseLoaded(section);

        Assert.Same(buttons[3], FocusManager.GetFocusedElement(section));
    });

    // 何も頼んでいなければ（最初の組み立て），読み込まれても，どこへも入れない
    [Fact]
    public void Loaded_AskedForNothing_FocusesNothing() => Sta.Run(() =>
    {
        var (section, _) = BuildDisplaySection(DisplayFocus.None);

        RaiseLoaded(section);

        Assert.Null(FocusManager.GetFocusedElement(section));
    });

    // 裏側が渡っていない画面が読み込まれても，何もしない（落ちない）
    [Fact]
    public void Loaded_WithoutAViewModel_DoesNothing() => Sta.Run(() =>
    {
        var section = new DisplaySectionView();
        FocusManager.SetIsFocusScope(section, true);

        RaiseLoaded(section);

        Assert.Null(FocusManager.GetFocusedElement(section));
    });

    // 同じ画面が続けて読み込まれても，入れるのは 1 回だけ（2 回目は，頼みが消えている）．
    // 1 回目のあと，論理的なフォーカスを外しておき，2 回目で入れ直さないことを見る
    [Fact]
    public void Loaded_RaisedTwice_FocusesOnlyOnce() => Sta.Run(() =>
    {
        var (section, vm) = BuildDisplaySection(DisplayFocus.Language);

        RaiseLoaded(section);
        Assert.Same(section.LanguageBox, FocusManager.GetFocusedElement(section));
        FocusManager.SetFocusedElement(section, null);
        RaiseLoaded(section);

        Assert.Null(FocusManager.GetFocusedElement(section));
        Assert.Equal(DisplayFocus.None, vm.Focus);
    });

    // 別の節を見てから表示の節へ戻ると，同じ裏側に新しい画面が読み込まれる．そのときは，もうフォーカスを入れない
    // （見出しをキーボードで替えているとき，節の中身へフォーカスが奪われないように）
    [Fact]
    public void Loaded_ComingBackToTheSection_DoesNotFocusAgain() => Sta.Run(() =>
    {
        var text = Localizer.Load("ja");
        var display = new DisplaySectionViewModel(new NoStore(), new NoSwitcher(), text, DisplayFocus.Language);
        var settings = new SettingsViewModel(
            [new SettingsSection("other", "別の節", new object()), new SettingsSection(SettingsViewModel.DisplayKey, text["viewer.settings.section.display"], display)],
            SettingsViewModel.DisplayKey);
        var view = new SettingsView { DataContext = settings };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load("Dark"));
        FocusManager.SetIsFocusScope(view, true);
        Layout(view);
        var first = DisplayViewOf(view);
        RaiseLoaded(first);
        Assert.Same(first.LanguageBox, FocusManager.GetFocusedElement(view));

        var headings = Assert.Single(Descendants<ListBox>(view));
        headings.SelectedItem = settings.Sections[0];
        Layout(view);
        Assert.Empty(Descendants<DisplaySectionView>(view));
        headings.SelectedItem = settings.Sections[1];
        Layout(view);
        FocusManager.SetFocusedElement(view, null);

        var second = DisplayViewOf(view);
        Assert.NotSame(first, second);
        RaiseLoaded(second);
        Assert.Null(FocusManager.GetFocusedElement(view));
    });

    /// <summary>設定の画面の中の，表示の節の画面．</summary>
    private static DisplaySectionView DisplayViewOf(SettingsView view) => Assert.Single(Descendants<DisplaySectionView>(view));

    /// <summary>
    /// 保存している間に押せなくする入れ物の，フォーカスの受け口を，代役にする（本物のフォーカスは，ウィンドウを出さないと入らない）．
    /// 入れ物に，フォーカスを戻す仕組みが付いていることも確かめる．戻すよう頼まれた部品を，頼まれた順に返す．
    /// </summary>
    /// <param name="section">表示の節の画面．</param>
    /// <param name="focused">いま，キーボードのフォーカスを持っている部品．</param>
    private static List<IInputElement> UseFakeFocus(DisplaySectionView section, IInputElement focused)
    {
        var restorer = FocusRestorer.Of(section.Body);
        Assert.NotNull(restorer);
        var restored = new List<IInputElement>();
        restorer.FocusedElement = () => focused;
        restorer.Focus = element =>
        {
            restored.Add(element);
            return true;
        };
        return restored;
    }

    // 保存している間に押せなくする入れ物には，フォーカスを戻す仕組みが付いていて，言語を選ぶ部品も，テーマのボタンも，その中にある
    [Fact]
    public void Body_RestoresFocus() => Sta.Run(() =>
    {
        var (view, _, _) = BuildDisplay(new NoStore(), new NoSwitcher());
        var section = DisplayViewOf(view);

        Assert.True(FocusRestorer.GetRestoresFocus(section.Body));
        Assert.NotNull(FocusRestorer.Of(section.Body));
        Assert.True(IsInside(section.LanguageBox, section.Body));
        Assert.All(Descendants<RadioButton>(section), button => Assert.True(IsInside(button, section.Body)));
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

    // 言語を選んで，保存できなかったとき: 押せるように戻ったあと，操作していた言語を選ぶ部品へ，フォーカスを戻す．保存している間は，戻さない
    [Fact]
    public void ChoosingALanguage_NotSaved_FocusReturnsToTheLanguageBox() => Sta.Run(() =>
    {
        using var gate = new ManualResetEventSlim();
        var x = StartSaving(saves: false, gate);
        var section = DisplayViewOf(x.View);
        var box = section.LanguageBox;
        var restored = UseFakeFocus(section, focused: box);

        box.SelectedItem = x.Vm.Languages[2];      // 「English」を選ぶ
        FlushBindings();
        FlushInput();

        Assert.True(x.Vm.IsBusy);
        Assert.False(section.Body.IsEnabled);
        Assert.Empty(restored);

        gate.Set();
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        FlushBindings();
        FlushInput();

        Assert.True(box.IsEnabled);
        Assert.Same(x.Vm.Languages[0], box.SelectedItem);
        Assert.Same(box, Assert.Single(restored));
    });

    // テーマのボタンを押して，保存できなかったとき: 押せるように戻ったあと，押したボタンへ，フォーカスを戻す．保存している間は，戻さない
    [Fact]
    public void ChoosingATheme_NotSaved_FocusReturnsToTheButtonPressed() => Sta.Run(() =>
    {
        using var gate = new ManualResetEventSlim();
        var x = StartSaving(saves: false, gate);
        var section = DisplayViewOf(x.View);
        var buttons = Descendants<RadioButton>(x.View).ToArray();
        var restored = UseFakeFocus(section, focused: buttons[1]);

        Click(buttons[1]);                         // 「白」を押す
        FlushBindings();
        FlushInput();

        Assert.True(x.Vm.IsBusy);
        Assert.False(section.Body.IsEnabled);
        Assert.Empty(restored);

        gate.Set();
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        FlushBindings();
        FlushInput();

        Assert.All(buttons, button => Assert.True(button.IsEnabled));
        Assert.Equal([true, false, false, false], buttons.Select(button => button.IsChecked == true));
        Assert.Same(buttons[1], Assert.Single(restored));
    });

    // 保存の間に，フォーカスが節の外（見出しの列など）へ移っていたら，保存できなかったあとも，戻さない（利用者が選んだものを奪わない）
    [Fact]
    public void ChoosingALanguage_NotSaved_FocusOutsideTheSection_IsNotTaken() => Sta.Run(() =>
    {
        using var gate = new ManualResetEventSlim();
        var x = StartSaving(saves: false, gate);
        var section = DisplayViewOf(x.View);
        var restored = UseFakeFocus(section, focused: new Button());

        section.LanguageBox.SelectedItem = x.Vm.Languages[2];
        FlushBindings();
        gate.Set();
        x.Pump.RunUntil(() => !x.Vm.IsBusy);
        FlushBindings();
        FlushInput();

        Assert.Empty(restored);
    });

    // 言語やテーマを替えて作り直すとき，古い設定の画面は，木から外れる前に，裏側が外れる（本物の枠の中では，DataContext が null に替わる）．
    // 古い見出しには，選択の変わった知らせが出る．その知らせで，新しい節が余分に読み直されない（読み直しは，ウィンドウが配る 1 回だけ）．
    // 裏側が null になる場合と，念のため，新しい節の並びへ丸ごと替わる場合の，どちらも，どの節も読み直さない（例外も出ない）
    [Theory]
    [InlineData("a", true)]
    [InlineData("b", true)]
    [InlineData("a", false)]
    [InlineData("b", false)]
    public void DataContext_ReplacedOrCleared_DoesNotRefreshAnySection(string selectedKey, bool cleared) => Sta.Run(() =>
    {
        var oldSections = new[] { new CountingSection(), new CountingSection() };
        var newSections = new[] { new CountingSection(), new CountingSection() };
        var view = new SettingsView
        {
            DataContext = new SettingsViewModel(
                [new SettingsSection("a", "A", oldSections[0]), new SettingsSection("b", "B", oldSections[1])], selectedKey),
        };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load("Dark"));
        Layout(view);

        view.DataContext = cleared
            ? null
            : new SettingsViewModel(
                [new SettingsSection("a", "A", newSections[0]), new SettingsSection("b", "B", newSections[1])], selectedKey);
        Layout(view);

        Assert.All(oldSections, section => Assert.Equal((0, 0, 0), section.Counts));
        Assert.All(newSections, section => Assert.Equal((0, 0, 0), section.Counts));
    });
}
