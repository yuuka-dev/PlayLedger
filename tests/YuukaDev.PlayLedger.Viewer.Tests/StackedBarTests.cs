using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using YuukaDev.PlayLedger.Viewer.Charts;
using YuukaDev.PlayLedger.Viewer.Themes;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class StackedBarTests
{
    /// <summary>棒の部品の幅（見本）．</summary>
    private const int BarWidth = 40;

    /// <summary><see cref="OneAndThree"/> を，<see cref="Arranged"/> で並べた棒の高さ．</summary>
    private const int BarHeight = 80;

    /// <summary>場所を比べるときの，小数の誤差の許し幅．</summary>
    private const double Tolerance = 0.001;

    /// <summary>何も塗られていないピクセル．</summary>
    private static readonly (int B, int G, int R, int A) Nothing = (0, 0, 0, 0);

    /// <summary>ダークの Series1Brush（#3987e5）のピクセル．</summary>
    private static readonly (int B, int G, int R, int A) Series1 = (0xE5, 0x87, 0x39, 255);

    /// <summary>ダークの Series2Brush（#d95926）のピクセル．</summary>
    private static readonly (int B, int G, int R, int A) Series2 = (0x26, 0x59, 0xD9, 255);

    /// <summary>ダークの Series3Brush（#199e70）のピクセル．</summary>
    private static readonly (int B, int G, int R, int A) Series3 = (0x70, 0x9E, 0x19, 255);

    /// <summary>ダークの OtherBrush（#5a5955）のピクセル．</summary>
    private static readonly (int B, int G, int R, int A) Other = (0x55, 0x59, 0x5A, 255);

    /// <summary>
    /// 下から，系列 1 の 1（文言 a）と，「その他」の 3（文言 b）．Maximum 8，棒の領域 160 なら，高さ 80
    /// （下の区分は 20．上の区分は 60 から，すき間の 2 を除いた 58）．
    /// </summary>
    private static StackedBarSegment[] OneAndThree() => [new(0, 1, "a"), new(null, 3, "b")];

    /// <summary>並べ終えた（幅 40 の）棒の部品（ダークのテーマ）．高さは，部品が自分で決める（ウィンドウは作らない）．</summary>
    private static StackedBar Arranged(IReadOnlyList<StackedBarSegment>? segments)
    {
        var bar = new StackedBar { Maximum = 8, PlotHeight = 160, Segments = segments };
        bar.Resources.MergedDictionaries.Add(ThemeLoader.Load(ThemeLoader.Dark));
        Layout(bar);
        return bar;
    }

    /// <summary>幅 40 で並べる．高さは，部品が決めた高さ．</summary>
    private static void Layout(StackedBar bar)
    {
        bar.Measure(new Size(BarWidth, double.PositiveInfinity));
        bar.Arrange(new Rect(bar.DesiredSize));
        bar.UpdateLayout();
    }

    /// <summary>部品を 96 DPI で描き，ピクセル（左上から行ごと．1 ピクセルは B，G，R，A の順）を返す．部品は，先に並べておく．</summary>
    internal static byte[] Render(FrameworkElement element, int width, int height)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    /// <summary><see cref="Render"/> で描いた絵の，1 ピクセル．</summary>
    internal static (int B, int G, int R, int A) PixelAt(byte[] pixels, int width, int x, int y)
    {
        var offset = ((y * width) + x) * 4;
        return (pixels[offset], pixels[offset + 1], pixels[offset + 2], pixels[offset + 3]);
    }

    // 区分は，下から積む．高さは値に比例し，区分の間は 2 空ける（上の区分の，下の端を削る）
    [Fact]
    public void SegmentRects_StackFromTheBottomInProportion()
    {
        var barHeight = StackedBar.BarHeight([1, 3], maximum: 8, plotHeight: 160);
        var rects = StackedBar.SegmentRects([1, 3], width: 40, barHeight);

        Assert.Equal(80, barHeight);
        Assert.Equal(new Rect(0, 60, 40, 20), rects[0]);      // 下の区分（下から 20）
        Assert.Equal(new Rect(0, 0, 40, 58), rects[1]);       // 上の区分（すき間 2 の上から，棒のいちばん上まで）
    }

    // どんなに小さい区分も，高さ 2 は描く．値のない棒は，高さ 0 で，区分もない
    [Fact]
    public void SegmentRects_TinySegment_IsAtLeast2High()
    {
        var barHeight = StackedBar.BarHeight([1000, 1], maximum: 2000, plotHeight: 100);

        Assert.True(StackedBar.SegmentRects([1000, 1], width: 40, barHeight)[1].Height >= 2);
        Assert.Equal(2, StackedBar.BarHeight([1], maximum: 100000, plotHeight: 100));
        Assert.Equal(0, StackedBar.BarHeight([], maximum: 2000, plotHeight: 100));
        Assert.Empty(StackedBar.SegmentRects([], width: 40, barHeight: 0));
    }

    // 高さ 2 に広げた区分も，棒の中に収まる（下の端の区分が小さいときに，基準線より下へはみ出さない）
    [Fact]
    public void SegmentRects_TinyBottomSegment_StaysInsideTheBar()
    {
        var barHeight = StackedBar.BarHeight([1, 1000], maximum: 2000, plotHeight: 100);
        var rects = StackedBar.SegmentRects([1, 1000], width: 40, barHeight);

        Assert.Equal(2, rects[0].Height);
        Assert.Equal(barHeight, rects[0].Bottom, 0.001);
        Assert.All(rects, rect => Assert.True(rect.Top >= 0 && rect.Bottom <= barHeight + 0.001, rect.ToString()));
    }

    // 値の合計が 0 以下なら，棒はない．Maximum が 0 以下や NaN でも，高さを無限や NaN にしない（並べるときに例外にしない）
    [Theory]
    [InlineData(new[] { 0.0, 0.0 }, 8)]
    [InlineData(new[] { 1.0 }, 0)]
    [InlineData(new[] { 1.0 }, -1)]
    [InlineData(new[] { 1.0 }, double.NaN)]
    public void BarHeight_NothingToShow_IsZero(double[] values, double maximum) =>
        Assert.Equal(0, StackedBar.BarHeight(values, maximum, plotHeight: 160));

    // マウスの下の区分．すき間は，上の区分に入る．棒の外は −1
    [Theory]
    [InlineData(79, 0)]
    [InlineData(61, 0)]
    [InlineData(59, 1)]
    [InlineData(0, 1)]
    [InlineData(-1, -1)]
    [InlineData(81, -1)]
    public void SegmentAt_FindsTheSliceUnderThePoint(double y, int expected) =>
        Assert.Equal(expected, StackedBar.SegmentAt([1, 3], barHeight: 80, y));

    // 区分がなければ，どの高さでも −1
    [Fact]
    public void SegmentAt_WithoutValues_ReturnsMinusOne() =>
        Assert.Equal(-1, StackedBar.SegmentAt([], barHeight: 0, y: 0));

    /// <summary>四角を，小数の誤差を許して比べる．</summary>
    private static void AssertRect(Rect expected, Rect actual)
    {
        Assert.Equal(expected.X, actual.X, Tolerance);
        Assert.Equal(expected.Y, actual.Y, Tolerance);
        Assert.Equal(expected.Width, actual.Width, Tolerance);
        Assert.Equal(expected.Height, actual.Height, Tolerance);
    }

    /// <summary>下から順の四角が，間を 2 空けて積まれていること（どの 2 つも重ならない）．</summary>
    private static void AssertStackedWithGaps(IReadOnlyList<Rect> rects) =>
        Assert.All(rects.Zip(rects.Skip(1)), pair => Assert.Equal(pair.First.Top - 2, pair.Second.Bottom, Tolerance));

    // 小さい区分が続いても，どれも高さ 2 で，間を 2 空けて積む（重ねない）．増えたぶんは，高い区分から削る
    [Fact]
    public void SegmentRects_TinySegmentsInARow_AreEach2HighAndDoNotOverlap()
    {
        var barHeight = StackedBar.BarHeight([100, 1, 1], maximum: 120, plotHeight: 150);
        var rects = StackedBar.SegmentRects([100, 1, 1], width: 40, barHeight);

        Assert.Equal(127.5, barHeight, Tolerance);
        Assert.Equal(3, rects.Count);
        AssertRect(new Rect(0, 8, 40, 119.5), rects[0]);
        AssertRect(new Rect(0, 4, 40, 2), rects[1]);
        AssertRect(new Rect(0, 0, 40, 2), rects[2]);
    }

    // 当たりは，描いた場所で決める．区分の中はその区分，すき間は上の区分，境目ちょうどは下の区分，棒の外は −1
    [Theory]
    [InlineData(1, 2)]
    [InlineData(3, 2)]          // 2 本目と 3 本目の間のすき間
    [InlineData(5, 1)]
    [InlineData(7, 1)]          // 1 本目と 2 本目の間のすき間
    [InlineData(8, 0)]
    [InlineData(127.5, 0)]
    [InlineData(-0.1, -1)]
    [InlineData(127.6, -1)]
    public void SegmentAt_InsideEachDrawnSegment_IsThatSegment(double y, int expected) =>
        Assert.Equal(expected, StackedBar.SegmentAt([100, 1, 1], barHeight: 127.5, y));

    // 計算の誤差で，いちばん上の区分の上の端が 0 ちょうどにならなくても，棒のいちばん上は，いちばん上の区分（−1 にしない）
    [Theory]
    [InlineData(new[] { 100.0, 1, 1 }, 127.5, 2)]
    [InlineData(new[] { 2.0, 1000 }, 10.4375, 1)]      // 上の端が，0 より少し大きく残る値
    [InlineData(new[] { 1000.0, 1 }, 50.05, 1)]        // 同上
    public void SegmentAt_AtTheTopOfTheBar_IsTheHighestSegmentEvenWithRoundingError(double[] values, double barHeight, int expected) =>
        Assert.Equal(expected, StackedBar.SegmentAt(values, barHeight, y: 0));

    // 入りきるときの上の端は，計算の誤差があっても，棒の上の端より上へ出ない（この値は，素直に引くと，わずかに負になる）
    [Fact]
    public void SegmentRects_RoundingErrorAtTheTop_DoesNotGoAboveTheBar()
    {
        var barHeight = StackedBar.BarHeight([1, 1000], maximum: 7200, plotHeight: 150);

        var rects = StackedBar.SegmentRects([1, 1000], width: 40, barHeight);

        Assert.Equal(2, rects.Count);
        Assert.All(rects, rect => Assert.True(rect.Top >= 0, rect.ToString()));
    }

    // 区分を全部，高さ 2 で，間を 2 空けて積める高さは，どんなに合計が小さくても取る
    [Fact]
    public void BarHeight_TinySegments_IsTallEnoughToShowThemAll()
    {
        Assert.Equal(10, StackedBar.BarHeight([1, 1, 1], maximum: 100000, plotHeight: 100));
        Assert.Equal(2, StackedBar.BarHeight([1], maximum: 100000, plotHeight: 100));
    }

    // 棒が低すぎて入りきらないときも，例外にせず，全部を高さ 2 で積む（上へはみ出すが，重ならない）
    [Fact]
    public void SegmentRects_BarTooShortForItsSegments_StillDoesNotOverlap()
    {
        var rects = StackedBar.SegmentRects([1, 1, 1], width: 40, barHeight: 2);

        Assert.Equal(3, rects.Count);
        Assert.All(rects, rect => Assert.Equal(2, rect.Height, Tolerance));
        AssertStackedWithGaps(rects);
    }

    // 値が 0 の区分は，場所も，すき間も取らず，当たりにもならない（前後の区分は，0 がないときと同じ場所）
    [Fact]
    public void SegmentRects_ValueOfZero_TakesNoSpace()
    {
        var barHeight = StackedBar.BarHeight([3, 0, 1], maximum: 8, plotHeight: 160);
        var rects = StackedBar.SegmentRects([3, 0, 1], width: 40, barHeight);
        var without = StackedBar.SegmentRects([3, 1], width: 40, barHeight);

        Assert.Equal(3, rects.Count);
        Assert.Equal(0, rects[1].Height);
        Assert.Equal(without[0], rects[0]);
        Assert.Equal(without[1], rects[2]);
        Assert.All(Enumerable.Range(0, (int)barHeight + 1), y => Assert.NotEqual(1, StackedBar.SegmentAt([3, 0, 1], barHeight, y)));
    }

    // 区分が 1 つ，全部が同じ小さい値，余りの合計が 0，棒が低すぎる，のどれでも，0 で割らず，高さは有限で 2 以上
    [Theory]
    [InlineData(new[] { 5.0 }, 2)]              // 区分が 1 つ（下限の高さ）
    [InlineData(new[] { 5.0 }, 1)]              // 区分が 1 つで，棒が低すぎる
    [InlineData(new[] { 1.0, 1, 1 }, 10)]       // 全部が同じ小さい値（下限の高さ）
    [InlineData(new[] { 1.0, 1, 1 }, 6)]        // 余りの合計が 0（どれも高さ 2 以下）
    [InlineData(new[] { 1.0, 1000 }, 50.05)]    // 余りのある区分が 1 つだけ
    public void SegmentRects_EdgeValues_HaveFiniteHeightsOfAtLeast2(double[] values, double barHeight)
    {
        var rects = StackedBar.SegmentRects(values, width: 40, barHeight);

        Assert.Equal(values.Length, rects.Count);
        Assert.All(rects, rect => Assert.True(
            double.IsFinite(rect.Y) && double.IsFinite(rect.Height) && rect.Height >= 2 - Tolerance, rect.ToString()));
        AssertStackedWithGaps(rects);
    }

    // 棒の高さが 0 なら，区分はなく，当たりもない
    [Fact]
    public void SegmentRects_BarOfZeroHeight_IsEmpty()
    {
        Assert.Empty(StackedBar.SegmentRects([1, 1], width: 40, barHeight: 0));
        Assert.Equal(-1, StackedBar.SegmentAt([1, 1], barHeight: 0, y: 0));
    }

    // 小さい区分が続く棒を描くと，どれも自分の色で出る（間の 2 は塗らない）．同じ点では，その区分の文言が出る
    [Fact]
    public void Render_TinySegmentsInARow_PaintsEachInItsOwnColor() => Sta.Run(() =>
    {
        var bar = new StackedBar { Maximum = 102, PlotHeight = 102, Segments = [new(0, 100, "a"), new(1, 1, "b"), new(2, 1, "c")] };
        bar.Resources.MergedDictionaries.Add(ThemeLoader.Load(ThemeLoader.Dark));
        Layout(bar);
        Assert.Equal(102, bar.ActualHeight);

        var pixels = Render(bar, BarWidth, 102);

        Assert.Equal(Series3, PixelAt(pixels, BarWidth, 20, 1));      // 3 本目
        Assert.Equal(Nothing, PixelAt(pixels, BarWidth, 20, 3));      // すき間
        Assert.Equal(Series2, PixelAt(pixels, BarWidth, 20, 5));      // 2 本目
        Assert.Equal(Nothing, PixelAt(pixels, BarWidth, 20, 7));      // すき間
        Assert.Equal(Series1, PixelAt(pixels, BarWidth, 20, 50));     // 1 本目

        bar.UpdateToolTip(new Point(20, 5));
        Assert.Equal("b", bar.CurrentToolTipText);
        bar.UpdateToolTip(new Point(20, 1));
        Assert.Equal("c", bar.CurrentToolTipText);
    });

    // 並べたあとの高さは，棒の高さ（合計 ÷ Maximum × PlotHeight）で，幅は渡された幅．値がなければ高さ 0．幅が決まらない入れ物では幅 0
    [Fact]
    public void Measure_Height_IsTheBarHeight() => Sta.Run(() =>
    {
        var bar = Arranged(OneAndThree());
        Assert.Equal(BarHeight, bar.ActualHeight);
        Assert.Equal(BarWidth, bar.ActualWidth);

        Assert.Equal(0, Arranged([]).ActualHeight);
        Assert.Equal(0, Arranged(null).ActualHeight);

        var unbounded = new StackedBar { Maximum = 8, PlotHeight = 160, Segments = OneAndThree() };
        unbounded.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Assert.Equal(0, unbounded.DesiredSize.Width);
        Assert.Equal(BarHeight, unbounded.DesiredSize.Height);
    });

    // 下の区分は系列の色，番号が null の区分は「その他」の色．区分の間の 2 は塗らない
    [Fact]
    public void Render_PaintsEachSegmentInItsThemeColor() => Sta.Run(() =>
    {
        var pixels = Render(Arranged(OneAndThree()), BarWidth, BarHeight);

        Assert.Equal(Series1, PixelAt(pixels, BarWidth, 20, 70));      // 下の区分の中
        Assert.Equal(Other, PixelAt(pixels, BarWidth, 20, 30));        // 上の区分の中
        Assert.Equal(Series1, PixelAt(pixels, BarWidth, 20, 60));      // 下の区分の上の端
        Assert.Equal(Nothing, PixelAt(pixels, BarWidth, 20, 59));      // すき間
        Assert.Equal(Nothing, PixelAt(pixels, BarWidth, 20, 58));
        Assert.Equal(Other, PixelAt(pixels, BarWidth, 20, 57));        // 上の区分の下の端
    });

    // いちばん上の区分だけ，上の角を丸める（角の 1 ピクセルは塗らない）．ほかの角は，四角のまま
    [Fact]
    public void Render_TopSegment_HasRoundedUpperCornersOnly() => Sta.Run(() =>
    {
        var pixels = Render(Arranged(OneAndThree()), BarWidth, BarHeight);

        Assert.Equal(Nothing, PixelAt(pixels, BarWidth, 0, 0));
        Assert.Equal(Nothing, PixelAt(pixels, BarWidth, BarWidth - 1, 0));

        // 上の区分の下の角
        Assert.Equal(Other, PixelAt(pixels, BarWidth, 0, 57));
        Assert.Equal(Other, PixelAt(pixels, BarWidth, BarWidth - 1, 57));

        // 下の区分の，4 つの角
        Assert.Equal(Series1, PixelAt(pixels, BarWidth, 0, 60));
        Assert.Equal(Series1, PixelAt(pixels, BarWidth, BarWidth - 1, 60));
        Assert.Equal(Series1, PixelAt(pixels, BarWidth, 0, BarHeight - 1));
        Assert.Equal(Series1, PixelAt(pixels, BarWidth, BarWidth - 1, BarHeight - 1));
    });

    // 色の辞書を差し替えて描き直すと，新しいテーマの色になる（色を，値や写しで持たない）
    [Fact]
    public void Render_AfterTheThemeIsReplaced_PaintsInTheNewColors() => Sta.Run(() =>
    {
        var bar = Arranged(OneAndThree());
        Assert.Equal(Series1, PixelAt(Render(bar, BarWidth, BarHeight), BarWidth, 20, 70));

        bar.Resources.MergedDictionaries.Clear();
        bar.Resources.MergedDictionaries.Add(ThemeLoader.Load("MenheraPink"));
        bar.InvalidateVisual();
        Layout(bar);
        var pixels = Render(bar, BarWidth, BarHeight);

        Assert.Equal((0xD6, 0x78, 0x2A, 255), PixelAt(pixels, BarWidth, 20, 70));      // #2a78d6
        Assert.Equal((0xC0, 0xB4, 0xCD, 255), PixelAt(pixels, BarWidth, 20, 30));      // #cdb4c0
    });

    // 区分の上では，その区分の文言を出す．すき間は，上の区分
    [Theory]
    [InlineData(70, "a")]
    [InlineData(59, "b")]
    [InlineData(30, "b")]
    public void UpdateToolTip_OverASegment_ShowsItsText(double y, string expected) => Sta.Run(() =>
    {
        var bar = Arranged(OneAndThree());

        bar.UpdateToolTip(new Point(20, y));

        Assert.Equal(expected, bar.CurrentToolTipText);
        Assert.Null(bar.ToolTip);      // WPF の仕組みの ToolTip には入れない（自分で開け閉めするものと二重に出る）
    });

    // 棒の外へ出たら，消す
    [Theory]
    [InlineData(-1)]
    [InlineData(81)]
    public void UpdateToolTip_OutsideTheBar_HidesIt(double y) => Sta.Run(() =>
    {
        var bar = Arranged(OneAndThree());
        bar.UpdateToolTip(new Point(20, 70));
        Assert.Equal("a", bar.CurrentToolTipText);

        bar.UpdateToolTip(new Point(20, y));

        Assert.Null(bar.CurrentToolTipText);
    });

    // 出している間に区分が入れ替わったら，同じ位置の，新しい区分の文言に替える
    [Fact]
    public void Segments_ReplacedWhileTheToolTipIsShown_UpdatesTheText() => Sta.Run(() =>
    {
        var bar = Arranged(OneAndThree());
        bar.UpdateToolTip(new Point(20, 70));

        bar.Segments = [new(0, 1, "x"), new(null, 3, "y")];

        Assert.Equal("x", bar.CurrentToolTipText);
    });

    // 区分が入れ替わって棒の高さが変わっても，マウスの位置は，棒の下の端（基準線）からの高さで見直す（並べ直す前の高さで見ない）
    [Theory]
    [InlineData(70, "z")]      // 下の端から 10．新しい棒（高さ 20）の中
    [InlineData(10, null)]     // 下の端から 70．新しい棒より上
    public void Segments_ReplacedWithALowerBarWhileTheToolTipIsShown_LooksAtTheNewBar(double y, string? expected) => Sta.Run(() =>
    {
        var bar = Arranged(OneAndThree());
        bar.UpdateToolTip(new Point(20, y));
        Assert.NotNull(bar.CurrentToolTipText);

        bar.Segments = [new(0, 1, "z")];

        Assert.Equal(expected, bar.CurrentToolTipText);
    });

    // 出していないときに区分が入れ替わっても，新しくは出さない（マウスが動いたときに出す）．
    // 棒の上の外で消したあと，そこまで届く高い棒に替わっても，出さない
    [Fact]
    public void Segments_ReplacedWhileNotShown_DoesNotShowAToolTip() => Sta.Run(() =>
    {
        var bar = Arranged(OneAndThree());
        bar.UpdateToolTip(new Point(20, -1));

        bar.Segments = [new(0, 16, "x")];

        Assert.Null(bar.CurrentToolTipText);
    });

    // マウスが動いたら，その下の区分の文言を出す．ウィンドウのない部品では，マウスの位置は (0, 0)（いちばん上の区分）になる
    [Fact]
    public void MouseMove_OverTheBar_ShowsTheTextOfTheSegmentUnderTheMouse() => Sta.Run(() =>
    {
        var bar = Arranged(OneAndThree());

        bar.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseMoveEvent });

        Assert.Equal("b", bar.CurrentToolTipText);
    });

    // マウスが部品の外へ出たら，ツールチップを消す
    [Fact]
    public void MouseLeave_WhileShown_HidesTheToolTip() => Sta.Run(() =>
    {
        var bar = Arranged(OneAndThree());
        bar.UpdateToolTip(new Point(20, 70));
        Assert.Equal("a", bar.CurrentToolTipText);

        bar.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseLeaveEvent });

        Assert.Null(bar.CurrentToolTipText);
    });

    // 部品が画面の木から外れたら（列が作り直されたとき），ツールチップを消す．開いたまま残らないようにする
    [Fact]
    public void Unloaded_WhileShown_HidesTheToolTip() => Sta.Run(() =>
    {
        var bar = Arranged(OneAndThree());
        bar.UpdateToolTip(new Point(20, 70));
        Assert.Equal("a", bar.CurrentToolTipText);

        bar.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));

        Assert.Null(bar.CurrentToolTipText);
    });
}
