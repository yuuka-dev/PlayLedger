using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Sessions;

namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>
/// 入力（集計する日の区間，今日，記録のいちばん古い日，セッション，ゲーム，ゲームごとの最初の始まり，いまの時刻）から，
/// 年間ハイライトの集計を作るだけの部品．データベースにも時計にもタイムゾーンにも触らないので，テストで入力を固定できる．
/// 日ごと・ゲームごとの時間と起動は，期間の集計と同じ <see cref="PlayTable"/> から取る．
/// </summary>
public static class HighlightReportBuilder
{
    /// <summary>棒 1 本に，ゲームごとに分けて出す数．</summary>
    private const int TopCount = 2;

    /// <summary>年間ハイライトの集計を作る．今日より先の日は，記録があっても，時間にも起動にも入れない．</summary>
    /// <param name="year">集計する年．通算は null．</param>
    /// <param name="days">集計する日の区間．年の集計は，その年の 1 月 1 日から 12 月 31 日まで．通算は，最初の日から今日まで．条件は <see cref="PlayTable.Build"/> と同じ．</param>
    /// <param name="today">今日．これより先の日は，数えない．</param>
    /// <param name="firstRecordedDay">記録のいちばん古い日．記録が 1 つもなければ null．</param>
    /// <param name="sessions">期間に重なりうるセッション．並びは問わない．重ならないものが混じっていてもよい．</param>
    /// <param name="games">ゲームの一覧（統合したもの，今後記録しないものも含む）．</param>
    /// <param name="firstStartByGame">ゲーム（記録されたままの ID）ごとの，最初のセッションの始まり．通算では使わない．</param>
    /// <param name="nowUtc">いまの時刻．記録中のセッションを，どこまで数えるかに使う．</param>
    /// <param name="stalledAfter">開いたままのセッションの最後の確認が，これより古ければ，確認が途切れているものとして扱う．</param>
    /// <param name="seriesCount">色を持つゲームの数の上限．</param>
    public static HighlightReport Build(
        int? year, IReadOnlyList<DayRange> days, DateOnly today, DateOnly? firstRecordedDay,
        IReadOnlyList<Session> sessions, IReadOnlyList<Game> games, IReadOnlyDictionary<long, DateTimeOffset> firstStartByGame,
        DateTimeOffset nowUtc, TimeSpan stalledAfter, int seriesCount)
    {
        var table = PlayTable.Build(days, today, sessions, games, nowUtc, stalledAfter);
        var ranked = table.Games;

        var total = TimeSpan.FromTicks(ranked.Sum(game => game.Time.Ticks));
        var shares = SessionCounting.Shares(ranked.Select(game => game.Time).ToArray(), total);

        // 全体の連続: どれかのゲームを遊んだ日が続いた並び．
        var played = Enumerable.Range(0, days.Count)
            .Select(day => ranked.Any(game => game.TimesByDay[day] > TimeSpan.Zero))
            .ToArray();
        var (length, start) = Streaks.Longest(played);
        var streak = length == 0 ? null : new Streak(length, days[start].Date, days[start + length - 1].Date);

        // 通算には，新しいゲームがない．
        var newGames = year is null ? [] : NewGameIds(ranked, games, firstStartByGame, days[0].StartUtc);

        // 棒: 年の集計は月ごと，通算は年ごと．GroupBy は，日の列に出てくる順を保つ．
        var buckets = Enumerable.Range(0, days.Count)
            .GroupBy(day => new DateOnly(days[day].Date.Year, year is null ? 1 : days[day].Date.Month, 1))
            .Select(group =>
            {
                var times = ranked.Select(game => Sum(game, group)).ToArray();
                return (First: group.Key, Times: times, Tops: ByTime(times).Take(TopCount).ToArray());
            })
            .ToArray();

        var colors = HighlightColors.Assign(buckets.Select(bucket => bucket.Tops).ToArray(), ranked.Count, seriesCount);

        var rows = ranked
            .Select((game, rank) => new HighlightGameRow(
                game.Game, game.Time, shares[rank], game.Launches,
                LongestStreak: Streaks.Longest(game.TimesByDay.Select(time => time > TimeSpan.Zero).ToArray()).Length,
                IsNew: newGames.Contains(game.Game.Id),
                SeriesIndex: colors[rank]))
            .ToArray();

        // 連続の間に遊んだゲーム（連続がなければ，範囲が空になる）．
        var streakTimes = ranked.Select(game => Sum(game, Enumerable.Range(start, length))).ToArray();

        return new HighlightReport(
            year, today, firstRecordedDay, total,
            NewGames: year is null ? null : rows.Count(row => row.IsNew),
            Launches: table.LaunchesByDay.Sum(),
            streak, ByTime(streakTimes).ToArray(),
            rows,
            buckets.Select(bucket => Bucket(bucket.First, today, bucket.Times, bucket.Tops, colors)).ToArray());
    }

    /// <summary>指定した日の，そのゲームの時間の合計．</summary>
    private static TimeSpan Sum(PlayTableGame game, IEnumerable<int> days) =>
        TimeSpan.FromTicks(days.Sum(day => game.TimesByDay[day].Ticks));

    /// <summary>時間が 0 より大きいゲームの位置を，時間の多い順に並べる．同じなら，位置の小さい（順位の高い）順．</summary>
    private static IEnumerable<int> ByTime(IReadOnlyList<TimeSpan> times) =>
        Enumerable.Range(0, times.Count)
            .Where(index => times[index] > TimeSpan.Zero)
            .OrderByDescending(index => times[index])
            .ThenBy(index => index);

    /// <summary>
    /// 新しいゲーム（最初の始まりが，日の列の始まり以後）の ID．
    /// 統合したゲームは，統合元も合わせた，いちばん早い始まりで判定する．
    /// </summary>
    private static HashSet<long> NewGameIds(
        IReadOnlyList<PlayTableGame> ranked, IReadOnlyList<Game> games,
        IReadOnlyDictionary<long, DateTimeOffset> firstStartByGame, DateTimeOffset periodStartUtc)
    {
        var gamesById = games.ToDictionary(game => game.Id);
        var firstByTarget = new Dictionary<long, DateTimeOffset>();
        foreach (var (gameId, first) in firstStartByGame)
        {
            if (!gamesById.TryGetValue(gameId, out var recorded))
            {
                continue;
            }

            var target = GameMerge.Follow(recorded, gamesById).Id;
            if (!firstByTarget.TryGetValue(target, out var earliest) || first < earliest)
            {
                firstByTarget[target] = first;
            }
        }

        return ranked
            .Where(game => firstByTarget.TryGetValue(game.Game.Id, out var first) && first >= periodStartUtc)
            .Select(game => game.Game.Id)
            .ToHashSet();
    }

    /// <summary>棒 1 本ぶんを作る．区分は，上位のうち色を持つもの（下から順），残りがあれば最後に「その他」．</summary>
    private static HighlightBucket Bucket(DateOnly first, DateOnly today, IReadOnlyList<TimeSpan> times, int[] tops, int?[] colors)
    {
        var total = TimeSpan.FromTicks(times.Sum(time => time.Ticks));
        var parts = tops
            .Where(index => colors[index] is not null)
            .Select(index => (GameIndex: (int?)index, Time: times[index]))
            .ToList();

        var rest = total - TimeSpan.FromTicks(parts.Sum(part => part.Time.Ticks));
        if (rest > TimeSpan.Zero)
        {
            parts.Add((null, rest));
        }

        var shares = SessionCounting.Shares(parts.Select(part => part.Time).ToArray(), total);
        return new HighlightBucket(
            first, IsFuture: first > today, total,
            TopGameIndex: tops.Length == 0 ? null : tops[0],
            parts.Select((part, i) => new HighlightSegment(part.GameIndex, part.Time, shares[i])).ToArray());
    }
}
