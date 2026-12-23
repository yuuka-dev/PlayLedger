using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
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

    // 並べ終えた（幅 400，高さ 18 の）帯の部品．ツールチップを出す・消す動きを確かめるために使う（ウィンドウは作らない）
    private static TimelineTrack Arranged(IReadOnlyList<TimelineSegment>? segments, bool withTheme = true)
    {
        var track = Track(0, segments, withTheme);
        track.Measure(new Size(TrackWidth, TrackHeight));
        track.Arrange(new Rect(0, 0, TrackWidth, TrackHeight));
        return track;
    }

    // マウスの下にある帯の文言を返す．帯のないところは null（ツールチップを出さない）
    [Theory]
    [InlineData(250, "a")]     // 1 本目（0.5〜0.75）の上
    [InlineData(390, "b")]     // 2 本目（0.9〜1.0）の上
    [InlineData(100, null)]    // 帯のないところ
    public void ToolTipTextAt_ReturnsTheTextOfTheBarUnderTheMouse(double x, string? expected) =>
        Assert.Equal(expected, TimelineTrack.ToolTipTextAt([new(0.5, 0.75, "a"), new(0.9, 1.0, "b")], x, 400));

    // 帯が重なっているところでは，後ろの帯（上に描かれるほう）の文言を返す
    [Fact]
    public void ToolTipTextAt_OverlappingBars_ReturnsTheLaterOnesText() =>
        Assert.Equal("b", TimelineTrack.ToolTipTextAt([new(0.2, 0.6, "a"), new(0.4, 0.8, "b")], 200, 400));

    // 帯がないとき（null でも空でも）は，出す文言がない
    [Fact]
    public void ToolTipTextAt_WithoutSegments_ReturnsNull()
    {
        Assert.Null(TimelineTrack.ToolTipTextAt(null, 200, 400));
        Assert.Null(TimelineTrack.ToolTipTextAt([], 200, 400));
    }

    // 帯の上では，その帯の文言を出し，帯の外では出さない．ほかの帯へ移ると，文言が切り替わる
    [Fact]
    public void UpdateToolTip_OverABar_ShowsItsTextAndOutsideItShowsNothing() => Sta.Run(() =>
    {
        var track = Arranged([new(0.5, 0.75, "a"), new(0.9, 1.0, "b")]);

        track.UpdateToolTip(new Point(250, 9));
        Assert.Equal("a", track.CurrentToolTipText);

        track.UpdateToolTip(new Point(390, 9));
        Assert.Equal("b", track.CurrentToolTipText);

        track.UpdateToolTip(new Point(100, 9));
        Assert.Null(track.CurrentToolTipText);
    });

    // 帯がないとき（Segments が null）は，ツールチップを出さない
    [Fact]
    public void UpdateToolTip_WithoutSegments_ShowsNothing() => Sta.Run(() =>
    {
        var track = Arranged(null);

        track.UpdateToolTip(new Point(250, 9));

        Assert.Null(track.CurrentToolTipText);
    });

    // ウィンドウに載っていない部品（このテストの部品）でも，ツールチップを出す処理は例外にならない（出す先がないので，何も開かない）
    [Fact]
    public void UpdateToolTip_OverABarWithoutAWindow_DoesNotThrow() => Sta.Run(() =>
    {
        var track = Arranged([new(0.5, 0.75, "a")]);

        var exception = Record.Exception(() => track.UpdateToolTip(new Point(250, 9)));

        Assert.Null(exception);
        Assert.Equal("a", track.CurrentToolTipText);
    });

    // WPF の仕組みの ToolTip プロパティ（FrameworkElement.ToolTip）には，何も入れない．入れると，自分で開け閉めするものと二重に出る
    [Fact]
    public void UpdateToolTip_Always_LeavesTheToolTipPropertyEmpty() => Sta.Run(() =>
    {
        var track = Arranged([new(0.5, 0.75, "a")]);

        track.UpdateToolTip(new Point(250, 9));
        Assert.Null(track.ToolTip);

        track.UpdateToolTip(new Point(100, 9));
        Assert.Null(track.ToolTip);
    });

    // 出している間に Segments が入れ替わって，同じ位置に帯がなくなったら，出さなくする
    [Fact]
    public void Segments_ReplacedWhileShowing_ShowsNothingWhenNoBarIsUnderTheMouse() => Sta.Run(() =>
    {
        var track = Arranged([new(0.5, 0.75, "a")]);
        track.UpdateToolTip(new Point(250, 9));
        Assert.Equal("a", track.CurrentToolTipText);

        track.Segments = [new(0.9, 1.0, "b")];

        Assert.Null(track.CurrentToolTipText);
    });

    // 出している間に Segments が入れ替わって，同じ位置に別の文言の帯があれば，文言を替える
    [Fact]
    public void Segments_ReplacedWhileShowing_ChangesTheTextToTheBarNowUnderTheMouse() => Sta.Run(() =>
    {
        var track = Arranged([new(0.5, 0.75, "a")]);
        track.UpdateToolTip(new Point(250, 9));

        track.Segments = [new(0.4, 0.8, "c")];

        Assert.Equal("c", track.CurrentToolTipText);
    });

    // 出していないときに Segments が入れ替わっても，新しく出さない（マウスが動いたときに出す）
    [Fact]
    public void Segments_ReplacedWhileNotShowing_DoesNotShowAToolTip() => Sta.Run(() =>
    {
        var track = Arranged([new(0.9, 1.0, "b")]);
        track.UpdateToolTip(new Point(250, 9));
        Assert.Null(track.CurrentToolTipText);

        track.Segments = [new(0.5, 0.75, "a")];

        Assert.Null(track.CurrentToolTipText);
    });

    /// <summary>マウスが動いた出来事を，本物のマウスの出来事と同じ経路（ルーティングイベント）で起こす．</summary>
    private static void RaiseMouseMove(UIElement element) =>
        element.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseMoveEvent });

    // マウスが動いたとき（OnMouseMove）に，帯の上なら，その帯の文言を出す．
    // ウィンドウに載っていない部品では，マウスの位置が取れず (0, 0) になるので，(0, 0) に帯がある並びで，
    // 「マウスの動きが，ツールチップの更新につながっていること」だけを確かめる（位置の取り方までは，ウィンドウがないと確かめられない）
    [Fact]
    public void MouseMove_OverABar_ShowsItsText() => Sta.Run(() =>
    {
        var track = Arranged([new(0.0, 0.25, "a")]);

        RaiseMouseMove(track);

        Assert.Equal("a", track.CurrentToolTipText);
    });

    // マウスが動いても，その位置に帯がなければ，出さない（動いた位置で，帯を探している）
    [Fact]
    public void MouseMove_NotOverABar_ShowsNothing() => Sta.Run(() =>
    {
        var track = Arranged([new(0.5, 0.75, "a")]);

        RaiseMouseMove(track);

        Assert.Null(track.CurrentToolTipText);
    });

    // マウスが部品の外へ出たら，ツールチップを消す（本物のマウスの出来事と同じ経路で確かめる）
    [Fact]
    public void MouseLeave_WhileShowing_HidesTheToolTip() => Sta.Run(() =>
    {
        var track = Arranged([new(0.5, 0.75, "a")]);
        track.UpdateToolTip(new Point(250, 9));
        Assert.Equal("a", track.CurrentToolTipText);

        track.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseLeaveEvent });

        Assert.Null(track.CurrentToolTipText);
    });

    // 部品が画面の木から外れたら（一覧が入れ替わって，行が作り直されたとき），ツールチップを消す．開いたまま残らないようにする
    [Fact]
    public void Unloaded_WhileShowing_HidesTheToolTip() => Sta.Run(() =>
    {
        var track = Arranged([new(0.5, 0.75, "a")]);
        track.UpdateToolTip(new Point(250, 9));
        Assert.Equal("a", track.CurrentToolTipText);

        track.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));

        Assert.Null(track.CurrentToolTipText);
    });

    // ツールチップの色は，テーマの名前（背景 NavSelectedBrush，文字 InkBrush，枠 AxisBrush）で引く．字体と大きさは，この部品のものに合わせる
    [Fact]
    public void ApplyToolTipLook_WithTheTheme_UsesTheThemeBrushesAndTheFontOfTheTrack() => Sta.Run(() =>
    {
        var track = Track(0, null);
        var theme = Assert.Single(track.Resources.MergedDictionaries);
        TextElement.SetFontFamily(track, new FontFamily("Meiryo UI"));
        TextElement.SetFontSize(track, 13);
        var toolTip = new ToolTip();

        track.ApplyToolTipLook(toolTip);

        Assert.Same(theme["NavSelectedBrush"], toolTip.Background);
        Assert.Same(theme["InkBrush"], toolTip.Foreground);
        Assert.Same(theme["AxisBrush"], toolTip.BorderBrush);
        Assert.Equal("Meiryo UI", toolTip.FontFamily.Source);
        Assert.Equal(13, toolTip.FontSize);
    });

    // テーマが見つからなくても例外にせず，色は何も決めない（色の値をこの部品に持たせない）
    [Fact]
    public void ApplyToolTipLook_WithoutTheTheme_DoesNotThrowAndSetsNoBrush() => Sta.Run(() =>
    {
        var track = Track(0, null, withTheme: false);
        var toolTip = new ToolTip();

        track.ApplyToolTipLook(toolTip);

        Assert.Equal(DependencyProperty.UnsetValue, toolTip.ReadLocalValue(Control.BackgroundProperty));
        Assert.Equal(DependencyProperty.UnsetValue, toolTip.ReadLocalValue(Control.ForegroundProperty));
        Assert.Equal(DependencyProperty.UnsetValue, toolTip.ReadLocalValue(Control.BorderBrushProperty));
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
