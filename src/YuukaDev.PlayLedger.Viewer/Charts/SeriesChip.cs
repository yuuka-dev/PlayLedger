using System.Windows;
using System.Windows.Media;

namespace YuukaDev.PlayLedger.Viewer.Charts;

/// <summary>色の印（10×10，角丸 2）．色は，描くたびにテーマから引く．凡例や表で，系列の色を示す．</summary>
public sealed class SeriesChip : FrameworkElement
{
    /// <summary>色の番号（0 から）．null は「その他」の色．</summary>
    public static readonly DependencyProperty SeriesIndexProperty = DependencyProperty.Register(
        nameof(SeriesIndex), typeof(int?), typeof(SeriesChip),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>印の 1 辺の長さ．</summary>
    private const double ChipSize = 10;

    /// <summary>印の角の丸みの半径．</summary>
    private const double Radius = 2;

    /// <summary>作る．縁がにじまないよう，ピクセルの境目に合わせて描く．</summary>
    public SeriesChip() => SnapsToDevicePixels = true;

    /// <summary>色の番号（0 から）．null は「その他」の色．</summary>
    public int? SeriesIndex
    {
        get => (int?)GetValue(SeriesIndexProperty);
        set => SetValue(SeriesIndexProperty, value);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) => new(ChipSize, ChipSize);

    /// <summary>引き伸ばして置かれても，10×10 のままにする（入れ物の中で，真ん中に置かれる）．</summary>
    protected override Size ArrangeOverride(Size finalSize) => new(ChipSize, ChipSize);

    /// <summary>描く．色は，この部品から親をたどって，テーマから引く．色が見つからないときは，描かない．</summary>
    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        if (TryFindResource(SeriesBrushes.KeyOf(SeriesIndex)) is Brush brush)
        {
            drawingContext.DrawRoundedRectangle(brush, null, new Rect(RenderSize), Radius, Radius);
        }
    }
}
