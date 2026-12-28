using YuukaDev.PlayLedger.Viewer.Periods;

namespace YuukaDev.PlayLedger.Viewer.Highlights;

/// <summary>年間ハイライトの画面の，表の 1 行（ゲーム 1 本ぶん）．画面にそのまま出す文字と，色の番号を持つ．</summary>
/// <param name="Name">ゲームの名前．</param>
/// <param name="Tag">名前の横に出す札（Steam，エミュレータの機種）．出さないときは null．</param>
/// <param name="IsNew">「新しいゲーム」の札を出すか．</param>
/// <param name="HasChip">色の印を出すか（色を持つゲームだけ）．</param>
/// <param name="SeriesIndex">色の番号（0 から）．色を持たないなら null．</param>
/// <param name="TimeText">期間の中で遊んだ時間（「132:00」）．</param>
/// <param name="ShareText">期間の合計に対する割合（「16%」）．</param>
/// <param name="LaunchesText">期間の中で起動した回数（「95 回」）．</param>
/// <param name="StreakText">このゲームの，いちばん長い連続日数（「9 日」）．</param>
public sealed record HighlightGameRowViewModel(
    string Name, string? Tag, bool IsNew, bool HasChip, int? SeriesIndex,
    string TimeText, string ShareText, string LaunchesText, string StreakText);

/// <summary>最長連続の枠．</summary>
/// <param name="TitleText">「最長連続 23 日」．</param>
/// <param name="RangeText">「2026-03-02（月）〜 2026-03-24（火）」．</param>
/// <param name="GamesText">「この期間に遊んだゲーム 5 本」．</param>
/// <param name="Games">その間に遊んだゲーム（色の番号と名前）．色を持たないゲームは，「その他」の色．</param>
public sealed record HighlightStreakViewModel(string TitleText, string RangeText, string GamesText, IReadOnlyList<PeriodLegendItem> Games);
