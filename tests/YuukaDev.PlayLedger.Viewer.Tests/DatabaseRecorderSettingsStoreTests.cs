using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Core.Storage;
using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class DatabaseRecorderSettingsStoreTests
{
    /// <summary>前もって入れておく設定の更新時刻．いまの時刻（<see cref="TimeProvider.System"/>）とは違う値にして，書き直されたかを見分けられるようにする．</summary>
    private static readonly DateTimeOffset SavedAt = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>保存した結果．</summary>
    private static readonly UpdateResult UpdateSaved = new(SaveOutcome.Saved, EditRejection.None);

    /// <summary>開けない・書けないので，保存できなかった結果．</summary>
    private static readonly UpdateResult UpdateFailed = new(SaveOutcome.Failed, EditRejection.None);

    /// <summary>
    /// 設定の表の中身（キー，値，更新時刻）を，キーの順に読む．
    /// 新しい版のデータベースは <see cref="SettingsRepository"/> では開けないので，接続を直接開いて SQL で読む．
    /// </summary>
    private static List<(string Key, string Value, long UpdatedUtcMs)> ReadSettings(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT key, value, updated_utc_ms FROM settings ORDER BY key";
        using var reader = command.ExecuteReader();
        var rows = new List<(string, string, long)>();
        while (reader.Read())
        {
            rows.Add((reader.GetString(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return rows;
    }

    /// <summary>データベースを作って，記録の設定を保存しておく（更新時刻は <see cref="SavedAt"/>）．</summary>
    private static void Seed(string path, RecorderSettings settings)
    {
        using var db = PlayLedgerDatabase.Open(path);
        new SettingsRepository(db).SaveRecorderSettings(settings, SavedAt);
    }

    /// <summary>データベースの版を，このプログラムの扱える版より新しくする（新しい版のプログラムが作ったファイルの真似）．</summary>
    private static void MarkAsNewerVersion(string path)
    {
        using var db = PlayLedgerDatabase.Open(path);
        using var command = db.Connection.CreateCommand();
        command.CommandText = "PRAGMA user_version=99";
        command.ExecuteNonQuery();
    }

    /// <summary>監視フォルダを足す変更．</summary>
    private static Func<RecorderSettings, EditResult> AddWatchFolder(string folder) =>
        current => RecorderSettingsEditor.AddWatchFolder(current, folder);

    /// <summary>入口を作る．<paramref name="validate"/> を渡さなければ，本物の確かめ（実際のフォルダとファイルを見る）になる．</summary>
    private static DatabaseRecorderSettingsStore Store(
        string path,
        List<string> logs,
        Func<RecorderSettings, IReadOnlyList<SettingsWarning>>? validate = null,
        TimeProvider? time = null) =>
        new(path, time ?? TimeProvider.System, logs.Add, validate);

    // まだないデータベースを読むと，既定の設定が返る．読むだけでは，ファイルもフォルダも作らない
    // （フォルダも作らないことを見るため，まだないフォルダの中を指す）
    [Fact]
    public void Read_NoDatabase_IsTheDefaultAndCreatesNothing()
    {
        using var folder = new TempFolder();
        var path = folder.File("not-yet\\playledger.db");

        var loaded = Assert.IsType<RecorderSettingsRead.Loaded>(Store(path, []).Read());

        Assert.Equal(RecorderSettings.Default, loaded.Settings);
        Assert.Equal(6, loaded.Settings.ExcludedExePatterns.Count);
        Assert.Empty(loaded.Warnings);
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Path));
    }

    // 保存してある設定を読むと，その設定と，確かめた注意が返る．確かめる関数は，読んだ設定を受け取る
    [Fact]
    public void Read_SavedSettings_ReturnsThemWithWarnings()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        Seed(path, RecorderSettings.Default with { WatchFolders = [@"D:\Games"] });
        var warning = new SettingsWarning(SettingsWarningKind.WatchFolderNotFound, @"D:\Games");
        var validated = new List<RecorderSettings>();

        var loaded = Assert.IsType<RecorderSettingsRead.Loaded>(Store(
            path,
            [],
            validate: settings =>
            {
                validated.Add(settings);
                return [warning];
            }).Read());

        Assert.Equal([@"D:\Games"], loaded.Settings.WatchFolders);
        Assert.Equal([warning], loaded.Warnings);
        Assert.Equal(loaded.Settings, Assert.Single(validated));
    }

    // 注意づくり（フォルダやファイルがあるかの確認）は，データベースを閉じたあとに行う．
    // 確認の間，ファイルを握らない（ネットワークの場所の確認で時間がかかっても，記録係や，ファイルの差し替えを邪魔しない）
    [Fact]
    public void Read_BuildsTheWarningsAfterClosingTheDatabase()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        Seed(path, RecorderSettings.Default with { WatchFolders = [@"D:\Games"] });
        var wasClosed = false;

        var loaded = Store(
            path,
            [],
            validate: _ =>
            {
                // データベースを握っていれば，ここで開けずに例外になる．
                using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                wasClosed = exclusive.CanWrite;
                return [];
            }).Read();

        Assert.IsType<RecorderSettingsRead.Loaded>(loaded);
        Assert.True(wasClosed);
    }

    // 新しい版のプログラムが作ったデータベースは読まずに Failed を返し，理由をログに 1 行残す
    [Fact]
    public void Read_NewerSchemaVersion_IsFailedAndLogs()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        PlayLedgerDatabase.Open(path).Dispose();
        MarkAsNewerVersion(path);
        var logs = new List<string>();

        Assert.IsType<RecorderSettingsRead.Failed>(Store(path, logs).Read());

        Assert.StartsWith($"error recorder settings: {nameof(DatabaseVersionMismatchException)}: ", Assert.Single(logs));
    }

    // データベースではないファイル（壊れている）: 落ちずに Failed を返し，理由をログに 1 行残す
    [Fact]
    public void Read_NotADatabase_IsFailedAndLogs()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        File.WriteAllText(path, new string('x', 4096));
        var logs = new List<string>();

        Assert.IsType<RecorderSettingsRead.Failed>(Store(path, logs).Read());

        Assert.StartsWith("error recorder settings: ", Assert.Single(logs));
    }

    // まだないデータベース（--database で新しい場所を指したとき，記録係を動かす前）でも，保存できる．そこに作る
    [Fact]
    public void TryUpdate_NoDatabaseYet_CreatesItAndSaves()
    {
        using var folder = new TempFolder();
        var path = folder.File("new.db");
        var store = Store(path, [], validate: _ => []);

        Assert.Equal(UpdateSaved, store.TryUpdate(AddWatchFolder(@"D:\Games")));

        Assert.True(File.Exists(path));
        var loaded = Assert.IsType<RecorderSettingsRead.Loaded>(store.Read());
        Assert.Equal([@"D:\Games"], loaded.Settings.WatchFolders);
    }

    // まだないデータベースに，当たらない変更（空の入力，既定の設定にもうあるものを足す）をしても，理由を返すだけで，ファイルもフォルダも作らない
    // （フォルダも作らないことを見るため，まだないフォルダの中を指す）
    [Fact]
    public void TryUpdate_NoDatabaseRejectedEdit_CreatesNothing()
    {
        using var folder = new TempFolder();
        var path = folder.File("not-yet\\playledger.db");
        var logs = new List<string>();
        var store = Store(path, logs);

        Assert.Equal(new UpdateResult(SaveOutcome.NotSaved, EditRejection.Empty), store.TryUpdate(AddWatchFolder("")));
        Assert.Equal(
            new UpdateResult(SaveOutcome.NotSaved, EditRejection.AlreadyExists),
            store.TryUpdate(current => RecorderSettingsEditor.AddExcludedExePattern(current, "unins*.exe")));

        Assert.False(File.Exists(path));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Path));
        Assert.Empty(logs);
    }

    // まだないデータベースで，変更を当てる関数が例外を投げたときも，そのまま外へ出し，ファイルもフォルダも作らない
    [Fact]
    public void TryUpdate_NoDatabaseEditThrows_IsRethrownAndCreatesNothing()
    {
        using var folder = new TempFolder();
        var path = folder.File("not-yet\\playledger.db");
        var logs = new List<string>();
        var thrown = new InvalidOperationException("変更を当てる関数の誤り");

        var caught = Assert.Throws<InvalidOperationException>(() => Store(path, logs).TryUpdate(_ => throw thrown));

        Assert.Same(thrown, caught);
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Path));
        Assert.Empty(logs);
    }

    // 変更を当てると，保存して，設定の版が 1 つだけ進む（記録係が読み直す合図）．更新時刻は，渡した時計の時刻
    [Fact]
    public void TryUpdate_Applied_BumpsTheRevisionOnce()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        Seed(path, RecorderSettings.Default with { WatchFolders = [@"D:\Games"] });
        long before;
        using (var db = PlayLedgerDatabase.Open(path))
        {
            before = new SettingsRepository(db).GetRevision();
        }

        var logs = new List<string>();
        var clock = new FakeTimeProvider(TestData.Now);

        Assert.Equal(UpdateSaved, Store(path, logs, time: clock).TryUpdate(AddWatchFolder(@"E:\Other")));

        using var check = PlayLedgerDatabase.Open(path);
        var settings = new SettingsRepository(check);
        Assert.Equal(before + 1, settings.GetRevision());
        Assert.Equal([@"D:\Games", @"E:\Other"], settings.LoadRecorderSettings().WatchFolders);
        var rows = ReadSettings(path).ToDictionary(row => row.Key);
        Assert.Equal(TestData.Now.ToUnixTimeMilliseconds(), rows["recorder"].UpdatedUtcMs);
        Assert.Equal(TestData.Now.ToUnixTimeMilliseconds(), rows["revision"].UpdatedUtcMs);
        Assert.Empty(logs);
    }

    // 変更を当てなかった（同じフォルダをもう一度足す）ときは，何も保存せず，理由を返す．版も，recorder の行の更新時刻も，前のまま
    [Fact]
    public void TryUpdate_Rejected_SavesNothing()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        Seed(path, RecorderSettings.Default with { WatchFolders = [@"D:\Games"] });
        var before = ReadSettings(path);
        Assert.Equal(["recorder", "revision"], before.Select(row => row.Key));
        var logs = new List<string>();

        var result = Store(path, logs).TryUpdate(AddWatchFolder(@"D:\Games"));

        Assert.Equal(new UpdateResult(SaveOutcome.NotSaved, EditRejection.AlreadyExists), result);
        Assert.Equal(before, ReadSettings(path));
        Assert.Empty(logs);
    }

    // 入口を作ったあとで，別の接続（手での取り込みなど）が設定を保存しても，その変更を消さない．
    // 画面が前に読んだ内容ではなく，保存するときに読んだ内容へ，変更を当てる
    [Fact]
    public void TryUpdate_AnotherConnectionSavedJustBefore_KeepsThatChange()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        var store = Store(path, []);

        // 画面にない設定（自作の種類）と，エミュレータを，別の接続が保存する．
        using (var db = PlayLedgerDatabase.Open(path))
        {
            new SettingsRepository(db).ImportRecorderSettings(
                """
                {
                  "CustomEmulatorKinds": [{ "Id": "mine", "DisplayName": "Mine", "Platform": "Mine", "TitlePattern": "^(?<title>.+) - Mine$" }],
                  "Emulators": [{ "ExePath": "E:\\Emu\\mine.exe", "KindId": "mine" }]
                }
                """,
                SavedAt);
        }

        Assert.Equal(UpdateSaved, store.TryUpdate(AddWatchFolder(@"D:\Games")));

        using var check = PlayLedgerDatabase.Open(path);
        var saved = new SettingsRepository(check).LoadRecorderSettings();
        Assert.Equal([@"D:\Games"], saved.WatchFolders);
        Assert.Equal([new EmulatorRegistration(@"E:\Emu\mine.exe", "mine")], saved.Emulators);
        Assert.Equal("mine", Assert.Single(saved.CustomEmulatorKinds).Id);
    }

    // ほかの接続が書き込みを握ったままのとき（記録係が書いている最中）: 待っても書けなければ Failed．理由をログに 1 行残す．約 5 秒かかる（待ちの上限）
    [Fact]
    public void TryUpdate_LockedByAnotherWriter_IsFailedAndLogs()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        PlayLedgerDatabase.Open(path).Dispose();
        using var other = new SqliteConnection($"Data Source={path};Pooling=False");
        other.Open();
        using (var begin = other.CreateCommand())
        {
            begin.CommandText = "BEGIN IMMEDIATE";
            begin.ExecuteNonQuery();
        }

        var logs = new List<string>();

        Assert.Equal(UpdateFailed, Store(path, logs).TryUpdate(AddWatchFolder(@"D:\Games")));

        Assert.StartsWith("error recorder settings: ", Assert.Single(logs));
    }

    // 新しい版のプログラムが作ったデータベース: 書かずに Failed を返す．保存してあった設定の表は，全部の行（キー，値，更新時刻）が前のまま残る
    [Fact]
    public void TryUpdate_NewerSchemaVersion_IsFailedAndLeavesTheSettings()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        Seed(path, RecorderSettings.Default with { WatchFolders = [@"D:\Games"] });
        MarkAsNewerVersion(path);
        var before = ReadSettings(path);
        Assert.Equal(["recorder", "revision"], before.Select(row => row.Key));
        var logs = new List<string>();

        Assert.Equal(UpdateFailed, Store(path, logs).TryUpdate(AddWatchFolder(@"E:\Other")));

        Assert.StartsWith("error recorder settings: ", Assert.Single(logs));
        Assert.Equal(before, ReadSettings(path));
    }

    // 保存のあと，ファイルを握り続けない（握っていると，記録係の入れ替えや，ファイルの差し替えができない）
    [Fact]
    public void TryUpdate_AfterReturning_DoesNotKeepTheFileOpen()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");

        Assert.Equal(UpdateSaved, Store(path, []).TryUpdate(AddWatchFolder(@"D:\Games")));

        using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    // ファイルの場所として使えない書き方（--database で，使えない文字の入った場所を指したとき）: 例外を外へ出さずに Failed を返し，理由をログに 1 行残す
    [Theory]
    [InlineData("a|b.db")]
    [InlineData("bad|folder\\playledger.db")]
    public void TryUpdate_PathCannotBeAFile_IsFailed(string name)
    {
        using var folder = new TempFolder();
        var logs = new List<string>();

        Assert.Equal(UpdateFailed, Store(folder.File(name), logs).TryUpdate(AddWatchFolder(@"D:\Games")));

        Assert.StartsWith("error recorder settings: ", Assert.Single(logs));
    }

    // TryUpdate は，注意を作らない（作ると，書き込みを握ったまま，フォルダやファイルがあるかを確かめて，記録係の書き込みを待たせる）
    [Fact]
    public void TryUpdate_Applied_DoesNotBuildWarnings()
    {
        using var folder = new TempFolder();
        var validated = 0;
        var store = Store(
            folder.File("playledger.db"),
            [],
            validate: _ =>
            {
                validated++;
                return [];
            });

        Assert.Equal(UpdateSaved, store.TryUpdate(AddWatchFolder(@"D:\Games")));

        Assert.Equal(0, validated);
    }

    // 変更を当てる関数が例外を投げたときは，どの型でも，保存できなかったことにして隠さず，そのまま外へ出す（プログラムの誤りを隠さない）．
    // 開けない・書けない場合の例外（受ける 4 つの型）も，ここでは，データベースの側の失敗ではなく，変更を当てる関数の誤りなので，同じ．
    // 何も保存されず（版も進まない），ログに「保存できなかった」の行は出ず，ファイルも握り続けない
    [Theory]
    [InlineData(nameof(FormatException))]
    [InlineData(nameof(InvalidOperationException))]
    [InlineData(nameof(IOException))]
    [InlineData(nameof(UnauthorizedAccessException))]
    [InlineData(nameof(SqliteException))]
    public void TryUpdate_EditThrows_IsRethrownAndSavesNothing(string exceptionName)
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        Seed(path, RecorderSettings.Default with { WatchFolders = [@"D:\Games"] });
        var before = ReadSettings(path);
        var logs = new List<string>();
        Exception thrown = exceptionName switch
        {
            nameof(FormatException) => new FormatException("変更を当てる関数の誤り"),
            nameof(InvalidOperationException) => new InvalidOperationException("変更を当てる関数の誤り"),
            nameof(IOException) => new IOException("変更を当てる関数の誤り"),
            nameof(UnauthorizedAccessException) => new UnauthorizedAccessException("変更を当てる関数の誤り"),
            _ => new SqliteException("変更を当てる関数の誤り", 5),
        };

        var caught = Assert.Throws(thrown.GetType(), () => Store(path, logs).TryUpdate(_ => throw thrown));

        Assert.Same(thrown, caught);
        Assert.Empty(logs);
        Assert.Equal(before, ReadSettings(path));
        using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }
}
