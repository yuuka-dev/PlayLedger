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
            if (SessionCounting.TargetOf(session, gamesById) is not { } game)
            {
                continue;
            }

            var (state, end) = SessionCounting.StateAndEnd(session, nowUtc, stalledAfter);
            var (partStart, partEnd) = SessionCounting.PartIn(range, session.StartUtc, end);
            var timeInDay = partEnd - partStart;
            var startsInDay = SessionCounting.StartsIn(range, session);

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
        var shares = SessionCounting.Shares(rows.Select(row => row.Time).ToArray(), total);
        var gameRows = rows.Select((row, index) => row with { SharePercent = shares[index] }).ToArray();

        return new DayReport(range, total, gameRows.Length, launches, gameRows, sessionRows);
    }
}
