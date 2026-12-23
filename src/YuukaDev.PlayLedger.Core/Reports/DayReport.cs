using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Sessions;

namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>セッションの状態．Running は記録中，Stalled は開いたままで確認が途切れている．</summary>
public enum SessionState
{
    /// <summary>終わっている．</summary>
    Closed,

    /// <summary>記録中．開いたままで，最後の確認が新しい．</summary>
    Running,

    /// <summary>開いたままで，最後の確認が途切れている（記録係が止まったなど）．</summary>
    Stalled,
}

/// <summary>帯 1 本．時刻は，その日の区間で切ったあとのもの．</summary>
/// <param name="StartUtc">帯の始まり．</param>
/// <param name="EndUtc">帯の終わり．</param>
/// <param name="State">元のセッションの状態．</param>
public sealed record DaySegment(DateTimeOffset StartUtc, DateTimeOffset EndUtc, SessionState State);

/// <summary>帯の表の 1 行．Game は統合先をたどったあとのゲーム．</summary>
/// <param name="Game">統合先をたどったあとのゲーム．</param>
/// <param name="Time">その日に遊んだ時間の合計．</param>
/// <param name="SharePercent">その日の合計に対する割合（整数の %）．全部の行を足すと 100 になる．</param>
/// <param name="IsRunning">記録中のセッションが 1 つでもある．</param>
/// <param name="Segments">帯．その日で切った区間を，始まった順に並べたもの．</param>
public sealed record DayGameRow(Game Game, TimeSpan Time, int SharePercent, bool IsRunning, IReadOnlyList<DaySegment> Segments);

/// <summary>セッションの表の 1 行．Session は保存されているままの値．TimeInDay は，その日に入る長さ．</summary>
/// <param name="Session">保存されているままのセッション．</param>
/// <param name="Game">統合先をたどったあとのゲーム．</param>
/// <param name="State">セッションの状態．</param>
/// <param name="TimeInDay">その日に入る長さ．</param>
public sealed record DaySessionRow(Session Session, Game Game, SessionState State, TimeSpan TimeInDay);

/// <summary>1 日ぶんの集計．</summary>
/// <param name="Range">集計した日の区間．</param>
/// <param name="Total">ゲームごとの時間の合計．同時に動いたゲームは別々に数えるので，実時間を超えることがある．</param>
/// <param name="GamesPlayed">その日に，時間が 0 より大きいゲームの数．</param>
/// <param name="Launches">その日に始まったセッションの数（起動の回数は，始まった日に数える）．</param>
/// <param name="Games">帯の表．時間の多い順．</param>
/// <param name="Sessions">セッションの表．始まった順．</param>
public sealed record DayReport(
    DayRange Range, TimeSpan Total, int GamesPlayed, int Launches,
    IReadOnlyList<DayGameRow> Games, IReadOnlyList<DaySessionRow> Sessions);
