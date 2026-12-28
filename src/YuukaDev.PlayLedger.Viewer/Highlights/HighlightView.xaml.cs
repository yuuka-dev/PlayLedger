using System.Windows.Controls;

namespace YuukaDev.PlayLedger.Viewer.Highlights;

/// <summary>
/// 年間ハイライトの画面．<c>DataContext</c> には <see cref="HighlightViewModel"/> を渡す．
/// 表示の中身は <c>HighlightView.xaml</c> に書いてあり，ここには手順を持たない（値を作るのは <see cref="HighlightViewModel"/>）．
/// </summary>
public partial class HighlightView : UserControl
{
    /// <summary>画面を組み立てる．</summary>
    public HighlightView()
    {
        InitializeComponent();
    }
}
