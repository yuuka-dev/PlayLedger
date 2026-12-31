using System.Windows;

namespace YuukaDev.PlayLedger.Viewer.Declare;

/// <summary>
/// 「今日は出発する」の確認の窓．<c>DataContext</c> は <see cref="DeclareWindowModel"/>．
/// <c>ShowDialog</c> で出す．宣言するなら真，やめた（「やめる」，Esc，閉じる）なら偽が返る．
/// </summary>
public partial class DeclareWindow : Window
{
    private readonly DeclareWindowModel _model;

    /// <summary>窓を作る．出すのは呼び出す側．</summary>
    /// <param name="model">窓の裏側．</param>
    public DeclareWindow(DeclareWindowModel model)
    {
        _model = model;
        InitializeComponent();
        DataContext = model;
    }

    // 見せている出発の瞬間のまま宣言できるときだけ閉じる（替わっていたら，新しい終わりを見せて，もう一度押してもらう）．
    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        if (_model.Confirm())
        {
            DialogResult = true;
        }
    }
}
