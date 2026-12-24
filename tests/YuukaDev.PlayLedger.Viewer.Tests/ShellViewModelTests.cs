namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class ShellViewModelTests
{
    // 並べた画面のうち，最初の 1 つを選んだ状態で始まる
    [Fact]
    public void Constructor_SelectsTheFirstScreen()
    {
        var first = new ScreenEntry("日", new object());
        var shell = new ShellViewModel([first, new ScreenEntry("週・月", new object())]);
        Assert.Same(first, shell.Selected);
        Assert.Equal(2, shell.Screens.Count);
    }

    // 選ぶ画面を変えたら，Selected の変更だけが通知される
    [Fact]
    public void Selected_Changed_RaisesPropertyChanged()
    {
        var second = new ScreenEntry("週・月", new object());
        var shell = new ShellViewModel([new ScreenEntry("日", new object()), second]);
        var raised = new List<string?>();
        shell.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        shell.Selected = second;

        Assert.Equal([nameof(ShellViewModel.Selected)], raised);
    }

    // 画面が 1 つもないナビは作れない（最初に選ぶ画面がない）
    [Fact]
    public void Constructor_NoScreens_Throws() => Assert.Throws<ArgumentException>(() => new ShellViewModel([]));

    // ナビの項目を Ctrl を押しながらクリックすると選択が外れ，null が入ってくる．そのときも，いま選んでいる画面を残し，何も通知しない
    [Fact]
    public void Selected_SetToNull_KeepsTheCurrentScreenAndRaisesNothing()
    {
        var first = new ScreenEntry("日", new object());
        var shell = new ShellViewModel([first]);
        var raised = new List<string?>();
        shell.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        shell.Selected = null!;

        Assert.Same(first, shell.Selected);
        Assert.Empty(raised);
    }

    // 渡した一覧をあとから変えても，ナビの画面は変わらない（中で写しを持つ）
    [Fact]
    public void Constructor_ListChangedAfterwards_DoesNotChangeTheScreens()
    {
        var screens = new List<ScreenEntry> { new("日", new object()) };
        var shell = new ShellViewModel(screens);

        screens.Add(new ScreenEntry("週・月", new object()));

        Assert.Single(shell.Screens);
    }

    // 並びを入れ替えると，新しい画面が並び，指定した位置の画面が選ばれる
    [Fact]
    public void Replace_SwapsTheScreensAndSelectsTheGivenPosition()
    {
        var shell = new ShellViewModel([new ScreenEntry("日", new object()), new ScreenEntry("設定", new object())]);
        var day = new ScreenEntry("Day", new object());
        var settings = new ScreenEntry("Settings", new object());

        shell.Replace([day, settings], selectedIndex: 1);

        Assert.Equal([day, settings], shell.Screens);
        Assert.Same(settings, shell.Selected);
        Assert.Equal(1, shell.SelectedIndex);
    }

    // 知らせる順番は，並び → 選んでいる画面（ナビが，新しい並びの中から，選んでいる画面を探せるように）
    [Fact]
    public void Replace_RaisesScreensThenSelected()
    {
        var shell = new ShellViewModel([new ScreenEntry("日", new object())]);
        var raised = new List<string?>();
        shell.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        shell.Replace([new ScreenEntry("Day", new object())], selectedIndex: 0);

        Assert.Equal([nameof(ShellViewModel.Screens), nameof(ShellViewModel.Selected)], raised);
    }

    // 位置が範囲の外なら，最初の画面を選ぶ
    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    public void Replace_IndexOutOfRange_SelectsTheFirst(int index)
    {
        var shell = new ShellViewModel([new ScreenEntry("日", new object())]);
        var first = new ScreenEntry("Day", new object());

        shell.Replace([first, new ScreenEntry("Settings", new object())], index);

        Assert.Same(first, shell.Selected);
    }

    // 画面を 1 つも渡さずに入れ替えようとすると，例外にする（最初に選ぶ画面がなくなる）
    [Fact]
    public void Replace_NoScreens_Throws()
    {
        var shell = new ShellViewModel([new ScreenEntry("日", new object())]);
        Assert.Throws<ArgumentException>(() => shell.Replace([], 0));
    }

    // 入れ替えで渡した一覧をあとから変えても，ナビの画面は変わらない（中で写しを持つ）
    [Fact]
    public void Replace_ListChangedAfterwards_DoesNotChangeTheScreens()
    {
        var shell = new ShellViewModel([new ScreenEntry("日", new object())]);
        var screens = new List<ScreenEntry> { new("Day", new object()) };
        shell.Replace(screens, 0);

        screens.Add(new ScreenEntry("Settings", new object()));

        Assert.Single(shell.Screens);
    }

    // 選んでいる画面の位置は，作った直後は 0，選ぶ画面を変えたらその位置になり，並びにない画面を選んでいれば −1
    [Fact]
    public void SelectedIndex_FollowsTheSelectedScreen()
    {
        var second = new ScreenEntry("週・月", new object());
        var shell = new ShellViewModel([new ScreenEntry("日", new object()), second]);
        Assert.Equal(0, shell.SelectedIndex);

        shell.Selected = second;
        Assert.Equal(1, shell.SelectedIndex);

        shell.Selected = new ScreenEntry("並びにない画面", new object());
        Assert.Equal(-1, shell.SelectedIndex);
    }
}
