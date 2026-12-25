using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>プロセスを特定する鍵．PID は使い回されるので，作成の時刻と組にする．</summary>
public readonly record struct ProcessIdentity(int Pid, DateTimeOffset StartUtc);

/// <summary>台帳に書いた，止める・戻すの段階．</summary>
public enum LedgerStage
{
    /// <summary>止める前．</summary>
    BeforeSuspend,

    /// <summary>止めた．</summary>
    Suspended,

    /// <summary>「1 分」の最中．</summary>
    MinuteGrace,

    /// <summary>戻す前．</summary>
    BeforeResume,
}

/// <summary>台帳の 1 件．自分が止めたプロセスの記録．</summary>
/// <param name="Process">止めたプロセス．</param>
/// <param name="ExePath">exe の場所．</param>
/// <param name="Group">ゲームの組の鍵．</param>
/// <param name="DisplayName">ゲームの名前．</param>
/// <param name="SuspendCount">自分が止めて，まだ戻していない回数．</param>
/// <param name="Stage">段階．</param>
public sealed record LedgerEntry(
    ProcessIdentity Process, string ExePath, GameKey Group, string DisplayName, int SuspendCount, LedgerStage Stage);

/// <summary>ある回で，組を触らないことにした理由．</summary>
public enum HandsOffReason
{
    /// <summary>アンチチートの印がある．</summary>
    AntiCheat,

    /// <summary>アンチチートの印を調べられなかった．</summary>
    ScanFailed,

    /// <summary>プロセスを開けない・止められない．</summary>
    OpenFailed,
}

/// <summary>この回は触らない組．</summary>
public sealed record HandsOffGroup(GameKey Group, HandsOffReason Reason);

/// <summary>エミュレータのプロセスを，この回で触るかどうかを決めた結果．</summary>
/// <param name="Process">エミュレータのプロセス．</param>
/// <param name="Exempt">触らない（AI 用の印がある）．</param>
public sealed record EmulatorDecision(ProcessIdentity Process, bool Exempt);

/// <summary>戻したあとに，ほかのアプリも止めていないかを確かめる予定．</summary>
public sealed record ResumeCheck(ProcessIdentity Process, string DisplayName, DateTimeOffset CheckAtUtc);

/// <summary>締め切りを過ぎて確定した回．</summary>
/// <param name="Id">回の ID．</param>
/// <param name="LocalDate">設定のタイムゾーンでの日付．</param>
/// <param name="StartUtc">始まり．</param>
/// <param name="EndUtc">終わり．</param>
/// <param name="Untouched">確定したときの，触らないゲームの写し．</param>
/// <param name="EmulatorDecisions">エミュレータのプロセスごとの判断．</param>
/// <param name="HandsOff">この回は触らない組．</param>
/// <param name="Dead">終了させた，またはもう終わっていた，と分かったプロセス（一覧に残っていても数えない）．</param>
/// <param name="MinutesUsed">使った「1 分」の回数．</param>
/// <param name="MinuteEndsUtc">「1 分」の終わりの時刻．使っていなければ null．</param>
/// <param name="BlockedSinceUtc">排他の全画面で止められないでいる，始まりの時刻．</param>
/// <param name="LastBeepUtc">止められないでいる間に，最後に音を鳴らした時刻．</param>
/// <param name="NoticesShown">出した知らせ（"30"，"10"）．</param>
/// <param name="Released">非常口で外した．</param>
public sealed record ConfirmedRound(
    string Id,
    DateOnly LocalDate,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    UntouchedSet Untouched,
    IReadOnlyList<EmulatorDecision> EmulatorDecisions,
    IReadOnlyList<HandsOffGroup> HandsOff,
    IReadOnlyList<ProcessIdentity> Dead,
    int MinutesUsed,
    DateTimeOffset? MinuteEndsUtc,
    DateTimeOffset? BlockedSinceUtc,
    DateTimeOffset? LastBeepUtc,
    IReadOnlyList<string> NoticesShown,
    bool Released);

/// <summary>止める役の状態．ファイルに保存して，落ちても引き継ぐ．</summary>
/// <param name="Rounds">確定した回．</param>
/// <param name="Ledger">台帳．</param>
/// <param name="LedgerUnreadable">台帳を読めなかった．</param>
/// <param name="LastGoodSettings">最後に正しく読めた設定．</param>
/// <param name="LastGoodUntouched">最後に正しく読めた，触らないゲームの集合．</param>
/// <param name="ResumeChecks">戻したあとの確かめの予定．</param>
/// <param name="HandledRequests">取り込んだ依頼の ID．</param>
/// <param name="HeartbeatUtc">最後に生きていた時刻．</param>
public sealed record LockState(
    IReadOnlyList<ConfirmedRound> Rounds,
    IReadOnlyList<LedgerEntry> Ledger,
    bool LedgerUnreadable,
    LockSettings? LastGoodSettings,
    UntouchedSet LastGoodUntouched,
    IReadOnlyList<ResumeCheck> ResumeChecks,
    IReadOnlyList<string> HandledRequests,
    DateTimeOffset HeartbeatUtc)
{
    /// <summary>何もない状態．</summary>
    public static LockState Empty { get; } = new([], [], false, null, UntouchedSet.Empty, [], [], DateTimeOffset.MinValue);
}
