using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 「記録するもの」の節の画面．<c>DataContext</c> には <see cref="RecordingSectionViewModel"/> を渡す．
/// 表示の中身は <c>RecordingSectionView.xaml</c> に書いてあり，ここには，2 つの枠を並べる向きの切り替え
/// （中身の幅が <see cref="ViewerDefaults.TwoColumnMinWidth"/> 以上なら横に 2 列，それより狭ければ縦に 1 列．幅が変わったら，並べ直す）と，
/// 入力欄の Enter の受け口だけを持つ．
/// 足す・消す・読み直すの手順は持たない（<see cref="RecordingSectionViewModel"/>）．
/// </summary>
public partial class RecordingSectionView : UserControl
{
    /// <summary>2 つの枠のあいだのあき．</summary>
    private const double PaneGap = 16;

    /// <summary>画面を組み立てる．</summary>
    public RecordingSectionView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// キーを押した知らせから，そのとき押している修飾キー（Shift，Ctrl，Alt，Windows）を答える所．既定は，知らせを送ったキーボードの状態（実機の状態）．
    /// 本物のキーの知らせは，実機の修飾キーの状態が見えるので，ウィンドウを出さないテストが，実機で Shift などが押されている間に動いても
    /// 結果が変わらないよう，テストから差し替える．
    /// </summary>
    internal Func<KeyEventArgs, ModifierKeys> ModifiersOf { get; set; } = static e => e.KeyboardDevice.Modifiers;

    /// <summary>
    /// 入力欄で，パターンを足すキー（<see cref="IsAddPatternKey"/>）を押したとき．「追加」と同じ命令を動かして，キーを処理した（<c>Handled</c>）ことにする．
    /// 入力欄の Enter を <c>KeyBinding</c> にしないのは，WPF の <c>KeyBinding</c> が，日本語入力（IME）が処理したキーでも，もとのキー（Enter）で照合するため．
    /// 変換を確定する Enter でも，「追加」が動いてしまう．日本語入力が処理しているキーは，<c>e.Key</c> が <see cref="Key.ImeProcessed"/> になるので，
    /// ここで <c>e.Key</c> を見れば，除ける．そのキーは，処理したことにせず，日本語入力へ任せる．
    /// 画面に裏側が渡っていない（<c>DataContext</c> がない）ときは，何もしない．
    /// </summary>
    private void OnPatternBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (!IsAddPatternKey(e.Key, ModifiersOf(e)) || DataContext is not RecordingSectionViewModel viewModel)
        {
            return;
        }

        e.Handled = true;
        viewModel.AddPatternCommand.Execute(null);
    }

    /// <summary>
    /// 入力欄で，このキーを押したとき，パターンを足すか．修飾キー（Shift，Ctrl，Alt，Windows）を押していない Enter だけ．
    /// 日本語入力が処理しているキー（<paramref name="key"/> が <see cref="Key.ImeProcessed"/>）と，ほかのキーでは，足さない．
    /// </summary>
    /// <param name="key">押したキー（<c>KeyEventArgs.Key</c>）．</param>
    /// <param name="modifiers">押している修飾キー．</param>
    internal static bool IsAddPatternKey(Key key, ModifierKeys modifiers) => key == Key.Enter && modifiers == ModifierKeys.None;

    /// <summary>
    /// 並べるときに使える幅（この画面の幅）で，枠の並べ方を決めてから，中身を並べる．
    /// 幅が変われば，並べ直すときに，また決まる（幅は，枠の並べ方に左右されない）．ちょうど <see cref="ViewerDefaults.TwoColumnMinWidth"/> は，2 列．
    /// </summary>
    /// <param name="constraint">使える大きさ．</param>
    protected override Size MeasureOverride(Size constraint)
    {
        PlacePanes(sideBySide: constraint.Width >= ViewerDefaults.TwoColumnMinWidth);
        return base.MeasureOverride(constraint);
    }

    /// <summary>2 つの枠を，横に 2 列（<paramref name="sideBySide"/>），または縦に 1 列に並べる．同じ並べ方を続けて指定しても，何も起きない．</summary>
    /// <param name="sideBySide">横に 2 列に並べるか．</param>
    private void PlacePanes(bool sideBySide)
    {
        if (sideBySide)
        {
            Place(FirstPane, row: 0, column: 0, columnSpan: 1, new Thickness(0, 0, PaneGap / 2, 0));
            Place(SecondPane, row: 0, column: 1, columnSpan: 1, new Thickness(PaneGap / 2, 0, 0, 0));
        }
        else
        {
            Place(FirstPane, row: 0, column: 0, columnSpan: 2, new Thickness(0, 0, 0, PaneGap));
            Place(SecondPane, row: 1, column: 0, columnSpan: 2, new Thickness(0));
        }
    }

    /// <summary>枠 1 つの位置（行，列，何列にまたがるか）と，まわりのあきを決める．</summary>
    private static void Place(FrameworkElement pane, int row, int column, int columnSpan, Thickness margin)
    {
        Grid.SetRow(pane, row);
        Grid.SetColumn(pane, column);
        Grid.SetColumnSpan(pane, columnSpan);
        pane.Margin = margin;
    }
}
