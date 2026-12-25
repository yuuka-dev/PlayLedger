using System.IO.Enumeration;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>アンチチートの印になる，ファイルやフォルダの名前．</summary>
public static class AntiCheatMarks
{
    /// <summary>根のフォルダから何階層目まで調べるか（直下が 1 階層目）．</summary>
    public const int MaxDepth = 3;

    /// <summary>印の名前．</summary>
    public static IReadOnlyList<string> Patterns { get; } =
    [
        "EasyAntiCheat*",
        "BattlEye*",
        "GameGuard*",
        "xigncode*",
        "mhyprot*",
        "ACE-*",
        "AntiCheatExpert*",
        "vgc*",
        "nProtect*",
    ];

    /// <summary>名前が印に当たるか．名前の頭から照らし，大文字小文字は区別しない．</summary>
    public static bool Matches(string fileOrFolderName) =>
        Patterns.Any(pattern => FileSystemName.MatchesSimpleExpression(pattern, fileOrFolderName, ignoreCase: true));
}
