namespace YuukaDev.PlayLedger.Core.Settings;

/// <summary>JSON で書いた記録の設定を取り込んだ結果．</summary>
/// <param name="Settings">保存した設定．</param>
/// <param name="Skipped">
/// 書きかけで使えず，読み飛ばした項目（保存した設定には入っていない）．
/// 何も書いていない項目（null，空）は含めない．
/// </param>
public sealed record RecorderSettingsImport(RecorderSettings Settings, IReadOnlyList<SettingsWarning> Skipped);
