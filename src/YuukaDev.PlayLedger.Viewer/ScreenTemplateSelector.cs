using System.Windows;
using System.Windows.Controls;

namespace YuukaDev.PlayLedger.Viewer;

/// <summary>
/// 画面の裏側（<see cref="ScreenEntry.ViewModel"/>）に当てる画面を選ぶ．<c>MainWindow.xaml</c> の，右の中身の <c>ContentControl</c> に付ける．
/// 探すのは，ふつうの当て方と同じ，裏側の型に当ててある <c>DataTemplate</c>（<c>MainWindow.xaml</c> に書いてある）．
/// 付けるのは，画面の並びを入れ替えたとき（<see cref="ShellViewModel.Replace"/>）に，同じ型の裏側へ替わっても，画面の部品を作り直すため．
/// 付けないと，WPF は，同じ型の裏側に替わったときは当てる画面を選び直さず，前の部品を使い回して，<c>DataContext</c> だけを替える．
/// そうなると，XAML に直接書いた文言（<c>{l:Text ...}</c>）と，作ったときに引いた色が，前のまま残る（設計書 5.7）．
/// 選び直させるだけでは足りず，選んだものが，前と同じ <c>DataTemplate</c> だと，やはり使い回される．
/// そのため，<c>MainWindow.xaml</c> の <c>DataTemplate</c> は <c>x:Shared="False"</c>（探すたびに，新しいものができる）にしてある．
/// </summary>
public sealed class ScreenTemplateSelector : DataTemplateSelector
{
    /// <summary>
    /// 裏側の型（なければ，基になる型）に当ててある <c>DataTemplate</c> を探して返す．<c>DataTemplate</c> が <c>x:Shared="False"</c> なので，呼ぶたびに，新しいものを返す．
    /// 見つからないとき，裏側が null か <see cref="object"/>（<c>DataTemplate</c> を当てられない型）のときは，null を返す（WPF が，ふつうの当て方で探す）．
    /// </summary>
    /// <param name="item">画面の裏側．</param>
    /// <param name="container">画面の裏側を出す部品（ここから，リソースを探す）．</param>
    public override DataTemplate? SelectTemplate(object? item, DependencyObject container)
    {
        if (item is null || container is not FrameworkElement element)
        {
            return null;
        }

        // 裏側の型から，基になる型へたどる．object には，DataTemplate を当てられない（DataTemplateKey が受け付けない）ので，そこで止める．
        for (var type = item.GetType(); type is not null && type != typeof(object); type = type.BaseType)
        {
            if (element.TryFindResource(new DataTemplateKey(type)) is DataTemplate template)
            {
                return template;
            }
        }

        return null;
    }
}
