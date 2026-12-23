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
}
