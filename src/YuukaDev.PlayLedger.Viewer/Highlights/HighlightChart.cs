using System.Globalization;
using System.Windows.Input;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Viewer.Charts;
using YuukaDev.PlayLedger.Viewer.Periods;

namespace YuukaDev.PlayLedger.Viewer.Highlights;

/// <summary>年間ハイライトの集計から，積み上げ棒の図と凡例のデータを作る（入力と結果だけ．時計にも，読み元にも触らない）．</summary>
internal static class HighlightChart
{
    /// <summary>
    /// 図を作る．列は棒ごと（年の集計は月，通算は年）．区分は，集計の順のまま下から積む．
    /// まだ来ていない棒は，数字も命令もない．棒の下の 2 行目は，その棒の 1 位のゲーム．
    /// </summary>
    /// <param name="report">年間ハイライトの集計．</param>
    /// <param name="format">時間と日付の書き方．</param>
    /// <param name="text">画面に出す文言．</param>
    /// <param name="commandOf">その棒（月の 1 日．通算は，年の 1 月 1 日）を選んだときの命令を作る関数（まだ来ていない棒には，呼ばない）．</param>
    public static StackedBarChartModel Build(HighlightReport report, DisplayFormat format, Localizer text, Func<DateOnly, ICommand> commandOf)
    {
        var isAllTime = report.Year is null;
        var columns = report.Buckets
            .Select(bucket => new StackedBarColumn(
                isAllTime ? format.Year(bucket.First.Year) : format.MonthShort(bucket.First),
                bucket.IsFuture ? null : format.DurationShort(bucket.Total),
                SegmentsOf(report, bucket, format, text),
                bucket.IsFuture ? null : commandOf(bucket.First),
                CaptionOf(report, bucket)))
            .ToArray();

        // 目盛りは，いちばん高い棒の合計に合わせる．どの棒も 0 なら，目盛りの値は出さない（図のいちばん上は，0 より大きくする必要があるので 1）．
        var highest = report.Buckets.Max(bucket => bucket.Total);
        if (highest <= TimeSpan.Zero)
        {
            return new StackedBarChartModel([], 1, columns);
        }

        var (step, lines) = DurationAxis.For(highest);
        var ticks = Enumerable.Range(0, lines).Select(index => format.DurationShort(step * (lines - index))).ToArray();
        return new StackedBarChartModel(ticks, (step * lines).TotalSeconds, columns);
    }

    /// <summary>
    /// 凡例．色を持つゲームを，色の番号の順に．どこかの棒に「その他」の区分があれば，最後に「その他」．
    /// 色を持つゲームも，上位 2 本に入らない月の棒では「その他」に入るので，色を持たないゲームがあるかどうかでは決めない．
    /// </summary>
    /// <param name="report">年間ハイライトの集計．</param>
    /// <param name="text">画面に出す文言．</param>
    public static IReadOnlyList<PeriodLegendItem> Legend(HighlightReport report, Localizer text)
    {
        var items = report.Games
            .Where(row => row.SeriesIndex is not null)
            .OrderBy(row => row.SeriesIndex)
            .Select(row => new PeriodLegendItem(row.SeriesIndex, row.Game.DisplayName))
            .ToList();
        if (report.Buckets.Any(bucket => bucket.Segments.Any(segment => segment.GameIndex is null)))
        {
            items.Add(new PeriodLegendItem(null, text["viewer.period.other"]));
        }

        return items;
    }

    /// <summary>棒 1 本ぶんの区分（下から積む順）．値は秒．</summary>
    private static IReadOnlyList<StackedBarSegment> SegmentsOf(
        HighlightReport report, HighlightBucket bucket, DisplayFormat format, Localizer text)
    {
        var name = report.Year is null ? format.Year(bucket.First.Year) : format.Month(bucket.First);
        return bucket.Segments
            .Select(segment =>
            {
                var game = segment.GameIndex is { } index ? report.Games[index] : null;
                return new StackedBarSegment(
                    game?.SeriesIndex,
                    segment.Time.TotalSeconds,
                    string.Format(
                        CultureInfo.InvariantCulture, text["viewer.highlight.segment"],
                        name, format.DurationShort(bucket.Total), game?.Game.DisplayName ?? text["viewer.period.other"],
                        format.DurationShort(segment.Time), format.Percent(segment.SharePercent)));
            })
            .ToArray();
    }

    /// <summary>棒の下の 2 行目（その棒の 1 位の色の印と名前）．時間のない棒は null．</summary>
    private static StackedBarCaption? CaptionOf(HighlightReport report, HighlightBucket bucket)
    {
        if (bucket.TopGameIndex is not { } index)
        {
            return null;
        }

        var top = report.Games[index];
        return new StackedBarCaption(top.SeriesIndex, top.Game.DisplayName);
    }
}
