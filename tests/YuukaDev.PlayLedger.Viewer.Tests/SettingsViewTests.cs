using System.Collections.Concurrent;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using YuukaDev.PlayLedger.Core.Localization;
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

    // ここから下は，brief のテストに足した確かめ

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

    /// <summary>効かせる役の代役．効かせた順を覚え，効いているものも書き換える．</summary>
    private sealed class RecordingSwitcher : IAppearanceSwitcher
    {
        public string LanguageId { get; private set; } = "ja";

        public string ThemeId { get; private set; } = "dark";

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

    /// <summary>
    /// 画面のスレッドの代わりの同期の文脈．await の続きとして Post された処理を，<see cref="RunUntil"/> を呼んだスレッド（STA のスレッド）で動かす
    /// （製品では，続きが UI のスレッドで動く．ここでも，値の書き換えと画面の更新が，同じスレッドで起きるようにする）．
    /// </summary>
    private sealed class PumpContext : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];

        /// <inheritdoc />
        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

        /// <summary>条件がそろうまで，Post された処理をこのスレッドで動かし続ける．上限は 10 秒．</summary>
        public void RunUntil(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (!condition())
            {
                if (DateTime.UtcNow > deadline)
                {
                    throw new TimeoutException("上限の時間までに，条件がそろいませんでした．");
                }

                if (_queue.TryTake(out var item, TimeSpan.FromMilliseconds(20)))
                {
                    item.Callback(item.State);
                }
            }
        }
    }

    /// <summary>
    /// 結び付けを働かせる．結び付けは，値が変わった直後ではなく，ディスパッチャが次に処理するとき（DataBind の優先度）に働く．
    /// 製品ではメッセージが回るので気にならないが，テストでは回らないので，ここで 1 回処理させる．
    /// </summary>
    private static void FlushBindings() => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => { }));

    /// <summary>画面を出さずに並べる（結び付けも働かせる）．</summary>
    private static void Layout(SettingsView view, double height = 720)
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

    /// <summary>ボタンを押す．押した動き（選ぶ → 命令を実行）は <c>ButtonBase.OnClick</c> が受け持つので，マウスを使わずに，それを呼ぶ．</summary>
    private static void Click(ButtonBase button)
    {
        var method = typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method.Invoke(button, null);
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
        var pump = new PumpContext();
        SynchronizationContext.SetSynchronizationContext(pump);
        var store = new HeldStore { Result = saves, Gate = gate };
        var switcher = new RecordingSwitcher();
        var (view, _, vm) = BuildDisplay(store, switcher);
        return (view, vm, store, switcher, pump);
    }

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
        Assert.Equal(Visibility.Collapsed, Assert.Single(Descendants<DisplaySectionView>(x.View)).MessageText.Visibility);

        // 保存は，画面のスレッドの外で行い，効かせるのは，画面のスレッドに戻ってから
        // （この STA のスレッドは専用のもので，スレッドプールのスレッドではない．保存が同じスレッドで動けば，ID が一致してしまう）
        Assert.NotEqual(Environment.CurrentManagedThreadId, x.Store.SaveThreadId);
        Assert.Equal(Environment.CurrentManagedThreadId, x.Switcher.ApplyThreadId);
    });

    // 言語を選んで，保存できなかったとき: 効かせず，選択が効いている言語へ戻り，選ぶ部品とボタンが押せるようになり，「⚠ 」つきの知らせが出る
    [Fact]
    public void ChoosingALanguage_NotSaved_RevertsTheChoiceAndShowsTheWarning() => Sta.Run(() =>
    {
        using var gate = new ManualResetEventSlim();
        var x = StartSaving(saves: false, gate);
        var box = Assert.Single(Descendants<ComboBox>(x.View));
        var message = Assert.Single(Descendants<DisplaySectionView>(x.View)).MessageText;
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

    // テーマのボタンを押して，保存できなかったとき: 効かせず，効いているテーマのボタンが選ばれた状態に戻り，ボタンが押せるようになり，「⚠ 」つきの知らせが出る
    [Fact]
    public void ChoosingATheme_NotSaved_ChecksTheThemeInEffectAgainAndShowsTheWarning() => Sta.Run(() =>
    {
        using var gate = new ManualResetEventSlim();
        var x = StartSaving(saves: false, gate);
        var buttons = Descendants<RadioButton>(x.View).ToArray();
        var message = Assert.Single(Descendants<DisplaySectionView>(x.View)).MessageText;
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
}
