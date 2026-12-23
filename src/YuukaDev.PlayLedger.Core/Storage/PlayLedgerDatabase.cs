using System.Globalization;
using Microsoft.Data.Sqlite;

namespace YuukaDev.PlayLedger.Core.Storage;

/// <summary>
/// PlayLedger のデータベース（SQLite のファイル 1 つ）への接続．
/// 記録係と画面が同じファイルを同時に開くので，WAL と待ち時間を設定して開く．
/// </summary>
public sealed class PlayLedgerDatabase : IDisposable
{
    /// <summary>このプログラムが扱えるスキーマの版．</summary>
    public const int SchemaVersion = 1;

    /// <summary>ロックされているときに待つ時間（秒）．</summary>
    private const int BusyTimeoutSeconds = 5;

    private const string SchemaV1 = """
        CREATE TABLE games(
          id INTEGER PRIMARY KEY,
          kind INTEGER NOT NULL,
          key TEXT NOT NULL COLLATE NOCASE,
          display_name TEXT NOT NULL,
          platform TEXT,
          ignored INTEGER NOT NULL DEFAULT 0,
          merged_into_id INTEGER REFERENCES games(id),
          cover_path TEXT,
          created_utc_ms INTEGER NOT NULL,
          UNIQUE(kind, key));
        CREATE TABLE sessions(
          id INTEGER PRIMARY KEY,
          game_id INTEGER NOT NULL REFERENCES games(id),
          start_utc_ms INTEGER NOT NULL,
          end_utc_ms INTEGER,
          last_seen_utc_ms INTEGER NOT NULL,
          origin INTEGER NOT NULL DEFAULT 0);
        CREATE INDEX ix_sessions_game_start ON sessions(game_id, start_utc_ms);
        CREATE INDEX ix_sessions_start ON sessions(start_utc_ms);
        CREATE INDEX ix_sessions_open ON sessions(end_utc_ms) WHERE end_utc_ms IS NULL;
        CREATE TABLE settings(
          key TEXT PRIMARY KEY,
          value TEXT NOT NULL,
          updated_utc_ms INTEGER NOT NULL);
        """;

    private PlayLedgerDatabase(SqliteConnection connection) => Connection = connection;

    /// <summary>開いている接続．</summary>
    public SqliteConnection Connection { get; }

    /// <summary>
    /// データベースを開く．ファイルやフォルダがなければ作り，スキーマがなければ作る．
    /// </summary>
    /// <exception cref="InvalidOperationException">新しい版のプログラムが作ったファイルだった．</exception>
    public static PlayLedgerDatabase Open(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            // 接続を使い回さない．閉じたらすぐファイルを離す（インポートやバックアップでファイルを差し替えるため）．
            Pooling = false,
            DefaultTimeout = BusyTimeoutSeconds,
        }.ToString();

        var connection = new SqliteConnection(connectionString);
        try
        {
            connection.Open();
            // 待ち時間を先に設定する（WAL への切り替えも，ほかの接続と重なると待たされるため）．
            Execute(connection, string.Create(CultureInfo.InvariantCulture, $"PRAGMA busy_timeout={BusyTimeoutSeconds * 1000}"));
            Execute(connection, "PRAGMA journal_mode=WAL");
            Execute(connection, "PRAGMA foreign_keys=ON");
            Migrate(connection);
            return new PlayLedgerDatabase(connection);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 読み取り専用で開く．ファイルがない，またはスキーマがまだ作られていないときは null．
    /// 画面が使う入口で，データベースのファイル，フォルダ，スキーマは作らず，書き込もうとすると失敗する．
    /// ただし，SQLite が WAL のためにデータベースの横に置く補助のファイル（<c>-wal</c>，<c>-shm</c>）は別で，
    /// 記録係が止まっているときに読むと残ることがある（記録の中身は変わらない）．
    /// </summary>
    /// <exception cref="DatabaseVersionMismatchException">スキーマの版が，このプログラムの版と違う．</exception>
    public static PlayLedgerDatabase? OpenReadOnly(string path)
    {
        // ファイルがなければ，ディスクに触らずに返す（フォルダも作らない）．
        if (!File.Exists(path))
        {
            return null;
        }

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            // 接続を使い回さない．閉じたらすぐファイルを離す（記録係の邪魔をしないため）．
            Pooling = false,
            DefaultTimeout = BusyTimeoutSeconds,
        }.ToString();

        var connection = new SqliteConnection(connectionString);
        try
        {
            connection.Open();
            // 待ち時間だけ設定する．journal_mode の切り替えと Migrate は，ファイルへの書き込みになるので実行しない．
            Execute(connection, string.Create(CultureInfo.InvariantCulture, $"PRAGMA busy_timeout={BusyTimeoutSeconds * 1000}"));

            var version = ReadUserVersion(connection);
            if (version == 0)
            {
                // 記録係がファイルだけ作って，スキーマを作る前の状態．まだ記録がないのと同じに扱う．
                connection.Dispose();
                return null;
            }

            if (version != SchemaVersion)
            {
                throw new DatabaseVersionMismatchException(version, SchemaVersion);
            }

            return new PlayLedgerDatabase(connection);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public void Dispose() => Connection.Dispose();

    private static void Migrate(SqliteConnection connection)
    {
        var version = ReadUserVersion(connection);
        if (version > SchemaVersion)
        {
            throw new InvalidOperationException(
                $"データベースの版（{version}）が，このプログラムの扱える版（{SchemaVersion}）より新しいため開けません．");
        }

        if (version == SchemaVersion)
        {
            return;
        }

        // 記録係と画面が，まだないデータベースを同時に開くことがある．
        // 書き込みロックを取ってから版を読み直し，先に作られていたら何もしない．
        using var transaction = connection.BeginTransaction(deferred: false);
        if (ReadUserVersion(connection) == SchemaVersion)
        {
            return;
        }

        Execute(connection, SchemaV1, transaction);
        Execute(connection, string.Create(CultureInfo.InvariantCulture, $"PRAGMA user_version={SchemaVersion}"), transaction);
        transaction.Commit();
    }

    private static long ReadUserVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void Execute(SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        command.ExecuteNonQuery();
    }
}
