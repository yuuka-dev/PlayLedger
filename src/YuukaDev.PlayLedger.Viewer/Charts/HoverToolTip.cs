using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace YuukaDev.PlayLedger.Viewer.Charts;

/// <summary>
/// 部品が自分で持つツールチップ．帯の部品（<c>TimelineTrack</c>）と，積み上げ棒の部品（<see cref="StackedBar"/>）が使う．
/// 持ち主の <c>ToolTip</c> プロパティには入れず，持ち主が，文言と，出すか消すかを決めて呼ぶ．
/// WPF のツールチップの仕組みは，マウスの下の要素が変わったときにしか持ち主を探さず，持ち主は 1 つの要素の中で文言を切り替えるため．
/// </summary>
/// <param name="owner">ツールチップを出す部品．場所はこの部品を基準にし，色と字体はこの部品から引き継ぐ．</param>
internal sealed class HoverToolTip(FrameworkElement owner)
{
    /// <summary>ツールチップの背景の色の名前（テーマ）．</summary>
    private const string BackgroundBrushKey = "NavSelectedBrush";

    /// <summary>ツールチップの文字の色の名前（テーマ）．</summary>
    private const string ForegroundBrushKey = "InkBrush";

    /// <summary>ツールチップの枠の色の名前（テーマ）．</summary>
    private const string BorderBrushKey = "AxisBrush";

    /// <summary>ツールチップを，マウスの位置から右へずらす量．マウスの矢印に重ならないようにする．</summary>
    private const double OffsetX = 12;

    /// <summary>ツールチップを，マウスの位置から下へずらす量．マウスの矢印に重ならないようにする．</summary>
    private const double OffsetY = 20;

    /// <summary>テーマから引く色の名前（背景，文字，枠）．</summary>
    public static IReadOnlyList<string> ThemeBrushKeys { get; } = [BackgroundBrushKey, ForegroundBrushKey, BorderBrushKey];

    /// <summary>出すツールチップ．使い回して，中身と場所だけ入れ替える．初めて出すときに作る．</summary>
    private ToolTip? _toolTip;

    /// <summary>
    /// いま出している文言．出していないときは null．
    /// ウィンドウのない部品（テストの中など）では，実際には開けないが，出すことにした文言はここに残る．
    /// </summary>
    public string? CurrentText { get; private set; }

    /// <summary>
    /// 文言を出す（中身を <paramref name="text"/> にして，マウスの少し右下に置く）．
    /// 同じツールチップを使い回すので，出したまま呼び直すと，文言が切り替わり，場所もマウスについていく．
    /// ウィンドウに載っていない部品（テストの中など）には，出す先がないので，何も開かない．
    /// </summary>
    /// <param name="text">出す文言．</param>
    /// <param name="mouse">持ち主の中での，マウスの位置．</param>
    public void Show(string text, Point mouse)
    {
        CurrentText = text;
        if (PresentationSource.FromVisual(owner) is null)
        {
            return;
        }

        var toolTip = _toolTip ??= new ToolTip
        {
            PlacementTarget = owner,
            Placement = PlacementMode.Relative,

            // 右下にずらしてあるが，万一マウスの下に重なっても，マウスの動きを横取りしない．
            IsHitTestVisible = false,
        };

        if (!toolTip.IsOpen)
        {
            ApplyLook(toolTip);
        }

        toolTip.Content = text;
        toolTip.HorizontalOffset = mouse.X + OffsetX;
        toolTip.VerticalOffset = mouse.Y + OffsetY;
        toolTip.IsOpen = true;
    }

    /// <summary>ツールチップを消す（開いていなければ，何もしない）．</summary>
    public void Hide()
    {
        CurrentText = null;
        if (_toolTip is { IsOpen: true })
        {
            _toolTip.IsOpen = false;
        }
    }

    /// <summary>
    /// ツールチップの色と字体を整える．色は，値を書かず，テーマの名前で，持ち主から親をたどって引く（<c>Application</c> には頼らない）．
    /// 自分で持つツールチップは，持ち主の木の外にあるので，テーマの色も，字体と大きさも，自動では引き継がない．そのため，ここで渡す．
    /// 色が見つからないときは，その色は決めない．
    /// </summary>
    /// <param name="toolTip">整えるツールチップ．</param>
    internal void ApplyLook(ToolTip toolTip)
    {
        if (owner.TryFindResource(BackgroundBrushKey) is Brush background)
        {
            toolTip.Background = background;
        }

        if (owner.TryFindResource(ForegroundBrushKey) is Brush foreground)
        {
            toolTip.Foreground = foreground;
        }

        if (owner.TryFindResource(BorderBrushKey) is Brush border)
        {
            toolTip.BorderBrush = border;
        }

        toolTip.FontFamily = TextElement.GetFontFamily(owner);
        toolTip.FontSize = TextElement.GetFontSize(owner);
    }
}
