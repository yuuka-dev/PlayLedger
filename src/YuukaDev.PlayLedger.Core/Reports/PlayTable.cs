using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Sessions;

namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>「日 × ゲーム」の表の，ゲーム 1 本ぶん．Game は，統合先をたどったあとのゲーム．</summary>
/// <param name="Time">全部の日の時間の合計．</param>
/// <param name="Launches">数える範囲の日の中で始まった，このゲームのセッションの数．</param>
/// <param name="FirstStart">日で切ったあとの，長さのある部分のうち，いちばん早い始まり．</param>
/// <param name="TimesByDay">日ごとの時間．渡した日の列と同じ並び，同じ長さ．</param>
internal sealed record PlayTableGame(Game Game, TimeSpan Time, int Launches, DateTimeOffset FirstStart, IReadOnlyList<TimeSpan> TimesByDay);

/// <summary>「日 × ゲーム」の時間の表．期間の集計と，年間ハイライトの集計が，ここから数字を出す．</summary>
/// <param name="Games">時間が 0 より大きいゲーム．順位の順．</param>
/// <param name="LaunchesByDay">日ごとの，始まったセッションの数（Games に出ないゲームの分も入る）．渡した日の列と同じ並び．</param>
internal sealed record PlayTable(IReadOnlyList<PlayTableGame> Games, IReadOnlyList<int> LaunchesByDay)
{
    /// <summary>セッションを日に配って，表を作る．数え方は <see cref="SessionCounting"/> のとおり．</summary>
    /// <param name="days">日の区間．1 つ以上．早い順で，すき間なく続いていること（前の日の EndUtc が，次の日の StartUtc）．</param>
    /// <param name="today">今日．これより先の日は，時間にも起動にも入れない．</param>
    /// <param name="sessions">セッション．並びは問わない．日の列に重ならないものが混じっていてもよい．</param>
    /// <param name="games">ゲームの一覧（統合したもの，今後記録しないものも含む）．</param>
    /// <param name="nowUtc">いまの時刻．記録中のセッションを，どこまで数えるかに使う．</param>
    /// <param name="stalledAfter">開いたままのセッションの最後の確認が，これより古ければ，確認が途切れているものとして扱う．</param>
    public static PlayTable Build(
        IReadOnlyList<DayRange> days, DateOnly today, IReadOnlyList<Session> sessions, IReadOnlyList<Game> games,
        DateTimeOffset nowUtc, TimeSpan stalledAfter)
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

            // 通算は日の列が長いので，始まりが入る日から，数える終わりがある日までだけを見る．
            var startDay = DayIndexOf(days, session.StartUtc);

            // 起動は，始まりが日の列の中にあるときに，その日に 1 回数える．長さが 0 でも数える（日の集計と同じ）．
            if (days[startDay].Date <= today && SessionCounting.StartsIn(days[startDay], session))
            {
                launchesByDay[startDay]++;
                tally.Launches++;
            }

            // 今日より先の日は数えない（時計が進んでいたときの記録は，その日が来るまで出さない）．
            for (var day = startDay; day < days.Count && days[day].Date <= today; day++)
            {
                var (partStart, partEnd) = SessionCounting.PartIn(days[day], session.StartUtc, end);
                tally.Add(day, partStart, partEnd);

                if (end <= days[day].EndUtc)
                {
                    break;
                }
            }
        }

        var ranked = SessionCounting.Rank(
            tallies.Values.Where(tally => tally.Time > TimeSpan.Zero),
            tally => tally.Time, tally => tally.FirstStart, tally => tally.Game.Id);

        return new PlayTable(
            [.. ranked.Select(tally => new PlayTableGame(tally.Game, tally.Time, tally.Launches, tally.FirstStart, tally.TimesByDay))],
            launchesByDay);
    }

    /// <summary>その時刻が入る日の位置（始まりが，その時刻以前の，最後の日）．最初の日より前なら 0．</summary>
    private static int DayIndexOf(IReadOnlyList<DayRange> days, DateTimeOffset instant)
    {
        // 二分探索: 始まりが instant より後の，最初の日を探す．
        var low = 0;
        var high = days.Count;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (days[middle].StartUtc <= instant)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return Math.Max(low - 1, 0);
    }

    /// <summary>ゲーム 1 本ぶんの，数えている途中の値．</summary>
    private sealed class Tally(Game game, int dayCount)
    {
        public Game Game { get; } = game;

        /// <summary>日ごとの時間（<c>days</c> と同じ並び）．</summary>
        public TimeSpan[] TimesByDay { get; } = new TimeSpan[dayCount];

        /// <summary>全部の日の時間の合計．</summary>
        public TimeSpan Time { get; private set; }

        /// <summary>日の列の中で始まったセッションの数．</summary>
        public int Launches { get; set; }

        /// <summary>日の列の中の，長さのある部分のうち，いちばん早い始まり．</summary>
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
