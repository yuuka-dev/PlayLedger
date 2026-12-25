using System.Text.Json;

namespace YuukaDev.PlayLedger.Core.Storage;

/// <summary>
/// 全スレッドが止まっているのを見たゲームの覚え．<c>settings</c> 表に，ゲームの ID の配列（JSON）で置く．
/// 記録係を起動し直しても残すために，データベースに置く．
/// </summary>
public sealed class SuspendedGameStore(PlayLedgerDatabase db)
{
    private const string Key = "recorder.suspended_games";

    /// <summary>覚えているゲームの ID．まだ保存していないか，読めないときは空．</summary>
    public IReadOnlySet<long> Load()
    {
        using var command = db.Command("SELECT value FROM settings WHERE key = $key", ("$key", Key));
        if (command.ExecuteScalar() is string json)
        {
            try
            {
                if (JsonSerializer.Deserialize<HashSet<long>>(json) is { } ids)
                {
                    return ids;
                }
            }
            catch (JsonException)
            {
                // 読めない値は，空とする（記録を止めないため）．
            }
        }

        return new HashSet<long>();
    }

    /// <summary>
    /// 覚えを，渡した内容に置き換える．設定の版の番号は進めない
    /// （進めると，版を見ている常駐と画面が，設定が変わったと見て読み直してしまう）．
    /// </summary>
    public void Save(IReadOnlySet<long> gameIds, DateTimeOffset nowUtc) =>
        db.Execute(
            """
            INSERT INTO settings(key, value, updated_utc_ms) VALUES($key, $value, $now)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value, updated_utc_ms = excluded.updated_utc_ms
            """,
            ("$key", Key), ("$value", JsonSerializer.Serialize(gameIds.Order().ToArray())), ("$now", nowUtc.ToMs()));
}
