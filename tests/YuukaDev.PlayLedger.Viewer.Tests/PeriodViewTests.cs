using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Core.Sessions;
using YuukaDev.PlayLedger.Viewer.Charts;
using YuukaDev.PlayLedger.Viewer.Periods;
using YuukaDev.PlayLedger.Viewer.Themes;
using static YuukaDev.PlayLedger.Viewer.Tests.TestData;
using static YuukaDev.PlayLedger.Viewer.Tests.VisualTree;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class PeriodViewTests
{
    /// <summary>場所を比べるときの，小数の誤差の許し幅（画面の座標）．</summary>
    private const double Tolerance = 0.01;

    /// <summary>丸めで出る，1 ピクセルまでの違いの許し幅（星の列がない Grid は，WPF が丸めの調整で各列を 1 ピクセルずつ広げることがある）．</summary>
    private const double PixelRounding = 1 + Tolerance;

    /// <summary>名前そのものの幅の上限．これより長い名前は，末尾を省略する．</summary>
    private const double MaxNameWidth = 360;

    /// <summary>画面の幅: ウィンドウの最小の幅（860）から，ナビの幅（132）を引いたもの．</summary>
    private const double NarrowWidth = 728;

    /// <summary>とても長いゲームの名前（200 文字．名前の上限に収まらない）．</summary>
    private static readonly string VeryLongName = string.Concat(Enumerable.Repeat("長すぎるゲームの名前", 20));

    private sealed record Screen(PeriodView View, PeriodViewModel ViewModel, List<DateOnly> Opened);

    /// <summary>読めた結果（渡したセッションを数えた，頼まれた期間の集計）を返す読み元の関数．</summary>
    private static Func<Period, DateTimeOffset, PeriodLoadResult> Loaded(params Session[] sessions) =>
        (period, nowUtc) => new PeriodLoadResult.Loaded(PeriodReportOf(period, nowUtc, ViewerDefaults.SeriesCount, sessions));

    /// <summary>名前が長すぎるゲーム（1）と，短い名前のゲーム（2）の集計を返す読み元の関数．</summary>
    private static PeriodLoadResult WithAVeryLongName(Period period, DateTimeOffset nowUtc)
    {
        var days = period.Dates().Select(date => DayRange.For(date, TimeZoneInfo.Utc)).ToArray();
        Session[] sessions = [Closed(1, 1, At("10:00:00"), At("13:00:00")), Closed(2, 2, At("14:00:00"), At("15:00:00"))];
        return new PeriodLoadResult.Loaded(PeriodReportBuilder.Build(
            period, days, Dec22, new DateOnly(2026, 12, 1), sessions, [Steam(1, VeryLongName), Steam(2, "B")], nowUtc, StalledAfter,
            ViewerDefaults.SeriesCount));
    }

    /// <summary>
    /// 結果を返す読み元と画面の裏側（時計は 2026-12-22 の 23:00，UTC）を作って読み，画面を作って並べる（ウィンドウは作らない）．
    /// 結び付けの失敗があれば，ここで失敗にする．
    /// </summary>
    private static Screen Build(Func<Period, DateTimeOffset, PeriodLoadResult> onLoad, PeriodViewState? initial = null, double width = 960)
    {
        var source = new FakePeriodReportSource { OnLoad = onLoad };
        var opened = new List<DateOnly>();
        var text = Localizer.Load(Languages.Japanese);
        var viewModel = new PeriodViewModel(
            source, new DisplayFormat(text), text, new FakeTimeProvider(Now), TimeZoneInfo.Utc, opened.Add, initial);

        // 読み終えてから画面を作る
        Task.Run(viewModel.RefreshAsync).GetAwaiter().GetResult();

        // 診断の設定はプロセス全体のものなので，結び付けの失敗を拾う間だけ変え，抜けたら元に戻す（BindingErrorWatch）．
        using var errors = new BindingErrorWatch();
        var view = new PeriodView { DataContext = viewModel };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load(ThemeLoader.Dark));
        PinDpi(view);
        LayOut(view, width);

        Assert.Empty(errors.Messages);
        return new Screen(view, viewModel, opened);
    }

    /// <summary>画面を，指定した幅で並べる（結び付けも働かせる）．</summary>
    private static void LayOut(PeriodView view, double width)
    {
        FlushBindings();
        view.Measure(new Size(width, 700));
        view.Arrange(new Rect(0, 0, width, 700));
        view.UpdateLayout();
    }

    /// <summary>出ている文字（隠れていないもの）．</summary>
    private static string[] ShownTexts(DependencyObject root) => [.. Descendants<TextBlock>(root).Where(IsShown).Select(block => block.Text)];

    /// <summary>部品の，祖先の中での場所．</summary>
    private static Rect BoundsIn(FrameworkElement element, Visual ancestor) =>
        element.TransformToAncestor(ancestor).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    /// <summary>文字の並びが，省略されずに 1 行に並ぶのに要る幅（同じ字体と大きさの部品を，幅を決めずに測る）．</summary>
    private static double NaturalWidth(TextBlock like)
    {
        var probe = new TextBlock
        {
            Text = like.Text,
            FontFamily = like.FontFamily,
            FontSize = like.FontSize,
            FontStyle = like.FontStyle,
            FontWeight = like.FontWeight,
            FontStretch = like.FontStretch,
        };
        PinDpi(probe);
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize.Width;
    }

    // 週の画面を組み立てると，4 つの数字と固定の文言が出て，凡例の印，棒（7 列），表の行の数が合う．知らせは出ない
    [Fact]
    public void Layout_WithAWeek_ShowsTheNumbersTheLegendTheBarsAndTheRows() => Sta.Run(() =>
    {
        var (view, viewModel, _) = Build(Loaded(Closed(1, 1, At("10:00:00"), At("13:00:00")), Closed(2, 2, At("14:00:00"), At("15:00:00"))));
        var texts = ShownTexts(view);

        foreach (var expected in new[]
        {
            viewModel.PeriodText, viewModel.TotalText, viewModel.PerDayText, viewModel.DaysPlayedText, viewModel.LaunchesText,
            "週", "月", "◀", "▶", "今週", "合計", "1 日あたり", "遊んだ日", "起動",
            "日ごとのプレイ時間．棒を選ぶと，その日に移る", "ゲーム", "時間", "割合", "A", "B", "Steam", "3:00", "75%", "1 回", "1 日",
        })
        {
            Assert.Contains(expected, texts);
        }

        Assert.Equal(viewModel.Legend.Count, Descendants<SeriesChip>(view.LegendList).Count(IsShown));
        Assert.Equal(7, Descendants<StackedBar>(view).Count(IsShown));
        Assert.Equal(viewModel.Games.Count, view.RowList.Items.Count);
        Assert.Equal(viewModel.Games.Count, Descendants<SeriesChip>(view.RowList).Count(IsShown));
        Assert.True(IsShown(view.TableHeader));
        Assert.Equal(Visibility.Collapsed, view.MessageText.Visibility);

        // 数字は，桁がそろう書き方になる
        var numbers = Descendants<TextBlock>(view).Where(block => block.Text == viewModel.TotalText || block.Text == "3:00").ToArray();
        Assert.NotEmpty(numbers);
        Assert.All(numbers, block => Assert.Equal(FontNumeralAlignment.Tabular, Typography.GetNumeralAlignment(block)));
    });

    // データベースがなければ，知らせを出し，図の部分も表も出さない
    [Fact]
    public void Layout_WithNoDatabase_ShowsTheMessageAndNeitherTheChartNorTheTable() => Sta.Run(() =>
    {
        var view = Build((_, _) => new PeriodLoadResult.NoDatabase()).View;

        Assert.Equal(Visibility.Visible, view.MessageText.Visibility);
        Assert.Contains("まだ記録がありません．記録係を動かすと，ここに出ます．", ShownTexts(view));
        Assert.Equal(Visibility.Collapsed, view.ChartSection.Visibility);
        Assert.Equal(Visibility.Collapsed, view.TableHeader.Visibility);
        Assert.Empty(view.RowList.Items);
        Assert.DoesNotContain(Descendants<StackedBar>(view), IsShown);
        Assert.DoesNotContain("ゲーム", ShownTexts(view));
    });

    // 記録が何もなければ，知らせと，空の列（7 日ぶん）を出し，表の見出しは出さない
    [Fact]
    public void Layout_WithNoRecords_ShowsTheMessageAndTheEmptyColumnsButNoTableHeader() => Sta.Run(() =>
    {
        var view = Build(Loaded()).View;

        Assert.Contains("この期間の記録はありません．", ShownTexts(view));
        Assert.Equal(Visibility.Visible, view.ChartSection.Visibility);
        Assert.Equal(7, Descendants<StackedBar>(view).Count(IsShown));
        Assert.All(Descendants<StackedBar>(view), bar => Assert.Equal(0, bar.ActualHeight));
        Assert.Equal(Visibility.Collapsed, view.TableHeader.Visibility);
    });

    // 5 つのボタンは，それぞれのコマンドにつながる．今週を見ているので「▶」は押せない．ツールチップは単位に合わせた言葉
    [Fact]
    public void Layout_Buttons_AreBoundToTheCommands() => Sta.Run(() =>
    {
        var (view, viewModel, _) = Build(Loaded());
        ButtonBase[] buttons = [view.WeekButton, view.MonthButton, view.PreviousButton, view.NextButton, view.CurrentButton];

        Assert.Same(viewModel.WeekCommand, view.WeekButton.Command);
        Assert.Same(viewModel.MonthCommand, view.MonthButton.Command);
        Assert.Same(viewModel.PreviousCommand, view.PreviousButton.Command);
        Assert.Same(viewModel.NextCommand, view.NextButton.Command);
        Assert.Same(viewModel.CurrentCommand, view.CurrentButton.Command);
        Assert.Equal(new object[] { "週", "月", "◀", "▶", "今週" }, buttons.Select(button => button.Content));
        Assert.Equal(["前の週", "次の週"], new[] { (string)view.PreviousButton.ToolTip, (string)view.NextButton.ToolTip });
        Assert.Equal([true, true, true, false, true], buttons.Select(button => button.IsEnabled));
    });

    // 「週」「月」は，いまの単位が選ばれた状態になる．押して切り替えたあとも，裏側の値を追い続ける（結び付けが切れない）
    [Fact]
    public void Layout_UnitButtons_ShowWhichUnitIsSelected() => Sta.Run(() =>
    {
        // このスレッドを画面のスレッドの代わりにする（押したあとの読みの続きは，このスレッドで動かす）
        var pump = PumpContext.Attach();
        var (view, viewModel, _) = Build(Loaded(Closed(1, 1, At("10:00:00"), At("13:00:00"))));
        Assert.True(view.WeekButton.IsChecked);
        Assert.False(view.MonthButton.IsChecked);

        Click(view.MonthButton);
        pump.RunUntil(() => viewModel.Chart?.Columns.Count == 31);
        LayOut(view, 960);

        Assert.False(view.WeekButton.IsChecked);
        Assert.True(view.MonthButton.IsChecked);
        Assert.Contains("今月", ShownTexts(view));
        Assert.Equal("前の月", view.PreviousButton.ToolTip);
        Assert.Equal(31, Descendants<StackedBar>(view).Count(IsShown));

        // 裏側から週へ戻すと，ボタンの状態も戻る
        pump.RunUntil(viewModel.SelectUnitAsync(PeriodUnit.Week));
        LayOut(view, 960);

        Assert.True(view.WeekButton.IsChecked);
        Assert.False(view.MonthButton.IsChecked);
    });

    // 9 本のゲームがあるとき，8 行目と 9 行目の印は「その他」の色．凡例は，色を持つ 7 本と「その他」の 8 つ
    [Fact]
    public void Layout_WithNineGames_GivesTheLastTwoRowsTheOtherChip() => Sta.Run(() =>
    {
        var sessions = Enumerable.Range(1, 9).Select(id => Closed(id, id, At("10:00:00"), At("10:00:00").AddMinutes(100 - id))).ToArray();

        var view = Build(Loaded(sessions)).View;

        Assert.Equal(new int?[] { 0, 1, 2, 3, 4, 5, 6, null, null }, Descendants<SeriesChip>(view.RowList).Select(chip => chip.SeriesIndex));
        Assert.Equal(new int?[] { 0, 1, 2, 3, 4, 5, 6, null }, Descendants<SeriesChip>(view.LegendList).Select(chip => chip.SeriesIndex));
    });

    // 名前が長すぎるときは，名前を 360 までで打ち切って末尾を省略する（表も凡例も）．最小の幅でも，数字はそれぞれの列の右端にそろったまま
    [Fact]
    public void Layout_WithAVeryLongName_TrimsTheNameAt360AndKeepsTheNumbersInTheirColumns() => Sta.Run(() =>
    {
        var view = Build(WithAVeryLongName, width: NarrowWidth).View;

        foreach (var names in new[] { view.RowList, view.LegendList })
        {
            var name = Assert.Single(Descendants<TextBlock>(names), block => block.Text == VeryLongName);
            Assert.Equal(TextTrimming.CharacterEllipsis, name.TextTrimming);
            Assert.True(NaturalWidth(name) > MaxNameWidth, "上限に収まらない名前のはず");
            Assert.InRange(name.ActualWidth, MaxNameWidth - 20, MaxNameWidth + Tolerance);
            Assert.Equal(VeryLongName, name.ToolTip);
        }

        var rows = Enumerable.Range(0, view.RowList.Items.Count)
            .Select(index => Assert.Single(Descendants<Grid>(view.RowList.ItemContainerGenerator.ContainerFromIndex(index))))
            .ToArray();
        Assert.Equal(2, rows.Length);
        for (var column = 1; column <= 4; column++)
        {
            var header = Assert.Single(view.TableHeader.Children.OfType<TextBlock>(), block => Grid.GetColumn(block) == column);
            var headerRight = BoundsIn(header, view).Right;
            Assert.True(headerRight <= NarrowWidth - 20 + Tolerance, $"{column} 列目が画面の中身からはみ出しています（{headerRight}）．");

            foreach (var row in rows)
            {
                var cell = Assert.Single(row.Children.OfType<TextBlock>(), block => Grid.GetColumn(block) == column);
                Assert.Equal(headerRight, BoundsIn(cell, view).Right, PixelRounding);
                Assert.True(cell.ActualWidth >= NaturalWidth(cell) - Tolerance, $"数字が省略されています（{cell.Text}）．");
            }
        }
    });

    // ウィンドウの最小の幅でも，31 日の月の列が全部，潰れずに並び，右端の列も画面の中身に収まる
    [Fact]
    public void Layout_Month_At860WindowWidth_FitsAll31Columns() => Sta.Run(() =>
    {
        var view = Build(
            Loaded(Closed(1, 1, At("10:00:00"), At("13:00:00"))), new PeriodViewState(PeriodUnit.Month, Dec22, IsFollowingToday: true), NarrowWidth).View;

        var bars = Descendants<StackedBar>(view).Where(IsShown).ToArray();

        Assert.Equal(31, bars.Length);
        Assert.All(bars, bar => Assert.True(bar.ActualWidth >= 4, $"棒の幅が {bar.ActualWidth} です．"));
        var last = Descendants<Button>(view.BarChart).Last();
        Assert.True(BoundsIn(last, view).Right <= NarrowWidth - 20 + Tolerance, "右端の列がはみ出しています．");
    });

    // 列を押すと，裏側に渡した「その日を開く」が，その日で呼ばれる．今日より先の列は押せない
    [Fact]
    public void Click_OnADayColumn_AsksToOpenThatDay() => Sta.Run(() =>
    {
        var (view, _, opened) = Build(Loaded(Closed(1, 1, At("10:00:00"), At("13:00:00"))));
        var columns = Descendants<Button>(view.BarChart).ToArray();
        Assert.Equal(7, columns.Length);

        Click(columns[1]);

        Assert.Equal([Dec22], opened);
        Assert.True(columns[1].IsEnabled);
        Assert.False(columns[2].IsEnabled);                          // 12-23 は先の日
    });
}
