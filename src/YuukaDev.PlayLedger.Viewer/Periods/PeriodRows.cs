namespace YuukaDev.PlayLedger.Viewer.Periods;

/// <summary>週・月の画面の，表の 1 行（ゲーム 1 本ぶん）．画面にそのまま出す文字と，色の番号を持つ．</summary>
/// <param name="Name">ゲームの名前．</param>
/// <param name="Tag">名前の横に出す札（Steam，エミュレータの機種）．出さないときは null．</param>
/// <param name="SeriesIndex">色の番号（0 から）．色を持たない（図で「その他」にまとめる）なら null．</param>
/// <param name="TimeText">期間の中で遊んだ時間（「3:30」）．</param>
/// <param name="ShareText">期間の合計に対する割合（「78%」）．</param>
/// <param name="LaunchesText">期間の中で起動した回数（「2 回」）．</param>
/// <param name="DaysPlayedText">遊んだ日の数（「1 日」）．</param>
public sealed record PeriodGameRowViewModel(
    string Name, string? Tag, int? SeriesIndex, string TimeText, string ShareText, string LaunchesText, string DaysPlayedText);

/// <summary>週・月の画面の，凡例の 1 つ．</summary>
/// <param name="SeriesIndex">色の番号（0 から）．null は「その他」の色．</param>
/// <param name="Name">ゲームの名前．「その他」は，その文言．</param>
public sealed record PeriodLegendItem(int? SeriesIndex, string Name);
