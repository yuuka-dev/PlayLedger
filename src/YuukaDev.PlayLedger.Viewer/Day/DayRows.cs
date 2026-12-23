namespace YuukaDev.PlayLedger.Viewer.Day;

/// <summary>日の画面の，帯の表の 1 行（ゲーム 1 本ぶん）．画面にそのまま出す文字と，帯の位置を持つ．</summary>
/// <param name="Name">ゲームの名前．</param>
/// <param name="Tag">名前の横に出す札（Steam，エミュレータの機種）．出さないときは null．</param>
/// <param name="IsRunning">記録中か．</param>
/// <param name="SeriesIndex">帯の色の番号（0 以上 <see cref="ViewerDefaults.SeriesCount"/> 未満）．行の順に回す．</param>
/// <param name="TimeText">その日に遊んだ時間（「2:40」）．</param>
/// <param name="ShareText">その日の合計に対する割合（「64%」）．</param>
/// <param name="Segments">帯．その日の中の位置と，マウスを載せたときの文言．</param>
public sealed record DayGameRowViewModel(
    string Name, string? Tag, bool IsRunning, int SeriesIndex, string TimeText, string ShareText, IReadOnlyList<TimelineSegment> Segments);

/// <summary>日の画面の，セッションの表の 1 行．画面にそのまま出す文字を持つ．</summary>
/// <param name="Name">ゲームの名前．</param>
/// <param name="StartText">開始の時刻（「12:05:40」）．見ている日と別の日なら，日付がつく．</param>
/// <param name="EndText">終了の時刻．記録中は「→ いま」，確認が途切れていれば「→ 最後に確認 …」．</param>
/// <param name="TimeText">その日に入る長さ（「1:29:22」）．</param>
/// <param name="IsStalled">開いたままで，確認が途切れているか．</param>
public sealed record DaySessionRowViewModel(string Name, string StartText, string EndText, string TimeText, bool IsStalled);
