using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace YuukaDev.PlayLedger.Viewer.Day;

/// <summary>
/// 帯 1 行ぶんを描く部品．3 時間ごとの縦の線と，帯（角丸 3）を描く．色はテーマから引く．
/// 帯は <see cref="Segments"/>（その日の中の位置），色は <see cref="SeriesIndex"/>（系列の色の番号）で決まる．
/// マウスを帯に載せると，その帯の文言がツールチップに出る．
/// ツールチップは，<c>ToolTip</c> プロパティには入れず，この部品が自分で持って，自分で開け閉めする．
/// WPF のツールチップの仕組みは，マウスの下の要素が変わったときにしか持ち主を探さず，この部品は 1 行ぜんたいで 1 つの要素なので，
/// 帯のないところから入って横にずらして帯に載せても，出ないため．
/// </summary>
public sealed class TimelineTrack : FrameworkElement
{
    /// <summary>帯の位置（<see cref="TimelineSegment"/> の並び）．</summary>
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<TimelineSegment>), typeof(TimelineTrack),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSegmentsChanged));

    /// <summary>帯の色の番号．色はテーマの <c>Series{n+1}Brush</c>（n は，この番号を <see cref="ViewerDefaults.SeriesCount"/> で割った余り）．</summary>
    public static readonly DependencyProperty SeriesIndexProperty = DependencyProperty.Register(
        nameof(SeriesIndex), typeof(int), typeof(TimelineTrack),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>部品の高さ（帯の行の高さ）．</summary>
    private const double TrackHeight = 18;

    /// <summary>帯の高さ．部品の縦の中央に置く．</summary>
    private const double BarHeight = 14;

    /// <summary>帯の最小の幅．どんなに短い帯でも，この幅は描く．</summary>
    private const double MinBarWidth = 3;

    /// <summary>帯の角丸の半径．</summary>
    private const double BarCornerRadius = 3;

    /// <summary>縦の線の数の元．幅を 8 つに分け，両端を含めて 9 本引く（24 時間を 3 時間ごと）．</summary>
    private const int GridDivisions = 8;

    /// <summary>縦の線の幅．</summary>
    private const double GridLineWidth = 1;

    /// <summary>縦の線の色の名前（テーマ）．</summary>
    private const string GridBrushKey = "GridBrush";

    /// <summary>帯の色の名前（テーマ）．番号は 0 から．色の数は <see cref="ViewerDefaults.SeriesCount"/>．</summary>
    private static readonly string[] SeriesBrushKeys = [.. Enumerable.Range(1, ViewerDefaults.SeriesCount).Select(n => $"Series{n}Brush")];

    /// <summary>ツールチップの背景の色の名前（テーマ）．</summary>
    private const string ToolTipBackgroundBrushKey = "NavSelectedBrush";

    /// <summary>ツールチップの文字の色の名前（テーマ）．</summary>
    private const string ToolTipForegroundBrushKey = "InkBrush";

    /// <summary>ツールチップの枠の色の名前（テーマ）．</summary>
    private const string ToolTipBorderBrushKey = "AxisBrush";

    /// <summary>ツールチップを，マウスの位置から右へずらす量．マウスの矢印に重ならないようにする．</summary>
    private const double ToolTipOffsetX = 12;

    /// <summary>ツールチップを，マウスの位置から下へずらす量．マウスの矢印に重ならないようにする．</summary>
    private const double ToolTipOffsetY = 20;

    /// <summary>
    /// この部品が，名前でテーマから引く色の名前のすべて（縦の線，帯の系列の色，ツールチップの色）．
    /// 名前の打ち間違いは，例外にならず，その色が出ないだけになるので，テーマにそろっているかを，テストが確かめるために見せる．
    /// </summary>
    internal static IReadOnlyList<string> ThemeBrushKeys { get; } =
        [GridBrushKey, .. SeriesBrushKeys, ToolTipBackgroundBrushKey, ToolTipForegroundBrushKey, ToolTipBorderBrushKey];

    /// <summary>帯の上に出すツールチップ．使い回して，中身と場所だけ入れ替える．初めて出すときに作る．</summary>
    private ToolTip? _toolTip;

    /// <summary>マウスの，この部品の中での最後の位置（ツールチップを出している間，新しい帯の一覧で見直すために覚える）．</summary>
    private Point _mouse;

    /// <summary>作る．縦の線と帯の縁がにじまないよう，ピクセルの境目に合わせて描く．</summary>
    public TimelineTrack()
    {
        SnapsToDevicePixels = true;

        // 一覧が入れ替わって，行が作り直されたとき（この部品が木から外れたとき）に，ツールチップを開いたまま残さない．
        Unloaded += OnUnloaded;
    }

    /// <summary>
    /// いまツールチップに出している文言．出していないときは null．
    /// ウィンドウのない部品（テストの中など）では，実際には開けないが，出すことにした文言はここに残る．
    /// </summary>
    internal string? CurrentToolTipText { get; private set; }

    /// <summary>帯の位置．ないとき（null）は，縦の線だけを描く．</summary>
    public IReadOnlyList<TimelineSegment>? Segments
    {
        get => (IReadOnlyList<TimelineSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    /// <summary>帯の色の番号（0〜）．</summary>
    public int SeriesIndex
    {
        get => (int)GetValue(SeriesIndexProperty);
        set => SetValue(SeriesIndexProperty, value);
    }

    /// <summary>
    /// 帯 1 本の，部品の中での場所．左端は <c>start × 幅</c>，幅は <c>(end − start) × 幅</c> と 3 の大きいほう．
    /// 右端からはみ出すなら左へ寄せる（左端の外には出ない）．高さは 14 で，部品の縦の中央に置く（高さ 18 なら上から 2）．
    /// </summary>
    /// <param name="start">帯の始まりの位置（0〜1）．</param>
    /// <param name="end">帯の終わりの位置（0〜1）．</param>
    /// <param name="width">部品の幅．</param>
    /// <param name="height">部品の高さ．</param>
    internal static Rect BarRect(double start, double end, double width, double height)
    {
        var barWidth = Math.Max((end - start) * width, MinBarWidth);
        var barHeight = Math.Min(BarHeight, height);
        var left = Math.Max(0, Math.Min(start * width, width - barWidth));
        return new Rect(left, (height - barHeight) / 2, barWidth, barHeight);
    }

    /// <summary>
    /// 横の位置 <paramref name="x"/> にある帯の番号．帯が重なっているところは，上に描かれる後ろの帯．帯がなければ -1．
    /// </summary>
    /// <param name="segments">帯．</param>
    /// <param name="x">部品の中での，横の位置．</param>
    /// <param name="width">部品の幅．</param>
    internal static int SegmentAt(IReadOnlyList<TimelineSegment> segments, double x, double width)
    {
        for (var i = segments.Count - 1; i >= 0; i--)
        {
            var bar = BarRect(segments[i].Start, segments[i].End, width, TrackHeight);
            if (x >= bar.Left && x <= bar.Right)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// 横の位置 <paramref name="x"/> にある帯の，ツールチップの文言．帯がなければ（帯の外，帯の一覧がない・空）null．
    /// どの帯の文言を出すかは，ここで決める（画面なしで確かめられる）．実際に開け閉めする部分は <see cref="OpenToolTip"/> と <see cref="HideToolTip"/>．
    /// </summary>
    /// <param name="segments">帯．</param>
    /// <param name="x">部品の中での，横の位置．</param>
    /// <param name="width">部品の幅．</param>
    internal static string? ToolTipTextAt(IReadOnlyList<TimelineSegment>? segments, double x, double width)
    {
        if (segments is null)
        {
            return null;
        }

        var index = SegmentAt(segments, x, width);
        return index < 0 ? null : segments[index].ToolTip;
    }

    /// <summary>
    /// マウスの位置にある帯の文言を，ツールチップに出す．帯の外では消す．
    /// 同じツールチップの部品を使い回すので，開いたままほかの帯へ移っても，文言が切り替わる（場所もマウスについていく）．
    /// </summary>
    /// <param name="mouse">この部品の中での，マウスの位置．</param>
    internal void UpdateToolTip(Point mouse)
    {
        var text = ToolTipTextAt(Segments, mouse.X, ActualWidth);
        if (text is null)
        {
            HideToolTip();
            return;
        }

        _mouse = mouse;
        CurrentToolTipText = text;
        OpenToolTip(text, mouse);
    }

    /// <summary>ツールチップを消す（開いていなければ，何もしない）．</summary>
    internal void HideToolTip()
    {
        CurrentToolTipText = null;
        if (_toolTip is { IsOpen: true })
        {
            _toolTip.IsOpen = false;
        }
    }

    /// <summary>
    /// ツールチップの色と字体を整える．色は，値を書かず，テーマの名前で，この部品から親をたどって引く（<c>Application</c> には頼らない）．
    /// 自分で持つツールチップは，この部品の木の外にあるので，テーマの色も，字体と大きさも，自動では引き継がない．そのため，ここで渡す．
    /// 色が見つからないときは，その色は決めない．
    /// </summary>
    /// <param name="toolTip">整えるツールチップ．</param>
    internal void ApplyToolTipLook(ToolTip toolTip)
    {
        if (TryFindResource(ToolTipBackgroundBrushKey) is Brush background)
        {
            toolTip.Background = background;
        }

        if (TryFindResource(ToolTipForegroundBrushKey) is Brush foreground)
        {
            toolTip.Foreground = foreground;
        }

        if (TryFindResource(ToolTipBorderBrushKey) is Brush border)
        {
            toolTip.BorderBrush = border;
        }

        toolTip.FontFamily = TextElement.GetFontFamily(this);
        toolTip.FontSize = TextElement.GetFontSize(this);
    }

    /// <summary>
    /// ツールチップを開く．中身を <paramref name="text"/> にして，マウスの少し右下に置く．マウスが動くたびに呼ばれ，場所と中身を追いかける．
    /// ウィンドウに載っていない部品（テストの中など）には，出す先がないので，何も開かない．
    /// </summary>
    private void OpenToolTip(string text, Point mouse)
    {
        if (PresentationSource.FromVisual(this) is null)
        {
            return;
        }

        var toolTip = _toolTip ??= new ToolTip
        {
            PlacementTarget = this,
            Placement = PlacementMode.Relative,

            // 右下にずらしてあるが，万一マウスの下に重なっても，マウスの動きを横取りしない．
            IsHitTestVisible = false,
        };

        if (!toolTip.IsOpen)
        {
            ApplyToolTipLook(toolTip);
        }

        toolTip.Content = text;
        toolTip.HorizontalOffset = mouse.X + ToolTipOffsetX;
        toolTip.VerticalOffset = mouse.Y + ToolTipOffsetY;
        toolTip.IsOpen = true;
    }

    /// <summary>帯の一覧が入れ替わったとき．ツールチップを出している間だけ，新しい一覧で見直す（帯がなくなっていれば消し，文言が変わっていれば替える）．</summary>
    private static void OnSegmentsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var track = (TimelineTrack)d;
        if (track.CurrentToolTipText is not null)
        {
            track.UpdateToolTip(track._mouse);
        }
    }

    /// <summary>この部品が画面の木から外れたとき．</summary>
    private void OnUnloaded(object sender, RoutedEventArgs e) => HideToolTip();

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width, TrackHeight);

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
    /// 描く．縦の線，帯の順（帯が線の上になる）．色は，この部品から親をたどって，テーマから引く（<c>Application</c> には頼らない）．
    /// 色が見つからないときは，その部分を描かない．
    /// </summary>
    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var width = ActualWidth;
        var height = ActualHeight;

        // 全体を透明で塗っておく．何も塗らないところは，マウスに反応しないため（帯のないところでも，ツールチップを消す動きを受ける）．
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));

        if (TryFindResource(GridBrushKey) is Brush gridBrush)
        {
            for (var i = 0; i <= GridDivisions; i++)
            {
                // 右端の線は，部品の内側に収める．
                var x = Math.Min(width * i / GridDivisions, width - GridLineWidth);
                drawingContext.DrawRectangle(gridBrush, null, new Rect(x, 0, GridLineWidth, height));
            }
        }

        if (Segments is { } segments && TryFindResource(SeriesBrushKeys[SeriesBrushIndex(SeriesIndex)]) is Brush barBrush)
        {
            foreach (var segment in segments)
            {
                var bar = BarRect(segment.Start, segment.End, width, height);
                drawingContext.DrawRoundedRectangle(barBrush, null, bar, BarCornerRadius, BarCornerRadius);
            }
        }
    }

    /// <summary>色の番号を，0 以上 <see cref="ViewerDefaults.SeriesCount"/> 未満に収める（負の値も）．</summary>
    private static int SeriesBrushIndex(int seriesIndex) =>
        ((seriesIndex % ViewerDefaults.SeriesCount) + ViewerDefaults.SeriesCount) % ViewerDefaults.SeriesCount;
}
