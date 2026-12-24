namespace YuukaDev.PlayLedger.Viewer.Day;

/// <summary>日の画面を作り直すときに，引き継ぐ値．</summary>
/// <param name="Date">見ている日．</param>
/// <param name="IsFollowingToday">今日を追いかけているか．</param>
public sealed record DayViewState(DateOnly Date, bool IsFollowingToday);
