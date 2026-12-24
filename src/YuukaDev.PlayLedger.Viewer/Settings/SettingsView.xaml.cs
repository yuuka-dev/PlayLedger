using System.Windows.Controls;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 設定の画面．左に見出しの列，右に選んだ節の名前と中身を出す．<c>DataContext</c> には <see cref="SettingsViewModel"/> を渡す．
/// 表示の中身は <c>SettingsView.xaml</c> に書いてあり，ここには，見出しの選択が外れたときの選び直しだけを持つ．
/// </summary>
public partial class SettingsView : UserControl
{
    /// <summary>画面を組み立てる．</summary>
    public SettingsView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// 見出しの選択が外れたとき．見出しは，いつも 1 つを選んだ状態にしたいので，選び直す（枠のナビ <c>MainWindow</c> と同じ）．
    /// 外れるのは，項目を Ctrl を押しながらクリックしたとき．<see cref="SettingsViewModel.Selected"/> は null を受け付けず，見ている節は変わらないが，
    /// ここで選び直さないと，見出しのどの項目も選ばれない見た目になる．
    /// </summary>
    private void OnHeadingSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count == 0 && e.RemovedItems.Count > 0)
        {
            // SelectedItem への代入では選び直せない（選択が外れて null が入ると，結び付けが，SelectedItem の値だけを元の項目に戻すため，
            // 代入しても値が同じで，何も起きない）．位置（SelectedIndex）で選ぶ．
            var list = (ListBox)sender;
            list.SelectedIndex = list.Items.IndexOf(e.RemovedItems[0]);
        }
    }
}
