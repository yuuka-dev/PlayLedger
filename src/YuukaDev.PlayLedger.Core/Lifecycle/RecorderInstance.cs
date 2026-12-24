namespace YuukaDev.PlayLedger.Core.Lifecycle;

/// <summary>記録係が，多重起動を防ぐために持つ印．画面は，この印があるかで，記録係が動いているかを見る．</summary>
public static class RecorderInstance
{
    /// <summary>印（名前つきの Mutex）の名前．同じログオンの中で 1 つ．</summary>
    public const string MutexName = @"Local\YuukaDev.PlayLedger.Recorder";
}
