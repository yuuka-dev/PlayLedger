using System.Windows;
using System.Windows.Media;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>画面のテストが共有する，部品の木をたどる補助と，部品を並べる前の下ごしらえ．</summary>
public static class VisualTree
{
    /// <summary>
    /// 画面の拡大率に左右されないよう，一番外の部品の拡大率を 100% に決める（並べる前に呼ぶ）．
    /// ウィンドウに載せていない部品の拡大率は，PC の拡大率で決まる．拡大率が 100% でないと，並べるときの丸め（<c>UseLayoutRounding</c>）で
    /// 幅が少しずれ，ちょうどの値を比べるテストが，PC によって通ったり落ちたりする．
    /// </summary>
    /// <param name="root">並べる，一番外の部品（親がないもの）．</param>
    public static void PinDpi(Visual root) => VisualTreeHelper.SetRootDpi(root, new DpiScale(1.0, 1.0));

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
