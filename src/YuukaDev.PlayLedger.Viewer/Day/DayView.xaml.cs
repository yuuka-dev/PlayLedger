using System.Windows.Controls;

namespace YuukaDev.PlayLedger.Viewer.Day;

/// <summary>
/// 日の画面．<c>DataContext</c> には <see cref="DayViewModel"/> を渡す．
/// 表示の中身は <c>DayView.xaml</c> に書いてあり，ここには手順を持たない（値を作るのは <see cref="DayViewModel"/>）．
/// </summary>
public partial class DayView : UserControl
{
    /// <summary>画面を組み立てる．</summary>
    public DayView()
    {
        InitializeComponent();
    }
}
