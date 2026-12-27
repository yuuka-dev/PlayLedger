using System.Windows.Controls;

namespace YuukaDev.PlayLedger.Viewer.Periods;

/// <summary>
/// 週・月の画面．<c>DataContext</c> には <see cref="PeriodViewModel"/> を渡す．
/// 表示の中身は <c>PeriodView.xaml</c> に書いてあり，ここには手順を持たない（値を作るのは <see cref="PeriodViewModel"/>）．
/// </summary>
public partial class PeriodView : UserControl
{
    /// <summary>画面を組み立てる．</summary>
    public PeriodView()
    {
        InitializeComponent();
    }
}
