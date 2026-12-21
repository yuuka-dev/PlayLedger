namespace YuukaDev.PlayLedger.Core.Settings;

/// <summary>記録係が「何をゲームとして記録するか」を決めるための設定．</summary>
/// <param name="WatchFolders">監視フォルダ．この下にある exe をゲームとして記録する．</param>
/// <param name="ExcludedFolders">記録しないフォルダ．</param>
/// <param name="ExcludedExePatterns">記録しない exe のファイル名のパターン（<c>*</c> と <c>?</c> が使える）．</param>
/// <param name="Emulators">登録したエミュレータ．</param>
/// <param name="CustomEmulatorKinds">ユーザーが足したエミュレータの種類．</param>
public sealed record RecorderSettings(
    IReadOnlyList<string> WatchFolders,
    IReadOnlyList<string> ExcludedFolders,
    IReadOnlyList<string> ExcludedExePatterns,
    IReadOnlyList<EmulatorRegistration> Emulators,
    IReadOnlyList<EmulatorKind> CustomEmulatorKinds)
{
    /// <summary>何も設定していないときの値．</summary>
    public static RecorderSettings Default { get; } = new(
        WatchFolders: [],
        ExcludedFolders: [],
        ExcludedExePatterns: ["unins*.exe", "*Updater*.exe", "UnityCrashHandler*.exe", "CrashReport*.exe", "DolphinTool.exe", "DSPTool.exe"],
        Emulators: [],
        CustomEmulatorKinds: []);

    /// <summary>種類の ID からエミュレータの種類を探す．用意してある種類が，同じ ID の自作の種類より優先される．</summary>
    public EmulatorKind? FindKind(string kindId) =>
        EmulatorPresets.All.FirstOrDefault(k => string.Equals(k.Id, kindId, StringComparison.OrdinalIgnoreCase))
        ?? CustomEmulatorKinds.FirstOrDefault(k => string.Equals(k.Id, kindId, StringComparison.OrdinalIgnoreCase));
}
