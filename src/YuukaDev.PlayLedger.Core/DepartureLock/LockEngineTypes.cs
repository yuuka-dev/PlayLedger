using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>1 周期ぶんの，決定の入力．</summary>
/// <param name="NowUtc">いまの時刻．</param>
/// <param name="Alive">一覧にあった全部のプロセス．一覧を取らなかった周期は null．</param>
/// <param name="Targets">一覧のうちの，ゲームのプロセスの扱い．<paramref name="Alive"/> と同じ周期にだけ入る．</param>
/// <param name="FullySuspended">調べた中で，全スレッドが止まっていたもの．調べなかった周期は null．</param>
/// <param name="ExclusiveFullscreen">前面が排他の全画面か．</param>
/// <param name="SuspendPaused">PC の終了の合図のあと，止めない間か．true の周期は，Suspend を 1 つも出さない．</param>
/// <param name="Commands">この周期の命令．</param>
public sealed record LockInput(
    DateTimeOffset NowUtc,
    IReadOnlySet<ProcessIdentity>? Alive,
    IReadOnlyList<LockTarget>? Targets,
    IReadOnlySet<ProcessIdentity>? FullySuspended,
    bool ExclusiveFullscreen,
    bool SuspendPaused,
    IReadOnlyList<LockCommand> Commands);

/// <summary>利用者や Windows からの命令．</summary>
public abstract record LockCommand
{
    private LockCommand()
    {
    }

    /// <summary>「1 分以内にセーブして終了する」．</summary>
    public sealed record Minute : LockCommand;

    /// <summary>「再開する」．</summary>
    public sealed record ResumeGame(GameKey Group) : LockCommand;

    /// <summary>非常口: 曜日の回を外して，持ち主のいなくなった分を戻す．宣言の回の相手は，戻さない．</summary>
    public sealed record Release(string RequestId) : LockCommand;

    /// <summary>故障のときの戻し道: 止めたものを全部戻す．回は変えない．</summary>
    public sealed record ResumeAll(string RequestId) : LockCommand;

    /// <summary>「出発ロックを使う」を切った．</summary>
    public sealed record Quit(string RequestId) : LockCommand;

    /// <summary>宣言: 「今日は出発する」．宣言の回を作る．受け付けるかはエンジンが決め，結果を状態に残す．</summary>
    /// <param name="RequestId">宣言の ID．</param>
    /// <param name="DepartureUtc">出発の時刻．</param>
    public sealed record Declare(string RequestId, DateTimeOffset DepartureUtc) : LockCommand;

    /// <summary>PC の終了・サインアウト．</summary>
    public sealed record SessionEnding : LockCommand;
}

/// <summary>呼ぶ側が，プロセスに行う操作．</summary>
/// <param name="Process">相手のプロセス．</param>
/// <param name="Group">ゲームの組の鍵．</param>
/// <param name="DisplayName">ゲームの名前．</param>
public abstract record LockOperation(ProcessIdentity Process, GameKey Group, string DisplayName)
{
    /// <summary>一時停止する．</summary>
    public sealed record Suspend(ProcessIdentity Process, GameKey Group, string DisplayName)
        : LockOperation(Process, Group, DisplayName);

    /// <summary>一時停止を <paramref name="Count"/> 回分戻す．</summary>
    public sealed record Resume(ProcessIdentity Process, GameKey Group, string DisplayName, int Count)
        : LockOperation(Process, Group, DisplayName);

    /// <summary>終了させる．</summary>
    public sealed record Terminate(ProcessIdentity Process, GameKey Group, string DisplayName)
        : LockOperation(Process, Group, DisplayName);
}

/// <summary>操作と，その結果．</summary>
public sealed record OperationResult(LockOperation Operation, OperationOutcome Outcome);

/// <summary>利用者への知らせ．</summary>
public abstract record LockNotice
{
    private LockNotice()
    {
    }

    /// <summary>出発の前の知らせ．</summary>
    /// <param name="Final">最後の知らせか．</param>
    /// <param name="MinutesLeft">出発までの分．</param>
    /// <param name="StartUtc">出発の時刻（曜日の回は，始まりと同じ）．</param>
    /// <param name="SoundOnly">音だけにする（排他の全画面の最中）．</param>
    /// <param name="GamesStop">false: 宣言の回の知らせ（「ゲームが止まります」を添えない）．</param>
    public sealed record Departure(
        bool Final, int MinutesLeft, DateTimeOffset StartUtc, bool SoundOnly, bool GamesStop = true) : LockNotice;

    /// <summary>ロックの間に起動したゲームを終了させた．</summary>
    /// <param name="GameName">ゲームの名前．</param>
    /// <param name="EndUtc">そのゲームを止める回のうち，いちばん遅い終わり．</param>
    /// <param name="SelectedOnly">止める回が，宣言の回だけか（選んだゲームだから終了させた）．</param>
    public sealed record Terminated(string GameName, DateTimeOffset EndUtc, bool SelectedOnly = false) : LockNotice;

    /// <summary>この回は触らない，と決めた（印がある，印を調べられない，止められない）．</summary>
    public sealed record Skipped(string GameName, HandsOffReason Reason) : LockNotice;

    /// <summary>ほかのアプリも，このゲームを止めている．</summary>
    public sealed record OtherHolder(string GameName) : LockNotice;

    /// <summary>排他の全画面で止められない間の音．</summary>
    public sealed record Beep : LockNotice;
}

/// <summary>ダイアログの形．</summary>
public enum DialogMode
{
    /// <summary>出さない．</summary>
    None,

    /// <summary>ロック中．</summary>
    Locked,

    /// <summary>「1 分」の最中．</summary>
    MinuteGrace,

    /// <summary>ロックは終わった．止めたゲームを戻せる．</summary>
    Ended,
}

/// <summary>ダイアログに出すゲーム．</summary>
/// <param name="Group">ゲームの組の鍵．</param>
/// <param name="DisplayName">ゲームの名前．</param>
/// <param name="CanResume">いま「再開する」で戻せる（持ち主の回がない）．</param>
public sealed record StoppedGame(GameKey Group, string DisplayName, bool CanResume = false);

/// <summary>ダイアログの見出し．</summary>
public enum DialogHeading
{
    /// <summary>出発の時刻で止めている．</summary>
    Departure,

    /// <summary>出すゲームを持つ回が，宣言の回だけ．</summary>
    Declared,
}

/// <summary>排他の全画面で，止めるのを待っている具合．</summary>
public enum FullscreenWait
{
    /// <summary>待っていない．</summary>
    None,

    /// <summary>外れるのを待っている．</summary>
    Waiting,

    /// <summary>待っても外れず，止められないでいる．</summary>
    Blocked,
}

/// <summary>画面に出すものの元になる，いまの様子．</summary>
/// <param name="Mode">ダイアログの形．</param>
/// <param name="Games">止めたゲームと，排他の全画面で止めるのを待っているゲーム．</param>
/// <param name="RoundEndUtc">出すゲームを持つ回のうち，いちばん遅い終わり．持つ回がなければ null．</param>
/// <param name="MinuteUsesLeft">
/// 「1 分」で戻せる行（持ち主の全部に残りがある行）の持ち主のうち，残りがいちばん少ない回の残り．戻せる行がなければ 0．
/// </param>
/// <param name="CanUseMinute">いま「1 分」を使えるか．</param>
/// <param name="MinuteEndsUtc">「1 分」の終わり．最中でなければ null．</param>
/// <param name="Fullscreen">排他の全画面で止めるのを待っている具合．</param>
/// <param name="Heading">見出し．</param>
public sealed record LockView(
    DialogMode Mode,
    IReadOnlyList<StoppedGame> Games,
    DateTimeOffset? RoundEndUtc,
    int MinuteUsesLeft,
    bool CanUseMinute,
    DateTimeOffset? MinuteEndsUtc,
    FullscreenWait Fullscreen,
    DialogHeading Heading = DialogHeading.Departure);

/// <summary>決定．</summary>
/// <param name="State">新しい状態．</param>
/// <param name="Operations">呼ぶ側が行う操作．</param>
/// <param name="Notices">出す知らせ．</param>
/// <param name="View">いまの様子．</param>
/// <param name="Exit">止める役を終わらせるか．</param>
public sealed record LockDecision(
    LockState State,
    IReadOnlyList<LockOperation> Operations,
    IReadOnlyList<LockNotice> Notices,
    LockView View,
    bool Exit);
