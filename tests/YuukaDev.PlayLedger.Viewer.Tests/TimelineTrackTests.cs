using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using YuukaDev.PlayLedger.Viewer.Day;
using YuukaDev.PlayLedger.Viewer.Themes;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class TimelineTrackTests
{
    /// <summary>帯の部品の幅（見本）．</summary>
    private const int TrackWidth = 400;

    /// <summary>帯の部品の高さ．</summary>
    private const int TrackHeight = 18;

    /// <summary>何も塗られていないピクセル．</summary>
    private static readonly (int B, int G, int R, int A) Nothing = (0, 0, 0, 0);

    /// <summary>ダークのテーマを持たせた帯の部品を作る（ウィンドウは作らない．<c>Application</c> も作らない）．</summary>
    private static TimelineTrack Track(int seriesIndex, IReadOnlyList<TimelineSegment>? segments, bool withTheme = true)
    {
        var track = new TimelineTrack { SeriesIndex = seriesIndex, Segments = segments };
        if (withTheme)
        {
            track.Resources.MergedDictionaries.Add(ThemeLoader.Load(ThemeLoader.Dark));
        }

        return track;
    }

    /// <summary>部品を並べて 96 DPI で描き，ピクセル（左上から行ごと．1 ピクセルは B，G，R，A の順）を返す．</summary>
    private static byte[] Render(FrameworkElement element)
    {
        element.Measure(new Size(TrackWidth, TrackHeight));
        element.Arrange(new Rect(0, 0, TrackWidth, TrackHeight));
        element.UpdateLayout();

        var bitmap = new RenderTargetBitmap(TrackWidth, TrackHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var pixels = new byte[TrackWidth * TrackHeight * 4];
        bitmap.CopyPixels(pixels, TrackWidth * 4, 0);
        return pixels;
    }

    private static (int B, int G, int R, int A) PixelAt(byte[] pixels, int x, int y)
    {
        var offset = ((y * TrackWidth) + x) * 4;
        return (pixels[offset], pixels[offset + 1], pixels[offset + 2], pixels[offset + 3]);
    }

    // 帯の位置と幅．ふつうの帯，短すぎる帯（幅 3），右端でのはみ出し，全幅
    [Theory]
    [InlineData(0.5, 0.75, 200, 100)]      // ふつうの帯
    [InlineData(0.5, 0.5001, 200, 3)]      // どんなに短くても幅 3 は描く
    [InlineData(0.999, 1.0, 397, 3)]       // 右端では，はみ出さないように左へ寄せる
    [InlineData(0.0, 1.0, 0, 400)]
    public void BarRect_PlacesTheBarInsideTheTrack(double start, double end, double x, double width) =>
        Assert.Equal(new Rect(x, 2, width, 14), TimelineTrack.BarRect(start, end, 400, 18));

    // 部品が最小の幅（3）より狭くても，帯の左端が負の位置にならない
    [Fact]
    public void BarRect_TrackNarrowerThanTheMinimumWidth_StartsAtZero() =>
        Assert.Equal(new Rect(0, 2, 3, 14), TimelineTrack.BarRect(0.5, 0.5, 2, 18));

    // 部品の高さが帯の高さ（14）より低ければ，部品の高さに収める
    [Fact]
    public void BarRect_TrackShorterThanTheBar_FitsTheTrackHeight() =>
        Assert.Equal(new Rect(0, 0, 400, 10), TimelineTrack.BarRect(0, 1, 400, 10));

    // マウスの下にある帯の番号を返す．帯のないところは -1
    [Theory]
    [InlineData(250, 0)]     // 1 本目（0.5〜0.75）の上
    [InlineData(390, 1)]     // 2 本目（0.9〜1.0）の上
    [InlineData(100, -1)]    // 帯のないところ
    public void SegmentAt_FindsTheBarUnderTheMouse(double x, int expected) =>
        Assert.Equal(expected, TimelineTrack.SegmentAt([new(0.5, 0.75, "a"), new(0.9, 1.0, "b")], x, 400));

    // 帯が重なっているところでは，後ろの帯（上に描かれるほう）を返す
    [Fact]
    public void SegmentAt_OverlappingBars_ReturnsTheLaterOne() =>
        Assert.Equal(1, TimelineTrack.SegmentAt([new(0.2, 0.6, "a"), new(0.4, 0.8, "b")], 200, 400));

    // 帯が 1 本もなければ -1
    [Fact]
    public void SegmentAt_NoSegments_ReturnsMinusOne() =>
        Assert.Equal(-1, TimelineTrack.SegmentAt([], 200, 400));

    // 帯の上では，その帯の文言がツールチップになり，帯の外では消える．ほかの帯へ移っても，同じツールチップの部品の文言が切り替わる
    [Fact]
    public void UpdateToolTip_OverABar_ShowsItsTextAndOutsideItHidesIt() => Sta.Run(() =>
    {
        var track = Track(0, [new(0.5, 0.75, "a"), new(0.9, 1.0, "b")]);
        track.Measure(new Size(TrackWidth, TrackHeight));
        track.Arrange(new Rect(0, 0, TrackWidth, TrackHeight));

        track.UpdateToolTip(250);
        var toolTip = Assert.IsType<ToolTip>(track.ToolTip);
        Assert.Equal("a", toolTip.Content);

        track.UpdateToolTip(390);
        Assert.Same(toolTip, track.ToolTip);
        Assert.Equal("b", toolTip.Content);

        track.UpdateToolTip(100);
        Assert.Null(track.ToolTip);
    });

    // 帯がないとき（Segments が null）は，ツールチップを出さない
    [Fact]
    public void UpdateToolTip_WithoutSegments_HasNoToolTip() => Sta.Run(() =>
    {
        var track = Track(0, null);
        track.Measure(new Size(TrackWidth, TrackHeight));
        track.Arrange(new Rect(0, 0, TrackWidth, TrackHeight));

        track.UpdateToolTip(250);

        Assert.Null(track.ToolTip);
    });

    // 帯はテーマの系列の色（番号は 7 で回る）で，高さ 14 の中だけを塗る
    [Theory]
    [InlineData(0, 0x39, 0x87, 0xE5)]      // Series1Brush
    [InlineData(2, 0x19, 0x9E, 0x70)]      // Series3Brush
    [InlineData(6, 0x90, 0x85, 0xE9)]      // Series7Brush
    [InlineData(7, 0x39, 0x87, 0xE5)]      // 8 番目は 1 に戻る
    [InlineData(9, 0x19, 0x9E, 0x70)]
    public void Render_WithASegment_PaintsTheBarInTheSeriesColor(int seriesIndex, int r, int g, int b) => Sta.Run(() =>
    {
        var pixels = Render(Track(seriesIndex, [new(0.5, 0.75, "a")]));

        Assert.Equal((b, g, r, 255), PixelAt(pixels, 225, 9));      // 帯の中
        Assert.Equal((b, g, r, 255), PixelAt(pixels, 200, 9));      // 帯の左端
        Assert.Equal((b, g, r, 255), PixelAt(pixels, 299, 9));      // 帯の右端
        Assert.Equal((b, g, r, 255), PixelAt(pixels, 225, 2));      // 帯の上端
        Assert.Equal((b, g, r, 255), PixelAt(pixels, 225, 15));     // 帯の下端
        Assert.Equal(Nothing, PixelAt(pixels, 225, 1));             // 帯の上（高さ 14 の外）
        Assert.Equal(Nothing, PixelAt(pixels, 225, 16));            // 帯の下
    });

    // 縦の線は，幅の 1/8 ごと（左端から右端まで 9 本）に，罫線の色で引く．線のあいだは何も塗らない
    [Fact]
    public void Render_Always_DrawsNineGridLinesInTheGridColor() => Sta.Run(() =>
    {
        var pixels = Render(Track(0, null));

        foreach (var x in new[] { 0, 50, 100, 150, 200, 250, 300, 350, 399 })
        {
            Assert.Equal((0x2A, 0x2C, 0x2C, 255), PixelAt(pixels, x, 9));       // GridBrush（#2c2c2a）
        }

        Assert.Equal(Nothing, PixelAt(pixels, 1, 9));
        Assert.Equal(Nothing, PixelAt(pixels, 75, 9));
        Assert.Equal(Nothing, PixelAt(pixels, 398, 9));
    });

    // 帯は縦の線の上に描く（帯の中に線が透けない）
    [Fact]
    public void Render_BarOverAGridLine_HidesTheLine() => Sta.Run(() =>
    {
        var pixels = Render(Track(0, [new(0.5, 0.75, "a")]));

        Assert.Equal((0xE5, 0x87, 0x39, 255), PixelAt(pixels, 250, 9));         // x=250 は縦の線の位置．帯の色が見える
        Assert.Equal((0x2A, 0x2C, 0x2C, 255), PixelAt(pixels, 300, 9));         // 帯の右隣の線は見える
    });

    // テーマが見つからなくても例外にせず，何も描かない（色の値をこの部品に持たせない）
    [Fact]
    public void Render_WithoutTheTheme_DrawsNothingAndDoesNotThrow() => Sta.Run(() =>
    {
        var pixels = Render(Track(0, [new(0.5, 0.75, "a")], withTheme: false));

        Assert.All(pixels, value => Assert.Equal(0, value));
    });
}
