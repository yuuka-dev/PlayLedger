using YuukaDev.PlayLedger.Core.Detection;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Core.Sessions;

/// <summary>
/// 「いま動いているゲームの一覧」を周期ごとに受け取り，セッションの開始・終了をデータベースに書く．
/// <para>
/// 覚えておくのは時刻だけで，開いているセッションは毎回データベースから読む．
/// インポートなどで外からセッションが消えても，次の周期で作り直される．
/// </para>
/// </summary>
public sealed class SessionTracker(GameRepository games, SessionRepository sessions, TrackerOptions options)
{
    /// <summary>前回の周期の時刻．書き込みに失敗した周期も含める（失敗をスリープと取り違えないため）．</summary>
    private DateTimeOffset? _lastTickUtc;

    /// <summary>「最後に確認した時刻」を前回書いた時刻．</summary>
    private DateTimeOffset? _lastHeartbeatUtc;

    /// <summary>スリープから戻ったあと，まだセッションを切り終えていない．</summary>
    private bool _resumePending;

    /// <summary>
    /// 記録係の起動時に 1 回呼ぶ．前回の実行が残した「開いたままのセッション」を始末する．
    /// プロセスが前回から動き続けていれば続け，そうでなければ「最後に確認した時刻」で閉じる．
    /// </summary>
    public IReadOnlyList<SessionChange> Recover(IReadOnlyList<ActiveGame> active, DateTimeOffset nowUtc)
    {
        var changes = InTransaction(() =>
        {
            var result = new List<SessionChange>();
            var running = ResolveActive(active, nowUtc);
            foreach (var session in sessions.GetOpen())
            {
                if (running.TryGetValue(session.GameId, out var entry) && entry.Active.ProcessStartUtc <= session.LastSeenUtc)
                {
                    sessions.UpdateLastSeen(session.Id, nowUtc);
                }
                else
                {
                    Close(session, session.LastSeenUtc, result);
                }
            }

            return result;
        });

        _lastTickUtc = nowUtc;
        _lastHeartbeatUtc = nowUtc;
        return changes;
    }

    /// <summary>見張りの 1 周期．動いているゲームの一覧に合わせて，セッションを開く・つなぐ・閉じる．</summary>
    public IReadOnlyList<SessionChange> Tick(IReadOnlyList<ActiveGame> active, DateTimeOffset nowUtc)
    {
        if (_lastTickUtc is { } last && nowUtc - last > options.SleepGap)
        {
            _resumePending = true;
        }

        _lastTickUtc = nowUtc;
        var resumed = _resumePending;
        var heartbeatDue = _lastHeartbeatUtc is not { } lastHeartbeat || nowUtc - lastHeartbeat >= options.HeartbeatInterval;

        var changes = InTransaction(() =>
        {
            var result = new List<SessionChange>();
            if (resumed)
            {
                // スリープの間は数えない．スリープ前に確認できた時刻で閉じる．
                foreach (var session in sessions.GetOpen())
                {
                    Close(session, session.LastSeenUtc, result);
                }
            }

            var running = ResolveActive(active, nowUtc);
            var open = new Dictionary<long, Session>();
            foreach (var session in sessions.GetOpen())
            {
                if (!running.ContainsKey(session.GameId) || !open.TryAdd(session.GameId, session))
                {
                    // ゲームが終わった．（同じゲームの開いたセッションが重なっていた場合も，余分なほうを閉じる．）
                    Close(session, nowUtc, result);
                }
            }

            foreach (var (gameId, (game, activeGame)) in running)
            {
                if (open.TryGetValue(gameId, out var session))
                {
                    if (heartbeatDue)
                    {
                        sessions.UpdateLastSeen(session.Id, nowUtc);
                    }

                    continue;
                }

                result.Add(OpenOrReopen(game, activeGame, resumed, nowUtc));
            }

            return result;
        });

        _resumePending = false;
        if (heartbeatDue)
        {
            _lastHeartbeatUtc = nowUtc;
        }

        return changes;
    }

    /// <summary>開いているセッションをすべて閉じる．記録係の終了時やログオフ時に呼ぶ．</summary>
    public IReadOnlyList<SessionChange> CloseAll(DateTimeOffset nowUtc) => InTransaction(() =>
    {
        var result = new List<SessionChange>();
        foreach (var session in sessions.GetOpen())
        {
            Close(session, nowUtc, result);
        }

        return result;
    });

    private SessionChange OpenOrReopen(Game game, ActiveGame activeGame, bool resumed, DateTimeOffset nowUtc)
    {
        // 開始の候補．スリープ明けとエミュレータは「いま」，それ以外はプロセスの開始（未来にはしない）．
        var candidate = resumed || !activeGame.StartsWithProcess || activeGame.ProcessStartUtc > nowUtc
            ? nowUtc
            : activeGame.ProcessStartUtc;

        // 直前のセッションから間がなければ（ランチャーから本体への受け渡しなど），同じセッションとしてつなぐ．
        // つながないもの: 手で直した記録（書き換えない），終了が「いま」より未来の記録（時計が直される前のもの）．
        if (sessions.GetLastClosed(game.Id) is { EndUtc: { } lastEnd, Origin: SessionOrigin.Recorded } lastClosed
            && lastEnd <= nowUtc
            && candidate - lastEnd <= options.MergeGap)
        {
            sessions.Reopen(lastClosed.Id, nowUtc);
            var lastSeen = lastClosed.LastSeenUtc > nowUtc ? lastClosed.LastSeenUtc : nowUtc;
            return new SessionChange(SessionChangeKind.Reopened, game, lastClosed with { EndUtc = null, LastSeenUtc = lastSeen });
        }

        return new SessionChange(SessionChangeKind.Opened, game, sessions.Insert(game.Id, candidate, nowUtc, SessionOrigin.Recorded));
    }

    /// <summary>
    /// 動いているゲームを，記録先のゲーム（統合先をたどった先）ごとにまとめる．
    /// 「今後記録しない」にしたゲームは捨てる．
    /// </summary>
    private Dictionary<long, (Game Game, ActiveGame Active)> ResolveActive(IReadOnlyList<ActiveGame> active, DateTimeOffset nowUtc)
    {
        var result = new Dictionary<long, (Game, ActiveGame)>();
        foreach (var activeGame in active)
        {
            var original = games.GetOrCreate(activeGame.Key, activeGame.DisplayName, activeGame.Platform, nowUtc);
            var game = games.Resolve(original);
            if (original.Ignored || game.Ignored)
            {
                continue;
            }

            if (!result.TryGetValue(game.Id, out var existing) || activeGame.ProcessStartUtc < existing.Item2.ProcessStartUtc)
            {
                result[game.Id] = (game, activeGame);
            }
        }

        return result;
    }

    private void Close(Session session, DateTimeOffset endUtc, List<SessionChange> changes)
    {
        sessions.Close(session.Id, endUtc);
        if (games.Find(session.GameId) is { } game)
        {
            var end = endUtc < session.StartUtc ? session.StartUtc : endUtc;
            changes.Add(new SessionChange(SessionChangeKind.Closed, game, session with { EndUtc = end }));
        }
    }

    private T InTransaction<T>(Func<T> body)
    {
        using var transaction = sessions.Database.BeginWrite();
        var result = body();
        transaction.Commit();
        return result;
    }
}
