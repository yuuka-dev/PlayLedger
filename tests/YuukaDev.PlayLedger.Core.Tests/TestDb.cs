using System.Globalization;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>一時フォルダに作るテスト用のデータベース．Dispose でファイルごと消す．</summary>
public sealed class TestDb : IDisposable
{
    private readonly string _directory;

    private TestDb(string directory, string path)
    {
        _directory = directory;
        Path = path;
        Db = PlayLedgerDatabase.Open(path);
    }

    public PlayLedgerDatabase Db { get; }

    public string Path { get; }

    public static TestDb Create()
    {
        var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"));
        return new TestDb(directory, System.IO.Path.Combine(directory, "playledger.db"));
    }

    public void Dispose()
    {
        Db.Dispose();
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // 消せなくてもテストの結果には関係しない．
        }
    }
}

/// <summary>テスト全体で使う小さな補助関数．</summary>
public static class TestHelpers
{
    /// <summary>2026-12-22 の UTC の時刻を作る．</summary>
    public static DateTimeOffset T(string hms) =>
        DateTimeOffset.Parse($"2026-12-22T{hms}Z", CultureInfo.InvariantCulture);

    public static void Exec(PlayLedgerDatabase db, string sql)
    {
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public static object ScalarObj(PlayLedgerDatabase db, string sql)
    {
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar()!;
    }

    public static long Scalar(PlayLedgerDatabase db, string sql) => Convert.ToInt64(ScalarObj(db, sql), CultureInfo.InvariantCulture);

    /// <summary>リポジトリの一番上のフォルダ（ソリューションのファイルがある場所）．</summary>
    public static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(System.IO.Path.Combine(directory.FullName, "PlayLedger.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("PlayLedger.slnx が見つからない．");
    }
}
