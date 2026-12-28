using System.Windows;
using System.Windows.Media;
using YuukaDev.PlayLedger.Viewer.Charts;
using YuukaDev.PlayLedger.Viewer.Themes;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class SeriesChipTests
{
    /// <summary>印の大きさ．</summary>
    private const int ChipSize = 10;

    /// <summary>並べ終えた色の印（ダークのテーマ．ウィンドウは作らない）．</summary>
    private static SeriesChip Arranged(int? seriesIndex)
    {
        var chip = new SeriesChip { SeriesIndex = seriesIndex };
        chip.Resources.MergedDictionaries.Add(ThemeLoader.Load(ThemeLoader.Dark));
        chip.Measure(new Size(ChipSize, ChipSize));
        chip.Arrange(new Rect(0, 0, ChipSize, ChipSize));
        chip.UpdateLayout();
        return chip;
    }

    /// <summary>印の真ん中と，左上の角のピクセル．</summary>
    private static ((int B, int G, int R, int A) Center, (int B, int G, int R, int A) Corner) Pixels(SeriesChip chip)
    {
        var pixels = StackedBarTests.Render(chip, ChipSize, ChipSize);
        return (StackedBarTests.PixelAt(pixels, ChipSize, 5, 5), StackedBarTests.PixelAt(pixels, ChipSize, 0, 0));
    }

    // 色の番号は，0 から 6 が系列の色．7 以上は，はじめに戻る（負の値も）．番号がないものは「その他」
    [Theory]
    [InlineData(0, "Series1Brush")]
    [InlineData(2, "Series3Brush")]
    [InlineData(6, "Series7Brush")]
    [InlineData(7, "Series1Brush")]
    [InlineData(-1, "Series7Brush")]
    [InlineData(null, "OtherBrush")]
    public void KeyOf_SeriesIndex_ReturnsTheThemeName(int? seriesIndex, string expected) =>
        Assert.Equal(expected, SeriesBrushes.KeyOf(seriesIndex));

    // 印は 10×10
    [Fact]
    public void Measure_Is10By10() => Sta.Run(() =>
    {
        var chip = new SeriesChip();

        chip.Measure(new Size(100, 100));

        Assert.Equal(new Size(ChipSize, ChipSize), chip.DesiredSize);
    });

    // 大きい入れ物に引き伸ばして置いても，10×10 のまま，真ん中に置く（入れ物いっぱいに塗らない）
    [Fact]
    public void Arrange_InALargerSlot_Stays10By10() => Sta.Run(() =>
    {
        var chip = new SeriesChip();
        chip.Measure(new Size(40, 30));

        chip.Arrange(new Rect(0, 0, 40, 30));

        Assert.Equal(new Size(ChipSize, ChipSize), new Size(chip.ActualWidth, chip.ActualHeight));
        Assert.Equal(new Vector(15, 10), VisualTreeHelper.GetOffset(chip));
    });

    // 番号の系列の色で塗る．角は丸い（角丸 2）
    [Fact]
    public void Render_PaintsTheSeriesColor() => Sta.Run(() =>
    {
        var (center, corner) = Pixels(Arranged(2));

        Assert.Equal((0x70, 0x9E, 0x19, 255), center);      // Series3Brush（#199e70）
        Assert.True(corner.A < 255, "角が丸くない");
    });

    // 番号がないもの（「その他」）は，「その他」の色で塗る
    [Fact]
    public void Render_NullIndex_PaintsTheOtherColor() => Sta.Run(() =>
    {
        var (center, _) = Pixels(Arranged(null));

        Assert.Equal((0x55, 0x59, 0x5A, 255), center);      // OtherBrush（#5a5955）
    });
}
