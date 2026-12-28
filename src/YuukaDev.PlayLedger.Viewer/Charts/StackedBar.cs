using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace YuukaDev.PlayLedger.Viewer.Charts;

/// <summary>
/// 棒 1 本を描く部品．区分を下から積み，高さは自分で決める（合計 ÷ <see cref="Maximum"/> × <see cref="PlotHeight"/>．
/// 区分を全部，高さ 2 で積める高さより低くはしない）．区分の間は 2 空け，どんなに小さい区分も高さ 2 は描き，
/// いちばん上の区分だけ，上の角を丸める．値が 0 以下の区分は，数えない．色は，描くたびにテーマから引く．
/// マウスを区分に載せると，その区分の文言がツールチップに出る（<see cref="HoverToolTip"/>）．
/// </summary>
public sealed class StackedBar : FrameworkElement
{
    /// <summary>区分（<see cref="StackedBarSegment"/> の並び．下から積む順）．</summary>
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<StackedBarSegment>), typeof(StackedBar),
        new FrameworkPropertyMetadata(
            null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnSegmentsChanged));

    /// <summary>棒の領域の高さ（<see cref="PlotHeight"/>）にあたる値．</summary>
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(StackedBar),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>棒の領域の高さ．値が <see cref="Maximum"/> の棒が，この高さになる．</summary>
    public static readonly DependencyProperty PlotHeightProperty = DependencyProperty.Register(
        nameof(PlotHeight), typeof(double), typeof(StackedBar),
        new FrameworkPropertyMetadata(150.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>区分の最小の高さ．どんなに小さい区分も，この高さは描く．</summary>
    private const double MinSegmentHeight = 2;

    /// <summary>区分の間のすき間．上の区分の，下の端を削る．</summary>
    private const double SegmentGap = 2;

    /// <summary>区分の上の端が，計算の誤差で 0 より小さくなったとみなす幅．</summary>
    private const double RoundingSlack = 1e-9;

    /// <summary>いちばん上の区分の，上の角の丸みの半径．</summary>
    private const double TopCornerRadius = 4;

    /// <summary>区分の上に出すツールチップ．</summary>
    private readonly HoverToolTip _toolTip;

    /// <summary>ツールチップを出したときの，マウスの横の位置．</summary>
    private double _mouseX;

    /// <summary>
    /// ツールチップを出したときの，マウスの位置の，棒の下の端（基準線）からの高さ．
    /// 区分が入れ替わって棒の高さが変わっても，下の端は動かないので，この高さで見直す．
    /// </summary>
    private double _mouseAboveBaseline;

    /// <summary>作る．区分の縁がにじまないよう，ピクセルの境目に合わせて描く．</summary>
    public StackedBar()
    {
        _toolTip = new HoverToolTip(this);
        SnapsToDevicePixels = true;

        // 列が作り直されて，この部品が木から外れたときに，ツールチップを開いたまま残さない．
        Unloaded += OnUnloaded;
    }

    /// <summary>区分．下から積む順．ないとき（null）は，何も描かない．</summary>
    public IReadOnlyList<StackedBarSegment>? Segments
    {
        get => (IReadOnlyList<StackedBarSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    /// <summary>棒の領域の高さ（<see cref="PlotHeight"/>）にあたる値．0 より大きい．</summary>
    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    /// <summary>棒の領域の高さ．</summary>
    public double PlotHeight
    {
        get => (double)GetValue(PlotHeightProperty);
        set => SetValue(PlotHeightProperty, value);
    }

    /// <summary>
    /// この部品が，名前でテーマから引く色の名前のすべて（区分の色，ツールチップの色）．
    /// 名前の打ち間違いは，例外にならず，その色が出ないだけになるので，テーマにそろっているかを，テストが確かめるために見せる．
    /// </summary>
    internal static IReadOnlyList<string> ThemeBrushKeys { get; } = [.. SeriesBrushes.AllKeys, .. HoverToolTip.ThemeBrushKeys];

    /// <summary>いまツールチップに出している文言．出していないときは null．</summary>
    internal string? CurrentToolTipText => _toolTip.CurrentText;

    /// <summary>
    /// 棒の高さ．値の合計が 0 以下なら 0．それ以外は，合計 ÷ <paramref name="maximum"/> × <paramref name="plotHeight"/> と，
    /// 区分を全部，高さ 2 にして間を 2 空けて積める高さ（区分が 1 つなら 2）の大きいほう．
    /// <paramref name="maximum"/> が 0 以下のとき（決まりの外）も 0（高さを無限にすると，並べるときに例外になるため）．
    /// </summary>
    /// <param name="values">区分の値（下から）．0 以下の値は数えない．</param>
    /// <param name="maximum">棒の領域の高さにあたる値．</param>
    /// <param name="plotHeight">棒の領域の高さ．</param>
    internal static double BarHeight(IReadOnlyList<double> values, double maximum, double plotHeight)
    {
        var total = TotalOf(values);
        var count = values.Count(value => value > 0);
        return total > 0 && maximum > 0
            ? Math.Max(total / maximum * plotHeight, (MinSegmentHeight * count) + (SegmentGap * (count - 1)))
            : 0;
    }

    /// <summary>
    /// 区分の場所（部品の左上が原点．<paramref name="values"/> と同じ順，同じ数）．下の区分から順に，間を 2 空けて積むので，重ならない．
    /// 高さは値に比例し，いちばん下でない区分は，下の端を 2 削る．2 に満たない区分は高さ 2 にして，そのぶんを，2 より高い区分の
    /// 余り（高さ − 2）に比例して削る（棒の高さは変わらない）．棒が低すぎて入りきらないときは，全部を高さ 2 で積み，上へはみ出す．
    /// 値が 0 以下の区分は，高さ 0 で，すき間も取らない．棒がない（値の合計か高さが 0 以下）なら空．
    /// </summary>
    /// <param name="values">区分の値（下から）．</param>
    /// <param name="width">部品の幅．区分は，幅いっぱい．</param>
    /// <param name="barHeight">棒の高さ．</param>
    internal static IReadOnlyList<Rect> SegmentRects(IReadOnlyList<double> values, double width, double barHeight)
    {
        var total = TotalOf(values);
        if (!(total > 0 && barHeight > 0))
        {
            return [];
        }

        var heights = SegmentHeights(values, total, barHeight);
        var rects = new Rect[values.Count];
        var bottom = barHeight;
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] <= 0)
            {
                rects[i] = new Rect(0, barHeight, width, 0);
                continue;
            }

            var top = bottom - heights[i];

            // 入りきるとき，いちばん上の区分の上の端は 0 になる．計算の誤差で，わずかに負になったぶんは，0 にする
            if (top < 0 && top > -RoundingSlack)
            {
                top = 0;
            }

            rects[i] = new Rect(0, top, width, heights[i]);
            bottom = top - SegmentGap;
        }

        return rects;
    }

    /// <summary>
    /// 縦の位置 <paramref name="y"/> にある区分の番号（下から 0）．場所は <see cref="SegmentRects"/> と同じで，区分の中はその区分，
    /// すき間は上の区分，境目ちょうどは下の区分．棒の外と，棒がないときは -1．値が 0 以下の区分は，返さない．
    /// </summary>
    /// <param name="values">区分の値（下から）．</param>
    /// <param name="barHeight">棒の高さ．</param>
    /// <param name="y">部品の中での，縦の位置（上の端が 0）．</param>
    internal static int SegmentAt(IReadOnlyList<double> values, double barHeight, double y)
    {
        if (y < 0 || y > barHeight)
        {
            return -1;
        }

        // 幅は，場所（縦の位置）を決めるのに要らないので，0
        var rects = SegmentRects(values, width: 0, barHeight);
        var highest = -1;
        for (var i = 0; i < rects.Count; i++)
        {
            if (values[i] <= 0)
            {
                continue;
            }

            if (y >= rects[i].Top)
            {
                return i;
            }

            highest = i;
        }

        // 計算の誤差で，いちばん上の区分の上の端が 0 より少し下に残ると，棒の上の端がどれにも届かない．そのときは，いちばん上の区分
        return highest;
    }

    /// <summary>
    /// マウスの位置にある区分の文言を，ツールチップに出す．棒の外では消す．
    /// </summary>
    /// <param name="mouse">この部品の中での，マウスの位置．</param>
    internal void UpdateToolTip(Point mouse)
    {
        _mouseX = mouse.X;
        _mouseAboveBaseline = ActualHeight - mouse.Y;
        ShowToolTip(ActualHeight);
    }

    /// <summary>ツールチップを消す（開いていなければ，何もしない）．</summary>
    internal void HideToolTip() => _toolTip.Hide();

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width, BarHeight(ValuesOf(Segments), Maximum, PlotHeight));

    /// <inheritdoc />
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        UpdateToolTip(e.GetPosition(this));
    }

    /// <inheritdoc />
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        HideToolTip();
    }

    /// <summary>
    /// 描く．色は，区分ごとに，この部品から親をたどって，テーマから引く（<c>Application</c> には頼らない）．
    /// 色が見つからない区分は，描かない．
    /// </summary>
    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var width = ActualWidth;
        var height = ActualHeight;

        // 全体を透明で塗っておく．何も塗らないところは，マウスに反応しないため（区分の間のすき間でも，ツールチップを出し直す）．
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));

        if (Segments is not { } segments)
        {
            return;
        }

        var values = ValuesOf(segments);
        var rects = SegmentRects(values, width, height);
        var highest = Array.FindLastIndex(values, value => value > 0);
        for (var i = 0; i < rects.Count; i++)
        {
            if (values[i] <= 0 || TryFindResource(SeriesBrushes.KeyOf(segments[i].SeriesIndex)) is not Brush brush)
            {
                continue;
            }

            if (i < highest)
            {
                drawingContext.DrawRectangle(brush, null, rects[i]);
            }
            else
            {
                drawingContext.DrawGeometry(brush, null, TopRounded(rects[i]));
            }
        }
    }

    /// <summary>区分の値（下から）．区分がなければ空．</summary>
    private static double[] ValuesOf(IReadOnlyList<StackedBarSegment>? segments) =>
        segments is null ? [] : [.. segments.Select(segment => segment.Value)];

    /// <summary>区分の値の合計．値が 0 以下の区分は数えない．</summary>
    private static double TotalOf(IReadOnlyList<double> values) => values.Where(value => value > 0).Sum();

    /// <summary>
    /// 区分ごとの高さ（<paramref name="values"/> と同じ順．値が 0 以下の区分は 0）．2 に満たない区分は 2 にして，
    /// そのぶんを，2 より高い区分の余りから削る．余りが足りないとき（棒が低すぎる）は，全部が 2．
    /// </summary>
    /// <param name="values">区分の値（下から）．</param>
    /// <param name="total">値の合計（0 より大きい）．</param>
    /// <param name="barHeight">棒の高さ．</param>
    private static double[] SegmentHeights(IReadOnlyList<double> values, double total, double barHeight)
    {
        // まず，値に比例した高さ．いちばん下でない区分は，下の区分との間の 2 を，下の端から削る
        var heights = new double[values.Count];
        var hasBelow = false;
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] > 0)
            {
                heights[i] = (barHeight * values[i] / total) - (hasBelow ? SegmentGap : 0);
                hasBelow = true;
            }
        }

        var needed = 0.0;      // 2 に満たない区分を 2 にするために，増える高さ
        var spare = 0.0;       // 2 より高い区分の，余り（高さ − 2）の合計
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] > 0)
            {
                needed += Math.Max(MinSegmentHeight - heights[i], 0);
                spare += Math.Max(heights[i] - MinSegmentHeight, 0);
            }
        }

        if (needed <= 0)
        {
            return heights;
        }

        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] > 0)
            {
                // 余りが足りるときだけ，余りに比例して削る（足りなければ 0 で割らずに，2 にする）
                heights[i] = spare > needed && heights[i] > MinSegmentHeight
                    ? MinSegmentHeight + ((heights[i] - MinSegmentHeight) * (spare - needed) / spare)
                    : MinSegmentHeight;
            }
        }

        return heights;
    }

    /// <summary>上の角だけを丸めた四角形．半径は 4．幅や高さが足りなければ，その半分まで．</summary>
    private static StreamGeometry TopRounded(Rect rect)
    {
        var radius = Math.Min(TopCornerRadius, Math.Min(rect.Width, rect.Height) / 2);
        var corner = new Size(radius, radius);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            // 左下から時計回り．塗るだけで，線は引かない．
            context.BeginFigure(rect.BottomLeft, isFilled: true, isClosed: true);
            context.LineTo(new Point(rect.Left, rect.Top + radius), isStroked: false, isSmoothJoin: false);
            context.ArcTo(
                new Point(rect.Left + radius, rect.Top), corner, rotationAngle: 0, isLargeArc: false,
                SweepDirection.Clockwise, isStroked: false, isSmoothJoin: false);
            context.LineTo(new Point(rect.Right - radius, rect.Top), isStroked: false, isSmoothJoin: false);
            context.ArcTo(
                new Point(rect.Right, rect.Top + radius), corner, rotationAngle: 0, isLargeArc: false,
                SweepDirection.Clockwise, isStroked: false, isSmoothJoin: false);
            context.LineTo(rect.BottomRight, isStroked: false, isSmoothJoin: false);
        }

        geometry.Freeze();
        return geometry;
    }

    /// <summary>区分が入れ替わったとき．ツールチップを出している間だけ，新しい区分で見直す（棒の外になれば消し，文言が変わっていれば替える）．</summary>
    private static void OnSegmentsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var bar = (StackedBar)d;
        if (bar.CurrentToolTipText is not null)
        {
            // 並べ直す前で，ActualHeight は前の区分の高さのままなので，新しい区分の高さは，ここで計算する．
            bar.ShowToolTip(BarHeight(ValuesOf(bar.Segments), bar.Maximum, bar.PlotHeight));
        }
    }

    /// <summary>覚えたマウスの位置にある区分の文言を出す．区分がなければ消す．</summary>
    /// <param name="barHeight">いまの区分の棒の高さ．</param>
    private void ShowToolTip(double barHeight)
    {
        var segments = Segments ?? [];
        var index = SegmentAt(ValuesOf(segments), barHeight, barHeight - _mouseAboveBaseline);
        if (index < 0)
        {
            HideToolTip();
            return;
        }

        // 出す場所は，いまの部品を基準にする（区分が入れ替わって，並べ直す前は，前の高さのまま）．
        _toolTip.Show(segments[index].ToolTip, new Point(_mouseX, ActualHeight - _mouseAboveBaseline));
    }

    /// <summary>この部品が画面の木から外れたとき．</summary>
    private void OnUnloaded(object sender, RoutedEventArgs e) => HideToolTip();
}
