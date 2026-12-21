namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>
/// ここのタイトルは，ユーザーが 2026-12-22 に報告した「形式」から組み立てた見本で，実物ではない．
/// 実物を採取したら差し替える（issue #2）．
/// </summary>
public class EmulatorTitleParserTests
{
    private static EmulatorKind K(string id) => EmulatorPresets.All.Single(k => k.Id == id);

    [Theory]
    [InlineData("desmume", "DeSmuME 0.9.13 x64 | ポケットモンスター ハートゴールド", "ポケットモンスター ハートゴールド", null)]
    [InlineData("dolphin", "Dolphin 2503 | JIT64 DC | OpenGL | HLE | マリオカートWii (RMCJ01)", "マリオカートWii", "RMCJ01")]
    [InlineData("dolphin", "Dolphin 2503 | JIT64 DC | OpenGL | HLE | マリオカートWii（RMCJ01）", "マリオカートWii", "RMCJ01")]
    [InlineData("pcsx2-qt", "ラチェット&クランク", "ラチェット&クランク", null)]
    [InlineData("ppsspp", "PPSSPP v1.17.1 - ULJM05500 : モンスターハンターポータブル 2nd G", "モンスターハンターポータブル 2nd G", "ULJM05500")]
    [InlineData("vbam", "POKEMON_EMER_BPEJ01.gba - VisualBoyAdvance-M 2.0.0", "POKEMON_EMER_BPEJ01.gba", null)]
    [InlineData("rpcs3", "FPS: 30.00 | OpenGL | 0.0.4 | ラチェット＆クランク (BCJS30014)", "ラチェット＆クランク", "BCJS30014")]
    [InlineData("rpcs3", "FPS: 59.94 | OpenGL | 0.0.4 | Ratchet & Clank Trilogy [NPEA00386]", "Ratchet & Clank Trilogy", "NPEA00386")]
    public void Preset_ParsesReportedFormat(string kind, string windowTitle, string title, string? id)
        => Assert.Equal(new ParsedTitle(title, id), EmulatorTitleParser.Parse(K(kind), [windowTitle]));

    // ゲームを読み込んでいないとき
    [Theory]
    [InlineData("desmume", "DeSmuME 0.9.13 x64")]
    [InlineData("dolphin", "Dolphin 2503")]
    [InlineData("pcsx2-qt", "PCSX2 v2.7.361")]
    [InlineData("ppsspp", "PPSSPP v1.17.1")]
    [InlineData("vbam", "VisualBoyAdvance-M 2.0.0")]
    [InlineData("rpcs3", "RPCS3 0.0.4")]
    public void Preset_IdleTitle_ReturnsNull(string kind, string windowTitle)
        => Assert.Null(EmulatorTitleParser.Parse(K(kind), [windowTitle]));

    // Dolphin と RPCS3 はゲームが別ウィンドウ
    [Fact]
    public void Parse_ChecksAllWindows_NotOnlyTheFirst()
    {
        Assert.Equal("RMCJ01", EmulatorTitleParser.Parse(K("dolphin"), ["Dolphin 2503", "", "Dolphin 2503 | JIT64 DC | OpenGL | HLE | マリオカートWii (RMCJ01)"])!.Id);
    }

    // Review Focus 4
    [Fact]
    public void GameNameContainingParentheses_KeepsThem()
    {
        Assert.Equal(
            new ParsedTitle("ゼルダの伝説 (風のタクト)", "GZLJ01"),
            EmulatorTitleParser.Parse(K("dolphin"), ["Dolphin 2503 | JIT64 DC | OpenGL | HLE | ゼルダの伝説 (風のタクト) (GZLJ01)"]));
    }

    // Review Focus 4
    [Fact]
    public void GameNameContainingPipe_DesmumeKeepsEverythingAfterFirstPipe()
    {
        Assert.Equal("A | B", EmulatorTitleParser.Parse(K("desmume"), ["DeSmuME 0.9.13 x64 | A | B"])!.Title);
    }

    // Review Focus 4
    [Fact]
    public void EmptyOrWhitespaceTitles_ReturnNull()
    {
        Assert.Null(EmulatorTitleParser.Parse(K("pcsx2-qt"), ["", "   "]));
    }

    // Review Focus 4
    [Fact]
    public void CustomKind_InvalidRegex_ReturnsNullInsteadOfThrowing()
    {
        Assert.Null(EmulatorTitleParser.Parse(new("x", "X", "X", "(?<title>"), ["anything"]));
    }

    // Review Focus 4
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void CustomKind_MissingPattern_ReturnsNullInsteadOfThrowing(string? pattern)
    {
        Assert.Null(EmulatorTitleParser.Parse(new("x", "X", "X", pattern!), ["anything"]));
    }

    // Review Focus 4
    [Fact]
    public void CustomKind_WithoutTitleGroup_ReturnsNull()
    {
        Assert.Null(EmulatorTitleParser.Parse(new("x", "X", "X", "^.+$"), ["anything"]));
    }

    // Review Focus 4: 終わらない正規表現でも記録係を止めない
    [Fact]
    public void CustomKind_CatastrophicRegex_TimesOutAndReturnsNull()
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(EmulatorTitleParser.Parse(new("x", "X", "X", "^(?<title>(a+)+)$"), [new string('a', 40) + "!"]));
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(5), $"時間がかかりすぎ: {started.Elapsed}");
    }

    [Fact]
    public void CustomKind_ValidPattern_Works()
    {
        Assert.Equal(new ParsedTitle("Super Mario Bros.", null), EmulatorTitleParser.Parse(new("fceux", "FCEUX", "FC", "^FCEUX.*: (?<title>.+)$"), ["FCEUX 2.6.6: Super Mario Bros."]));
    }
}
