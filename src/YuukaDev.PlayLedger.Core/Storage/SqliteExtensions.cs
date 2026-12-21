using Microsoft.Data.Sqlite;

namespace YuukaDev.PlayLedger.Core.Storage;

/// <summary>SQL を短く書くための補助．</summary>
internal static class SqliteExtensions
{
    /// <summary>パラメーターつきのコマンドを作る．進行中のトランザクションがあれば，それに乗る．</summary>
    public static SqliteCommand Command(this PlayLedgerDatabase db, string sql, params (string Name, object? Value)[] parameters)
    {
        var command = db.Connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    /// <summary>結果を返さない SQL を実行する．</summary>
    public static int Execute(this PlayLedgerDatabase db, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = db.Command(sql, parameters);
        return command.ExecuteNonQuery();
    }

    /// <summary>
    /// 書き込み用のトランザクションを始める．最初から書き込みロックを取る（BEGIN IMMEDIATE）．
    /// 読んでから書く形のトランザクションが，途中でほかの接続の書き込みとぶつかって失敗するのを防ぐ．
    /// </summary>
    public static SqliteTransaction BeginWrite(this PlayLedgerDatabase db) => db.Connection.BeginTransaction(deferred: false);

    /// <summary>保存用の Unix ミリ秒に直す．</summary>
    public static long ToMs(this DateTimeOffset value) => value.ToUnixTimeMilliseconds();

    /// <summary>保存してある Unix ミリ秒を時刻に戻す．</summary>
    public static DateTimeOffset FromMs(long value) => DateTimeOffset.FromUnixTimeMilliseconds(value);
}
