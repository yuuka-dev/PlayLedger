using System.Windows.Media;
using YuukaDev.PlayLedger.Viewer.Themes;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class ThemeLoaderTests
{
    // 画面が参照する名前がすべてあり，値が設計書のとおり
    [Theory]
    [InlineData("PlaneBrush", "#FF0D0D0D")]
    [InlineData("SurfaceBrush", "#FF1A1A19")]
    [InlineData("NavBackgroundBrush", "#FF141413")]
    [InlineData("NavSelectedBrush", "#FF2A2A28")]
    [InlineData("InkBrush", "#FFF0EFEC")]
    [InlineData("Ink2Brush", "#FFC3C2B7")]
    [InlineData("MutedBrush", "#FF898781")]
    [InlineData("GridBrush", "#FF2C2C2A")]
    [InlineData("AxisBrush", "#FF383835")]
    [InlineData("Series1Brush", "#FF3987E5")]
    [InlineData("Series2Brush", "#FFD95926")]
    [InlineData("Series3Brush", "#FF199E70")]
    [InlineData("Series4Brush", "#FFC98500")]
    [InlineData("Series5Brush", "#FFD55181")]
    [InlineData("Series6Brush", "#FF008300")]
    [InlineData("Series7Brush", "#FF9085E9")]
    [InlineData("OtherBrush", "#FF5A5955")]
    public void Load_Dark_HasTheBrushWithTheDesignColor(string key, string color) =>
        Sta.Run(() => Assert.Equal(color, ((SolidColorBrush)ThemeLoader.Load(ThemeLoader.Dark)[key]).Color.ToString()));
}
