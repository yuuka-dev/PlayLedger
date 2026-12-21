namespace YuukaDev.PlayLedger.Core.Games;

/// <summary>記録の対象になるゲーム 1 本．</summary>
/// <param name="Id">データベースの ID．</param>
/// <param name="Key">同じゲームかどうかを決める鍵．</param>
/// <param name="DisplayName">画面に出す名前．ユーザーが付け替えられる．</param>
/// <param name="Platform">エミュレータの機種（PS2 など）．それ以外は null．</param>
/// <param name="Ignored">今後は記録しない．</param>
/// <param name="MergedIntoId">別のゲームに統合したときの統合先．</param>
/// <param name="CoverPath">カバー画像の場所．</param>
public sealed record Game(long Id, GameKey Key, string DisplayName, string? Platform, bool Ignored, long? MergedIntoId, string? CoverPath);
