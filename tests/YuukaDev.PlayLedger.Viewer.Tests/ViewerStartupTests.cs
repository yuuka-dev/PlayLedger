using System.IO;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class ViewerStartupTests
{
    // データベースがまだないときは日本語にする．言語を読むためだけに，ファイルを作らない
    [Fact]
    public void LoadText_NoDatabase_IsJapaneseAndCreatesNothing()
    {
        using var folder = new TempFolder();
        var logs = new List<string>();
        Assert.Equal(Languages.Japanese, ViewerStartup.LoadText(folder.File("playledger.db"), logs.Add).LanguageId);
        Assert.False(File.Exists(folder.File("playledger.db")));
        Assert.Empty(logs);
    }

    // データベースに設定してある言語を使う
    [Fact]
    public void LoadText_LanguageSetInTheDatabase_IsThatLanguage()
    {
        using var folder = new TempFolder();
        using (var db = PlayLedgerDatabase.Open(folder.File("playledger.db")))
        {
            new SettingsRepository(db).SetLanguage(Languages.English, DateTimeOffset.UnixEpoch);
        }

        Assert.Equal(Languages.English, ViewerStartup.LoadText(folder.File("playledger.db"), _ => { }).LanguageId);
    }

    // 言語を読んだあと，データベースのファイルを握り続けない（握っていると，記録係の入れ替えや，ファイルの差し替えができない）
    [Fact]
    public void LoadText_AfterReturning_DoesNotKeepTheFileOpen()
    {
        using var folder = new TempFolder();
        using (var db = PlayLedgerDatabase.Open(folder.File("playledger.db")))
        {
            new SettingsRepository(db).SetLanguage(Languages.English, DateTimeOffset.UnixEpoch);
        }

        ViewerStartup.LoadText(folder.File("playledger.db"), _ => { });
        File.Delete(folder.File("playledger.db"));   // 握っていれば，ここで例外になる

        Assert.False(File.Exists(folder.File("playledger.db")));
    }

    // 読めないデータベースでも起動は続ける（日本語で出し，ログに残す）
    [Fact]
    public void LoadText_UnreadableDatabase_IsJapaneseAndLogsIt()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("playledger.db"), new string('x', 4096));
        var logs = new List<string>();
        Assert.Equal(Languages.Japanese, ViewerStartup.LoadText(folder.File("playledger.db"), logs.Add).LanguageId);
        Assert.StartsWith("error language:", Assert.Single(logs));
    }

    // 言語を読めなかったときのログにも，例外の型と内容を残す（日の画面の読み元と同じ書き方）
    [Fact]
    public void LoadText_UnreadableDatabase_LogsTheExceptionTypeAndMessage()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("playledger.db"), new string('x', 4096));
        var logs = new List<string>();

        ViewerStartup.LoadText(folder.File("playledger.db"), logs.Add);

        Assert.StartsWith("error language: SqliteException: ", Assert.Single(logs));
    }

    // 版の違うデータベースでも起動は続ける（日本語で出し，ログに残す）．英語を設定してあるので，日本語になるのは読めなかったから
    [Fact]
    public void LoadText_OtherSchemaVersion_IsJapaneseAndLogsIt()
    {
        using var folder = new TempFolder();
        using (var db = PlayLedgerDatabase.Open(folder.File("playledger.db")))
        {
            new SettingsRepository(db).SetLanguage(Languages.English, DateTimeOffset.UnixEpoch);
            using var command = db.Connection.CreateCommand();
            command.CommandText = "PRAGMA user_version=2";
            command.ExecuteNonQuery();
        }

        var logs = new List<string>();
        Assert.Equal(Languages.Japanese, ViewerStartup.LoadText(folder.File("playledger.db"), logs.Add).LanguageId);
        Assert.StartsWith("error language:", Assert.Single(logs));
    }
}
