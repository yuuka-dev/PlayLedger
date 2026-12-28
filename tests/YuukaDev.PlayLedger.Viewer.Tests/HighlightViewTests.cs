using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Core.Sessions;
using YuukaDev.PlayLedger.Viewer.Charts;
using YuukaDev.PlayLedger.Viewer.Highlights;
using YuukaDev.PlayLedger.Viewer.Localization;
using YuukaDev.PlayLedger.Viewer.Themes;
using static YuukaDev.PlayLedger.Viewer.Tests.TestData;
using static YuukaDev.PlayLedger.Viewer.Tests.VisualTree;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class HighlightViewTests
{
    /// <summary>場所を比べるときの，小数の誤差の許し幅（画面の座標）．</summary>
    private const double Tolerance = 0.01;

    /// <summary>画面の中身の左右の余白．</summary>
    private const double SideMargin = 20;

    /// <summary>60 文字の名前．</summary>
    private static readonly string LongName = string.Concat(Enumerable.Repeat("長すぎるゲームの名前", 6));

    private static readonly HighlightViewState AllTime = new(null, IsFollowingThisYear: false);

    private sealed record Screen(HighlightView View, HighlightViewModel ViewModel);

    /// <summary>読めた結果（渡したセッションを数えた，頼まれた年の集計）を返す読み元の関数．</summary>
    private static Func<int?, DateTimeOffset, HighlightLoadResult> Loaded(params Session[] sessions) =>
        (year, nowUtc) => new HighlightLoadResult.Loaded(HighlightReportOf(year, nowUtc, ViewerDefaults.SeriesCount, sessions));

    /// <summary>指定した日の 10:00 から，指定した時間のセッション．</summary>
    private static Session Play(long id, long gameId, int year, int month, int day, double hours = 1)
    {
        var start = new DateTimeOffset(year, month, day, 10, 0, 0, TimeSpan.Zero);
        return Closed(id, gameId, start, start.AddHours(hours));
    }

    /// <summary>9 本のゲームを，3 月の毎日 1 本ずつ（順位はゲームの番号の順．8 本目と 9 本目は色を持たない）．</summary>
    private static Session[] NineGamesInMarch() =>
        Enumerable.Range(1, 9).Select(game => Play(game, game, 2026, 3, game, hours: 10 - game)).ToArray();

    /// <summary>
    /// 結果を返す読み元と画面の裏側（時計は 2026-12-22 の 23:00，UTC）を作って読み，画面を作って並べる（ウィンドウは作らない）．
    /// 結び付けの失敗があれば，ここで失敗にする．<see cref="Sta.Run(Action)"/> の中で呼ぶ．
    /// </summary>
    private static Screen Build(
        Func<int?, DateTimeOffset, HighlightLoadResult> onLoad, HighlightViewState? initial = null, double width = 960,
        string theme = ThemeLoader.Dark, string language = Languages.Japanese)
    {
        var original = Texts.Current;
        var text = Localizer.Load(language);
        Texts.Current = text;
        try
        {
            var source = new FakeHighlightReportSource { OnLoad = onLoad };
            var viewModel = new HighlightViewModel(
                source, new DisplayFormat(text), text, new FakeTimeProvider(Now), TimeZoneInfo.Utc, _ => { }, initial);

            // 読み終えてから画面を作る
            Task.Run(viewModel.RefreshAsync).GetAwaiter().GetResult();

            // 診断の設定はプロセス全体のものなので，結び付けの失敗を拾う間だけ変え，抜けたら元に戻す（BindingErrorWatch）．
            using var errors = new BindingErrorWatch();
            var view = Create(viewModel, theme);
            LayOut(view, width);

            Assert.Empty(errors.Messages);
            return new Screen(view, viewModel);
        }
        finally
        {
            Texts.Current = original;
        }
    }

    /// <summary>画面を作って，テーマの色と，画面の裏側を当てる．</summary>
    private static HighlightView Create(HighlightViewModel viewModel, string theme = ThemeLoader.Dark)
    {
        var view = new HighlightView { DataContext = viewModel };
        view.Resources.MergedDictionaries.Add(ThemeLoader.Load(theme));
        PinDpi(view);
        return view;
    }

    /// <summary>画面を，指定した幅で並べる（結び付けも働かせる）．</summary>
    private static void LayOut(HighlightView view, double width)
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

    /// <summary>表の行の一番外の部品（行の順）．</summary>
    private static Grid[] Rows(HighlightView view) =>
        [.. Enumerable.Range(0, view.RowList.Items.Count)
            .Select(index => Descendants<Grid>(view.RowList.ItemContainerGenerator.ContainerFromIndex(index)).First())];

    /// <summary>4 つの枠（合計，遊んだゲーム，起動，最長連続の順）．</summary>
    private static Border[] Tiles(HighlightView view) =>
        [.. Descendants<WrapPanel>(view).First().Children.OfType<Border>()];

    // 年と通算を，4 つのテーマ × 日本語と英語で組み立てても，結び付けの失敗がない（Build が確かめる）
    [Theory]
    [InlineData("Dark", Languages.Japanese)]
    [InlineData("Dark", Languages.English)]
    [InlineData("White", Languages.Japanese)]
    [InlineData("White", Languages.English)]
    [InlineData("MenheraPink", Languages.Japanese)]
    [InlineData("MenheraPink", Languages.English)]
    [InlineData("Jirai", Languages.Japanese)]
    [InlineData("Jirai", Languages.English)]
    public void Build_WithAReport_HasNoBindingErrors(string theme, string language) => Sta.Run(() =>
    {
        foreach (var initial in new[] { null, AllTime })
        {
            var (view, viewModel) = Build(Loaded(NineGamesInMarch()), initial, theme: theme, language: language);

            Assert.True(IsShown(view.ChartSection));
            Assert.True(IsShown(view.StreakPanel));
            Assert.True(IsShown(view.TableHeader));
            Assert.Equal(ViewerDefaults.HighlightTopGames, view.RowList.Items.Count);
            Assert.Contains(viewModel.ChartTitle, ShownTexts(view));
        }
    });

    // 図の寸法は，棒の領域 170，棒の幅の上限 30，名前の下の行 18
    [Fact]
    public void Build_Chart_HasTheSizesOfTheDesign() => Sta.Run(() =>
    {
        var (view, viewModel) = Build(Loaded(NineGamesInMarch()));

        Assert.Equal((170d, 30d, 18d), (view.BarChart.PlotHeight, view.BarChart.MaxBarWidth, view.BarChart.CaptionHeight));
        Assert.Equal(12, Descendants<StackedBar>(view.BarChart).Count(IsShown));
        Assert.Equal(viewModel.Legend.Count, Descendants<SeriesChip>(view.LegendList).Count(IsShown));
        Assert.Contains("A", ShownTexts(view.BarChart));                 // 棒の下の，3 月の 1 位
    });

    // データベースがなければ，知らせを出し，図の部分も最長連続の枠も表も出さない
    [Fact]
    public void Build_WithoutAReport_HidesTheChartTheStreakAndTheTable() => Sta.Run(() =>
    {
        var view = Build((_, _) => new HighlightLoadResult.NoDatabase()).View;

        Assert.Equal(Visibility.Visible, view.MessageText.Visibility);
        Assert.Contains("まだ記録がありません．記録係を動かすと，ここに出ます．", ShownTexts(view));
        Assert.Equal(Visibility.Collapsed, view.ChartSection.Visibility);
        Assert.Equal(Visibility.Collapsed, view.StreakPanel.Visibility);
        Assert.Equal(Visibility.Collapsed, view.TableHeader.Visibility);
        Assert.Equal(Visibility.Collapsed, view.MoreButton.Visibility);
        Assert.Empty(view.RowList.Items);
        Assert.DoesNotContain(Descendants<StackedBar>(view), IsShown);
    });

    // 4 つの枠に，ラベル，数字，その下の行が出る
    [Fact]
    public void Tiles_ShowTheFourNumbers() => Sta.Run(() =>
    {
        var (view, _) = Build(Loaded(Play(1, 1, 2026, 3, 2), Play(2, 1, 2026, 3, 3, 2)));

        var tiles = Tiles(view);

        Assert.Equal(4, tiles.Length);
        Assert.Equal(["合計", "3 時間 0 分"], ShownTexts(tiles[0]));
        Assert.Equal(["遊んだゲーム", "1", "うち新しいゲーム 1"], ShownTexts(tiles[1]));
        Assert.Equal(["起動", "2 回"], ShownTexts(tiles[2]));
        Assert.Equal(["最長連続", "2 日", "3/2〜3/3"], ShownTexts(tiles[3]));
        Assert.All(tiles, tile => Assert.True(tile.ActualWidth >= 150 - Tolerance));
    });

    // 通算では，「うち新しいゲーム」の行を出さない
    [Fact]
    public void Tiles_AllTime_HideTheNewGamesLine() => Sta.Run(() =>
    {
        var (view, _) = Build(Loaded(Play(1, 1, 2026, 3, 2)), AllTime);

        Assert.Equal(["遊んだゲーム", "1"], ShownTexts(Tiles(view)[1]));
    });

    // 年を選ぶ部品は，年の一覧を持ち，見ている年を選んでいる
    [Fact]
    public void YearBox_ListsTheYears() => Sta.Run(() =>
    {
        var (view, _) = Build(Loaded(Play(1, 1, 2024, 3, 2), Play(2, 1, 2026, 3, 2)));

        Assert.Equal([2026, 2025, 2024], view.YearBox.Items.Cast<int>());
        Assert.Equal(2026, view.YearBox.SelectedItem);
        Assert.Equal("年を選ぶ", view.YearBox.ToolTip);
        Assert.False(view.AllTimeButton.IsChecked);
    });

    // 読んで年の一覧が増えても，年を選ぶ部品は，見ている年を選んだまま
    [Fact]
    public void YearBox_AfterTheYearsChange_KeepsTheSelection() => Sta.Run(() =>
    {
        // このスレッドを画面のスレッドの代わりにする（読みの続きは，このスレッドで動かす）
        var pump = PumpContext.Attach();
        var source = new FakeHighlightReportSource { OnLoad = Loaded(Play(1, 1, 2024, 3, 2), Play(2, 1, 2026, 3, 2)) };
        var text = Localizer.Load(Languages.Japanese);
        var viewModel = new HighlightViewModel(
            source, new DisplayFormat(text), text, new FakeTimeProvider(Now), TimeZoneInfo.Utc, _ => { });
        var view = Create(viewModel);
        LayOut(view, 960);
        Assert.Single(view.YearBox.Items);
        Assert.Equal(2026, view.YearBox.SelectedItem);

        pump.RunUntil(viewModel.RefreshAsync());
        LayOut(view, 960);

        Assert.Equal(3, view.YearBox.Items.Count);
        Assert.Equal(2026, view.YearBox.SelectedItem);
        Assert.Equal(2026, viewModel.Year);
    });

    // 年を選ぶ部品で年を選ぶと，その年になる
    [Fact]
    public void YearBox_Selected_SwitchesTheYear() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var (view, viewModel) = Build(Loaded(Play(1, 1, 2025, 3, 2, 2), Play(2, 1, 2026, 3, 2)));

        view.YearBox.SelectedItem = 2025;
        pump.RunUntil(() => viewModel.TotalText == "2 時間 0 分");
        LayOut(view, 960);

        Assert.Equal(2025, viewModel.Year);
        Assert.Equal(2025, view.YearBox.SelectedItem);
    });

    // 通算では，年を選ぶ部品は何も選ばない
    [Fact]
    public void YearBox_InAllTime_HasNoSelection() => Sta.Run(() =>
    {
        var (view, _) = Build(Loaded(Play(1, 1, 2025, 3, 2)), AllTime);

        Assert.Null(view.YearBox.SelectedItem);
        Assert.Equal(2, view.YearBox.Items.Count);
    });

    // 通算では，「通算」が選ばれた状態になる
    [Fact]
    public void AllTimeButton_InAllTime_IsChecked() => Sta.Run(() =>
    {
        var (view, viewModel) = Build(Loaded(Play(1, 1, 2026, 3, 2)), AllTime);

        Assert.True(view.AllTimeButton.IsChecked);
        Assert.Same(viewModel.AllTimeCommand, view.AllTimeButton.Command);
        Assert.Equal("通算", view.AllTimeButton.Content);
    });

    // 色を持たないゲームの行は，印の場所を空けたまま隠すので，名前の左の位置がそろう
    [Fact]
    public void Table_UncoloredRow_KeepsTheNameAligned() => Sta.Run(() =>
    {
        // 同じ月の 3 位は色を持たない
        var (view, _) = Build(Loaded(Play(1, 1, 2026, 3, 2, 3), Play(2, 2, 2026, 3, 3, 2), Play(3, 3, 2026, 3, 4)));
        var rows = Rows(view);

        var chips = rows.Select(row => Descendants<SeriesChip>(row).Single()).ToArray();
        Assert.Equal([Visibility.Visible, Visibility.Visible, Visibility.Hidden], chips.Select(chip => chip.Visibility));

        var lefts = rows
            .Select((row, index) => BoundsIn(Descendants<TextBlock>(row).Single(block => block.Text == "ABC"[index].ToString()), view).Left)
            .ToArray();
        Assert.All(lefts, left => Assert.Equal(lefts[0], left, Tolerance));
    });

    // 新しいゲームの行だけに，「新しいゲーム」の札を，種別の札の右に出す
    [Fact]
    public void Table_NewGame_ShowsTheNewTag() => Sta.Run(() =>
    {
        var (view, _) = Build(Loaded(Play(1, 1, 2025, 3, 2), Play(2, 1, 2026, 3, 2, 2), Play(3, 2, 2026, 3, 3)));
        var rows = Rows(view);

        Assert.DoesNotContain("新しいゲーム", ShownTexts(rows[0]));
        Assert.Contains("新しいゲーム", ShownTexts(rows[1]));

        var tag = Descendants<TextBlock>(rows[1]).Single(block => block.Text == "Steam");
        var newTag = Descendants<TextBlock>(rows[1]).Single(block => block.Text == "新しいゲーム");
        var name = Descendants<TextBlock>(rows[1]).Single(block => block.Text == "B");
        Assert.InRange(BoundsIn(tag, view).Left - BoundsIn(name, view).Right, 0, 8);         // 札は名前のすぐ後ろ
        Assert.True(BoundsIn(newTag, view).Left >= BoundsIn(tag, view).Right);
    });

    // 「ほか N 本を表示」を押すと，全部の行が出て，もう一度押すと戻る
    [Fact]
    public void MoreButton_Clicked_ShowsAllRows() => Sta.Run(() =>
    {
        var (view, _) = Build(Loaded(NineGamesInMarch()));
        Assert.Equal("ほか 3 本を表示", view.MoreButton.Content);
        Assert.Equal(6, view.RowList.Items.Count);

        Click(view.MoreButton);
        LayOut(view, 960);

        Assert.Equal(9, view.RowList.Items.Count);
        Assert.Equal("上位だけを表示", view.MoreButton.Content);

        Click(view.MoreButton);
        LayOut(view, 960);
        Assert.Equal(6, view.RowList.Items.Count);
    });

    // 見出しは，どの言語でも列の幅に収まる（切れない）
    [Theory]
    [InlineData(Languages.Japanese)]
    [InlineData(Languages.English)]
    public void Table_Headers_FitInTheirColumns(string language) => Sta.Run(() =>
    {
        var view = Build(Loaded(NineGamesInMarch()), width: 728, language: language).View;

        foreach (var header in view.TableHeader.Children.OfType<TextBlock>())
        {
            var probe = new TextBlock { Text = header.Text, FontFamily = header.FontFamily, FontSize = header.FontSize };
            PinDpi(probe);
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var column = view.TableHeader.ColumnDefinitions[Grid.GetColumn(header)];
            Assert.True(probe.DesiredSize.Width <= column.ActualWidth + Tolerance, $"見出しが列に収まりません（{header.Text}）．");
        }
    });

    // 60 文字の名前は，棒の下，最長連続の枠，表の，どこでも末尾を省略して，幅 700 の画面に収まる
    [Fact]
    public void LongNames_AreTrimmedEverywhere() => Sta.Run(() =>
    {
        const double Width = 700;
        Game[] games =
        [
            // 札が長い機種と「新しいゲーム」の札の両方が付いても，収まる
            new(1, new GameKey(GameKind.Emulator, "1"), LongName, "PlayStation Portable", false, null, null),
        ];
        Session[] sessions = [Play(1, 1, 2026, 3, 2, 3)];
        var view = Build(
            (year, nowUtc) =>
            {
                var days = Enumerable.Range(0, 365)
                    .Select(offset => DayRange.For(new DateOnly(2026, 1, 1).AddDays(offset), TimeZoneInfo.Utc))
                    .ToArray();
                return new HighlightLoadResult.Loaded(HighlightReportBuilder.Build(
                    year, days, Dec22, new DateOnly(2026, 3, 2), sessions, games,
                    new Dictionary<long, DateTimeOffset> { [1] = sessions[0].StartUtc }, nowUtc, StalledAfter,
                    ViewerDefaults.SeriesCount));
            },
            width: Width).View;

        FrameworkElement[] places = [view.BarChart, view.LegendList, view.StreakPanel, view.RowList];
        foreach (var place in places)
        {
            var name = Assert.Single(Descendants<TextBlock>(place), block => block.Text == LongName && IsShown(block));
            Assert.Equal(TextTrimming.CharacterEllipsis, name.TextTrimming);
            Assert.True(name.ActualWidth < 400, $"名前が省略されていません（{name.ActualWidth}）．");
            Assert.True(BoundsIn(name, view).Right <= Width - SideMargin + Tolerance, $"名前がはみ出しています（{BoundsIn(name, view).Right}）．");
        }

        // 表の札と数字も，画面の中身に収まる
        var row = Assert.Single(Rows(view));
        foreach (var block in Descendants<TextBlock>(row).Where(IsShown))
        {
            Assert.True(BoundsIn(block, view).Right <= Width - SideMargin + Tolerance, $"はみ出しています（{block.Text}）．");
        }

        Assert.Contains("PlayStation Portable", ShownTexts(row));
        Assert.Contains("新しいゲーム", ShownTexts(row));
    });

    // 幅が狭いと，4 つの枠は折り返して，横にはみ出さない
    [Fact]
    public void NarrowWindow_WrapsTheTiles() => Sta.Run(() =>
    {
        const double Width = 420;
        var view = Build(Loaded(NineGamesInMarch()), width: Width).View;

        var bounds = Tiles(view).Select(tile => BoundsIn(tile, view)).ToArray();

        Assert.True(bounds.Select(rect => rect.Top).Distinct().Count() >= 2, "折り返していません．");
        Assert.All(bounds, rect => Assert.True(rect.Right <= Width - SideMargin + Tolerance, $"枠がはみ出しています（{rect.Right}）．"));
    });
}
