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

    // 画面が先に起動しても，データベースのファイルもフォルダも作らない
    [Fact]
    public void OpenReadOnly_NoFile_ReturnsNullAndCreatesNothing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"));
        Assert.Null(PlayLedgerDatabase.OpenReadOnly(Path.Combine(dir, "x.db")));
        Assert.False(Directory.Exists(dir));
    }

    // 記録係がファイルだけ作って，スキーマを作る前に止まった場合．「まだ記録がない」と同じに扱い，ファイルに触らない
    [Fact]
    public void OpenReadOnly_SchemaNotCreatedYet_ReturnsNullAndLeavesTheFileAlone()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"))).FullName;
        var path = Path.Combine(dir, "x.db");
        File.WriteAllBytes(path, []);
        Assert.Null(PlayLedgerDatabase.OpenReadOnly(path));
        Assert.Equal(0, new FileInfo(path).Length);
        Directory.Delete(dir, recursive: true);
    }

    // 記録係と画面の版がずれている
    [Theory]
    [InlineData(2)]
    [InlineData(99)]
    public void OpenReadOnly_OtherSchemaVersion_ThrowsVersionMismatch(int version)
    {
        using var t = TestDb.Create();
        Exec(t.Db, $"PRAGMA user_version={version}");
        t.Db.Dispose();
        var e = Assert.Throws<DatabaseVersionMismatchException>(() => PlayLedgerDatabase.OpenReadOnly(t.Path));
        Assert.Equal(version, e.Found);
        Assert.Equal(PlayLedgerDatabase.SchemaVersion, e.Expected);
    }

    // 版が違って開けなかったあと，ファイルを握り続けない（握っていると，記録係の入れ替えやファイルの差し替えができない）
    [Fact]
    public void OpenReadOnly_OtherSchemaVersion_DoesNotKeepTheFileOpen()
    {
        var dir = Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "x.db");
        using (var db = PlayLedgerDatabase.Open(path))
        {
            Exec(db, "PRAGMA user_version=2");
        }

        Assert.Throws<DatabaseVersionMismatchException>(() => PlayLedgerDatabase.OpenReadOnly(path));
        File.Delete(path);
        Assert.False(File.Exists(path));
        Directory.Delete(dir, recursive: true);
    }

    // 記録係が動いていないとき（きれいに閉じたあと）でも読める
    [Fact]
    public void OpenReadOnly_AfterWriterClosed_ReadsRows()
    {
        using var t = TestDb.Create();
        Exec(t.Db, "INSERT INTO settings(key,value,updated_utc_ms) VALUES('k','v',0)");
        t.Db.Dispose();
        using var db = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        Assert.Equal(1L, Scalar(db, "SELECT count(*) FROM settings"));
    }

    // 記録係が書いている最中でも，確定済みの内容を読めて，記録係の書き込みを止めない
    [Fact]
    public void OpenReadOnly_WhileWriterIsInTheMiddleOfAWrite_ReadsCommittedRowsAndDoesNotBlockTheWriter()
    {
        using var t = TestDb.Create();
        Exec(t.Db, "INSERT INTO settings(key,value,updated_utc_ms) VALUES('a','1',0)");
        using var write = t.Db.Connection.BeginTransaction(deferred: false);
        Exec(t.Db, "INSERT INTO settings(key,value,updated_utc_ms) VALUES('b','2',0)");
        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;

        // 読み手が読み取りのトランザクションを開いて，1 件読んだまま（読み取りの途中のまま）にする
        using (reader.Connection.BeginTransaction(deferred: true))
        {
            Assert.Equal(1L, Scalar(reader, "SELECT count(*) FROM settings"));

            // 書き手は，読み手を待たずに確定できる（例外にならない）
            write.Commit();

            // 読み手は，同じトランザクションの中では，読み始めた時点の内容のまま
            Assert.Equal(1L, Scalar(reader, "SELECT count(*) FROM settings"));
        }

        // トランザクションを終えたあとは，確定した内容が見える
        Assert.Equal(2L, Scalar(reader, "SELECT count(*) FROM settings"));
    }

    // 記録係が止まっている間に画面が読むと，SQLite の補助のファイルが残る．そのあとの記録係の起動が，ふつうに通る
    [Fact]
    public void OpenReadOnly_ThenTheWriterOpensAgain_DatabaseIsIntact()
    {
        var dir = Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "x.db");

        // 記録係が行を 1 つ足して，閉じる
        using (var writer = PlayLedgerDatabase.Open(path))
        {
            Exec(writer, "INSERT INTO settings(key,value,updated_utc_ms) VALUES('k','v',0)");
        }

        // 記録係が止まっている間に，画面が読む
        using (var reader = PlayLedgerDatabase.OpenReadOnly(path)!)
        {
            Assert.Equal(1L, Scalar(reader, "SELECT count(*) FROM settings"));
        }

        // 記録係が，もう一度起動する
        using (var writer = PlayLedgerDatabase.Open(path))
        {
            Assert.Equal("ok", (string)ScalarObj(writer, "PRAGMA integrity_check"));
            Assert.Equal(1L, Scalar(writer, "SELECT count(*) FROM settings"));
        }

        Directory.Delete(dir, recursive: true);
    }

    // 画面は，誤って書こうとしても書けない
    [Fact]
    public void OpenReadOnly_Write_Throws()
    {
        using var t = TestDb.Create();
        t.Db.Dispose();
        using var db = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        Assert.Throws<SqliteException>(() => Exec(db, "INSERT INTO settings(key,value,updated_utc_ms) VALUES('k','v',0)"));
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
