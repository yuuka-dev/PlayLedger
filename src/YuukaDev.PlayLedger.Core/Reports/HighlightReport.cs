using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>連続した日．</summary>
/// <param name="Days">日数．</param>
/// <param name="First">始まりの日．</param>
/// <param name="Last">終わりの日．</param>
public sealed record Streak(int Days, DateOnly First, DateOnly Last);

/// <summary>年間ハイライトの表の 1 行．Game は，統合先をたどったあとのゲーム．</summary>
/// <param name="Game">ゲーム．</param>
/// <param name="Time">期間の中の時間．</param>
/// <param name="SharePercent">合計に対する割合（整数の %）．</param>
/// <param name="Launches">期間の中で始まったセッションの数．</param>
/// <param name="LongestStreak">このゲームの，いちばん長い連続日数．</param>
/// <param name="IsNew">新しいゲームか．通算では，いつも偽．</param>
/// <param name="SeriesIndex">色の番号（0 から）．色を持たないなら null．</param>
public sealed record HighlightGameRow(
    Game Game, TimeSpan Time, int SharePercent, int Launches, int LongestStreak, bool IsNew, int? SeriesIndex);

/// <summary>棒の区分 1 つ．</summary>
/// <param name="GameIndex"><see cref="HighlightReport.Games"/> の中の位置．null は「その他」．</param>
/// <param name="Time">区分の時間．</param>
/// <param name="SharePercent">その棒の合計に対する割合（整数の %）．1 本の棒の区分を足すと 100．</param>
public sealed record HighlightSegment(int? GameIndex, TimeSpan Time, int SharePercent);

/// <summary>棒 1 本ぶん（年の集計は月，通算は年）．</summary>
/// <param name="First">その月の 1 日（通算は，その年の 1 月 1 日）．</param>
/// <param name="IsFuture">まだ来ていないか（First が，今日より先）．</param>
/// <param name="Total">棒の合計の時間．</param>
/// <param name="TopGameIndex">その月の 1 位（<see cref="HighlightReport.Games"/> の中の位置）．時間が 0 なら null．</param>
/// <param name="Segments">区分．下から積む順．時間が 0 なら空．</param>
public sealed record HighlightBucket(
    DateOnly First, bool IsFuture, TimeSpan Total, int? TopGameIndex, IReadOnlyList<HighlightSegment> Segments);

/// <summary>年間ハイライトの集計．</summary>
/// <param name="Year">集計した年．通算は null．</param>
/// <param name="Today">今日．</param>
/// <param name="FirstRecordedDay">記録のいちばん古い日．記録が 1 つもなければ null．</param>
/// <param name="Total">期間の合計の時間（今日まで）．</param>
/// <param name="NewGames">新しいゲームの数．通算は null．</param>
/// <param name="Launches">期間の中（今日まで）で始まったセッションの数．</param>
/// <param name="LongestStreak">いちばん長い連続．0 日なら null．</param>
/// <param name="StreakGames">いちばん長い連続の間に遊んだゲーム（Games の中の位置）．その間の時間の多い順．</param>
/// <param name="Games">時間が 0 より大きいゲーム．順位の順．</param>
/// <param name="Buckets">棒．早い順．年の集計は 12 本．通算は，日の列に出てくる年の数．</param>
public sealed record HighlightReport(
    int? Year, DateOnly Today, DateOnly? FirstRecordedDay, TimeSpan Total, int? NewGames, int Launches,
    Streak? LongestStreak, IReadOnlyList<int> StreakGames,
    IReadOnlyList<HighlightGameRow> Games, IReadOnlyList<HighlightBucket> Buckets);
