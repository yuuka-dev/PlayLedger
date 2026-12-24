using System.Windows.Controls;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 「表示」の節の画面．<c>DataContext</c> には <see cref="DisplaySectionViewModel"/> を渡す．
/// 表示の中身は <c>DisplaySectionView.xaml</c> に書いてあり，ここには手順を持たない（選んだときの流れは <see cref="DisplaySectionViewModel"/>）．
/// </summary>
public partial class DisplaySectionView : UserControl
{
    /// <summary>画面を組み立てる．</summary>
    public DisplaySectionView()
    {
        InitializeComponent();
    }
}
