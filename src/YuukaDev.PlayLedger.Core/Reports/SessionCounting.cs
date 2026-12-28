using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Sessions;

namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>セッションの数え方と並べ方．日の集計と，「日 × ゲーム」の表（<see cref="PlayTable"/>）が，同じものを使う．</summary>
internal static class SessionCounting
{
    /// <summary>
    /// セッションの状態と，数える終わりを決める．
    /// 終わっていれば終了の時刻．開いたままなら，最後の確認が新しいとき（ちょうど境目を含む）は「いま」まで，古いときは最後の確認まで．
    /// 終わりが始まりより前になるとき（時計が戻ったときなど）は，始まりにする（長さ 0）．
    /// </summary>
    internal static (SessionState State, DateTimeOffset End) StateAndEnd(Session session, DateTimeOffset nowUtc, TimeSpan stalledAfter)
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

    /// <summary>順位の順に並べる: 時間の多い順．同じなら，始まりの早い順．それも同じなら，ゲームの ID の小さい順．</summary>
    internal static T[] Rank<T>(IEnumerable<T> rows, Func<T, TimeSpan> time, Func<T, DateTimeOffset> firstStart, Func<T, long> gameId) =>
        [.. rows.OrderByDescending(time).ThenBy(firstStart).ThenBy(gameId)];

    /// <summary>
    /// 各行の割合（整数の %）を返す．合計が 0 なら全部 0．
    /// それ以外は，切り捨てた割合を足して 100 に足りない分を，切り捨てた端数の大きい行から 1 ずつ足す（端数が同じなら上の行から）．
    /// </summary>
    internal static int[] Shares(IReadOnlyList<TimeSpan> times, TimeSpan total)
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

    /// <summary>数える先のゲーム（統合先をたどったあと）．一覧にないゲームのセッションは null．</summary>
    internal static Game? TargetOf(Session session, IReadOnlyDictionary<long, Game> gamesById) =>
        gamesById.TryGetValue(session.GameId, out var recorded) ? GameMerge.Follow(recorded, gamesById) : null;

    /// <summary>[startUtc, endUtc) のうち，その日の区間に入る部分．入る部分がなければ，Start と End が同じ．</summary>
    internal static (DateTimeOffset Start, DateTimeOffset End) PartIn(DayRange range, DateTimeOffset startUtc, DateTimeOffset endUtc)
    {
        // [startUtc, endUtc) と，その日の区間 [range.StartUtc, range.EndUtc) との重なり．
        var start = startUtc > range.StartUtc ? startUtc : range.StartUtc;
        var end = endUtc < range.EndUtc ? endUtc : range.EndUtc;
        return (start, end > start ? end : start);
    }

    /// <summary>セッションが，その日の区間の中で始まったか（始まりは入り，終わりは入らない）．</summary>
    internal static bool StartsIn(DayRange range, Session session) =>
        session.StartUtc >= range.StartUtc && session.StartUtc < range.EndUtc;
}
