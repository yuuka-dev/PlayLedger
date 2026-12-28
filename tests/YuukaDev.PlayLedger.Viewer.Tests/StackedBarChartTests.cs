using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YuukaDev.PlayLedger.Viewer.Charts;
using YuukaDev.PlayLedger.Viewer.Mvvm;
using YuukaDev.PlayLedger.Viewer.Themes;
using static YuukaDev.PlayLedger.Viewer.Tests.VisualTree;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class StackedBarChartTests
{
    /// <summary>場所を比べるときの，小数の誤差の許し幅．</summary>
    private const double Tolerance = 0.01;

    /// <summary>丸めで出る，1 ピクセルまでの違いの許し幅（部品は，整数のピクセルに丸めて並ぶ）．</summary>
    private const double PixelRounding = 1 + Tolerance;

    /// <summary>目盛りの値（上の線から順）．<see cref="Model"/> の Maximum は 6．</summary>
    private static readonly string[] Ticks = ["6:00", "4:00", "2:00"];

    /// <summary>列．区分は，値の順に下から積み，色の番号は 0 から順．命令はない．</summary>
    private static StackedBarColumn Column(string label, string? topText, params double[] values) =>
        new(label, topText, [.. values.Select((value, index) => new StackedBarSegment(index, value, $"{label}/{index}"))], null);

    private static StackedBarChartModel Model(params StackedBarColumn[] columns) => new(Ticks, 6, columns);

    /// <summary>3 列の見本．合計は，3（半分），6（いちばん上まで），なし．</summary>
    private static StackedBarChartModel ThreeColumns() => Model(Column("A", "top A", 1, 2), Column("B", "top B", 2, 4), Column("C", null));

    /// <summary>
    /// テーマと，画面と同じ字体を入れたウィンドウ（出さない）に，図を載せて並べる．結び付けの失敗があれば，ここで失敗にする．
    /// </summary>
    private static (StackedBarChart Chart, ResourceDictionary Theme) Build(
        StackedBarChartModel model, double width = 640, Action<StackedBarChart>? configure = null)
    {
        // 診断の設定はプロセス全体のものなので，結び付けの失敗を拾う間だけ変え，抜けたら元に戻す（BindingErrorWatch）．
        using var errors = new BindingErrorWatch();
        var chart = new StackedBarChart
        {
            DataContext = model,
            Width = width,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        configure?.Invoke(chart);
        var window = new Window { Content = chart, FontFamily = new FontFamily("Meiryo UI"), FontSize = 13, UseLayoutRounding = true };
        var theme = ThemeLoader.Load(ThemeLoader.Dark);
        window.Resources.MergedDictionaries.Add(theme);
        LayoutOf(window);
        Settle(chart);

        Assert.Empty(errors.Messages);
        return (chart, theme);
    }

    /// <summary>並べている間に用意された結び付けを働かせて，もう一度並べる．</summary>
    private static void Settle(StackedBarChart chart)
    {
        FlushBindings();
        chart.UpdateLayout();
    }

    /// <summary>列のボタン（左から順）．</summary>
    private static Button[] Columns(StackedBarChart chart) => [.. Descendants<Button>(chart)];

    private static StackedBar BarIn(Button column) => Assert.Single(Descendants<StackedBar>(column));

    private static TextBlock TextIn(DependencyObject root, string text) =>
        Assert.Single(Descendants<TextBlock>(root), block => block.Text == text);

    /// <summary>テーマの色で塗った線（<see cref="Border"/>）の，図の中の場所（上から順）．</summary>
    private static Rect[] Lines(StackedBarChart chart, ResourceDictionary theme, string brushKey) =>
    [
        .. Descendants<Border>(chart)
            .Where(border => ReferenceEquals(border.Background, theme[brushKey]))
            .Select(border => BoundsIn(border, chart))
            .OrderBy(bounds => bounds.Top),
    ];

    /// <summary>部品の，祖先の中での場所．</summary>
    private static Rect BoundsIn(FrameworkElement element, Visual ancestor) =>
        element.TransformToAncestor(ancestor).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    private static double CenterX(Rect bounds) => bounds.Left + (bounds.Width / 2);

    /// <summary>文字の並びが，省略されずに 1 行に並ぶのに要る幅（同じ字体と大きさの部品を，幅を決めずに測る）．</summary>
    private static double NaturalWidth(TextBlock like)
    {
        var probe = new TextBlock { Text = like.Text, FontFamily = like.FontFamily, FontSize = like.FontSize };
        PinDpi(probe);
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize.Width;
    }

    // 列は同じ幅で，左から順に並び，棒を 1 本ずつ持つ．見た目は，枠も余白もない列のボタン
    [Fact]
    public void Layout_Columns_HaveTheSameWidthAndOneBarEach() => Sta.Run(() =>
    {
        var (chart, _) = Build(ThreeColumns());
        var columns = Columns(chart);

        Assert.Equal(3, columns.Length);
        Assert.All(columns, column => Assert.Equal(columns[0].ActualWidth, column.ActualWidth, Tolerance));
        Assert.All(columns, column => Assert.Single(Descendants<StackedBar>(column)));
        var lefts = columns.Select(column => BoundsIn(column, chart).Left).ToArray();
        Assert.Equal(lefts.Order(), lefts);
        foreach (var (column, label) in columns.Zip(["A", "B", "C"]))
        {
            TextIn(column, label);
        }

        Assert.All(columns, column => Assert.Equal((new Thickness(0), new Thickness(0)), (column.BorderThickness, column.Padding)));
    });

    // 棒は，同じ下の端（基準線）に立つ．高さは Maximum に対する割合で，棒の領域（150）の中に収まる．基準線に軸の線を引く．全体の高さは 190
    [Fact]
    public void Layout_Bars_StandOnTheSameBaselineAndTheTallestIsAsHighAsItsShareOfThePlot() => Sta.Run(() =>
    {
        var (chart, theme) = Build(Model(Column("A", null, 3), Column("B", null, 2, 4), Column("C", null, 2), Column("D", null)));
        var bars = Columns(chart).Select(BarIn).ToArray();

        Assert.Equal(new[] { 75.0, 150, 50, 0 }, bars.Select(bar => bar.ActualHeight));
        Assert.All(bars, bar => Assert.Equal(20 + 150, BoundsIn(bar, chart).Bottom, Tolerance));
        var axis = Assert.Single(Lines(chart, theme, "AxisBrush"));
        Assert.Equal(20 + 150, axis.Bottom, Tolerance);
        Assert.Equal(20 + 150 + 20, chart.ActualHeight, Tolerance);
    });

    // 棒の上の数字は，棒のすぐ上（間は 3），棒の真ん中に置く．いちばん高い棒の数字も，上の余地（20）に全部収まる
    [Fact]
    public void Layout_TopText_SitsRightAboveItsBar() => Sta.Run(() =>
    {
        var (chart, theme) = Build(ThreeColumns());
        var columns = Columns(chart);
        Assert.Equal(3, columns.Length);

        foreach (var (column, text) in columns.Zip(["top A", "top B"]))
        {
            var top = TextIn(column, text);
            Assert.True(IsShown(top));

            var barBounds = BoundsIn(BarIn(column), chart);
            var textBounds = BoundsIn(top, chart);
            Assert.Equal(barBounds.Top - 3, textBounds.Bottom, PixelRounding);
            Assert.Equal(CenterX(barBounds), CenterX(textBounds), PixelRounding);
            Assert.True(textBounds.Top >= 0, $"数字が図の上にはみ出しています（{textBounds.Top}）．");
            Assert.True(top.ActualHeight + 3 <= 20 + Tolerance, $"数字が上の余地に収まりません（{top.ActualHeight}）．");
            Assert.Equal(11, top.FontSize);
            Assert.Same(theme["Ink2Brush"], top.Foreground);
        }
    });

    // 棒の上の数字がない列には，何も出さない（出るのは，列の名前だけ）
    [Fact]
    public void Layout_ColumnWithoutTopText_ShowsNone() => Sta.Run(() =>
    {
        var (chart, theme) = Build(ThreeColumns());

        var shown = Assert.Single(Descendants<TextBlock>(Columns(chart)[2]), IsShown);

        Assert.Equal("C", shown.Text);
        Assert.Equal(11, shown.FontSize);
        Assert.Same(theme["MutedBrush"], shown.Foreground);
    });

    // 目盛りの線は，値の数だけ，棒の領域を等分して引く（上の線から順）．値は，その線の高さで，線の左に出す
    [Fact]
    public void Layout_TickLabels_AreOnePerLineFromTheTop() => Sta.Run(() =>
    {
        var (chart, theme) = Build(ThreeColumns());
        var lines = Lines(chart, theme, "GridBrush");

        Assert.Equal(new[] { 20.0, 70, 120 }, lines.Select(line => line.Top));
        Assert.All(lines, line => Assert.Equal(chart.ActualWidth, line.Right, Tolerance));
        for (var i = 0; i < Ticks.Length; i++)
        {
            var label = TextIn(chart, Ticks[i]);
            var bounds = BoundsIn(label, chart);
            Assert.Equal(lines[i].Top, bounds.Top + (bounds.Height / 2), PixelRounding);
            Assert.True(bounds.Right <= lines[i].Left, $"値が線に重なっています（{bounds.Right} > {lines[i].Left}）．");
            Assert.Equal(11, label.FontSize);
            Assert.Same(theme["MutedBrush"], label.Foreground);

            // 線の高さより上に出る半分も，切れていない（いちばん上の値は，棒の領域より上に出る）
            Assert.Same(label, VisualTreeHelper.HitTest(chart, new Point(CenterX(bounds), bounds.Top + 1))?.VisualHit);
        }
    });

    // 棒の幅の上限は 44．広い図の 7 列では，列の真ん中に，幅 44 で立つ
    [Fact]
    public void Layout_SevenColumnsInAWideChart_CapsTheBarWidthAt44() => Sta.Run(() =>
    {
        var (chart, _) = Build(Model([.. Enumerable.Range(21, 7).Select(day => Column($"{day}（月）", "1:00", 3))]), width: 1000);
        var columns = Columns(chart);
        Assert.Equal(7, columns.Length);

        foreach (var column in columns)
        {
            var bar = BarIn(column);
            Assert.True(column.ActualWidth > 44 + 4, "列が，棒の上限より広いはず");
            Assert.Equal(44, bar.ActualWidth, Tolerance);
            Assert.Equal(CenterX(BoundsIn(column, chart)), CenterX(BoundsIn(bar, chart)), PixelRounding);
        }
    });

    // 幅 640 の図に 31 列（1 か月）を並べても，どの列の名前も，列の幅に収まり，切れない
    [Fact]
    public void Layout_31Columns_FitEveryLabelInItsColumn() => Sta.Run(() =>
    {
        var labels = Enumerable.Range(1, 31).Select(day => day.ToString(CultureInfo.InvariantCulture)).ToArray();
        var model = new StackedBarChartModel(["20:00", "15:00", "10:00", "5:00"], 20, [.. labels.Select(label => Column(label, null, 8))]);

        var (chart, _) = Build(model, width: 640);

        var columns = Columns(chart);
        Assert.Equal(31, columns.Length);
        for (var i = 0; i < columns.Length; i++)
        {
            var label = TextIn(columns[i], labels[i]);
            var columnBounds = BoundsIn(columns[i], chart);
            var labelBounds = BoundsIn(label, chart);
            Assert.True(NaturalWidth(label) <= columnBounds.Width + Tolerance, $"{labels[i]}: 列より広い（{columnBounds.Width}）");
            Assert.True(labelBounds.Left >= columnBounds.Left - Tolerance && labelBounds.Right <= columnBounds.Right + Tolerance, labels[i]);
            Assert.True(columnBounds.Right <= chart.ActualWidth + Tolerance, $"{labels[i]}: 列が図の外にはみ出しています（{columnBounds.Right}）．");
        }
    });

    // 月の列（棒の上限より細い列）の幅が割り切れなくても，列は同じ幅で，図の幅に収まる（右端の列が切れない）．
    // いくつかの幅で確かめる（列の幅の端数が切り上がる幅を含む）
    [Theory]
    [InlineData(28)]
    [InlineData(31)]
    public void Layout_MonthColumns_FitInsideTheChartAtVariousWidths(int count) => Sta.Run(() =>
    {
        var model = Model([.. Enumerable.Range(1, count).Select(day => Column(day.ToString(CultureInfo.InvariantCulture), null, 3))]);

        foreach (var width in new[] { 640, 720, 800, 928, 1100 })
        {
            var (chart, _) = Build(model, width);
            var columns = Columns(chart).Select(column => BoundsIn(column, chart)).ToArray();

            Assert.Equal(count, columns.Length);
            Assert.All(columns, column => Assert.Equal(columns[0].Width, column.Width, Tolerance));
            Assert.True(columns[^1].Right <= width + Tolerance, $"幅 {width}: 右端の列が {columns[^1].Right} まで出ています．");
        }
    });

    // 列を選ぶと，その列の命令が動く
    [Fact]
    public void Click_ColumnWithACommand_RunsIt() => Sta.Run(() =>
    {
        var clicked = new List<string>();
        var (chart, _) = Build(Model(
            Column("A", null, 1) with { Command = new RelayCommand(() => clicked.Add("A")) },
            Column("B", null, 1) with { Command = new RelayCommand(() => clicked.Add("B")) }));

        Click(Columns(chart)[1]);

        Assert.Equal(["B"], clicked);
    });

    // 命令のない列は，選べない（IsEnabled が偽）．命令のある列は，選べる
    [Fact]
    public void Column_WithoutACommand_IsDisabled() => Sta.Run(() =>
    {
        var (chart, _) = Build(Model(Column("A", null, 1) with { Command = new RelayCommand(() => { }) }, Column("B", null, 1)));

        Assert.Equal(new[] { true, false }, Columns(chart).Select(column => column.IsEnabled));
    });

    // 列も，一覧の入れ物も，Tab で止まらない
    [Fact]
    public void Columns_AreNotFocusable() => Sta.Run(() =>
    {
        var command = new RelayCommand(() => { });
        var (chart, _) = Build(Model(Column("A", null, 1) with { Command = command }, Column("B", null, 1) with { Command = command }));

        Assert.All(Columns(chart), column => Assert.False(column.Focusable));
        var containers = PlainContainers(chart).ToArray();
        Assert.Equal(3, containers.Length);      // 目盛りの値，目盛りの線，列
        Assert.All(containers, container => Assert.False(container.Focusable && container.IsTabStop));
    });

    // 棒のいちばん手前は，棒そのもの（目盛りの線や軸の線が上にかぶさらない）．かぶさると，ツールチップが出ない
    [Fact]
    public void Layout_Bars_AreNotCoveredByTheLines() => Sta.Run(() =>
    {
        var (chart, _) = Build(Model(Column("A", null, 6) with { Command = new RelayCommand(() => { }) }));
        var bar = BarIn(Columns(chart)[0]);
        var bounds = BoundsIn(bar, chart);

        // 棒の真ん中と，目盛りの線の高さ（上の端の 1 ピクセル下，1/3 の位置）と，軸の線の高さ（下の端の 1 ピクセル上）
        foreach (var y in new[] { bounds.Top + (bounds.Height / 2), bounds.Top + 0.5, bounds.Top + 50.5, bounds.Bottom - 0.5 })
        {
            Assert.Same(bar, VisualTreeHelper.HitTest(chart, new Point(CenterX(bounds), y))?.VisualHit);
        }
    });

    // 図のデータを入れ替えると（読み直し），目盛りも，列も，棒の高さも，新しいものになる．入れ替えでも，結び付けの失敗は出ない
    [Fact]
    public void DataContext_Replaced_ShowsTheNewColumnsAndHeights() => Sta.Run(() =>
    {
        var (chart, theme) = Build(Model(Column("A", null, 3)));

        using var errors = new BindingErrorWatch();
        chart.DataContext = new StackedBarChartModel(["12:00"], 12, [Column("X", null, 6), Column("Y", null, 12)]);
        Settle(chart);

        Assert.Empty(errors.Messages);
        Assert.Equal(new[] { 75.0, 150 }, Columns(chart).Select(column => BarIn(column).ActualHeight));
        Assert.Single(Lines(chart, theme, "GridBrush"));
        TextIn(chart, "12:00");
        TextIn(chart, "Y");
    });

    // 棒の領域の高さと，棒の幅の上限は，図の依存関係プロパティで替えられる
    [Fact]
    public void PlotHeightAndMaxBarWidth_Changed_ResizeThePlotAndTheBars() => Sta.Run(() =>
    {
        var (chart, theme) = Build(
            Model(Column("A", null, 6)), width: 400, configure: target => (target.PlotHeight, target.MaxBarWidth) = (90, 20));
        var bar = BarIn(Columns(chart)[0]);

        Assert.Equal(new Size(20, 90), new Size(bar.ActualWidth, bar.ActualHeight));
        Assert.Equal(20 + 90 + 20, chart.ActualHeight, Tolerance);
        Assert.Equal(new[] { 20.0, 50, 80 }, Lines(chart, theme, "GridBrush").Select(line => line.Top));
        Assert.Equal(20 + 90, Assert.Single(Lines(chart, theme, "AxisBrush")).Bottom, Tolerance);
    });

    /// <summary>色の印と名前を持つ列．棒は 1 区分．</summary>
    private static StackedBarColumn Captioned(string label, int? seriesIndex, string name) =>
        Column(label, null, 3) with { Caption = new StackedBarCaption(seriesIndex, name) };

    /// <summary>12 列（1 年の月）．どの列の名前も，40 文字．</summary>
    private static StackedBarChartModel TwelveLongCaptions() => Model(
        [.. Enumerable.Range(1, 12).Select(month => Captioned(month.ToString(CultureInfo.InvariantCulture), 0, new string('W', 40)))]);

    // 下の行の高さが 0（既定）なら，名前を持つ列があっても，図の高さは，余地 20 + 棒の領域 150 + 列の名前 20 のまま
    [Fact]
    public void Layout_WithoutCaptions_HasTheSameHeightAsBefore() => Sta.Run(() =>
    {
        var (chart, _) = Build(Model(Captioned("A", 0, "Sample Game 01")));

        Assert.Equal(0, chart.CaptionHeight);
        Assert.Equal(20 + 150 + 20, chart.ActualHeight, Tolerance);
        Assert.Equal(20 + 150, BoundsIn(BarIn(Columns(chart)[0]), chart).Bottom, Tolerance);
    });

    // 下の行の高さを指定すると，その分だけ図が高くなる．棒の下の端と，列の名前の位置は変わらず，印と名前は列の名前の下に出る
    [Fact]
    public void Layout_WithCaptionHeight_AddsTheRow() => Sta.Run(() =>
    {
        var (chart, theme) = Build(Model(Captioned("A", 0, "Sample Game 01")), configure: target => target.CaptionHeight = 18);
        var column = Columns(chart)[0];

        Assert.Equal(20 + 150 + 20 + 18, chart.ActualHeight, Tolerance);
        Assert.Equal(20 + 150, BoundsIn(BarIn(column), chart).Bottom, Tolerance);
        Assert.Equal(20 + 150, Assert.Single(Lines(chart, theme, "AxisBrush")).Bottom, Tolerance);
        Assert.True(BoundsIn(TextIn(column, "A"), chart).Bottom <= 20 + 150 + 20 + Tolerance);
        Assert.True(BoundsIn(TextIn(column, "Sample Game 01"), chart).Top >= 20 + 150 + 20 - Tolerance);
    });

    // 名前を持つ列は，色の印と名前を，列の中央に並べて出す（色の番号が null なら「その他」の印）
    [Fact]
    public void Caption_Present_ShowsTheChipAndTheName() => Sta.Run(() =>
    {
        var (chart, theme) = Build(
            Model(Captioned("A", 2, "Sample Game 01"), Captioned("B", null, "C")), configure: target => target.CaptionHeight = 18);
        var columns = Columns(chart);

        foreach (var (column, index, name) in new[] { (columns[0], (int?)2, "Sample Game 01"), (columns[1], null, "C") })
        {
            var chip = Assert.Single(Descendants<SeriesChip>(column));
            var text = TextIn(column, name);

            Assert.True(IsShown(chip));
            Assert.True(IsShown(text));
            Assert.Equal(index, chip.SeriesIndex);
            Assert.Equal(11, text.FontSize);
            Assert.Same(theme["MutedBrush"], text.Foreground);
            var chipBounds = BoundsIn(chip, chart);
            var textBounds = BoundsIn(text, chart);
            Assert.True(chipBounds.Right <= textBounds.Left, "印は，名前の左に置く");
            Assert.Equal(CenterX(BoundsIn(column, chart)), (chipBounds.Left + textBounds.Right) / 2, PixelRounding);
        }
    });

    // 名前を持たない列は，下の行に何も出さない
    [Fact]
    public void Caption_Null_ShowsNothingInTheRow() => Sta.Run(() =>
    {
        var (chart, _) = Build(Model(Column("A", null, 3)), configure: target => target.CaptionHeight = 18);
        var column = Columns(chart)[0];

        Assert.DoesNotContain(Descendants<SeriesChip>(column), IsShown);
        Assert.Equal("A", Assert.Single(Descendants<TextBlock>(column), IsShown).Text);
    });

    // 列より長い名前は，末尾を省略する．全部は，ツールチップで読める（選べない列でも出る）
    [Fact]
    public void Caption_LongName_IsTrimmedAndHasTheFullNameAsToolTip() => Sta.Run(() =>
    {
        var (chart, _) = Build(TwelveLongCaptions(), width: 600, configure: target => target.CaptionHeight = 18);
        var column = Columns(chart)[0];
        var name = new string('W', 40);
        var text = TextIn(column, name);

        Assert.Equal(TextTrimming.CharacterEllipsis, text.TextTrimming);
        Assert.True(text.ActualWidth < NaturalWidth(text), $"名前が省略されていません（{text.ActualWidth}）．");
        Assert.True(BoundsIn(text, chart).Right <= BoundsIn(column, chart).Right + Tolerance, "名前が列の外にはみ出しています．");
        Assert.Equal(name, text.ToolTip);
        Assert.True(ToolTipService.GetShowOnDisabled(text));
    });

    // 長い名前を持つ 12 列でも，列は図の幅に収まり（右端の列が切れない），印と名前は自分の列に収まる
    [Fact]
    public void Columns_TwelveWithCaptions_FitInTheWidth() => Sta.Run(() =>
    {
        foreach (var width in new[] { 500, 600, 900 })
        {
            var (chart, _) = Build(TwelveLongCaptions(), width, target => target.CaptionHeight = 18);
            var columns = Columns(chart);

            Assert.Equal(12, columns.Length);
            Assert.True(BoundsIn(columns[^1], chart).Right <= width + Tolerance, $"幅 {width}: 右端の列がはみ出しています．");
            foreach (var column in columns)
            {
                var columnBounds = BoundsIn(column, chart);
                var chip = BoundsIn(Assert.Single(Descendants<SeriesChip>(column)), chart);
                var text = BoundsIn(TextIn(column, new string('W', 40)), chart);
                Assert.True(chip.Left >= columnBounds.Left - Tolerance && text.Right <= columnBounds.Right + Tolerance, $"幅 {width}");
            }
        }
    });
}
