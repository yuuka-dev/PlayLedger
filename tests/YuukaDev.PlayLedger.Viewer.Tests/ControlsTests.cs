using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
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
    [InlineData("PrimaryButton", typeof(Button))]
    [InlineData("RowButton", typeof(Button))]
    [InlineData("InputBox", typeof(TextBox))]
    [InlineData("Switch", typeof(ToggleButton))]
    [InlineData("TableHeaderText", typeof(TextBlock))]
    [InlineData("ColumnButton", typeof(Button))]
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

    // ここから下は，計画のテストに足した確かめ（選ぶ部品の箱・一覧・選択肢の色．計画のテストは，これらを見ていない）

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

    // ここから下は，設定の画面の節（記録するもの，エミュレータ，起動）が使う見た目（主のボタン，行のボタン，入力欄，スイッチ，フォーカスの枠，表の列の名前）の確かめ

    /// <summary>新しい見た目のうち，部品（<see cref="Control"/>）に当てるもの．</summary>
    private static readonly string[] NewControlKeys = ["PrimaryButton", "RowButton", "InputBox", "Switch"];

    /// <summary>押せるもの（操作の行のボタンと，新しいボタン，スイッチ）の見た目．新しいものが，操作の行のボタンと同じ色づかいであることを見る．</summary>
    private static readonly string[] PressableKeys = ["BarButton", "PrimaryButton", "RowButton", "Switch"];

    /// <summary>Theory の入力: どのテーマも，色の一覧のファイルの名前で．</summary>
    public static TheoryData<string> EveryTheme()
    {
        var cases = new TheoryData<string>();
        foreach (var theme in ThemeLoader.All)
        {
            cases.Add(theme.ResourceName);
        }

        return cases;
    }

    /// <summary>Theory の入力: どのテーマと，新しい見た目の部品の，すべての組み合わせ．</summary>
    public static TheoryData<string, string> EveryThemeAndNewControl() => EveryThemeAnd(NewControlKeys);

    /// <summary>Theory の入力: どのテーマと，押せるものの見た目の，すべての組み合わせ．</summary>
    public static TheoryData<string, string> EveryThemeAndPressable() => EveryThemeAnd(PressableKeys);

    private static TheoryData<string, string> EveryThemeAnd(IEnumerable<string> keys)
    {
        var cases = new TheoryData<string, string>();
        foreach (var theme in ThemeLoader.All)
        {
            foreach (var key in keys)
            {
                cases.Add(theme.ResourceName, key);
            }
        }

        return cases;
    }

    /// <summary>
    /// 見た目の名前から，その見た目を当てた部品（見た目の対象の型）を作って，入れ物に足す．
    /// 見た目を当ててから入れ物に足す順は，このファイルのほかのテストと同じ．
    /// </summary>
    private static Control AddStyled(StackPanel host, string key)
    {
        var style = (Style)host.FindResource(key);
        var control = (Control)Activator.CreateInstance(style.TargetType)!;
        control.Style = style;
        if (control is TextBox box)
        {
            box.Text = "abc";
        }
        else if (control is ContentControl content)
        {
            content.Content = "x";
        }

        host.Children.Add(control);
        return control;
    }

    /// <summary>
    /// 読み取り専用の状態（キーボードのフォーカス，マウスを載せている，押している）を，部品に直接入れる．
    /// 本物の入力は，ウィンドウを出さないと起こせない（テストでは，ウィンドウを出さない）．
    /// そこで，状態の印（依存関係プロパティ）だけを入れて，その印で動く見た目の Trigger が効くことを確かめる．
    /// </summary>
    /// <param name="target">状態を入れる部品．</param>
    /// <param name="owner">印の鍵（<c>…PropertyKey</c>）を持つ型．</param>
    /// <param name="keyName">印の鍵の名前（非公開のフィールド）．</param>
    /// <param name="value">入れる値．</param>
    private static void SetState(DependencyObject target, Type owner, string keyName, bool value)
    {
        var field = owner.GetField(keyName, BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(field);
        target.SetValue((DependencyPropertyKey)field.GetValue(null)!, value);
    }

    // どのテーマでも，新しい見た目を当てて，並べて描ける．Template は，見た目が自分で書いたもの（Windows の既定のものではない）
    [Theory]
    [MemberData(nameof(EveryThemeAndNewControl))]
    public void NewStyles_ApplyUnderEveryTheme(string themeResourceName, string key) => Sta.Run(() =>
    {
        var (host, _) = HostWith(themeResourceName);
        var control = AddStyled(host, key);
        Layout(host);

        Assert.True(control.ActualWidth > 0 && control.ActualHeight > 0, $"{themeResourceName}: {key}");
        Assert.NotNull(control.Template);
        Assert.Equal(BaseValueSource.Style, DependencyPropertyHelper.GetValueSource(control, Control.TemplateProperty).BaseValueSource);
    });

    // 主のボタンは，背景が「アクセント」，文字が「アクセントの上の文字」，角丸 6（どのテーマでも）
    [Theory]
    [MemberData(nameof(EveryTheme))]
    public void PrimaryButton_UsesTheAccentColors(string themeResourceName) => Sta.Run(() =>
    {
        var (host, theme) = HostWith(themeResourceName);
        var button = (Button)AddStyled(host, "PrimaryButton");
        Layout(host);

        Assert.Equal(ColorOf(theme["AccentBrush"]), ColorOf(button.Background));
        Assert.Equal(ColorOf(theme["OnAccentBrush"]), ColorOf(button.Foreground));

        // 見た目の木の中でも同じ: いちばん外の枠の背景と，中の文字の色．
        var frame = VisualTree.Descendants<Border>(button).First();
        Assert.Equal(ColorOf(theme["AccentBrush"]), ColorOf(frame.Background));
        Assert.Equal(new CornerRadius(6), frame.CornerRadius);
        Assert.Equal(ColorOf(theme["OnAccentBrush"]), ColorOf(VisualTree.Descendants<TextBlock>(button).Single().Foreground));
    });

    // 行のボタンは，操作の行のボタンと同じ色づかいで，余白だけが小さい
    [Theory]
    [MemberData(nameof(EveryTheme))]
    public void RowButton_UsesTheBarButtonColorsWithASmallerPadding(string themeResourceName) => Sta.Run(() =>
    {
        var (host, theme) = HostWith(themeResourceName);
        var row = (Button)AddStyled(host, "RowButton");
        var bar = (Button)AddStyled(host, "BarButton");
        Layout(host);

        Assert.Equal(ColorOf(bar.Foreground), ColorOf(row.Foreground));
        Assert.Equal(ColorOf(bar.Background), ColorOf(row.Background));
        Assert.Equal(ColorOf(bar.BorderBrush), ColorOf(row.BorderBrush));
        Assert.Equal(ColorOf(theme["AxisBrush"]), ColorOf(row.BorderBrush));
        Assert.Equal(bar.BorderThickness, row.BorderThickness);
        Assert.True(row.Padding.Left < bar.Padding.Left && row.Padding.Top < bar.Padding.Top);
        Assert.True(row.ActualHeight < bar.ActualHeight);
    });

    // 入力欄は，ふだんは，背景が「入力欄の背景」，線が「枠」（操作の行のボタンの枠と同じ），文字とカーソルが「文字」，角丸 6．選択は「アクセント」を薄く重ね，選んだ文字は「文字」のまま
    [Theory]
    [MemberData(nameof(EveryTheme))]
    public void InputBox_Idle_UsesTheInputColors(string themeResourceName) => Sta.Run(() =>
    {
        var (host, theme) = HostWith(themeResourceName);
        var box = (TextBox)AddStyled(host, "InputBox");
        var bar = (Button)AddStyled(host, "BarButton");
        Layout(host);

        var frame = VisualTree.Descendants<Border>(box).First();
        Assert.Equal(ColorOf(theme["InputBackgroundBrush"]), ColorOf(frame.Background));
        Assert.Equal(ColorOf(theme["AxisBrush"]), ColorOf(frame.BorderBrush));
        Assert.Equal(ColorOf(bar.BorderBrush), ColorOf(frame.BorderBrush));
        Assert.Equal(new CornerRadius(6), frame.CornerRadius);

        Assert.Equal(ColorOf(theme["InkBrush"]), ColorOf(box.Foreground));
        Assert.Equal(ColorOf(theme["InkBrush"]), ColorOf(box.CaretBrush));
        Assert.Equal(ColorOf(theme["AccentBrush"]), ColorOf(box.SelectionBrush));
        Assert.Equal(ColorOf(theme["InkBrush"]), ColorOf(box.SelectionTextBrush));
    });

    // 入力欄の見た目は，文字を出す所（PART_ContentHost の ScrollViewer）を持つ（ないと，文字が出ず，入力もできない）
    [Fact]
    public void InputBox_Template_HasTheContentHost() => Sta.Run(() =>
    {
        var (host, _) = HostWith(ThemeLoader.Dark);
        var box = (TextBox)AddStyled(host, "InputBox");
        Layout(host);

        var contentHost = Assert.IsType<ScrollViewer>(box.Template.FindName("PART_ContentHost", box));
        Assert.False(contentHost.Focusable);
    });

    // 入力欄は，キーボードのフォーカスがない間は線が「枠」の色，ある間（IsKeyboardFocused）は「アクセント」の色になる．
    // フォーカスは，ウィンドウを出さないと当てられないので，IsKeyboardFocused の印を直接入れて，Trigger を効かせている
    [Theory]
    [MemberData(nameof(EveryTheme))]
    public void InputBox_WhileFocused_HasTheAccentBorder(string themeResourceName) => Sta.Run(() =>
    {
        var (host, theme) = HostWith(themeResourceName);
        var box = (TextBox)AddStyled(host, "InputBox");
        Layout(host);
        var frame = VisualTree.Descendants<Border>(box).First();

        var idle = ColorOf(frame.BorderBrush);
        Assert.Equal(ColorOf(theme["AxisBrush"]), idle);

        SetState(box, typeof(UIElement), "IsKeyboardFocusedPropertyKey", true);
        var focused = ColorOf(frame.BorderBrush);
        Assert.NotEqual(idle, focused);
        Assert.Equal(ColorOf(theme["AccentBrush"]), focused);

        // フォーカスが外れたら，元の色に戻る．
        SetState(box, typeof(UIElement), "IsKeyboardFocusedPropertyKey", false);
        Assert.Equal(idle, ColorOf(frame.BorderBrush));
    });

    // スイッチは，切れている間は台が「アクセント」ではなく，入っている間（IsChecked）は台の背景が「アクセント」の色になる
    [Theory]
    [MemberData(nameof(EveryTheme))]
    public void Switch_Checked_UsesTheAccentColor(string themeResourceName) => Sta.Run(() =>
    {
        var (host, theme) = HostWith(themeResourceName);
        var toggle = (ToggleButton)AddStyled(host, "Switch");
        Layout(host);
        var track = VisualTree.Descendants<Border>(toggle).First();

        Assert.NotEqual(ColorOf(theme["AccentBrush"]), ColorOf(track.Background));

        toggle.IsChecked = true;
        Assert.Equal(ColorOf(theme["AccentBrush"]), ColorOf(track.Background));

        toggle.IsChecked = false;
        Assert.NotEqual(ColorOf(theme["AccentBrush"]), ColorOf(track.Background));
    });

    // スイッチのつまみは，切れている間は台の左半分，入っている間（IsChecked）は右半分にある
    [Fact]
    public void Switch_Checked_MovesTheThumbToTheRight() => Sta.Run(() =>
    {
        var (host, _) = HostWith(ThemeLoader.Dark);
        var toggle = (ToggleButton)AddStyled(host, "Switch");
        Layout(host);
        var track = VisualTree.Descendants<Border>(toggle).First();
        var thumb = VisualTree.Descendants<Ellipse>(toggle).Single();

        // つまみの中心の，台の左端からの位置．
        double CenterX() => thumb.TranslatePoint(new Point(thumb.ActualWidth / 2, 0), track).X;

        Assert.True(CenterX() < track.ActualWidth / 2);

        toggle.IsChecked = true;
        Layout(host);
        Assert.True(CenterX() > track.ActualWidth / 2);

        toggle.IsChecked = false;
        Layout(host);
        Assert.True(CenterX() < track.ActualWidth / 2);
    });

    // スイッチは，置く側が大きさを決めなくても，幅 36，高さ 20 の台の大きさになる（広い入れ物に置いても，広がらない．フォーカスの枠が，台に合う）
    [Fact]
    public void Switch_InAWideHost_StaysTheSizeOfTheTrack() => Sta.Run(() =>
    {
        var (host, _) = HostWith(ThemeLoader.Dark);
        var toggle = (ToggleButton)AddStyled(host, "Switch");
        Layout(host);
        var track = VisualTree.Descendants<Border>(toggle).First();

        Assert.Equal(new Size(36, 20), new Size(toggle.ActualWidth, toggle.ActualHeight));
        Assert.Equal(new Size(toggle.ActualWidth, toggle.ActualHeight), new Size(track.ActualWidth, track.ActualHeight));
    });

    // フォーカスの枠は，キーボードのフォーカスが見えるよう，どのボタンにも同じものが入っている（Windows の既定の点線は，暗いテーマでほぼ見えない）
    [Theory]
    [InlineData("BarButton")]
    [InlineData("ChoiceButton")]
    [InlineData("PrimaryButton")]
    [InlineData("RowButton")]
    [InlineData("Switch")]
    public void Buttons_HaveAVisibleFocusVisual(string key) => Sta.Run(() =>
    {
        var (host, _) = HostWith(ThemeLoader.Dark);
        var control = AddStyled(host, key);

        Assert.NotNull(control.FocusVisualStyle);
        Assert.Same(host.FindResource("FocusVisual"), control.FocusVisualStyle);
    });

    // フォーカスの枠の見た目は，部品の外側に，「アクセント」の線 2 で，角の丸い四角を描く（中は抜けていて，部品を隠さない）
    [Theory]
    [MemberData(nameof(EveryTheme))]
    public void FocusVisual_Template_DrawsTheAccentOutlineOutsideTheControl(string themeResourceName) => Sta.Run(() =>
    {
        var (host, theme) = HostWith(themeResourceName);

        // フォーカスの枠は，フォーカスのある部品に重ねて出る Control に，この見た目が当たる．ここでは，その Control を，大きさを決めて並べる．
        var visual = new Control { Style = (Style)host.FindResource("FocusVisual"), Width = 60, Height = 24 };
        host.Children.Add(visual);
        Layout(host);

        var outline = VisualTree.Descendants<Rectangle>(visual).Single();
        Assert.Equal(ColorOf(theme["AccentBrush"]), ColorOf(outline.Stroke));
        Assert.Equal(2.0, outline.StrokeThickness);
        Assert.True(outline.RadiusX > 0 && outline.RadiusY > 0);
        Assert.Null(outline.Fill);
        Assert.True(outline.ActualWidth > visual.ActualWidth && outline.ActualHeight > visual.ActualHeight);
    });

    // マウスを載せたとき（背景が「ナビの選択中」，文字が「文字」），押している間（背景が「枠」）の色は，操作の行のボタンと同じ．Windows の既定の色が出ない
    [Theory]
    [MemberData(nameof(EveryThemeAndPressable))]
    public void Buttons_HoverAndPressed_UseTheBarButtonColors(string themeResourceName, string key) => Sta.Run(() =>
    {
        var (host, theme) = HostWith(themeResourceName);
        var control = AddStyled(host, key);
        Layout(host);
        var frame = VisualTree.Descendants<Border>(control).First();

        SetState(control, typeof(UIElement), "IsMouseOverPropertyKey", true);
        Assert.Equal(ColorOf(theme["NavSelectedBrush"]), ColorOf(frame.Background));
        Assert.Equal(ColorOf(theme["InkBrush"]), ColorOf(control.Foreground));

        SetState(control, typeof(ButtonBase), "IsPressedPropertyKey", true);
        Assert.Equal(ColorOf(theme["AxisBrush"]), ColorOf(frame.Background));
        Assert.Equal(ColorOf(theme["InkBrush"]), ColorOf(control.Foreground));
    });

    // PrimaryButton は，ふだんの文字が「アクセントの上の文字」なので，押している間の背景（「枠」）の上では，文字を「文字」にする．
    // キーボード（Space）で押すと，マウスを載せていなくても押している状態になるので，載せた状態を経ずに確かめる
    [Theory]
    [MemberData(nameof(EveryTheme))]
    public void PrimaryButton_PressedWithoutHover_UsesTheInkText(string themeResourceName) => Sta.Run(() =>
    {
        var (host, theme) = HostWith(themeResourceName);
        var control = AddStyled(host, "PrimaryButton");
        Layout(host);
        Assert.Equal(ColorOf(theme["OnAccentBrush"]), ColorOf(control.Foreground));

        SetState(control, typeof(ButtonBase), "IsPressedPropertyKey", true);

        Assert.Equal(ColorOf(theme["InkBrush"]), ColorOf(control.Foreground));
    });

    // 押せないとき（IsEnabled が偽）は，薄くなる（Opacity 0.4）．いまある部品と同じ
    [Theory]
    [InlineData("PrimaryButton")]
    [InlineData("RowButton")]
    [InlineData("InputBox")]
    [InlineData("Switch")]
    public void NewStyles_Disabled_AreFaded(string key) => Sta.Run(() =>
    {
        var (host, _) = HostWith(ThemeLoader.Dark);
        var control = AddStyled(host, key);
        Layout(host);
        Assert.Equal(1.0, control.Opacity);

        control.IsEnabled = false;
        Assert.Equal(0.4, control.Opacity);

        control.IsEnabled = true;
        Assert.Equal(1.0, control.Opacity);
    });

    // グラフの列のボタンは，Tab で止まらず，枠も余白もない．ふだんは背景が透明
    [Fact]
    public void ColumnButton_IsNotFocusableAndHasNoBorder() => Sta.Run(() =>
    {
        var (host, _) = HostWith(ThemeLoader.Dark);
        var button = (Button)AddStyled(host, "ColumnButton");
        Layout(host);

        Assert.False(button.Focusable);
        Assert.Equal((new Thickness(0), new Thickness(0)), (button.BorderThickness, button.Padding));
        var frame = VisualTree.Descendants<Border>(button).First();
        Assert.Equal(new Thickness(0), frame.BorderThickness);
        Assert.Equal(Colors.Transparent, ColorOf(frame.Background));
    });

    // 列のボタンは，マウスを載せている間，背景が「ナビの選択中」になり，カーソルが手の形になる
    [Theory]
    [MemberData(nameof(EveryTheme))]
    public void ColumnButton_Hover_UsesTheSelectedBackgroundAndTheHandCursor(string themeResourceName) => Sta.Run(() =>
    {
        var (host, theme) = HostWith(themeResourceName);
        var button = AddStyled(host, "ColumnButton");
        Layout(host);
        var frame = VisualTree.Descendants<Border>(button).First();
        Assert.Null(button.Cursor);

        SetState(button, typeof(UIElement), "IsMouseOverPropertyKey", true);

        Assert.Equal(ColorOf(theme["NavSelectedBrush"]), ColorOf(frame.Background));
        Assert.Same(Cursors.Hand, button.Cursor);
    });

    // 使えない列のボタン（IsEnabled が偽）は，見た目もカーソルも変えない（薄くしない．マウスを載せても，色を変えない）
    [Fact]
    public void ColumnButton_Disabled_LooksTheSameAndKeepsTheCursor() => Sta.Run(() =>
    {
        var (host, _) = HostWith(ThemeLoader.Dark);
        var button = AddStyled(host, "ColumnButton");
        button.IsEnabled = false;
        Layout(host);
        var frame = VisualTree.Descendants<Border>(button).First();

        SetState(button, typeof(UIElement), "IsMouseOverPropertyKey", true);

        Assert.Equal(1.0, button.Opacity);
        Assert.Equal(Colors.Transparent, ColorOf(frame.Background));
        Assert.Null(button.Cursor);
    });

    // 表の列の名前は，文字 12，「文字（補助）」の色（どのテーマでも）
    [Theory]
    [MemberData(nameof(EveryTheme))]
    public void TableHeaderText_UsesTheMutedColorAtSize12(string themeResourceName) => Sta.Run(() =>
    {
        var (host, theme) = HostWith(themeResourceName);
        var text = new TextBlock { Style = (Style)host.FindResource("TableHeaderText"), Text = "exe" };
        host.Children.Add(text);
        Layout(host);

        Assert.Equal(12.0, text.FontSize);
        Assert.Equal(ColorOf(theme["MutedBrush"]), ColorOf(text.Foreground));
    });
}
