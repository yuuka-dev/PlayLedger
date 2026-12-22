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

    /// <summary>時刻が大きく飛んだ（スリープから戻った，時計が直された）あと，まだセッションを切り終えていない．</summary>
    private bool _resumePending;

    /// <summary>
    /// 記録係の起動時に 1 回呼ぶ．前回の実行が残した「開いたままのセッション」を始末する．
    /// プロセスが前回から動き続けていれば続け，そうでなければ「最後に確認した時刻」で閉じる．
    /// </summary>
    public IReadOnlyList<SessionChange> Recover(IReadOnlyList<ActiveGame> active, DateTimeOffset nowUtc)
    {
        var clockWentBack = false;
        var changes = InTransaction(() =>
        {
            var result = new List<SessionChange>();
            var running = ResolveActive(active, nowUtc);
            foreach (var session in sessions.GetOpen())
            {
                // 時計が大きく戻っているときは続けない．
                // 続けると，時計が「最後に確認した時刻」に追いつくまでの間に遊んだ分が記録されない．
                var wentBack = session.LastSeenUtc - nowUtc > options.SleepGap;
                if (!wentBack
                    && running.TryGetValue(session.GameId, out var entry)
                    && entry.Active.ProcessStartUtc <= session.LastSeenUtc)
                {
                    sessions.UpdateLastSeen(session.Id, nowUtc);
                }
                else
                {
                    clockWentBack |= wentBack;
                    Close(session, session.LastSeenUtc, result);
                }
            }

            return result;
        });

        // 時計が戻ったと見て閉じたあとの最初の周期は，時刻が飛んだ直後として扱う
        // （閉じた記録を開き直さず，プロセスの開始時刻も使わない）．
        _resumePending |= clockWentBack;
        _lastTickUtc = nowUtc;
        _lastHeartbeatUtc = nowUtc;
        return changes;
    }

    /// <summary>見張りの 1 周期．動いているゲームの一覧に合わせて，セッションを開く・つなぐ・閉じる．</summary>
    public IReadOnlyList<SessionChange> Tick(IReadOnlyList<ActiveGame> active, DateTimeOffset nowUtc)
    {
        // 前回の周期から時刻が大きく飛んでいたら，前回とはつながっていない．
        // 進んだのはスリープや休止から戻ったとき，戻ったのは時計が直されたとき．
        if (_lastTickUtc is { } last && (nowUtc - last).Duration() > options.SleepGap)
        {
            _resumePending = true;
        }

        _lastTickUtc = nowUtc;
        var resumed = _resumePending;

        // 時計が戻ったときは，戻った時計で 30 秒を数え直す（数え直さないと，戻った分だけ書き込みが止まる）．
        // 「最後に確認した時刻」そのものは戻さないので，時計が追いつくまでは値は変わらない．
        var heartbeatDue = _lastHeartbeatUtc is not { } lastHeartbeat
            || nowUtc < lastHeartbeat
            || nowUtc - lastHeartbeat >= options.HeartbeatInterval;

        var changes = InTransaction(() =>
        {
            var result = new List<SessionChange>();
            if (resumed)
            {
                // 飛んだ間は数えない．飛ぶ前に確認できた時刻で閉じる．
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
                    Close(session, NotBeforeLastSeen(session, nowUtc), result);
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
            Close(session, NotBeforeLastSeen(session, nowUtc), result);
        }

        return result;
    });

    /// <summary>
    /// 「いま」で閉じるときの終了時刻．動いているのを確認できた時刻より前にはしない
    /// （時計が戻った直後に閉じても，戻る前に確認できた分を捨てないため）．
    /// </summary>
    private static DateTimeOffset NotBeforeLastSeen(Session session, DateTimeOffset nowUtc) =>
        session.LastSeenUtc > nowUtc ? session.LastSeenUtc : nowUtc;

    private SessionChange OpenOrReopen(Game game, ActiveGame activeGame, bool resumed, DateTimeOffset nowUtc)
    {
        var lastClosed = sessions.GetLastClosed(game.Id);

        // 時刻が飛んだあとか．この周期で飛びを見つけたとき（resumed）のほか，
        // 最後に閉じた記録の終了が「いま」より大きく先にあるときも，そのあとで時計が戻されている
        // （記録を止めている間に戻された場合は，こちらでしかわからない）．
        // 少し先（スリープとみなす間隔以内）なら，時計が少し戻っただけとして，飛びには数えない．
        var jumped = resumed || (lastClosed is { EndUtc: { } end } && end - nowUtc > options.SleepGap);

        // 開始の候補．時刻が飛んだあととエミュレータは「いま」，それ以外はプロセスの開始（未来にはしない）．
        // 時刻が飛んだあとは，プロセスの開始時刻が飛ぶ前の時計で記録されたものかもしれないので使わない
        // （使うと，飛ぶ前に閉じた記録と同じ時間をもう一度数える）．
        var candidate = jumped || !activeGame.StartsWithProcess || activeGame.ProcessStartUtc > nowUtc
            ? nowUtc
            : activeGame.ProcessStartUtc;

        // 直前のセッションから間がなければ（ランチャーから本体への受け渡しなど），同じセッションとしてつなぐ．
        // つながないもの: 手で直した記録（書き換えない），時刻が飛ぶ前の記録．
        if (!jumped
            && lastClosed is { EndUtc: { } lastEnd, Origin: SessionOrigin.Recorded }
            && candidate - lastEnd <= options.MergeGap)
        {
            // 終了が少し先（時計が少し戻った）の記録につなぐときは，「最後に確認した時刻」をその終了まで進めておく．
            // 開き直すと終了は消えるので，進めておかないと，時計が追いつく前にまた閉じたとき，
            // いったん書いた終了より前で閉じてしまう（記録済みの時間が減る）．
            var seen = lastEnd > nowUtc ? lastEnd : nowUtc;
            sessions.Reopen(lastClosed.Id, seen);
            var lastSeen = lastClosed.LastSeenUtc > seen ? lastClosed.LastSeenUtc : seen;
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
