using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class SettingsViewModelTests
{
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

    // 最初の節を見せる．キーを渡されたら，その節．知らないキーなら，最初の節
    [Theory]
    [InlineData(null, "a")]
    [InlineData("b", "b")]
    [InlineData("no-such-section", "a")]
    public void Constructor_SelectsTheSectionForTheKey(string? selectedKey, string expected)
    {
        var vm = new SettingsViewModel([new SettingsSection("a", "A", new object()), new SettingsSection("b", "B", new object())], selectedKey);
        Assert.Equal(expected, vm.Selected.Key);
    }

    // 節が 1 つもない設定の画面は作れない（最初に見せる節がない）
    [Fact]
    public void Constructor_NoSections_Throws() => Assert.Throws<ArgumentException>(() => new SettingsViewModel([]));

    // 見出しの選択が外れても（Ctrl を押しながらクリック），見ている節は変えない
    [Fact]
    public void Selected_SetToNull_KeepsTheCurrentSection()
    {
        var vm = new SettingsViewModel([new SettingsSection("a", "A", new object())]);
        vm.Selected = null!;
        Assert.Equal("a", vm.Selected.Key);
    }

    // ここから下は，計画のテストに足した確かめ（枠の裏側 ShellViewModel のテストと同じ見方）

    // 見ている節を変えたら，Selected の変更だけが通知される．外れた（null）ときは，何も通知しない
    [Fact]
    public void Selected_Changed_RaisesPropertyChangedOnlyForARealChange()
    {
        var second = new SettingsSection("b", "B", new object());
        var vm = new SettingsViewModel([new SettingsSection("a", "A", new object()), second]);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.Selected = null!;
        Assert.Empty(raised);

        vm.Selected = second;
        Assert.Equal([nameof(SettingsViewModel.Selected)], raised);
        Assert.Same(second, vm.Selected);
    }

    // 渡した一覧をあとから変えても，節の並びは変わらない（中で写しを持つ）
    [Fact]
    public void Constructor_ListChangedAfterwards_DoesNotChangeTheSections()
    {
        var sections = new List<SettingsSection> { new("a", "A", new object()) };
        var vm = new SettingsViewModel(sections);

        sections.Add(new SettingsSection("b", "B", new object()));

        Assert.Single(vm.Sections);
    }

    // 節のキーは，あとの区切りで足す節の分も含めて，4 つ．作り直したあとに，見ていた節を探すために使うので，値は変えない
    [Fact]
    public void SectionKeys_AreTheFourFixedNames()
    {
        Assert.Equal("recording", SettingsViewModel.RecordingKey);
        Assert.Equal("emulators", SettingsViewModel.EmulatorsKey);
        Assert.Equal("startup", SettingsViewModel.StartupKey);
        Assert.Equal("display", SettingsViewModel.DisplayKey);
    }

    // 見ている節が読み直せるなら，3 つの知らせ（読み直し，一定の間隔，前に出たとき）は，その節だけに，1 回ずつ届く．見ていない節には届かない
    [Fact]
    public async Task RefreshAsync_SelectedSectionIsRefreshable_ForwardsOnlyToIt()
    {
        var first = new CountingSection();
        var second = new CountingSection();
        var vm = new SettingsViewModel([new SettingsSection("a", "A", first), new SettingsSection("b", "B", second)]);
        vm.Selected = vm.Sections[1];

        await vm.RefreshAsync();
        await vm.TickAsync();
        await vm.ActivatedAsync();

        Assert.Equal((1, 1, 1), second.Counts);
        Assert.Equal((0, 0, 0), first.Counts);
    }

    // 見ている節が読み直せなくても（裏側が IRefreshable ではない），3 つの知らせは，例外にならず，何も起こさずに終わる
    [Fact]
    public async Task RefreshAsync_SelectedSectionIsNotRefreshable_DoesNothing()
    {
        var vm = new SettingsViewModel([new SettingsSection("a", "A", new object())]);

        await vm.RefreshAsync();
        await vm.TickAsync();
        await vm.ActivatedAsync();

        // 返す Task は，すぐ終わっている（待たせない）
        Assert.True(vm.RefreshAsync().IsCompletedSuccessfully);
        Assert.True(vm.TickAsync().IsCompletedSuccessfully);
        Assert.True(vm.ActivatedAsync().IsCompletedSuccessfully);
    }
}
