namespace YuukaDev.PlayLedger.Recorder.Tests;

public sealed class LazyDatabaseTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"));

    public LazyDatabaseTests() => Directory.CreateDirectory(_directory);

    private string DatabasePath => Path.Combine(_directory, "playledger.db");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // 消せなくてもテストの結果には関係しない．
        }
    }

    // 開けなかったら例外を出し，次に呼ばれたときにもう一度試す（開けるようになったら開く）
    [Fact]
    public void Get_ThrowsWhileItCannotOpen_ThenOpensOnceItCan()
    {
        // データベースの場所にフォルダがある間は，開けない．
        Directory.CreateDirectory(DatabasePath);
        using var database = new LazyDatabase(DatabasePath);
        Assert.ThrowsAny<Exception>(() => database.Get());

        Directory.Delete(DatabasePath);
        var db = database.Get();
        Assert.True(File.Exists(DatabasePath));

        // 一度開けたら，同じものを返す．
        Assert.Same(db, database.Get());
    }

    // 閉じたあとはファイルを離す（開いたままだと，ファイルを消せない）
    [Fact]
    public void Dispose_ClosesTheDatabase()
    {
        var database = new LazyDatabase(DatabasePath);
        database.Get();
        database.Dispose();
        File.Delete(DatabasePath);
        Assert.False(File.Exists(DatabasePath));
    }

    // 一度も使わなければ，データベースを作らない
    [Fact]
    public void Dispose_WithoutGet_CreatesNothing()
    {
        new LazyDatabase(DatabasePath).Dispose();
        Assert.False(File.Exists(DatabasePath));
    }
}
