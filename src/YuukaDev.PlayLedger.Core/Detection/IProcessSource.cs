namespace YuukaDev.PlayLedger.Core.Detection;

/// <summary>動いているプロセスの一覧の取得元．</summary>
public interface IProcessSource
{
    /// <summary>いま動いているプロセスを返す．exe の場所を取れないプロセスは含めない．</summary>
    IReadOnlyList<ProcessInfo> Snapshot();
}
