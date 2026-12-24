namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>言語とテーマを，その場で効かせる役（設計書 5.7）．効かせると，枠の中の画面は作り直される．</summary>
public interface IAppearanceSwitcher
{
    /// <summary>いま効いている言語の ID．</summary>
    string LanguageId { get; }

    /// <summary>いま効いているテーマの ID．</summary>
    string ThemeId { get; }

    /// <summary>言語を替えて，枠の中の画面を作り直す．UI のスレッドで呼ぶ．</summary>
    /// <param name="languageId">効かせる言語の ID．</param>
    void ApplyLanguage(string languageId);

    /// <summary>テーマを替えて，枠の中の画面を作り直す．UI のスレッドで呼ぶ．</summary>
    /// <param name="themeId">効かせるテーマの ID．</param>
    void ApplyTheme(string themeId);
}
