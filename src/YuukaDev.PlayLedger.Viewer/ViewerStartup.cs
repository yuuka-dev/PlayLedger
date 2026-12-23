using System.IO;
using Microsoft.Data.Sqlite;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Viewer;

/// <summary>画面の起動の手順のうち，ウィンドウを使わない部分．</summary>
public static class ViewerStartup
{
    /// <summary>
    /// データベースの設定から表示言語を読む．データベースがない・読めないときは日本語にする（読めなかったときはログに残す）．
    /// </summary>
    /// <param name="databasePath">データベースの場所．</param>
    /// <param name="log">ログに 1 行書く関数．</param>
    public static Localizer LoadText(string databasePath, Action<string> log)
    {
        try
        {
            // 読み取り専用で開く．言語を読むためだけに，ファイルやスキーマは作らない（まだなければ，言語の設定もない）．
            using var db = PlayLedgerDatabase.OpenReadOnly(databasePath);
            return Localizer.Load(db is null ? Languages.Japanese : new SettingsRepository(db).GetLanguage());
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException or DatabaseVersionMismatchException)
        {
            // 読めなくても起動は続ける．日本語で出し，読めなかったことをログに残す．
            log($"error language: {e.Message}");
            return Localizer.Load(Languages.Japanese);
        }
    }
}
