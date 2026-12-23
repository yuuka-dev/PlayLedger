namespace YuukaDev.PlayLedger.Viewer.Day;

/// <summary>帯 1 本の位置（その日の中の 0〜1）と，マウスを載せたときの文言．</summary>
/// <param name="Start">帯の始まりの位置．その日の 0:00 が 0，次の日の 0:00 が 1．</param>
/// <param name="End">帯の終わりの位置．</param>
/// <param name="ToolTip">マウスを載せたときに出す文言（「名前 開始〜終了（長さ）」）．</param>
public sealed record TimelineSegment(double Start, double End, string ToolTip);
