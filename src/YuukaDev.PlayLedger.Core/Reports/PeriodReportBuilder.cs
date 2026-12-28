using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Sessions;

namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>
/// 入力（期間の日の区間，今日，記録のいちばん古い日，セッション，ゲーム，いまの時刻）から，期間の集計を作るだけの部品．
/// データベースにも時計にもタイムゾーンにも触らないので，テストで入力を固定できる．
/// セッションの数え方は，日の集計（<see cref="DayReportBuilder"/>）と同じ部品を使う．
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
        var gamesById = games.ToDictionary(game => game.Id);
        var tallies = new Dictionary<long, Tally>();
        var launchesByDay = new int[days.Count];

        foreach (var session in sessions)
        {
            // 読んでいる間に足されたゲームなど，一覧にないゲームのセッションは捨てる．
            if (SessionCounting.TargetOf(session, gamesById) is not { } game)
            {
                continue;
            }

            if (!tallies.TryGetValue(game.Id, out var tally))
            {
                tally = new Tally(game, days.Count);
                tallies.Add(game.Id, tally);
            }

            var (_, end) = SessionCounting.StateAndEnd(session, nowUtc, stalledAfter);
            for (var day = 0; day < days.Count; day++)
            {
                // 今日より先の日は数えない（時計が進んでいたときの記録は，その日が来るまで出さない）．
                if (days[day].Date > today)
                {
                    continue;
                }

                var (partStart, partEnd) = SessionCounting.PartIn(days[day], session.StartUtc, end);
                tally.Add(day, partStart, partEnd);

                // 長さが 0 でも，その日に始まったものは起動に数える（日の集計と同じ）．
                if (SessionCounting.StartsIn(days[day], session))
                {
                    launchesByDay[day]++;
                    tally.Launches++;
                }
            }
        }

        // 順位: 時間の多い順．同じなら期間の中で早く始まった順，それも同じなら ID の順（日の集計の帯の表と同じ）．
        var ranked = tallies.Values
            .Where(tally => tally.Time > TimeSpan.Zero)
            .OrderByDescending(tally => tally.Time)
            .ThenBy(tally => tally.FirstStart)
            .ThenBy(tally => tally.Game.Id)
            .ToArray();

        var total = TimeSpan.FromTicks(ranked.Sum(tally => tally.Time.Ticks));
        var shares = SessionCounting.Shares(ranked.Select(tally => tally.Time).ToArray(), total);
        var rows = ranked
            .Select((tally, rank) => new PeriodGameRow(
                tally.Game, tally.Time, shares[rank], tally.Launches,
                DaysPlayed: tally.TimesByDay.Count(time => time > TimeSpan.Zero),
                SeriesIndex: rank < seriesCount ? rank : null))
            .ToArray();

        var periodDays = days
            .Select((range, day) =>
            {
                var times = ranked.Select(tally => tally.TimesByDay[day]).ToArray();
                return new PeriodDay(
                    range.Date, IsFuture: range.Date > today, TimeSpan.FromTicks(times.Sum(time => time.Ticks)), launchesByDay[day], times);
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
            Launches: launchesByDay.Sum(),
            rows, periodDays);
    }

    /// <summary>ゲーム 1 本ぶんの，数えている途中の値．</summary>
    private sealed class Tally(Game game, int dayCount)
    {
        public Game Game { get; } = game;

        /// <summary>日ごとの時間（<c>days</c> と同じ並び）．</summary>
        public TimeSpan[] TimesByDay { get; } = new TimeSpan[dayCount];

        /// <summary>期間の中の時間の合計．</summary>
        public TimeSpan Time { get; private set; }

        /// <summary>期間の中で始まったセッションの数．</summary>
        public int Launches { get; set; }

        /// <summary>期間の中の，長さのある部分のうち，いちばん早い始まり．</summary>
        public DateTimeOffset FirstStart { get; private set; } = DateTimeOffset.MaxValue;

        /// <summary>その日に入る部分 [start, end) を足す．長さがなければ何もしない．</summary>
        public void Add(int day, DateTimeOffset start, DateTimeOffset end)
        {
            if (end <= start)
            {
                return;
            }

            TimesByDay[day] += end - start;
            Time += end - start;
            if (start < FirstStart)
            {
                FirstStart = start;
            }
        }
    }
}
