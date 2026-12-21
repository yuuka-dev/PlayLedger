namespace YuukaDev.PlayLedger.Core.Settings;

/// <summary>ユーザーが設定で登録したエミュレータ 1 つ．</summary>
/// <param name="ExePath">エミュレータの exe の場所．</param>
/// <param name="KindId">種類の ID（<see cref="EmulatorKind.Id"/>）．</param>
public sealed record EmulatorRegistration(string ExePath, string KindId);
