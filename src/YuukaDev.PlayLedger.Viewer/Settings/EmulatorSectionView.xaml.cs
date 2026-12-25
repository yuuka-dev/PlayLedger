using System.Windows.Controls;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 「エミュレータ」の節の画面．<c>DataContext</c> には <see cref="EmulatorSectionViewModel"/> を渡す．
/// 表示の中身は <c>EmulatorSectionView.xaml</c> に書いてあり，ここには手順を持たない（足す・種類を選ぶ・消すの流れは <see cref="EmulatorSectionViewModel"/>）．
/// </summary>
public partial class EmulatorSectionView : UserControl
{
    /// <summary>画面を組み立てる．</summary>
    public EmulatorSectionView()
    {
        InitializeComponent();
    }
}
