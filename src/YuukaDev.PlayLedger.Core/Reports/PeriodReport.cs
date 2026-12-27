using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>期間の順位の 1 行．Game は統合先をたどったあとのゲーム．</summary>
/// <param name="Game">統合先をたどったあとのゲーム．</param>
/// <param name="Time">期間の中で遊んだ時間の合計．</param>
/// <param name="SharePercent">期間の合計に対する割合（整数の %）．全部の行を足すと 100 になる．</param>
/// <param name="Launches">期間の中（今日まで）で始まった，このゲームのセッションの数．</param>
/// <param name="DaysPlayed">このゲームの時間が 0 より大きい日の数．</param>
/// <param name="SeriesIndex">色の番号（0 から）．色を持たない（「その他」にまとめる）なら null．</param>
public sealed record PeriodGameRow(Game Game, TimeSpan Time, int SharePercent, int Launches, int DaysPlayed, int? SeriesIndex);

/// <summary>期間の 1 日ぶん．</summary>
/// <param name="Date">その日．</param>
/// <param name="IsFuture">今日より先の日か．先の日は，Total も Launches も 0．</param>
/// <param name="Total">その日の合計．</param>
/// <param name="Launches">その日に始まったセッションの数．</param>
/// <param name="Times">ゲームごとの，その日の時間．<see cref="PeriodReport.Games"/> と同じ並び，同じ長さ．</param>
public sealed record PeriodDay(DateOnly Date, bool IsFuture, TimeSpan Total, int Launches, IReadOnlyList<TimeSpan> Times);

/// <summary>期間の集計．</summary>
/// <param name="Period">集計した期間．</param>
/// <param name="Today">集計に使った「今日」．これより先の日は，集計に入っていない．</param>
/// <param name="Total">期間の合計．</param>
/// <param name="PerDay">1 日あたり（合計 ÷ 数える日．秒に満たない端は切り捨て）．数える日が 0 なら null．</param>
/// <param name="DaysPlayed">合計が 0 より大きい日の数．</param>
/// <param name="CountedDays">数える日（期間の日のうち，記録のいちばん古い日から，今日まで）の数．</param>
/// <param name="Launches">期間の中（今日まで）で始まったセッションの数．</param>
/// <param name="Games">時間が 0 より大きいゲーム．順位の順．</param>
/// <param name="Days">期間の全部の日（今日より先の日も入る）．早い順．</param>
public sealed record PeriodReport(
    Period Period, DateOnly Today, TimeSpan Total, TimeSpan? PerDay, int DaysPlayed, int CountedDays, int Launches,
    IReadOnlyList<PeriodGameRow> Games, IReadOnlyList<PeriodDay> Days);
