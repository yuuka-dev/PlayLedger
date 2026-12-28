using System.Windows;
using System.Windows.Controls;

namespace YuukaDev.PlayLedger.Viewer.Charts;

/// <summary>
/// 積み上げ棒の図．<c>DataContext</c> は <see cref="StackedBarChartModel"/>．
/// 並べ方は XAML にある．棒は <see cref="StackedBar"/> が描く．
/// </summary>
public partial class StackedBarChart : UserControl
{
    /// <summary>棒の領域の高さ．</summary>
    public static readonly DependencyProperty PlotHeightProperty = DependencyProperty.Register(
        nameof(PlotHeight), typeof(double), typeof(StackedBarChart), new PropertyMetadata(150.0));

    /// <summary>棒の幅の上限．</summary>
    public static readonly DependencyProperty MaxBarWidthProperty = DependencyProperty.Register(
        nameof(MaxBarWidth), typeof(double), typeof(StackedBarChart), new PropertyMetadata(44.0));

    /// <summary>列の名前の下の行の高さ．</summary>
    public static readonly DependencyProperty CaptionHeightProperty = DependencyProperty.Register(
        nameof(CaptionHeight), typeof(double), typeof(StackedBarChart), new PropertyMetadata(0.0));

    /// <summary>作る．</summary>
    public StackedBarChart() => InitializeComponent();

    /// <summary>棒の領域の高さ．値が <see cref="StackedBarChartModel.Maximum"/> の棒が，この高さになる．</summary>
    public double PlotHeight
    {
        get => (double)GetValue(PlotHeightProperty);
        set => SetValue(PlotHeightProperty, value);
    }

    /// <summary>棒の幅の上限．</summary>
    public double MaxBarWidth
    {
        get => (double)GetValue(MaxBarWidthProperty);
        set => SetValue(MaxBarWidthProperty, value);
    }

    /// <summary>列の名前の下の行（<see cref="StackedBarColumn.Caption"/>）の高さ．0 なら，行を取らない（既定）．</summary>
    public double CaptionHeight
    {
        get => (double)GetValue(CaptionHeightProperty);
        set => SetValue(CaptionHeightProperty, value);
    }
}
