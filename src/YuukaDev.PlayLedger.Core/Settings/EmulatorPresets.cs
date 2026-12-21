namespace YuukaDev.PlayLedger.Core.Settings;

/// <summary>
/// 最初から用意してあるエミュレータの種類．
/// パターンはユーザーが報告したタイトルの形式から作ってある．
/// </summary>
public static class EmulatorPresets
{
    /// <summary>用意してある種類の一覧．</summary>
    public static IReadOnlyList<EmulatorKind> All { get; } =
    [
        // 例: "DeSmuME 0.9.13 x64 | ゲーム名"
        new("desmume", "DeSmuME", "DS", @"^DeSmuME[^|]*\|\s*(?<title>.+?)\s*$"),

        // 例: "Dolphin 2503 | JIT64 DC | OpenGL | HLE | ゲーム名 (RMCJ01)"（ゲームは別ウィンドウ）
        new("dolphin", "Dolphin", "Wii・GC", @"^Dolphin\b.*\|\s*(?<title>[^|]+?)\s*[（(](?<id>[A-Z0-9]{6})[)）]\s*$"),

        // 例: "ゲーム名"（未読み込みのときは "PCSX2 v2.7.361"）
        new("pcsx2-qt", "PCSX2（Qt 版）", "PS2", @"^(?!PCSX2\b)(?<title>.+?)\s*$"),

        // 例: "PPSSPP v1.17.1 - ULJM05500 : ゲーム名"
        new("ppsspp", "PPSSPP", "PSP", @"^PPSSPP.*? - (?<id>[A-Z]{4}\d{5})\s*:\s*(?<title>.+?)\s*$"),

        // 例: "ROM のファイル名 - VisualBoyAdvance-M 2.0.0"
        new("vbam", "VisualBoyAdvance-M", "GBA", @"^(?<title>.+?) - VisualBoyAdvance-M\b.*$"),

        // 例: "FPS: 30.00 | OpenGL | 0.0.4 | ゲーム名 (BCJS30014)"（ゲームは別ウィンドウ）
        new("rpcs3", "RPCS3", "PS3", @"\|\s*(?<title>[^|]+?)\s*[\[（(](?<id>[A-Z]{4}\d{5})[\]）)]\s*$"),
    ];
}
