using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class SettingsViewModelTests
{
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
}
