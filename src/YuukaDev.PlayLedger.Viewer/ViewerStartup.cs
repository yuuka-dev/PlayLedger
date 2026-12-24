using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Storage;
using YuukaDev.PlayLedger.Viewer.Themes;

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
        catch (Exception e) when (ReadFailure.Is(e))
        {
            // 読めなくても起動は続ける．日本語で出し，読めなかったことをログに残す．
            log($"error language: {ReadFailure.Describe(e)}");
            return Localizer.Load(Languages.Japanese);
        }
    }

    /// <summary>
    /// データベースの設定からテーマを読む．データベースがない・読めない・知らない値のときはダーク（読めなかったときはログに残す）．
    /// ファイルは作らず，データベースの値も書き換えない（知らない値は，そのまま残す）．
    /// </summary>
    /// <param name="databasePath">データベースの場所．</param>
    /// <param name="log">ログに 1 行書く関数．</param>
    public static ThemeInfo LoadTheme(string databasePath, Action<string> log)
    {
        try
        {
            // 読み取り専用で開く．テーマを読むためだけに，ファイルやスキーマは作らない（まだなければ，テーマの設定もない）．
            using var db = PlayLedgerDatabase.OpenReadOnly(databasePath);
            return ThemeLoader.Find(db is null ? null : new SettingsRepository(db).GetTheme());
        }
        catch (Exception e) when (ReadFailure.Is(e))
        {
            // 読めなくても起動は続ける．ダークで出し，読めなかったことをログに残す．
            log($"error theme: {ReadFailure.Describe(e)}");
            return ThemeLoader.Find(null);
        }
    }
}
