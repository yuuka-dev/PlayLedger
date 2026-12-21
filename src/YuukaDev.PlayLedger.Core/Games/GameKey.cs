namespace YuukaDev.PlayLedger.Core.Games;

/// <summary>
/// 同じゲームかどうかを決める鍵．
/// Steam は appid，フォルダはフォルダ名，エミュレータは「機種|ID またはタイトル」．
/// </summary>
public readonly record struct GameKey(GameKind Kind, string Value);
