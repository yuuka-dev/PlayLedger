using System.Windows.Input;

namespace YuukaDev.PlayLedger.Viewer.Charts;

/// <summary>積み上げ棒の区分 1 つ．</summary>
/// <param name="SeriesIndex">色の番号（0 から）．null は「その他」の色．</param>
/// <param name="Value">大きさ．0 より大きい．同じ図の中では，同じ単位（週・月の画面は，秒）．</param>
/// <param name="ToolTip">マウスを載せたときの文言．</param>
public sealed record StackedBarSegment(int? SeriesIndex, double Value, string ToolTip);

/// <summary>列の名前の下に出す，色の印と名前（年間ハイライトの，その月の 1 位）．</summary>
/// <param name="SeriesIndex">色の番号（0 から）．null は「その他」の色．</param>
/// <param name="Name">名前．入りきらなければ，末尾を省略する．マウスを載せると，全部が出る．</param>
public sealed record StackedBarCaption(int? SeriesIndex, string Name);

/// <summary>積み上げ棒の図の，列 1 つ．</summary>
/// <param name="Label">棒の下に出す名前．</param>
/// <param name="TopText">棒の上に出す数字．出さないなら null．</param>
/// <param name="Segments">区分．下から積む順．棒がなければ空．</param>
/// <param name="Command">列を選んだときの命令．選べない列は null．</param>
/// <param name="Caption">
/// 列の名前の下に出す色の印と名前．出さないなら null．図の <see cref="StackedBarChart.CaptionHeight"/> が 0 なら，行がないので出ない．
/// </param>
public sealed record StackedBarColumn(
    string Label, string? TopText, IReadOnlyList<StackedBarSegment> Segments, ICommand? Command, StackedBarCaption? Caption = null);

/// <summary>積み上げ棒の図のデータ（<see cref="StackedBarChart"/> の <c>DataContext</c>）．</summary>
/// <param name="TickLabels">目盛りの値．上の線から順（いちばん上が Maximum）．線は，棒の領域を等分する．</param>
/// <param name="Maximum">図のいちばん上の値．0 より大きい．</param>
/// <param name="Columns">列．左から順．</param>
public sealed record StackedBarChartModel(IReadOnlyList<string> TickLabels, double Maximum, IReadOnlyList<StackedBarColumn> Columns);
