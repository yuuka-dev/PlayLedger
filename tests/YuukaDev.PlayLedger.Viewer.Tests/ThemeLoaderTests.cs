using System.Windows.Media;
using YuukaDev.PlayLedger.Viewer.Themes;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class ThemeLoaderTests
{
    /// <summary>設計書 6.1 の色の表．1 行に，名前，Dark，White，MenheraPink，Jirai の順．</summary>
    private const string DesignColors = """
        PlaneBrush           0d0d0d f9f9f7 fbdce9 0b080a
        SurfaceBrush         1a1a19 fcfcfb fff3f8 1b1318
        NavBackgroundBrush   141413 f1f0eb fad1e2 120c10
        NavSelectedBrush     2a2a28 e1e0d9 f5a9c8 4d1f36
        InkBrush             f0efec 0b0b0b 3a1528 ffeaf3
        Ink2Brush            c3c2b7 52514e 6b4157 e3b5ca
        MutedBrush           898781 71706a 8f5f76 a8869a
        GridBrush            2c2c2a e1e0d9 f7d9e6 2e2028
        AxisBrush            383835 c3c2b7 e9aecb 4b3140
        Series1Brush         3987e5 2a78d6 2a78d6 3987e5
        Series2Brush         d95926 eb6834 d95926 d95926
        Series3Brush         199e70 1baf7a 199e70 199e70
        Series4Brush         c98500 eda100 c98500 c98500
        Series5Brush         d55181 e87ba4 d55181 d55181
        Series6Brush         008300 008300 008300 008300
        Series7Brush         9085e9 6250d6 6250d6 9085e9
        OtherBrush           5a5955 b9b8b0 cdb4c0 62525b
        AccentBrush          256abf 256abf d6336c ff5fa2
        OnAccentBrush        ffffff ffffff ffffff 1b1318
        DangerBrush          e66767 c7322f b3261e ff7a7a
        InputBackgroundBrush 121211 ffffff ffffff 120c10
        """;

    private static readonly string[] ResourceNames = ["Dark", "White", "MenheraPink", "Jirai"];

    /// <summary>表を，（テーマのファイルの名前，色の名前，#AARRGGBB）の並びにする．</summary>
    public static TheoryData<string, string, string> DesignColorCases()
    {
        var cases = new TheoryData<string, string, string>();
        foreach (var line in DesignColors.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var cells = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < ResourceNames.Length; i++)
            {
                cases.Add(ResourceNames[i], cells[0], "#FF" + cells[i + 1].ToUpperInvariant());
            }
        }

        return cases;
    }

    // どのテーマにも，画面が引く名前がすべてあり，値が設計書のとおり
    [Theory]
    [MemberData(nameof(DesignColorCases))]
    public void Load_EachTheme_HasTheBrushWithTheDesignColor(string resourceName, string key, string color) =>
        Sta.Run(() => Assert.Equal(color, ((SolidColorBrush)ThemeLoader.Load(resourceName)[key]).Color.ToString()));

    // 選べるテーマは 4 つ．設定に保存する名前と，ファイルの名前と，画面に出す名前のキー
    [Fact]
    public void All_HasTheFourThemesInOrder() =>
        Assert.Equal(
            [
                new ThemeInfo("dark", "Dark", "viewer.theme.dark"),
                new ThemeInfo("white", "White", "viewer.theme.white"),
                new ThemeInfo("menhera-pink", "MenheraPink", "viewer.theme.menhera_pink"),
                new ThemeInfo("jirai", "Jirai", "viewer.theme.jirai"),
            ],
            ThemeLoader.All);

    // 知らない値と，まだ設定していないときは，ダーク
    [Theory]
    [InlineData("white", "white")]
    [InlineData("MENHERA-PINK", "menhera-pink")]
    [InlineData("no-such-theme", "dark")]
    [InlineData("", "dark")]
    [InlineData(null, "dark")]
    public void Find_ReturnsTheThemeOrTheDefault(string? id, string expected) => Assert.Equal(expected, ThemeLoader.Find(id).Id);
}
