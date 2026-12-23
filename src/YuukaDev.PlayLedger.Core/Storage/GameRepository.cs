using Microsoft.Data.Sqlite;
using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.Storage;

/// <summary>ゲームの読み書き．</summary>
public sealed class GameRepository(PlayLedgerDatabase db)
{
    private const string Columns = "id, kind, key, display_name, platform, ignored, merged_into_id, cover_path";

    /// <summary>
    /// 鍵に合うゲームを返す．なければ作る．
    /// すでにあるゲームの名前は書き換えない（ユーザーが付け替えた名前を守る）．
    /// </summary>
    public Game GetOrCreate(GameKey key, string displayName, string? platform, DateTimeOffset nowUtc)
    {
        db.Execute(
            """
            INSERT INTO games(kind, key, display_name, platform, created_utc_ms)
            VALUES($kind, $key, $name, $platform, $now)
            ON CONFLICT(kind, key) DO NOTHING
            """,
            ("$kind", (int)key.Kind), ("$key", key.Value), ("$name", displayName), ("$platform", platform), ("$now", nowUtc.ToMs()));

        using var command = db.Command(
            $"SELECT {Columns} FROM games WHERE kind = $kind AND key = $key",
            ("$kind", (int)key.Kind), ("$key", key.Value));
        using var reader = command.ExecuteReader();
        reader.Read();
        return Read(reader);
    }

    /// <summary>ID でゲームを探す．</summary>
    public Game? Find(long id)
    {
        using var command = db.Command($"SELECT {Columns} FROM games WHERE id = $id", ("$id", id));
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    /// <summary>すべてのゲームを，ID の順に返す（統合したもの，今後記録しないものも含む）．</summary>
    public IReadOnlyList<Game> GetAll()
    {
        using var command = db.Command($"SELECT {Columns} FROM games ORDER BY id");
        using var reader = command.ExecuteReader();
        var result = new List<Game>();
        while (reader.Read())
        {
            result.Add(Read(reader));
        }

        return result;
    }

    /// <summary>統合先をたどった先のゲームを返す．統合していなければそのまま返す．</summary>
    public Game Resolve(Game game)
    {
        // 統合が輪になっていても止まるよう，通ったゲームを覚えておく．
        var current = game;
        var visited = new HashSet<long> { game.Id };
        while (current.MergedIntoId is { } targetId && visited.Add(targetId) && Find(targetId) is { } target)
        {
            current = target;
        }

        return current;
    }

    /// <summary>今後は記録しないかどうかを設定する．</summary>
    public void SetIgnored(long id, bool ignored) =>
        db.Execute("UPDATE games SET ignored = $ignored WHERE id = $id", ("$ignored", ignored ? 1 : 0), ("$id", id));

    /// <summary>統合先を設定する．null で統合を解く．</summary>
    public void SetMergedInto(long id, long? targetId) =>
        db.Execute("UPDATE games SET merged_into_id = $target WHERE id = $id", ("$target", targetId), ("$id", id));

    private static Game Read(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        new GameKey((GameKind)reader.GetInt32(1), reader.GetString(2)),
        reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.GetInt64(5) != 0,
        reader.IsDBNull(6) ? null : reader.GetInt64(6),
        reader.IsDBNull(7) ? null : reader.GetString(7));
}
