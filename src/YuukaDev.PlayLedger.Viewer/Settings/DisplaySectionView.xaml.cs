using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 「表示」の節の画面．<c>DataContext</c> には <see cref="DisplaySectionViewModel"/> を渡す．
/// 表示の中身は <c>DisplaySectionView.xaml</c> に書いてあり，ここには手順を持たない（選んだときの流れは <see cref="DisplaySectionViewModel"/>）．
/// 持つのは，読み込まれたとき（<c>Loaded</c>）に，裏側が頼んだ部品へフォーカスを入れること（<see cref="DisplaySectionViewModel.Focus"/>）だけ．
/// 言語やテーマを替えると，画面が作り直されて，操作していた部品も新しい部品に替わり，フォーカスが外れる．それを，新しい画面が，同じ種類の部品へ入れ直す．
/// </summary>
public partial class DisplaySectionView : UserControl
{
    /// <summary>画面を組み立てる．</summary>
    public DisplaySectionView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>
    /// 読み込まれたとき．裏側が頼んだ先（<see cref="DisplaySectionViewModel.TakeFocus"/>）の部品へ，フォーカスを入れる．
    /// 頼みがなければ（最初の組み立て，もう入れたあと）何もしない．裏側が渡っていないときも，何もしない．
    /// 頼みは，受け取った時点で消える．同じ裏側に，別の節から戻って新しい画面が読み込まれても，フォーカスを奪い直さない．
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not DisplaySectionViewModel viewModel)
        {
            return;
        }

        UIElement? target = viewModel.TakeFocus() switch
        {
            DisplayFocus.Language => LanguageBox,
            DisplayFocus.Theme => FindCheckedThemeButton(ThemeList),
            _ => null,
        };

        target?.Focus();
    }

    /// <summary>テーマのボタンのうち，選ばれているもの（見た目の木をたどって探す）．なければ null．</summary>
    /// <param name="root">たどり始める部品（テーマのボタンを並べた所）．</param>
    private static RadioButton? FindCheckedThemeButton(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is RadioButton { IsChecked: true } button)
            {
                return button;
            }

            if (FindCheckedThemeButton(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
