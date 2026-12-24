using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YuukaDev.PlayLedger.Viewer.Themes;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class ControlsTests
{
    // 画面をまたいで使う見た目が，名前と対象のとおりにある
    [Theory]
    [InlineData("BarButton", typeof(Button))]
    [InlineData("NavItemStyle", typeof(ListBoxItem))]
    [InlineData("ChoiceButton", typeof(RadioButton))]
    [InlineData("ChoiceBox", typeof(ComboBox))]
    [InlineData("Pane", typeof(Border))]
    [InlineData("SectionTitleText", typeof(TextBlock))]
    [InlineData("FieldLabelText", typeof(TextBlock))]
    [InlineData("NoteText", typeof(TextBlock))]
    [InlineData("WarningText", typeof(TextBlock))]
    public void Load_HasTheStyleForTheTarget(string key, Type target) => Sta.Run(() =>
        Assert.Equal(target, Assert.IsType<Style>(ThemeLoader.Load("Controls")[key]).TargetType));

    // どのテーマでも，部品に見た目を当てて組み立てられる（色の名前の打ち間違い，型の合わない値は，ここで例外になる）
    [Fact]
    public void Styles_ApplyInEveryTheme() => Sta.Run(() =>
    {
        foreach (var theme in ThemeLoader.All)
        {
            var host = new StackPanel();
            host.Resources.MergedDictionaries.Add(ThemeLoader.Load(theme.ResourceName));
            host.Resources.MergedDictionaries.Add(ThemeLoader.Load("Controls"));
            var box = new ComboBox { Style = (Style)host.FindResource("ChoiceBox"), ItemsSource = new[] { "a", "b" }, SelectedIndex = 0 };
            var choice = new RadioButton { Style = (Style)host.FindResource("ChoiceButton"), Content = "x", IsChecked = true };
            var button = new Button { Style = (Style)host.FindResource("BarButton"), Content = "y" };
            host.Children.Add(box);
            host.Children.Add(choice);
            host.Children.Add(button);

            host.Measure(new Size(400, 300));
            host.Arrange(new Rect(0, 0, 400, 300));
            host.UpdateLayout();

            Assert.True(box.ActualHeight > 0 && choice.ActualHeight > 0 && button.ActualHeight > 0, theme.Id);
        }
    });

    // 選ばれているボタンは，背景が「ナビの選択中」，線が「アクセント」になる
    [Fact]
    public void ChoiceButton_Checked_UsesTheSelectedColors() => Sta.Run(() =>
    {
        var host = new StackPanel();
        var theme = ThemeLoader.Load("MenheraPink");
        host.Resources.MergedDictionaries.Add(theme);
        host.Resources.MergedDictionaries.Add(ThemeLoader.Load("Controls"));
        var choice = new RadioButton { Style = (Style)host.FindResource("ChoiceButton"), Content = "x", IsChecked = true };
        host.Children.Add(choice);
        host.Measure(new Size(200, 100));
        host.Arrange(new Rect(0, 0, 200, 100));
        host.UpdateLayout();

        // 見た目の木の，いちばん外の枠（Border）．たどり方は，このプロジェクトの VisualTree の補助に合わせる．
        var frame = VisualTree.Descendants<Border>(choice).First();
        Assert.Equal(((SolidColorBrush)theme["NavSelectedBrush"]).Color, ((SolidColorBrush)frame.Background).Color);
        Assert.Equal(((SolidColorBrush)theme["AccentBrush"]).Color, ((SolidColorBrush)frame.BorderBrush).Color);
    });

    // ここから下は，brief のテストに足した確かめ（選ぶ部品の箱・一覧・選択肢の色．brief のテストは，これらを見ていない）

    /// <summary>ブラシ（単色）の色．</summary>
    private static Color ColorOf(object? brush) => ((SolidColorBrush)brush!).Color;

    /// <summary>テーマと，画面をまたいで使う見た目を取り込んだ入れ物を作る．</summary>
    private static (StackPanel Host, ResourceDictionary Theme) HostWith(string themeResourceName)
    {
        var host = new StackPanel();
        var theme = ThemeLoader.Load(themeResourceName);
        host.Resources.MergedDictionaries.Add(theme);
        host.Resources.MergedDictionaries.Add(ThemeLoader.Load("Controls"));
        return (host, theme);
    }

    /// <summary>入れ物の中の部品を並べる（見た目の木を作る）．</summary>
    private static void Layout(StackPanel host)
    {
        host.Measure(new Size(300, 100));
        host.Arrange(new Rect(0, 0, 300, 100));
        host.UpdateLayout();
    }

    // 選ぶ部品は，箱が「入力欄の背景」と「枠」，文字が「文字」，閉じている一覧が「面」と「枠」の色になる（Windows の既定の色が残らない）．選択肢には，選択肢の見た目が当たる
    [Fact]
    public void ChoiceBox_Closed_UsesTheInputColorsForTheBoxAndTheSurfaceColorsForTheList() => Sta.Run(() =>
    {
        var (host, theme) = HostWith("MenheraPink");
        var box = new ComboBox { Style = (Style)host.FindResource("ChoiceBox"), ItemsSource = new[] { "a", "b" }, SelectedIndex = 0 };
        host.Children.Add(box);
        Layout(host);

        // 箱: 見た目の木の，いちばん外の枠（Border）と，選んでいる項目の文字．
        var frame = VisualTree.Descendants<Border>(box).First();
        Assert.Equal(ColorOf(theme["InputBackgroundBrush"]), ColorOf(frame.Background));
        Assert.Equal(ColorOf(theme["AxisBrush"]), ColorOf(frame.BorderBrush));
        Assert.Equal(new CornerRadius(6), frame.CornerRadius);
        Assert.Equal(ColorOf(theme["InkBrush"]), ColorOf(VisualTree.Descendants<TextBlock>(box).Single().Foreground));

        // 一覧: 閉じていて見た目の木には入らないが，Popup の子に，色が引かれている．
        var dropDown = Assert.IsType<Border>(VisualTree.Descendants<System.Windows.Controls.Primitives.Popup>(box).Single().Child);
        Assert.Equal(ColorOf(theme["SurfaceBrush"]), ColorOf(dropDown.Background));
        Assert.Equal(ColorOf(theme["AxisBrush"]), ColorOf(dropDown.BorderBrush));

        Assert.Same(host.FindResource("ChoiceBoxItem"), box.ItemContainerStyle);
    });

    // 選択肢は，ふだんは背景なしで「文字（弱）」，選ばれているときは「ナビの選択中」の背景で「文字」になる
    [Fact]
    public void ChoiceBoxItem_SelectedOrNot_UsesTheListColors() => Sta.Run(() =>
    {
        var (host, theme) = HostWith("MenheraPink");
        var style = (Style)host.FindResource("ChoiceBoxItem");
        var plain = new ComboBoxItem { Style = style, Content = "a" };
        var selected = new ComboBoxItem { Style = style, Content = "b", IsSelected = true };
        host.Children.Add(plain);
        host.Children.Add(selected);
        Layout(host);

        Assert.Equal(Colors.Transparent, ColorOf(VisualTree.Descendants<Border>(plain).First().Background));
        Assert.Equal(ColorOf(theme["Ink2Brush"]), ColorOf(plain.Foreground));
        Assert.Equal(ColorOf(theme["NavSelectedBrush"]), ColorOf(VisualTree.Descendants<Border>(selected).First().Background));
        Assert.Equal(ColorOf(theme["InkBrush"]), ColorOf(selected.Foreground));
    });
}
