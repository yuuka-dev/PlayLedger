using System.Globalization;
using System.Windows.Input;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Viewer.Charts;

namespace YuukaDev.PlayLedger.Viewer.Periods;

/// <summary>期間の集計から，積み上げ棒の図と凡例のデータを作る（入力と結果だけ．時計にも，読み元にも触らない）．</summary>
internal static class PeriodChart
{
    /// <summary>
    /// 図を作る．列は期間の日ごと．区分は，下から，色を持つゲームを順位の順に積み，色を持たないゲームは足して「その他」にし，いちばん上に積む．
    /// その日の時間が 0 のゲーム（「その他」は，足して 0 のとき）は，区分にしない．棒の上の数字は週だけ．今日より先の日は，数字も命令もない．
    /// </summary>
    /// <param name="report">期間の集計．</param>
    /// <param name="format">時間と日付の書き方．</param>
    /// <param name="text">画面に出す文言．</param>
    /// <param name="commandOf">その日の列を選んだときの命令を作る関数（今日より先の日には，呼ばない）．</param>
    public static StackedBarChartModel Build(PeriodReport report, DisplayFormat format, Localizer text, Func<DateOnly, ICommand> commandOf)
    {
        var isWeek = report.Period.Unit == PeriodUnit.Week;
        var columns = report.Days
            .Select(day => new StackedBarColumn(
                isWeek ? format.DayWithWeekday(day.Date) : format.DayNumber(day.Date),
                isWeek && !day.IsFuture ? format.DurationShort(day.Total) : null,
                SegmentsOf(report, day, format, text),
                day.IsFuture ? null : commandOf(day.Date)))
            .ToArray();

        // 目盛りは，いちばん高い日の合計に合わせる．どの日も 0 なら，目盛りの値は出さない（図のいちばん上は，0 より大きくする必要があるので 1）．
        var highest = report.Days.Max(day => day.Total);
        if (highest <= TimeSpan.Zero)
        {
            return new StackedBarChartModel([], 1, columns);
        }

        var (step, lines) = DurationAxis.For(highest);
        var ticks = Enumerable.Range(0, lines).Select(index => format.DurationShort(step * (lines - index))).ToArray();
        return new StackedBarChartModel(ticks, (step * lines).TotalSeconds, columns);
    }

    /// <summary>凡例．色を持つゲームを順位の順に並べ，色を持たないゲームが 1 本でもあれば，最後に「その他」を足す．</summary>
    /// <param name="report">期間の集計．</param>
    /// <param name="text">画面に出す文言．</param>
    public static IReadOnlyList<PeriodLegendItem> Legend(PeriodReport report, Localizer text)
    {
        var items = report.Games
            .Where(row => row.SeriesIndex is not null)
            .Select(row => new PeriodLegendItem(row.SeriesIndex, row.Game.DisplayName))
            .ToList();
        if (report.Games.Any(row => row.SeriesIndex is null))
        {
            items.Add(new PeriodLegendItem(null, text["viewer.period.other"]));
        }

        return items;
    }

    /// <summary>1 日ぶんの区分（下から積む順）．値は秒．</summary>
    private static IReadOnlyList<StackedBarSegment> SegmentsOf(PeriodReport report, PeriodDay day, DisplayFormat format, Localizer text)
    {
        var segments = new List<StackedBarSegment>();
        var other = TimeSpan.Zero;

        // day.Times は report.Games と同じ並び（順位の順）．色を持たないゲームは，順位の下のほうにまとまっている．
        for (var rank = 0; rank < report.Games.Count; rank++)
        {
            var row = report.Games[rank];
            var time = day.Times[rank];
            if (row.SeriesIndex is null)
            {
                other += time;
            }
            else if (time > TimeSpan.Zero)
            {
                segments.Add(SegmentOf(row.SeriesIndex, row.Game.DisplayName, time));
            }
        }

        if (other > TimeSpan.Zero)
        {
            segments.Add(SegmentOf(null, text["viewer.period.other"], other));
        }

        return segments;

        StackedBarSegment SegmentOf(int? seriesIndex, string name, TimeSpan time) => new(
            seriesIndex,
            time.TotalSeconds,
            string.Format(
                CultureInfo.InvariantCulture, text["viewer.period.segment"],
                format.Date(day.Date), format.DurationShort(day.Total), name, format.DurationShort(time)));
    }
}
