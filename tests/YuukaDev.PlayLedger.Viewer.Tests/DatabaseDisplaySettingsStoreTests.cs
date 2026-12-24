using System.IO;
using Microsoft.Data.Sqlite;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Storage;
using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class DatabaseDisplaySettingsStoreTests
{
    /// <summary>前もって入れておく設定の更新時刻．いまの時刻（<see cref="TimeProvider.System"/>）とは違う値にして，書き直されたかを見分けられるようにする．</summary>
    private static readonly DateTimeOffset SavedAt = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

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

    // 言語を保存すると，データベースに入り，設定の版が進む（記録係が読み直す）
    [Fact]
    public void TrySaveLanguage_SavesAndBumpsTheRevision()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        long before;
        using (var db = PlayLedgerDatabase.Open(path))
        {
            before = new SettingsRepository(db).GetRevision();
        }

        Assert.True(new DatabaseDisplaySettingsStore(path, TimeProvider.System, _ => { }).TrySaveLanguage(Languages.Menhera));

        using var check = PlayLedgerDatabase.Open(path);
        Assert.Equal(Languages.Menhera, new SettingsRepository(check).GetLanguage());
        Assert.Equal(before + 1, new SettingsRepository(check).GetRevision());
    }

    // まだないデータベース（--database で新しい場所を指したとき，記録係を動かす前）でも，保存できる．そこに作る
    [Fact]
    public void TrySaveTheme_NoDatabaseYet_CreatesItAndSaves()
    {
        using var folder = new TempFolder();
        var path = folder.File("new.db");

        Assert.True(new DatabaseDisplaySettingsStore(path, TimeProvider.System, _ => { }).TrySaveTheme("white"));

        using var check = PlayLedgerDatabase.Open(path);
        Assert.Equal("white", new SettingsRepository(check).GetTheme());
    }

    // 保存のあと，ファイルを握り続けない（握っていると，記録係の入れ替えや，ファイルの差し替えができない）
    [Fact]
    public void TrySave_AfterReturning_DoesNotKeepTheFileOpen()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        Assert.True(new DatabaseDisplaySettingsStore(path, TimeProvider.System, _ => { }).TrySaveTheme("jirai"));

        using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    // 開けない場所（ファイルのはずの所がフォルダ）: 落ちずに false を返し，理由をログに残す
    [Fact]
    public void TrySave_CannotOpen_ReturnsFalseAndLogs()
    {
        using var folder = new TempFolder();
        var path = folder.File("is-a-folder");
        Directory.CreateDirectory(path);
        var logs = new List<string>();
        var store = new DatabaseDisplaySettingsStore(path, TimeProvider.System, logs.Add);

        Assert.False(store.TrySaveLanguage(Languages.English));
        Assert.False(store.TrySaveTheme("white"));
        Assert.Equal(2, logs.Count);
        Assert.All(logs, line => Assert.StartsWith("error ", line));
    }

    // ファイルの場所として使えない書き方（--database で，使えない文字の入った場所を指したとき）: 落ちずに false を返し，理由をログに残す
    [Theory]
    [InlineData("a|b.db")]
    [InlineData("a<b>.db")]
    [InlineData("a?b.db")]
    [InlineData("a*b.db")]
    [InlineData("a\"b.db")]
    [InlineData("bad|folder\\playledger.db")]
    public void TrySave_PathCannotBeAFile_ReturnsFalseAndLogs(string name)
    {
        using var folder = new TempFolder();

        AssertCannotSave(folder.File(name));
    }

    // 指した場所の途中が，フォルダではなくファイル: 落ちずに false を返し，理由をログに残す
    [Fact]
    public void TrySave_ParentIsAFile_ReturnsFalseAndLogs()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("not-a-folder"), string.Empty);

        AssertCannotSave(folder.File("not-a-folder\\playledger.db"));
    }

    // ドライブの根を指した（フォルダの部分がない場所）: 落ちずに false を返し，理由をログに残す
    [Fact]
    public void TrySave_PathIsADriveRoot_ReturnsFalseAndLogs()
    {
        using var folder = new TempFolder();

        AssertCannotSave(Path.GetPathRoot(folder.Path)!);
    }

    // 長すぎる場所: 落ちずに false を返し，理由をログに残す
    [Fact]
    public void TrySave_PathIsTooLong_ReturnsFalseAndLogs()
    {
        using var folder = new TempFolder();

        AssertCannotSave(folder.File(new string('a', 40000) + ".db"));
    }

    /// <summary>その場所には保存できない（言語もテーマも）．例外を外へ出さずに false を返し，1 回ごとに，理由をログに 1 行残す．</summary>
    private static void AssertCannotSave(string path)
    {
        var logs = new List<string>();
        var store = new DatabaseDisplaySettingsStore(path, TimeProvider.System, logs.Add);

        Assert.False(store.TrySaveLanguage(Languages.English));
        Assert.False(store.TrySaveTheme("white"));
        Assert.Equal(2, logs.Count);
        Assert.All(logs, line => Assert.StartsWith("error ", line));
    }

    // 新しい版のプログラムが作ったデータベース: 書かずに false を返す．保存してあった設定（言語，テーマ，設定の版）は，前のまま残る
    [Fact]
    public void TrySave_NewerSchemaVersion_ReturnsFalseAndLeavesTheSettings()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        using (var db = PlayLedgerDatabase.Open(path))
        {
            var settings = new SettingsRepository(db);
            settings.SetLanguage(Languages.English, SavedAt);
            settings.SetTheme("jirai", SavedAt);
            using var command = db.Connection.CreateCommand();
            command.CommandText = "PRAGMA user_version=99";
            command.ExecuteNonQuery();
        }

        var before = ReadSettings(path);
        Assert.Equal(["revision", "ui.language", "ui.theme"], before.Select(row => row.Key));

        var logs = new List<string>();
        Assert.False(new DatabaseDisplaySettingsStore(path, TimeProvider.System, logs.Add).TrySaveTheme("white"));
        Assert.Single(logs);

        Assert.Equal(before, ReadSettings(path));
    }

    // ほかの接続が書き込みを握ったままのとき（記録係が書いている最中）: 待っても書けなければ false．約 5 秒かかる（待ちの上限）
    [Fact]
    public void TrySave_LockedByAnotherWriter_ReturnsFalseAndLogs()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        PlayLedgerDatabase.Open(path).Dispose();
        using var other = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False");
        other.Open();
        using (var begin = other.CreateCommand())
        {
            begin.CommandText = "BEGIN IMMEDIATE";
            begin.ExecuteNonQuery();
        }

        var logs = new List<string>();
        Assert.False(new DatabaseDisplaySettingsStore(path, TimeProvider.System, logs.Add).TrySaveTheme("white"));
        Assert.Single(logs);
    }
}
