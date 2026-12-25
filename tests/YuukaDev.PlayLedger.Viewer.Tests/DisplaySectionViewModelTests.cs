using System.ComponentModel;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class DisplaySectionViewModelTests
{
    /// <summary>保存の代役．呼ばれた順を覚える．結果と，途中で止めるための門を，差し替えられる．</summary>
    private sealed class FakeStore : IDisplaySettingsStore
    {
        public List<string> Saved { get; } = [];
        public bool Result { get; set; } = true;
        public ManualResetEventSlim? Gate { get; set; }

        public bool TrySaveLanguage(string languageId) => Save($"language:{languageId}");

        public bool TrySaveTheme(string themeId) => Save($"theme:{themeId}");

        private bool Save(string what)
        {
            Gate?.Wait(TimeSpan.FromSeconds(10));
            lock (Saved)
            {
                Saved.Add(what);
            }

            return Result;
        }
    }

    /// <summary>効かせる役の代役．</summary>
    private sealed class FakeSwitcher : IAppearanceSwitcher
    {
        public string LanguageId { get; set; } = "ja";
        public string ThemeId { get; set; } = "dark";
        public List<string> Applied { get; } = [];

        public void ApplyLanguage(string languageId)
        {
            LanguageId = languageId;
            Applied.Add($"language:{languageId}");
        }

        public void ApplyTheme(string themeId)
        {
            ThemeId = themeId;
            Applied.Add($"theme:{themeId}");
        }
    }

    private static (DisplaySectionViewModel Vm, FakeStore Store, FakeSwitcher Switcher) Make(string shownLanguage = "ja")
    {
        var store = new FakeStore();
        var switcher = new FakeSwitcher();
        return (new DisplaySectionViewModel(store, switcher, Localizer.Load(shownLanguage)), store, switcher);
    }

    // 言語の選択肢は 5 つ．どの言語で表示していても，その言語自身の書き方で出す
    [Theory]
    [InlineData("ja")]
    [InlineData("en")]
    public void Languages_AreTheFiveInOrderWithTheirOwnNames(string shownLanguage)
    {
        var (vm, _, _) = Make(shownLanguage);
        Assert.Equal(
            [
                new LanguageChoice("ja", "日本語（標準語）"), new LanguageChoice("ja-kansai", "関西弁"), new LanguageChoice("en", "English"),
                new LanguageChoice("ja-inmu", "淫夢語録"), new LanguageChoice("ja-menhera", "メンヘラ"),
            ],
            vm.Languages);
    }

    // テーマの選択肢は 4 つ．名前は，表示している言語で出す．効いているテーマが選ばれている
    [Fact]
    public void Themes_AreTheFourInOrderNamedInTheShownLanguage()
    {
        var (vm, _, _) = Make("en");
        Assert.Equal(["dark", "white", "menhera-pink", "jirai"], vm.Themes.Select(theme => theme.Id));
        Assert.Equal(["Dark", "White", "Menhera Pink", "Jirai"], vm.Themes.Select(theme => theme.Name));
        Assert.Equal([true, false, false, false], vm.Themes.Select(theme => theme.IsSelected));
    }

    // 選んでいる言語は，効いている言語から始まる
    [Fact]
    public void SelectedLanguage_IsTheLanguageInEffect() => Assert.Equal("ja", Make().Vm.SelectedLanguage.Id);

    // 選ぶと，保存してから，効かせる
    [Fact]
    public async Task SelectLanguageAsync_Saved_AppliesIt()
    {
        var (vm, store, switcher) = Make();
        await vm.SelectLanguageAsync("ja-menhera");
        Assert.Equal(["language:ja-menhera"], store.Saved);
        Assert.Equal(["language:ja-menhera"], switcher.Applied);
        Assert.Null(vm.Message);
        Assert.False(vm.IsBusy);
    }

    // 保存できなければ，効かせない．選択を元へ戻して，知らせる（次に開いたときに元へ戻る状態を，作らない）
    [Fact]
    public async Task SelectLanguageAsync_NotSaved_DoesNotApplyAndRevertsAndTells()
    {
        var (vm, store, switcher) = Make();
        store.Result = false;
        await vm.SelectLanguageAsync("en");
        Assert.Empty(switcher.Applied);
        Assert.Equal("ja", vm.SelectedLanguage.Id);
        Assert.Equal(Localizer.Load("ja")["viewer.settings.save_failed"], vm.Message);
        Assert.False(vm.IsBusy);
    }

    // いま効いているものを選び直しても，何もしない（見ているだけで，設定を書き換えない）
    [Fact]
    public async Task SelectAsync_SameAsInEffect_DoesNothing()
    {
        var (vm, store, switcher) = Make();
        await vm.SelectLanguageAsync("ja");
        await vm.SelectThemeAsync("dark");
        Assert.Empty(store.Saved);
        Assert.Empty(switcher.Applied);
    }

    // 保存が終わる前に次を選んでも，受け付けない（保存された値と，効いている値を，食い違わせない）
    [Fact]
    public async Task SelectAsync_WhileSaving_IsIgnored()
    {
        var (vm, store, switcher) = Make();
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;

        var first = vm.SelectLanguageAsync("en");
        Assert.True(vm.IsBusy);
        await vm.SelectLanguageAsync("ja-kansai");
        await vm.SelectThemeAsync("white");
        gate.Set();
        await first;

        Assert.Equal(["language:en"], store.Saved);
        Assert.Equal(["language:en"], switcher.Applied);
    }

    // テーマを選ぶと，言語と同じく，保存してから，効かせる
    [Fact]
    public async Task SelectThemeAsync_Saved_AppliesIt()
    {
        var (vm, store, switcher) = Make();
        await vm.SelectThemeAsync("jirai");
        Assert.Equal(["theme:jirai"], store.Saved);
        Assert.Equal(["theme:jirai"], switcher.Applied);
    }

    // テーマが保存できなければ，効かせない．効いているテーマが選ばれた状態のまま残り，知らせる
    [Fact]
    public async Task SelectThemeAsync_NotSaved_KeepsTheThemeInEffectSelectedAndTells()
    {
        var (vm, store, switcher) = Make();
        store.Result = false;
        await vm.SelectThemeAsync("white");
        Assert.Empty(switcher.Applied);
        Assert.Equal([true, false, false, false], vm.Themes.Select(theme => theme.IsSelected));
        Assert.NotNull(vm.Message);
    }

    // ここから下は，計画のテストに足した確かめ

    // 効いている言語とテーマが，選ばれた状態で始まる．知らない ID は，既定（日本語，ダーク）として出す
    [Theory]
    [InlineData("ja-menhera", "jirai", "ja-menhera", 3)]
    [InlineData("no-such-language", "no-such-theme", "ja", 0)]
    public void Constructor_ShowsTheLanguageAndTheThemeInEffect(string language, string theme, string expectedLanguage, int expectedTheme)
    {
        var switcher = new FakeSwitcher { LanguageId = language, ThemeId = theme };
        var vm = new DisplaySectionViewModel(new FakeStore(), switcher, Localizer.Load("ja"));

        Assert.Equal(expectedLanguage, vm.SelectedLanguage.Id);
        Assert.Same(vm.Themes[expectedTheme], Assert.Single(vm.Themes, choice => choice.IsSelected));
    }

    // 保存している間は，選んだものが選ばれた状態で出る．保存できなければ，効いているものに戻る
    [Fact]
    public async Task SelectAsync_WhileSaving_ShowsTheChosenOnesAndRevertsWhenNotSaved()
    {
        var (vm, store, _) = Make();
        store.Result = false;
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;

        var language = vm.SelectLanguageAsync("en");
        Assert.Equal("en", vm.SelectedLanguage.Id);
        gate.Set();
        await language;
        Assert.Equal("ja", vm.SelectedLanguage.Id);

        gate.Reset();
        var theme = vm.SelectThemeAsync("white");
        Assert.Equal([false, true, false, false], vm.Themes.Select(choice => choice.IsSelected));
        gate.Set();
        await theme;
        Assert.Equal([true, false, false, false], vm.Themes.Select(choice => choice.IsSelected));
    }

    // 保存の前後で，画面が見ている値（保存している間，選択，知らせ）が変わったことを知らせる
    [Fact]
    public async Task SelectLanguageAsync_NotSaved_RaisesPropertyChangedForBusyMessageAndSelection()
    {
        var (vm, store, _) = Make();
        store.Result = false;
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await vm.SelectLanguageAsync("en");

        Assert.Equal(
            [nameof(DisplaySectionViewModel.IsBusy), nameof(DisplaySectionViewModel.Message), nameof(DisplaySectionViewModel.SelectedLanguage)],
            raised.Distinct().Order());
    }

    // 選択肢にない ID と，選択が外れたこと（null）は，受け付けない（保存も，効かせることもしない）
    [Fact]
    public async Task Select_UnknownIdOrNull_IsIgnored()
    {
        var (vm, store, switcher) = Make();

        await vm.SelectLanguageAsync("no-such-language");
        await vm.SelectThemeAsync("no-such-theme");
        vm.SelectedLanguage = null!;

        Assert.Empty(store.Saved);
        Assert.Empty(switcher.Applied);
        Assert.False(vm.IsBusy);
        Assert.Equal("ja", vm.SelectedLanguage.Id);
    }

    // ここから下は，計画 2c で足した確かめ（作り直したあとの，フォーカスの頼み）

    // フォーカスの先は，渡したとおりに持つ
    [Theory]
    [InlineData(DisplayFocus.None)]
    [InlineData(DisplayFocus.Language)]
    [InlineData(DisplayFocus.Theme)]
    public void Constructor_FocusGiven_KeepsIt(DisplayFocus focus)
    {
        var vm = new DisplaySectionViewModel(new FakeStore(), new FakeSwitcher(), Localizer.Load("ja"), focus);

        Assert.Equal(focus, vm.Focus);
    }

    // フォーカスの先を渡さなければ，どこへも入れない（最初の組み立て）
    [Fact]
    public void Constructor_FocusNotGiven_AsksForNone() => Assert.Equal(DisplayFocus.None, Make().Vm.Focus);

    // フォーカスの頼みは，受け取れるのは 1 回だけ．受け取ったあとは None に戻る
    // （別の節を見てから戻ると，同じ裏側に新しい画面が読み込まれる．そのたびに，フォーカスを奪い直さないため）
    [Theory]
    [InlineData(DisplayFocus.Language)]
    [InlineData(DisplayFocus.Theme)]
    public void TakeFocus_Asked_ReturnsItOnlyOnce(DisplayFocus focus)
    {
        var vm = new DisplaySectionViewModel(new FakeStore(), new FakeSwitcher(), Localizer.Load("ja"), focus);

        Assert.Equal(focus, vm.TakeFocus());
        Assert.Equal(DisplayFocus.None, vm.Focus);
        Assert.Equal(DisplayFocus.None, vm.TakeFocus());
    }

    // 頼みがなければ，受け取っても None のまま
    [Fact]
    public void TakeFocus_NotAsked_ReturnsNone() => Assert.Equal(DisplayFocus.None, Make().Vm.TakeFocus());

    // ここから下は，知らせを消すときと，通知先が例外を投げたときの確かめ

    /// <summary>言語かテーマ（<paramref name="what"/>）を，<paramref name="turn"/> 回目に選ぶ．回ごとに，別のものを選ぶ．</summary>
    private static Task Choose(DisplaySectionViewModel vm, string what, int turn) => what == "language"
        ? vm.SelectLanguageAsync(new[] { "en", "ja-kansai", "ja-inmu" }[turn])
        : vm.SelectThemeAsync(new[] { "white", "jirai", "menhera-pink" }[turn]);

    // 保存できなかった知らせは，次の選びを始めたときに消える（保存している間は出ない）．また保存できなければ，また出る．保存できたら，出ない
    [Theory]
    [InlineData("language")]
    [InlineData("theme")]
    public async Task SelectAsync_AfterNotSaved_ClearsTheNoticeWhenTheNextSavingStarts(string what)
    {
        var (vm, store, _) = Make();
        var notice = Localizer.Load("ja")["viewer.settings.save_failed"];
        store.Result = false;
        await Choose(vm, what, turn: 0);
        Assert.Equal(notice, vm.Message);

        using var gate = new ManualResetEventSlim();
        store.Gate = gate;
        var next = Choose(vm, what, turn: 1);
        Assert.True(vm.IsBusy);
        Assert.Null(vm.Message);
        gate.Set();
        await next;
        Assert.Equal(notice, vm.Message);

        store.Result = true;
        await Choose(vm, what, turn: 2);

        Assert.Null(vm.Message);
    }

    // 通知先（画面の結び付けなど）が，保存の前の通知（保存している間の印，前の知らせを消す，選んだものを見せる）で例外を投げても，
    // 保存している間の印が真のまま残らない．例外は外へ出る（保存は始めない）．次の選びは受け付ける
    [Theory]
    [InlineData("language", nameof(DisplaySectionViewModel.IsBusy))]
    [InlineData("language", nameof(DisplaySectionViewModel.Message))]
    [InlineData("language", nameof(DisplaySectionViewModel.SelectedLanguage))]
    [InlineData("theme", nameof(ThemeChoice.IsSelected))]
    public async Task SelectAsync_NotificationBeforeSavingThrows_DoesNotLeaveItBusy(string what, string property)
    {
        var (vm, store, _) = Make();

        // 前の知らせがある状態にする（知らせを消すときの通知も起きるように）
        store.Result = false;
        await Choose(vm, what, turn: 0);
        store.Result = true;
        store.Saved.Clear();

        var failure = new InvalidOperationException("通知先の誤り");
        var armed = true;
        void Throw(object? sender, PropertyChangedEventArgs e)
        {
            if (armed && e.PropertyName == property)
            {
                armed = false;
                throw failure;
            }
        }

        vm.PropertyChanged += Throw;
        foreach (var theme in vm.Themes)
        {
            theme.PropertyChanged += Throw;
        }

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => Choose(vm, what, turn: 1));

        Assert.Same(failure, thrown);
        Assert.False(vm.IsBusy);
        Assert.Empty(store.Saved);

        await Choose(vm, what, turn: 2);

        Assert.Single(store.Saved);
        Assert.False(vm.IsBusy);
    }
}
