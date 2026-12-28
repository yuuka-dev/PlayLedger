using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Core.Sessions;
using YuukaDev.PlayLedger.Viewer.Charts;
using YuukaDev.PlayLedger.Viewer.Highlights;
using YuukaDev.PlayLedger.Viewer.Mvvm;
using YuukaDev.PlayLedger.Viewer.Periods;
using static YuukaDev.PlayLedger.Viewer.Tests.TestData;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class HighlightChartTests
{
    private static readonly Localizer Text = Localizer.Load(Languages.Japanese);

    /// <summary>図を作る．命令は，押しても何もしないもの（命令の行き先は，画面の裏側のテストで確かめる）．</summary>
    private static StackedBarChartModel BuildChart(HighlightReport report) =>
        HighlightChart.Build(report, new DisplayFormat(Text), Text, _ => new RelayCommand(() => { }));

    /// <summary>指定した月の 1 日の 0:00 から始まる，指定した時間のセッション．</summary>
    private static Session Play(long id, long gameId, int year, int month, double hours)
    {
        var start = new DateTimeOffset(year, month, 1, 0, 0, 0, TimeSpan.Zero);
        return Closed(id, gameId, start, start.AddHours(hours));
    }

    // 区分は，下から，その月の 1 位，2 位，その他．値は秒で，ツールチップは，月，月の合計，名前，時間，割合
    [Fact]
    public void Build_Segments_AreTopTwoAndOtherFromTheBottom()
    {
        var report = HighlightReportOf(2026, Now, seriesCount: 7,
            Play(1, 1, 2026, 3, 6), Play(2, 2, 2026, 3, 3), Play(3, 3, 2026, 3, 1));

        var march = BuildChart(report).Columns[2];

        Assert.Equal(("3月", "10:00"), (march.Label, march.TopText));
        Assert.Equal(new (int?, double)[] { (0, 21600), (1, 10800), (null, 3600) }, march.Segments.Select(segment => (segment.SeriesIndex, segment.Value)));
        Assert.Equal("2026 年 3 月  合計 10:00\nA  6:00（60%）", march.Segments[0].ToolTip);
        Assert.Equal("2026 年 3 月  合計 10:00\nその他  1:00（10%）", march.Segments[2].ToolTip);
        Assert.Equal(new StackedBarCaption(0, "A"), march.Caption);
    }

    // その月の 1 位が色を持たなければ，棒では「その他」にまとめ，棒の下には，そのゲームの名前を「その他」の色で出す
    [Fact]
    public void Build_UncoloredTopGame_IsOtherInTheBarButNamedUnderIt()
    {
        // 色は 1 つだけ．年の順位が上の A が取り，1 月の 1 位の B は色を持たない．
        var report = HighlightReportOf(2026, Now, seriesCount: 1, Play(1, 2, 2026, 1, 1), Play(2, 1, 2026, 2, 10));

        var january = BuildChart(report).Columns[0];

        var segment = Assert.Single(january.Segments);
        Assert.Equal(((int?)null, 3600d), (segment.SeriesIndex, segment.Value));
        Assert.Equal("2026 年 1 月  合計 1:00\nその他  1:00（100%）", segment.ToolTip);
        Assert.Equal(new StackedBarCaption(null, "B"), january.Caption);
    }

    // 時間のない月は，棒も下の名前もなく，数字は 0:00
    [Fact]
    public void Build_MonthWithoutTime_HasNoSegmentsAndNoCaption()
    {
        var report = HighlightReportOf(2026, Now, seriesCount: 7, Play(1, 1, 2026, 3, 6));

        var january = BuildChart(report).Columns[0];

        Assert.Equal("0:00", january.TopText);
        Assert.Empty(january.Segments);
        Assert.Null(january.Caption);
    }

    // まだ来ていない月は，数字も命令もない（命令を作る関数は，呼ばない）
    [Fact]
    public void Build_FutureMonths_DoNotAskForACommand()
    {
        var report = HighlightReportOf(2027, Now, seriesCount: 7);
        var asked = new List<DateOnly>();

        var chart = HighlightChart.Build(report, new DisplayFormat(Text), Text, first =>
        {
            asked.Add(first);
            return new RelayCommand(() => { });
        });

        Assert.Empty(asked);
        Assert.All(chart.Columns, column => Assert.Equal((null, null), (column.TopText, column.Command)));
    }

    // 通算は，列の名前が年で，ツールチップの先頭も年
    [Fact]
    public void Build_AllTime_LabelsTheColumnsWithYears()
    {
        var report = HighlightReportOf(null, Now, seriesCount: 7, Play(1, 1, 2025, 3, 2), Play(2, 1, 2026, 3, 1));

        var chart = BuildChart(report);

        Assert.Equal(["2025", "2026"], chart.Columns.Select(column => column.Label));
        Assert.Equal("2025  合計 2:00\nA  2:00（100%）", chart.Columns[0].Segments[0].ToolTip);
    }

    // どの棒も時間が 0 なら，目盛りの値は出さず，図のいちばん上は 1
    [Fact]
    public void Build_NoTime_HasNoTickLabels()
    {
        var chart = BuildChart(HighlightReportOf(2026, Now, seriesCount: 7));

        Assert.Empty(chart.TickLabels);
        Assert.Equal(1, chart.Maximum);
        Assert.Equal(12, chart.Columns.Count);
    }

    // 目盛りは，いちばん高い棒の合計に合わせる
    [Fact]
    public void Build_Ticks_FitTheHighestBucket()
    {
        var report = HighlightReportOf(2026, Now, seriesCount: 7, Play(1, 1, 2026, 3, 10), Play(2, 1, 2026, 4, 3));

        var chart = BuildChart(report);

        Assert.Equal(["10:00", "8:00", "6:00", "4:00", "2:00"], chart.TickLabels);
        Assert.Equal(36000, chart.Maximum);
    }

    // 凡例は，色を持つゲームを色の番号の順に（時間の順ではなく），最後に「その他」
    [Fact]
    public void Legend_ListsTheColoredGamesBySeriesIndexThenOther()
    {
        // B は 1 月の 1 位なので系列の先頭．時間がいちばん多い A は，2 月に登場するので 2 番目．C は 2 月の 3 位で，色を持たない．
        var report = HighlightReportOf(2026, Now, seriesCount: 7,
            Play(1, 2, 2026, 1, 1), Play(2, 1, 2026, 2, 10), Play(3, 4, 2026, 2, 5), Play(4, 3, 2026, 2, 0.5));

        Assert.Equal(
            [new PeriodLegendItem(0, "B"), new PeriodLegendItem(1, "A"), new PeriodLegendItem(2, "D"), new PeriodLegendItem(null, "その他")],
            HighlightChart.Legend(report, Text));
    }

    // 全部のゲームが色を持っていても，どこかの棒に「その他」の区分があれば，凡例に「その他」を出す（図にある色が，凡例にないことがないように）
    [Fact]
    public void Legend_AllColoredButABarHasOther_ListsOther()
    {
        // C は 1 月の 1 位なので色を持つ．2 月は A，B，C の順で，C は上位 2 本に入らないので，2 月の棒では「その他」になる．
        var report = HighlightReportOf(2026, Now, seriesCount: 7,
            Play(1, 3, 2026, 1, 1), Play(2, 1, 2026, 2, 3), Play(3, 2, 2026, 2, 2), Play(4, 3, 2026, 2, 1));

        Assert.All(report.Games, row => Assert.NotNull(row.SeriesIndex));
        Assert.Null(BuildChart(report).Columns[1].Segments[^1].SeriesIndex);
        Assert.Equal(
            [new PeriodLegendItem(0, "C"), new PeriodLegendItem(1, "A"), new PeriodLegendItem(2, "B"), new PeriodLegendItem(null, "その他")],
            HighlightChart.Legend(report, Text));
    }

    // どの棒にも「その他」の区分がなければ，「その他」は出さない
    [Fact]
    public void Legend_NoBarHasOther_HasNoOther()
    {
        var report = HighlightReportOf(2026, Now, seriesCount: 7, Play(1, 1, 2026, 3, 2), Play(2, 2, 2026, 3, 1));

        Assert.Equal([new PeriodLegendItem(0, "A"), new PeriodLegendItem(1, "B")], HighlightChart.Legend(report, Text));
    }
}
