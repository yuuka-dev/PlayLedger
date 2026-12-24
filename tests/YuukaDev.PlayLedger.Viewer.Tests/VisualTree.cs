using System.Reflection;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 画面のテストが共有する，部品の木をたどる補助と，部品を並べるための下ごしらえ（結び付けを働かせる，ウィンドウの中身を並べる），
/// 部品を操作する補助（ボタンを押す）．
/// </summary>
public static class VisualTree
{
    /// <summary>
    /// 画面の拡大率に左右されないよう，一番外の部品の拡大率を 100% に決める（並べる前に呼ぶ）．
    /// ウィンドウに載せていない部品の拡大率は，PC の拡大率で決まる．拡大率が 100% でないと，並べるときの丸め（<c>UseLayoutRounding</c>）で
    /// 幅が少しずれ，ちょうどの値を比べるテストが，PC によって通ったり落ちたりする．
    /// </summary>
    /// <param name="root">並べる，一番外の部品（親がないもの）．</param>
    public static void PinDpi(Visual root) => VisualTreeHelper.SetRootDpi(root, new DpiScale(1.0, 1.0));

    /// <summary>
    /// XAML の結び付けを働かせる．結び付けは，ウィンドウを作った直後ではなく，ディスパッチャが次に処理するとき（DataBind の優先度）に働く．
    /// 製品ではメッセージが回るので気にならないが，テストでは回らないので，ここで 1 回処理させる．
    /// </summary>
    public static void FlushBindings() => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => { }));

    /// <summary>
    /// ウィンドウの中身を，出さずに並べる（最初の 1100×720）．出していないウィンドウは，自分では並べない（見た目の木ができない）ので，
    /// 中身（一番外の部品）を直接並べる．結び付けも働かせる．返すのは，その一番外の部品（見た目の木をたどる元になる）．
    /// </summary>
    /// <param name="window">並べるウィンドウ（出していないもの）．</param>
    public static FrameworkElement LayoutOf(Window window)
    {
        FlushBindings();
        var root = Assert.IsAssignableFrom<FrameworkElement>(window.Content);
        PinDpi(root);
        root.Measure(new Size(1100, 720));
        root.Arrange(new Rect(0, 0, 1100, 720));
        root.UpdateLayout();
        return root;
    }

    /// <summary>ボタンを押す．押した動き（選ぶ → 命令を実行）は <c>ButtonBase.OnClick</c> が受け持つので，マウスを使わずに，それを呼ぶ．</summary>
    /// <param name="button">押すボタン．</param>
    public static void Click(ButtonBase button)
    {
        var method = typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method.Invoke(button, null);
    }

    /// <summary>見た目の木をたどって，指定した型の部品をすべて返す（木の順）．</summary>
    /// <typeparam name="T">探す部品の型．</typeparam>
    /// <param name="root">たどり始める部品（これ自身は含めない）．</param>
    public static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in Descendants<T>(child))
            {
                yield return descendant;
            }
        }
    }
}
