using System.Windows.Media;
using YuukaDev.PlayLedger.Viewer.Themes;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>テーマの，文字と背景のコントラスト（WCAG の比）の目安．テーマを足す・値を変えるたびに確かめる（設計書 6.2，6.3）．</summary>
public sealed class ThemeContrastTests
{
    private static double Channel(byte value)
    {
        var c = value / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static double Luminance(Color color) =>
        (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));

    /// <summary>WCAG のコントラストの比（1〜21）．</summary>
    private static double Contrast(Color a, Color b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    // 計算のしかたの確かめ: 黒と白は 21，同じ色は 1
    [Fact]
    public void Contrast_BlackOnWhiteIs21_AndSameColorIs1()
    {
        Assert.Equal(21.0, Contrast(Colors.Black, Colors.White), precision: 6);
        Assert.Equal(1.0, Contrast(Colors.Gray, Colors.Gray), precision: 6);
    }

    // どのテーマも，設計書 6.2 の目安を満たす
    [Theory]
    [InlineData("InkBrush", "SurfaceBrush", 7.0)]
    [InlineData("InkBrush", "NavBackgroundBrush", 7.0)]
    [InlineData("InkBrush", "InputBackgroundBrush", 7.0)]
    [InlineData("InkBrush", "NavSelectedBrush", 4.5)]
    [InlineData("Ink2Brush", "SurfaceBrush", 4.5)]
    [InlineData("Ink2Brush", "NavBackgroundBrush", 4.5)]
    [InlineData("Ink2Brush", "NavSelectedBrush", 4.5)]
    [InlineData("MutedBrush", "SurfaceBrush", 4.5)]
    [InlineData("MutedBrush", "NavBackgroundBrush", 3.0)]
    [InlineData("AccentBrush", "SurfaceBrush", 3.0)]
    [InlineData("OnAccentBrush", "AccentBrush", 4.5)]
    [InlineData("DangerBrush", "SurfaceBrush", 4.5)]
    public void EveryTheme_MeetsTheContrastGuide(string foreground, string background, double atLeast) => Sta.Run(() =>
    {
        foreach (var theme in ThemeLoader.All)
        {
            var colors = ThemeLoader.Load(theme.ResourceName);
            var ratio = Contrast(((SolidColorBrush)colors[foreground]).Color, ((SolidColorBrush)colors[background]).Color);
            Assert.True(ratio >= atLeast, $"{theme.Id}: {foreground} と {background} の比が {ratio:0.000}（目安 {atLeast}）");
        }
    });
}
