namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 表示の設定（言語，テーマ）を保存する入口．同期の処理で，ほかの接続が書き込み中だと，約 5 秒戻らないことがある．
/// 時間がかかることがあるので，UI のスレッドから呼ばない（別のスレッドで呼ぶ．代役に差し替えるときも同じ）．
/// </summary>
public interface IDisplaySettingsStore
{
    /// <summary>表示言語を保存する．保存できたら true．できなければ false（理由はログに残す）．</summary>
    /// <param name="languageId">表示言語の ID．</param>
    bool TrySaveLanguage(string languageId);

    /// <summary>テーマを保存する．保存できたら true．できなければ false（理由はログに残す）．</summary>
    /// <param name="themeId">テーマの ID．</param>
    bool TrySaveTheme(string themeId);
}
