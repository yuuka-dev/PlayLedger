using System.Windows.Controls;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 「起動」の節の画面．<c>DataContext</c> には <see cref="StartupSectionViewModel"/> を渡す．
/// 表示の中身は <c>StartupSectionView.xaml</c> に書いてあり，ここには手順を持たない（調べる・入れる・切る・起こすの流れは <see cref="StartupSectionViewModel"/>）．
/// </summary>
public partial class StartupSectionView : UserControl
{
    /// <summary>画面を組み立てる．</summary>
    public StartupSectionView()
    {
        InitializeComponent();
    }
}
