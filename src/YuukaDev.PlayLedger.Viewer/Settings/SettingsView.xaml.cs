using System.Windows.Controls;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 設定の画面．左に見出しの列，右に選んだ節の名前と中身を出す．<c>DataContext</c> には <see cref="SettingsViewModel"/> を渡す．
/// 表示の中身は <c>SettingsView.xaml</c> に書いてあり，ここには，見出しの選択が変わったときの処理
/// （選択が外れたときの選び直しと，別の節へ替わったときの読み直し）だけを持つ．
/// </summary>
public partial class SettingsView : UserControl
{
    /// <summary>画面を組み立てる．</summary>
    public SettingsView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// 見出しの選択が変わったとき．
    /// 選択が外れたとき（外れた項目だけがある）は，見出しは，いつも 1 つを選んだ状態にしたいので，選び直す（枠のナビ <c>MainWindow</c> と同じ）．
    /// 外れるのは，項目を Ctrl を押しながらクリックしたとき．<see cref="SettingsViewModel.Selected"/> は null を受け付けず，見ている節は変わらないが，
    /// ここで選び直さないと，見出しのどの項目も選ばれない見た目になる．この選び直しでは，読み直さない．
    /// 前の節から別の節へ替わったとき（外れた項目と，選ばれた項目の両方がある）は，新しく見る節を 1 回読み直す（「起動」の節を選んだときの自動起動の確認など）．
    /// 画面を読み込んだときの最初の選択（選ばれた項目だけがある）では読み直さない．最初の読み直しは，ウィンドウが配る．
    /// </summary>
    /// <remarks>
    /// async void．結果の Task を捨てずに await するので，中で起きた例外は，UI のスレッドの文脈へ戻って投げ直され，
    /// 起動時に仕掛けた「予期しない例外」の受け口（<c>DispatcherUnhandledException</c>）に届く（<c>MainWindow</c> の受け口と同じ書き方）．
    /// </remarks>
    private async void OnHeadingSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count == 0 && e.RemovedItems.Count > 0)
        {
            // SelectedItem への代入では選び直せない（選択が外れて null が入ると，結び付けが，SelectedItem の値だけを元の項目に戻すため，
            // 代入しても値が同じで，何も起きない）．位置（SelectedIndex）で選ぶ．
            var list = (ListBox)sender;
            list.SelectedIndex = list.Items.IndexOf(e.RemovedItems[0]);
            return;
        }

        // SelectedItem の結び付けは，この知らせより前に，見ている節（SettingsViewModel.Selected）を新しい節に替えている．
        if (e.AddedItems.Count > 0 && e.RemovedItems.Count > 0 && DataContext is SettingsViewModel settings)
        {
            await settings.RefreshAsync();
        }
    }
}
