using YuukaDev.PlayLedger.Core.Reports;

namespace YuukaDev.PlayLedger.Viewer.Periods;

/// <summary>週・月の画面を作り直すときに，次の画面へ渡す状態．</summary>
/// <param name="Unit">期間の単位．</param>
/// <param name="Anchor">基準の日．この日を含む期間を見ている．</param>
/// <param name="IsFollowingToday">今日を追いかけているか．</param>
public sealed record PeriodViewState(PeriodUnit Unit, DateOnly Anchor, bool IsFollowingToday);
