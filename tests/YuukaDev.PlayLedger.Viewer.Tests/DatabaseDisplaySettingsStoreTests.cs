using System.IO;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Storage;
using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class DatabaseDisplaySettingsStoreTests
{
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

    // 新しい版のプログラムが作ったデータベース: 書かずに false を返す
    [Fact]
    public void TrySave_NewerSchemaVersion_ReturnsFalseAndLeavesTheSettings()
    {
        using var folder = new TempFolder();
        var path = folder.File("playledger.db");
        using (var db = PlayLedgerDatabase.Open(path))
        {
            using var command = db.Connection.CreateCommand();
            command.CommandText = "PRAGMA user_version=99";
            command.ExecuteNonQuery();
        }

        var logs = new List<string>();
        Assert.False(new DatabaseDisplaySettingsStore(path, TimeProvider.System, logs.Add).TrySaveTheme("white"));
        Assert.Single(logs);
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
