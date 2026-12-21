namespace YuukaDev.PlayLedger.Core.Tests;

public class PlayLedgerDatabaseTests
{
    [Fact]
    public void Open_NewFile_CreatesSchemaVersion1()
    {
        using var t = TestDb.Create();
        Assert.Equal(1L, Scalar(t.Db, "PRAGMA user_version"));
        Assert.Equal(3L, Scalar(t.Db, "SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN ('games','sessions','settings')"));
    }

    [Fact]
    public void Open_UsesWalAndBusyTimeout()
    {
        using var t = TestDb.Create();
        Assert.Equal("wal", (string)ScalarObj(t.Db, "PRAGMA journal_mode"));
        Assert.Equal(5000L, Scalar(t.Db, "PRAGMA busy_timeout"));
        Assert.Equal(1L, Scalar(t.Db, "PRAGMA foreign_keys"));
    }

    [Fact]
    public void Open_ExistingFile_KeepsData()
    {
        using var t = TestDb.Create();
        Exec(t.Db, "INSERT INTO settings(key,value,updated_utc_ms) VALUES('k','v',0)");
        t.Db.Dispose();
        using var again = PlayLedgerDatabase.Open(t.Path);
        Assert.Equal(1L, Scalar(again, "SELECT count(*) FROM settings"));
    }

    [Fact]
    public void Open_CreatesMissingDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"), "nested");
        using (var db = PlayLedgerDatabase.Open(Path.Combine(dir, "x.db")))
        {
            Assert.True(Directory.Exists(dir));
        }
        Directory.Delete(Path.GetDirectoryName(dir)!, recursive: true);
    }

    [Fact]
    public void Open_FileFromNewerVersion_Throws()
    {
        using var t = TestDb.Create();
        Exec(t.Db, "PRAGMA user_version=99");
        t.Db.Dispose();
        Assert.Throws<InvalidOperationException>(() => PlayLedgerDatabase.Open(t.Path));
    }

    // 記録係と画面が，まだないデータベースを同時に開く（初回起動）
    [Fact]
    public void Open_SameNewFileFromManyThreadsAtOnce_AllSucceed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "x.db");
        const int Count = 16;
        using var barrier = new Barrier(Count);
        var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();
        var threads = Enumerable.Range(0, Count).Select(_ => new Thread(() =>
        {
            barrier.SignalAndWait();
            try
            {
                using var db = PlayLedgerDatabase.Open(path);
                Assert.Equal(1L, Scalar(db, "PRAGMA user_version"));
            }
            catch (Exception e)
            {
                errors.Add(e);
            }
        })).ToList();
        threads.ForEach(thread => thread.Start());
        threads.ForEach(thread => thread.Join());
        Assert.Empty(errors);
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void AppPaths_AreUnderLocalAppData()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PlayLedger");
        Assert.Equal(root, AppPaths.DataDirectory);
        Assert.Equal(Path.Combine(root, "playledger.db"), AppPaths.DatabasePath);
        Assert.Equal(Path.Combine(root, "logs"), AppPaths.LogDirectory);
        Assert.Equal(Path.Combine(root, "stop-marker.txt"), AppPaths.StopMarkerPath);
    }
}
