using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.Detection;

/// <summary>いま動いているゲーム 1 本．</summary>
/// <param name="Key">同じゲームかどうかを決める鍵．</param>
/// <param name="DisplayName">初めて記録するときに付ける名前．</param>
/// <param name="Platform">エミュレータの機種．それ以外は null．</param>
/// <param name="ProcessStartUtc">プロセスが始まった時刻（複数あれば最も早いもの）．</param>
/// <param name="StartsWithProcess">
/// プロセスの開始がゲームの開始とみなせるか．
/// エミュレータは，起動してからゲームを読み込むまで間があるので偽．
/// </param>
public sealed record ActiveGame(GameKey Key, string DisplayName, string? Platform, DateTimeOffset ProcessStartUtc, bool StartsWithProcess);
