namespace YuukaDev.PlayLedger.Core.Localization;

/// <summary>選べる表示言語．</summary>
public static class Languages
{
    /// <summary>日本語（標準語）．既定．</summary>
    public const string Japanese = "ja";

    /// <summary>関西弁．</summary>
    public const string Kansai = "ja-kansai";

    /// <summary>英語．</summary>
    public const string English = "en";

    /// <summary>淫夢語録．</summary>
    public const string Inmu = "ja-inmu";

    /// <summary>メンヘラ．</summary>
    public const string Menhera = "ja-menhera";

    /// <summary>選べる言語の ID．設定画面に出す順．</summary>
    public static IReadOnlyList<string> All { get; } = [Japanese, Kansai, English, Inmu, Menhera];
}
