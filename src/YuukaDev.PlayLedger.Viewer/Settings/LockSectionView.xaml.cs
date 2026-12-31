using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 「出発ロック」の節の画面．<c>DataContext</c> には <see cref="LockSectionViewModel"/> を渡す．
/// 表示の中身は <c>LockSectionView.xaml</c> に書いてあり，ここには，入力欄の確定の受け口（Enter と，フォーカスが外れたとき）だけを持つ．
/// 保存や，止める役・自動起動の操作の手順は持たない（<see cref="LockSectionViewModel"/>）．
/// </summary>
public partial class LockSectionView : UserControl
{
    /// <summary>画面を組み立てる．</summary>
    public LockSectionView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// キーを押した知らせから，そのとき押している修飾キーを答える所．既定は実機の状態．
    /// テストが，実機のキーボードの状態に左右されないように差し替える（<see cref="RecordingSectionView"/> と同じ）．
    /// </summary>
    internal Func<KeyEventArgs, ModifierKeys> ModifiersOf { get; set; } = static e => e.KeyboardDevice.Modifiers;

    /// <summary>
    /// 入力欄で，このキーを押したとき，確定するか．修飾キーを押していない Enter だけ．
    /// 日本語入力が処理しているキー（<see cref="Key.ImeProcessed"/>．変換を確定する Enter）では，確定しない．
    /// </summary>
    /// <param name="key">押したキー（<c>KeyEventArgs.Key</c>）．</param>
    /// <param name="modifiers">押している修飾キー．</param>
    internal static bool IsCommitKey(Key key, ModifierKeys modifiers) => key == Key.Enter && modifiers == ModifierKeys.None;

    // 曜日の時刻の欄の Enter で，その曜日を確定する．
    private void OnWeekdayKeyDown(object sender, KeyEventArgs e)
    {
        if (!IsCommitKey(e.Key, ModifiersOf(e)) || sender is not FrameworkElement { DataContext: WeekdayRow row })
        {
            return;
        }

        e.Handled = true;
        row.CommitCommand.Execute(null);
    }

    // 曜日の時刻の欄からフォーカスが外れたら，確定する（変えていなければ，裏側は何もしない）．
    private void OnWeekdayLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WeekdayRow row })
        {
            row.CommitCommand.Execute(null);
        }
    }

    // 既定の出発の時刻の欄の Enter で，確定する（曜日の欄と同じ）．
    // async void にするのは，結果の Task を捨てずに await して，例外を UI の文脈へ流すため（次の受け口も同じ）．
    private async void OnDefaultDepartureKeyDown(object sender, KeyEventArgs e)
    {
        if (!IsCommitKey(e.Key, ModifiersOf(e)) || DataContext is not LockSectionViewModel viewModel)
        {
            return;
        }

        e.Handled = true;
        await viewModel.CommitDefaultDepartureAsync();
    }

    // 既定の出発の時刻の欄からフォーカスが外れたら，確定する（変えていなければ，裏側は何もしない）．
    private async void OnDefaultDepartureLostFocus(object sender, RoutedEventArgs e)
    {
        if (DataContext is LockSectionViewModel viewModel)
        {
            await viewModel.CommitDefaultDepartureAsync();
        }
    }

    // 「その日だけ」を足す欄（日付，時刻）の Enter で，「足す」と同じ命令を動かす（除外する exe の入力欄と同じ）．
    private void OnNewOverrideKeyDown(object sender, KeyEventArgs e)
    {
        if (!IsCommitKey(e.Key, ModifiersOf(e)) || DataContext is not LockSectionViewModel viewModel)
        {
            return;
        }

        e.Handled = true;
        viewModel.AddOverrideCommand.Execute(null);
    }
}
