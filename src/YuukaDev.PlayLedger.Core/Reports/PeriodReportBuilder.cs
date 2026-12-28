using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Sessions;

namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>
/// 入力（期間の日の区間，今日，記録のいちばん古い日，セッション，ゲーム，いまの時刻）から，期間の集計を作るだけの部品．
/// データベースにも時計にもタイムゾーンにも触らないので，テストで入力を固定できる．
/// 日ごと・ゲームごとの時間と起動は <see cref="PlayTable"/> から取る．数え方は，日の集計（<see cref="DayReportBuilder"/>）と同じ．
/// </summary>
public static class PeriodReportBuilder
{
    /// <summary>
    /// 期間の集計を作る．今日より先の日は，記録があっても，時間にも起動にも入れない．
    /// 同時に動いたゲームは別々に数えるので，合計は実時間を超えることがある．
    /// </summary>
    /// <param name="period">集計する期間．</param>
    /// <param name="days">期間の全部の日の区間．<c>period.Dates()</c> と同じ並び．</param>
    /// <param name="today">今日．これより先の日は，数えない．</param>
    /// <param name="firstRecordedDay">記録のいちばん古い日．記録が 1 つもなければ null．</param>
    /// <param name="sessions">期間に重なりうるセッション．並びは問わない．重ならないものが混じっていてもよい．</param>
    /// <param name="games">ゲームの一覧（統合したもの，今後記録しないものも含む）．</param>
    /// <param name="nowUtc">いまの時刻．記録中のセッションを，どこまで数えるかに使う．</param>
    /// <param name="stalledAfter">開いたままのセッションの最後の確認が，これより古ければ，確認が途切れているものとして扱う．</param>
    /// <param name="seriesCount">色を持つゲームの数の上限．</param>
    public static PeriodReport Build(
        Period period, IReadOnlyList<DayRange> days, DateOnly today, DateOnly? firstRecordedDay,
        IReadOnlyList<Session> sessions, IReadOnlyList<Game> games, DateTimeOffset nowUtc, TimeSpan stalledAfter, int seriesCount)
    {
        var table = PlayTable.Build(days, today, sessions, games, nowUtc, stalledAfter);
        var ranked = table.Games;

        var total = TimeSpan.FromTicks(ranked.Sum(game => game.Time.Ticks));
        var shares = SessionCounting.Shares(ranked.Select(game => game.Time).ToArray(), total);
        var rows = ranked
            .Select((game, rank) => new PeriodGameRow(
                game.Game, game.Time, shares[rank], game.Launches,
                DaysPlayed: game.TimesByDay.Count(time => time > TimeSpan.Zero),
                SeriesIndex: rank < seriesCount ? rank : null))
            .ToArray();

        var periodDays = days
            .Select((range, day) =>
            {
                var times = ranked.Select(game => game.TimesByDay[day]).ToArray();
                return new PeriodDay(
                    range.Date, IsFuture: range.Date > today, TimeSpan.FromTicks(times.Sum(time => time.Ticks)), table.LaunchesByDay[day], times);
            })
            .ToArray();

        var countedDays = firstRecordedDay is { } first ? days.Count(range => range.Date >= first && range.Date <= today) : 0;

        // 秒に満たない端は切り捨てる
        TimeSpan? perDay = countedDays == 0
            ? null
            : TimeSpan.FromTicks(total.Ticks / countedDays / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond);

        return new PeriodReport(
            period, today, total, perDay,
            DaysPlayed: periodDays.Count(day => day.Total > TimeSpan.Zero),
            countedDays,
            Launches: table.LaunchesByDay.Sum(),
            rows, periodDays);
    }
}
