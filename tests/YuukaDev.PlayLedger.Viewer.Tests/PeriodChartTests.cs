using System.Globalization;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Viewer.Charts;
using YuukaDev.PlayLedger.Viewer.Mvvm;
using YuukaDev.PlayLedger.Viewer.Periods;
using static YuukaDev.PlayLedger.Viewer.Tests.TestData;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class PeriodChartTests
{
    private static readonly Localizer Text = Localizer.Load(Languages.Japanese);

    /// <summary>2026-12-21（月）〜 12-27（日）の週．いまは 12-22 の 23:00．</summary>
    private static readonly Period Week = Period.Containing(PeriodUnit.Week, Dec22);

    /// <summary>図を作る．命令は，押しても何もしないもの（命令そのものを確かめるテストは，これを使わない）．</summary>
    private static StackedBarChartModel BuildChart(PeriodReport report) =>
        PeriodChart.Build(report, new DisplayFormat(Text), Text, _ => new RelayCommand(() => { }));

    // 列は 1 日に 1 つ．区分は，順位の順に下から積み，色を持たないゲームは「その他」にまとめて，いちばん上
    [Fact]
    public void Build_Week_MakesOneColumnPerDayWithTheSegmentsInRankOrderAndOtherOnTop()
    {
        var week = Period.Containing(PeriodUnit.Week, Dec22);       // 12-21（月）〜 12-27（日）．いまは 12-22 の 23:00
        var report = PeriodReportOf(week, Now, seriesCount: 2,
            Closed(1, 1, At("10:00:00"), At("13:00:00")), Closed(2, 2, At("14:00:00"), At("16:00:00")), Closed(3, 3, At("17:00:00"), At("18:00:00")));
        var text = Localizer.Load(Languages.Japanese);
        var opened = new List<DateOnly>();

        var chart = PeriodChart.Build(report, new DisplayFormat(text), text, date => new RelayCommand(() => opened.Add(date)));

        Assert.Equal(["6:00", "4:00", "2:00"], chart.TickLabels);
        Assert.Equal(21600, chart.Maximum);
        Assert.Equal(["21（月）", "22（火）", "23（水）", "24（木）", "25（金）", "26（土）", "27（日）"], chart.Columns.Select(column => column.Label));

        var tuesday = chart.Columns[1];
        Assert.Equal("6:00", tuesday.TopText);
        Assert.Equal(new (int?, double)[] { (0, 10800), (1, 7200), (null, 3600) }, tuesday.Segments.Select(segment => (segment.SeriesIndex, segment.Value)));
        Assert.Equal("2026-12-22（火）  合計 6:00\nA  3:00", tuesday.Segments[0].ToolTip);
        Assert.Equal("2026-12-22（火）  合計 6:00\nその他  1:00", tuesday.Segments[2].ToolTip);

        Assert.Equal("0:00", chart.Columns[0].TopText);             // 時間が 0 の日: 棒はないが，選べる
        Assert.Empty(chart.Columns[0].Segments);
        chart.Columns[0].Command!.Execute(null);
        Assert.Equal([new DateOnly(2026, 12, 21)], opened);

        Assert.Null(chart.Columns[2].TopText);                      // 今日より先の日: 数字も棒もなく，選べない
        Assert.Null(chart.Columns[2].Command);
    }

    // 月は，列の名前が日の数字だけで，棒の上の数字は，どの日にも出さない
    [Fact]
    public void Build_Month_HasPlainDayNumbersAndNoTopText()
    {
        var month = Period.Containing(PeriodUnit.Month, Dec22);
        var report = PeriodReportOf(month, Now, seriesCount: 7, Closed(1, 1, At("10:00:00"), At("13:00:00")));

        var chart = BuildChart(report);

        Assert.Equal(Enumerable.Range(1, 31).Select(day => day.ToString(CultureInfo.InvariantCulture)), chart.Columns.Select(column => column.Label));
        Assert.All(chart.Columns, column => Assert.Null(column.TopText));
        Assert.NotEmpty(chart.Columns[21].Segments);                // 22 日には棒がある
    }

    // どの日も時間が 0 なら（長さが 0 の記録があっても），目盛りの値は出さず，図のいちばん上は 1
    [Fact]
    public void Build_NoTimeAtAll_HasNoTickLabels()
    {
        var report = PeriodReportOf(Week, Now, seriesCount: 7, Closed(1, 1, At("10:00:00"), At("10:00:00")));

        var chart = BuildChart(report);

        Assert.Empty(chart.TickLabels);
        Assert.Equal(1, chart.Maximum);
        Assert.Equal(7, chart.Columns.Count);
        Assert.All(chart.Columns, column => Assert.Empty(column.Segments));
    }

    // その日の時間が 0 のゲームは，その日の区分にしない．色を持たないゲームの時間がない日は，「その他」も出さない
    [Fact]
    public void Build_GameWithNoTimeOnTheDay_HasNoSegment()
    {
        var report = PeriodReportOf(Week, Now, seriesCount: 2,
            Closed(1, 1, At("10:00:00").AddDays(-1), At("13:00:00").AddDays(-1)),       // A: 月曜だけ（3 時間）
            Closed(2, 2, At("10:00:00"), At("12:00:00")),                               // B: 火曜だけ（2 時間）
            Closed(3, 3, At("13:00:00"), At("14:00:00")));                              // C: 火曜だけ（1 時間．色を持たない）

        var chart = BuildChart(report);

        Assert.Equal(new int?[] { 0 }, chart.Columns[0].Segments.Select(segment => segment.SeriesIndex));
        Assert.Equal(new int?[] { 1, null }, chart.Columns[1].Segments.Select(segment => segment.SeriesIndex));
    }

    // 色を持たないゲームが何本あっても，その日の時間を足して，1 つの「その他」にする
    [Fact]
    public void Build_UncoloredGamesOnOneDay_AreAddedUpIntoOneOther()
    {
        var report = PeriodReportOf(Week, Now, seriesCount: 1,
            Closed(1, 1, At("10:00:00"), At("13:00:00")), Closed(2, 2, At("14:00:00"), At("15:00:00")), Closed(3, 3, At("17:00:00"), At("17:30:00")));

        var tuesday = BuildChart(report).Columns[1];

        Assert.Equal(new (int?, double)[] { (0, 10800), (null, 5400) }, tuesday.Segments.Select(segment => (segment.SeriesIndex, segment.Value)));
        Assert.Equal("2026-12-22（火）  合計 4:30\nその他  1:30", tuesday.Segments[1].ToolTip);
    }

    // 今日より先の日には，命令を作る関数を呼ばない（命令は null で，選べない）
    [Fact]
    public void Build_FutureDays_DoNotAskForACommand()
    {
        var asked = new List<DateOnly>();

        var chart = PeriodChart.Build(PeriodReportOf(Week, Now, seriesCount: 7), new DisplayFormat(Text), Text, date =>
        {
            asked.Add(date);
            return new RelayCommand(() => { });
        });

        Assert.Equal([Dec22.AddDays(-1), Dec22], asked);
        Assert.All(chart.Columns.Skip(2), column => Assert.Null(column.Command));
    }

    // 凡例は，色を持つゲームを順位の順に並べ，色を持たないゲームが 1 本でもあれば，最後に「その他」
    [Fact]
    public void Legend_ColoredGamesInRankOrderThenOther()
    {
        // 9 本．A がいちばん長く，I がいちばん短い（順位は A，B，…，I の順）
        var sessions = Enumerable.Range(1, 9).Select(id => Closed(id, id, At("10:00:00"), At("10:00:00").AddMinutes(100 - id))).ToArray();

        var legend = PeriodChart.Legend(PeriodReportOf(Week, Now, seriesCount: 7, sessions), Text);

        Assert.Equal(["A", "B", "C", "D", "E", "F", "G", "その他"], legend.Select(item => item.Name));
        Assert.Equal(new int?[] { 0, 1, 2, 3, 4, 5, 6, null }, legend.Select(item => item.SeriesIndex));

        // 色を持つ数までなら，「その他」はない
        var seven = PeriodChart.Legend(PeriodReportOf(Week, Now, seriesCount: 7, sessions[..7]), Text);
        Assert.Equal(["A", "B", "C", "D", "E", "F", "G"], seven.Select(item => item.Name));
    }
}
