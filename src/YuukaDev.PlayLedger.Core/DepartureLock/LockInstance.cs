namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>止める役（出発ロックの常駐）の，多重起動の印と，自動起動のタスクと，ログの名前．</summary>
public static class LockInstance
{
    /// <summary>多重起動を防ぐ印（名前つきの Mutex）の名前．同じログオンの中で 1 つ．</summary>
    public const string MutexName = @"Local\YuukaDev.PlayLedger.Lock";

    /// <summary>自動起動のタスクの名前．</summary>
    public const string TaskName = "PlayLedger Lock";

    /// <summary>自動起動のタスクの説明．</summary>
    public const string TaskDescription = "PlayLedger の出発ロックを起動する．落ちても 1 分以内に戻す．";

    /// <summary>ログの名前（ファイル名の頭）．</summary>
    public const string LogName = "lock";
}
