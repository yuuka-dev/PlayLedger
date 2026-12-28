using Microsoft.Data.Sqlite;
using YuukaDev.PlayLedger.Core.Sessions;

namespace YuukaDev.PlayLedger.Core.Storage;

/// <summary>セッションの読み書き．時計が巻き戻っても，終了が開始より前になる行は書かない．</summary>
public sealed class SessionRepository(PlayLedgerDatabase db)
{
    private const string Columns = "id, game_id, start_utc_ms, end_utc_ms, last_seen_utc_ms, origin";

    /// <summary>このリポジトリが使っているデータベース．</summary>
    internal PlayLedgerDatabase Database => db;

    /// <summary>まだ終わっていないセッションをすべて返す．</summary>
    public IReadOnlyList<Session> GetOpen()
    {
        using var command = db.Command($"SELECT {Columns} FROM sessions WHERE end_utc_ms IS NULL ORDER BY id");
        using var reader = command.ExecuteReader();
        var result = new List<Session>();
        while (reader.Read())
        {
            result.Add(Read(reader));
        }

        return result;
    }

    /// <summary>そのゲームの，最後に終わったセッションを返す．</summary>
    public Session? GetLastClosed(long gameId)
    {
        using var command = db.Command(
            $"SELECT {Columns} FROM sessions WHERE game_id = $game AND end_utc_ms IS NOT NULL ORDER BY end_utc_ms DESC, id DESC LIMIT 1",
            ("$game", gameId));
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    /// <summary>
    /// 期間 [fromUtc, toUtc) に重なりうるセッションを，始まった順に返す．開いたままのものは，toUtc より前に始まっていれば入る．
    /// 期間の中で始まったものは，長さが 0 でも入る（時計が戻ったときにできる．始まった日の起動に数えるため）．
    /// </summary>
    public IReadOnlyList<Session> GetOverlapping(DateTimeOffset fromUtc, DateTimeOffset toUtc)
    {
        // 端がちょうど触れるだけのもの（fromUtc ちょうどに終わる，toUtc ちょうどに始まる）は重ならない．
        // ただし，fromUtc ちょうどに始まって同じ瞬間に終わった（長さ 0 の）ものは，期間の中で始まったので入れる．
        using var command = db.Command(
            $"SELECT {Columns} FROM sessions WHERE start_utc_ms < $to AND (end_utc_ms IS NULL OR end_utc_ms > $from OR start_utc_ms >= $from) ORDER BY start_utc_ms, id",
            ("$from", fromUtc.ToMs()), ("$to", toUtc.ToMs()));
        using var reader = command.ExecuteReader();
        var result = new List<Session>();
        while (reader.Read())
        {
            result.Add(Read(reader));
        }

        return result;
    }

    /// <summary>いちばん早く始まったセッションの，始まりの時刻．セッションが 1 つもなければ null．</summary>
    public DateTimeOffset? GetEarliestStart()
    {
        using var command = db.Command("SELECT MIN(start_utc_ms) FROM sessions");

        // 行がなければ，MIN は NULL になる
        return command.ExecuteScalar() is long ms ? SqliteExtensions.FromMs(ms) : null;
    }

    /// <summary>ゲーム（記録されたままの ID．統合はたどらない）ごとの，いちばん早く始まったセッションの始まり．セッションのないゲームは，入らない．</summary>
    public IReadOnlyDictionary<long, DateTimeOffset> GetFirstStartsByGame()
    {
        using var command = db.Command("SELECT game_id, MIN(start_utc_ms) FROM sessions GROUP BY game_id");
        using var reader = command.ExecuteReader();
        var result = new Dictionary<long, DateTimeOffset>();
        while (reader.Read())
        {
            result.Add(reader.GetInt64(0), SqliteExtensions.FromMs(reader.GetInt64(1)));
        }

        return result;
    }

    /// <summary>開いたセッションを 1 つ足す．</summary>
    public Session Insert(long gameId, DateTimeOffset startUtc, DateTimeOffset lastSeenUtc, SessionOrigin origin)
    {
        using var command = db.Command(
            $"""
            INSERT INTO sessions(game_id, start_utc_ms, last_seen_utc_ms, origin)
            VALUES($game, $start, max($start, $seen), $origin)
            RETURNING {Columns}
            """,
            ("$game", gameId), ("$start", startUtc.ToMs()), ("$seen", lastSeenUtc.ToMs()), ("$origin", (int)origin));
        using var reader = command.ExecuteReader();
        reader.Read();
        return Read(reader);
    }

    /// <summary>動いているのを確認した時刻を進める．戻すことはしない．</summary>
    public void UpdateLastSeen(long sessionId, DateTimeOffset lastSeenUtc) =>
        db.Execute(
            "UPDATE sessions SET last_seen_utc_ms = max(last_seen_utc_ms, $seen) WHERE id = $id",
            ("$seen", lastSeenUtc.ToMs()), ("$id", sessionId));

    /// <summary>セッションを終える．終了が開始より前なら，開始と同じ時刻で終える．</summary>
    public void Close(long sessionId, DateTimeOffset endUtc) =>
        db.Execute(
            "UPDATE sessions SET end_utc_ms = max(start_utc_ms, $end) WHERE id = $id",
            ("$end", endUtc.ToMs()), ("$id", sessionId));

    /// <summary>終えたセッションを開き直す（短い中断をつなぐとき）．</summary>
    public void Reopen(long sessionId, DateTimeOffset lastSeenUtc) =>
        db.Execute(
            "UPDATE sessions SET end_utc_ms = NULL, last_seen_utc_ms = max(last_seen_utc_ms, $seen) WHERE id = $id",
            ("$seen", lastSeenUtc.ToMs()), ("$id", sessionId));

    private static Session Read(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetInt64(1),
        SqliteExtensions.FromMs(reader.GetInt64(2)),
        reader.IsDBNull(3) ? null : SqliteExtensions.FromMs(reader.GetInt64(3)),
        SqliteExtensions.FromMs(reader.GetInt64(4)),
        (SessionOrigin)reader.GetInt32(5));
}
