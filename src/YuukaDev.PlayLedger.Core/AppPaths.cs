namespace YuukaDev.PlayLedger.Core;

/// <summary>データの置き場所．すべて <c>%LOCALAPPDATA%\PlayLedger</c> の下に置く．</summary>
public static class AppPaths
{
    /// <summary>データを置くフォルダ．</summary>
    public static string DataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PlayLedger");

    /// <summary>データベースのファイル．</summary>
    public static string DatabasePath { get; } = Path.Combine(DataDirectory, "playledger.db");

    /// <summary>ログを置くフォルダ．</summary>
    public static string LogDirectory { get; } = Path.Combine(DataDirectory, "logs");

    /// <summary>「ユーザーが記録を止めた」ことを残す印のファイル（中身は，止めたときのログオン時刻）．</summary>
    public static string StopMarkerPath { get; } = Path.Combine(DataDirectory, "stop-marker.txt");

    /// <summary>出発ロックの止める役の，状態のファイル．</summary>
    public static string LockStatePath { get; } = Path.Combine(DataDirectory, "lock-state.json");

    /// <summary>出発ロックの止める役への依頼を置くファイル．</summary>
    public static string LockRequestPath { get; } = Path.Combine(DataDirectory, "lock-request.json");

    /// <summary>画面の宣言（「今日は出発する」）を置くファイル．非常口と終了の依頼とは，別にする．</summary>
    public static string LockDeclarePath { get; } = Path.Combine(DataDirectory, "lock-declare.json");
}
