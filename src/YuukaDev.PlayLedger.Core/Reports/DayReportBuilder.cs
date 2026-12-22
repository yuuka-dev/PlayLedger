using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Sessions;

namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>
/// 入力（セッション，ゲーム，日の区間，いまの時刻）から，1 日ぶんの集計を作るだけの部品．
/// データベースにも時計にも触らないので，テストで入力を固定できる．
/// </summary>
public static class DayReportBuilder
{
    /// <summary>
    /// 1 日ぶんの集計を作る．
    /// 同時に動いたゲームは別々に数えるので，合計は実時間を超えることがある．
    /// </summary>
    /// <param name="range">集計する日の区間．</param>
    /// <param name="sessions">その日に重なりうるセッション．並びは問わない．重ならないものが混じっていてもよい．</param>
    /// <param name="games">ゲームの一覧（統合したもの，今後記録しないものも含む）．</param>
    /// <param name="nowUtc">いまの時刻．記録中のセッションを，どこまで数えるかに使う．</param>
    /// <param name="stalledAfter">開いたままのセッションの最後の確認が，これより古ければ，確認が途切れているものとして扱う．</param>
    public static DayReport Build(
        DayRange range, IReadOnlyList<Session> sessions, IReadOnlyList<Game> games, DateTimeOffset nowUtc, TimeSpan stalledAfter)
    {
        var gamesById = games.ToDictionary(g => g.Id);
        var sessionRows = new List<DaySessionRow>();
        var launches = 0;

        // その日の分が 0 より大きいセッションの帯．ゲームごとにまとめるため，統合先をたどったあとのゲームと組にしておく．
        var bands = new List<(Game Game, DaySegment Segment)>();

        // 始まった順（同じなら ID の順）に見る．帯も，この順に並ぶ
        // （その日で切った始まりは，元の始まりに対して，減ることなく増えるため）．
        foreach (var session in sessions.OrderBy(s => s.StartUtc).ThenBy(s => s.Id))
        {
            // 読んでいる間に足されたゲームなど，一覧にないゲームのセッションは捨てる．
            if (!gamesById.TryGetValue(session.GameId, out var recorded))
            {
                continue;
            }

            var game = Resolve(recorded, gamesById);
            var (state, end) = StateAndEnd(session, nowUtc, stalledAfter);

            // その日の分は，[始まり, 終わり) と，その日の区間 [range.StartUtc, range.EndUtc) との重なり．
            var partStart = session.StartUtc > range.StartUtc ? session.StartUtc : range.StartUtc;
            var partEnd = end < range.EndUtc ? end : range.EndUtc;
            var timeInDay = partEnd > partStart ? partEnd - partStart : TimeSpan.Zero;
            var startsInDay = session.StartUtc >= range.StartUtc && session.StartUtc < range.EndUtc;

            // 長さが 0 でも，その日に始まったものは表に残す（時計が戻ったときなど．起動の回数にも数える）．
            if (timeInDay == TimeSpan.Zero && !startsInDay)
            {
                continue;
            }

            sessionRows.Add(new DaySessionRow(session, game, state, timeInDay));
            if (startsInDay)
            {
                launches++;
            }

            if (timeInDay > TimeSpan.Zero)
            {
                bands.Add((game, new DaySegment(partStart, partEnd, state)));
            }
        }

        // 帯の表: ゲームごとにまとめる．時間の多い順．同じなら最初の帯の始まりが早い順，それも同じなら ID の順．
        var rows = bands
            .GroupBy(band => band.Game.Id)
            .Select(group =>
            {
                var segments = group.Select(band => band.Segment).ToArray();
                return new DayGameRow(
                    group.First().Game,
                    TimeSpan.FromTicks(segments.Sum(segment => (segment.EndUtc - segment.StartUtc).Ticks)),
                    SharePercent: 0,
                    IsRunning: segments.Any(segment => segment.State == SessionState.Running),
                    Segments: segments);
            })
            .OrderByDescending(row => row.Time)
            .ThenBy(row => row.Segments[0].StartUtc)
            .ThenBy(row => row.Game.Id)
            .ToArray();

        var total = TimeSpan.FromTicks(rows.Sum(row => row.Time.Ticks));
        var shares = Shares(rows.Select(row => row.Time).ToArray(), total);
        var gameRows = rows.Select((row, index) => row with { SharePercent = shares[index] }).ToArray();

        return new DayReport(range, total, gameRows.Length, launches, gameRows, sessionRows);
    }

    /// <summary>
    /// セッションの状態と，数える終わりを決める．
    /// 終わっていれば終了の時刻．開いたままなら，最後の確認が新しいとき（ちょうど境目を含む）は「いま」まで，古いときは最後の確認まで．
    /// 終わりが始まりより前になるとき（時計が戻ったときなど）は，始まりにする（長さ 0）．
    /// </summary>
    private static (SessionState State, DateTimeOffset End) StateAndEnd(Session session, DateTimeOffset nowUtc, TimeSpan stalledAfter)
    {
        SessionState state;
        DateTimeOffset end;
        if (session.EndUtc is { } endUtc)
        {
            state = SessionState.Closed;
            end = endUtc;
        }
        else if (nowUtc - session.LastSeenUtc <= stalledAfter)
        {
            state = SessionState.Running;
            end = nowUtc;
        }
        else
        {
            state = SessionState.Stalled;
            end = session.LastSeenUtc;
        }

        return (state, end < session.StartUtc ? session.StartUtc : end);
    }

    /// <summary>
    /// 統合先をたどった先のゲームを返す．<c>GameRepository.Resolve</c> と同じ結果になる
    /// （こちらはデータベースを引かず，渡された一覧の中でたどる）．
    /// </summary>
    private static Game Resolve(Game game, IReadOnlyDictionary<long, Game> gamesById)
    {
        // 統合が輪になっていても止まるよう，通ったゲームを覚えておく．先が一覧になければ，たどれたところまで．
        var current = game;
        var visited = new HashSet<long> { game.Id };
        while (current.MergedIntoId is { } targetId && visited.Add(targetId) && gamesById.TryGetValue(targetId, out var target))
        {
            current = target;
        }

        return current;
    }

    /// <summary>
    /// 各行の割合（整数の %）を返す．合計が 0 なら全部 0．
    /// それ以外は，切り捨てた割合を足して 100 に足りない分を，切り捨てた端数の大きい行から 1 ずつ足す（端数が同じなら上の行から）．
    /// </summary>
    private static int[] Shares(IReadOnlyList<TimeSpan> times, TimeSpan total)
    {
        var shares = new int[times.Count];
        if (total == TimeSpan.Zero)
        {
            return shares;
        }

        // 端数が同じかどうかまで正確に比べるため，整数で割って余りを使う（ticks × 100 があふれないよう Int128 で計算する）．
        var remainders = new Int128[times.Count];
        for (var i = 0; i < times.Count; i++)
        {
            var scaled = (Int128)times[i].Ticks * 100;
            shares[i] = (int)(scaled / total.Ticks);
            remainders[i] = scaled % total.Ticks;
        }

        // OrderByDescending は安定なので，端数が同じなら上の行が先になる．
        // 足りない分は行の数より少ない（端数は 1 未満で，足すと整数になるため）．
        var shortfall = 100 - shares.Sum();
        foreach (var index in Enumerable.Range(0, times.Count).OrderByDescending(i => remainders[i]).Take(shortfall))
        {
            shares[index]++;
        }

        return shares;
    }
}
