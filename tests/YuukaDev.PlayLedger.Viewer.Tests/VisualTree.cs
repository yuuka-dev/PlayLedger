using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 画面のテストが共有する，部品の木をたどる補助と，部品を並べるための下ごしらえ（結び付けを働かせる，ウィンドウの中身を並べる），
/// 部品を操作する補助（ボタンを押す，キーを押す）．
/// </summary>
public static class VisualTree
{
    /// <summary>
    /// ウィンドウに結び付かない，入力元の代役．本物の <see cref="KeyEventArgs"/> は，入力元（<see cref="PresentationSource"/>）がないと作れないが，
    /// 本物の入力元はウィンドウがないと作れない．キーを部品へ流すだけなら，入力元の中身は使われないので，何も持たない代役でよい．
    /// </summary>
    private sealed class NoWindowSource : PresentationSource
    {
        public override Visual RootVisual { get; set; } = null!;

        public override bool IsDisposed => false;

        protected override CompositionTarget GetCompositionTargetCore() => null!;
    }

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
    /// 入力の優先度までに頼まれた処理を，全部済ませる（押せるように戻ったあとの，フォーカスを戻す頼みなど）．
    /// 結び付けだけなら <see cref="FlushBindings"/> でよい（こちらは，それより低い優先度の処理まで動かす）．
    /// </summary>
    public static void FlushInput() => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Input, new Action(() => { }));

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

    /// <summary>
    /// 部品に，キーを押した知らせ（<see cref="Keyboard.KeyDownEvent"/>）を，本物の <see cref="KeyEventArgs"/> で送る．
    /// 本物のキー入力は，ウィンドウを出さないと起こせないので，入力元は代役（<see cref="NoWindowSource"/>）にする．
    /// 修飾キー（Shift など）は，実機のキーボードの状態が見える（<c>e.KeyboardDevice.Modifiers</c>）ので，
    /// 受け取る側が修飾キーを見るなら，その読み取りを，テストから差し替えられる形にして，実機の状態に左右されないようにする．
    /// </summary>
    /// <param name="target">キーを受け取る部品．</param>
    /// <param name="key">押すキー．</param>
    /// <returns>送った知らせ．受け口が処理したか（<see cref="RoutedEventArgs.Handled"/>）を見られる．</returns>
    public static KeyEventArgs PressKey(UIElement target, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, new NoWindowSource(), 0, key) { RoutedEvent = Keyboard.KeyDownEvent };
        target.RaiseEvent(args);
        return args;
    }

    /// <summary>
    /// 部品に，キーを押した知らせのうち，部品へ下りていく側（<see cref="Keyboard.PreviewKeyDownEvent"/>）だけを送る．
    /// 入力元などの事情は <see cref="PressKey"/> と同じ．
    /// </summary>
    /// <param name="target">キーを受け取る部品．</param>
    /// <param name="key">押すキー．</param>
    /// <returns>送った知らせ．</returns>
    public static KeyEventArgs PressPreviewKey(UIElement target, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, new NoWindowSource(), 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(args);
        return args;
    }

    /// <summary>
    /// 本物のキー入力と同じ順で，部品にキーを押した知らせを送る．先に <see cref="PressPreviewKey"/> を送り，処理されなければ，
    /// 同じ知らせを <see cref="Keyboard.KeyDownEvent"/> として送る（WPF も，PreviewKeyDown が処理されたキーでは，KeyDown を出さない）．
    /// </summary>
    /// <param name="target">キーを受け取る部品．</param>
    /// <param name="key">押すキー．</param>
    /// <returns>送った知らせ．</returns>
    public static KeyEventArgs PressKeyThroughPreview(UIElement target, Key key)
    {
        var args = PressPreviewKey(target, key);
        if (!args.Handled)
        {
            args.RoutedEvent = Keyboard.KeyDownEvent;
            target.RaiseEvent(args);
        }

        return args;
    }

    /// <summary>
    /// 日本語入力（IME）が処理しているときに押したキーを，部品に送る．IME が処理したキーは，<c>Key</c> が <see cref="Key.ImeProcessed"/> になり，
    /// もとのキー（変換を確定する Enter なら Enter）は <c>ImeProcessedKey</c> に入る．
    /// 「処理した」と印を付ける入口（<c>KeyEventArgs.MarkImeProcessed</c>）は，WPF の非公開の入口なので，リフレクションで呼ぶ．
    /// 名前が変わったら，黙って通らずに，ここで落ちる．
    /// </summary>
    /// <param name="target">キーを受け取る部品．</param>
    /// <param name="key">IME が処理した，もとのキー．</param>
    /// <returns>送った知らせ．</returns>
    public static KeyEventArgs PressKeyWhileComposing(UIElement target, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, new NoWindowSource(), 0, key) { RoutedEvent = Keyboard.KeyDownEvent };
        var mark = typeof(KeyEventArgs).GetMethod("MarkImeProcessed", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(mark);
        mark.Invoke(args, null);
        Assert.Equal(Key.ImeProcessed, args.Key);
        Assert.Equal(key, args.ImeProcessedKey);
        target.RaiseEvent(args);
        return args;
    }

    /// <summary>その部品と，見た目の木の上のすべての親が，Collapsed や Hidden になっていない（ウィンドウがなくても調べられる）．</summary>
    /// <param name="element">調べる部品．</param>
    public static bool IsShown(UIElement element)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is UIElement { Visibility: not Visibility.Visible })
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 部品を入れるだけの入れ物（型がちょうど <see cref="ItemsControl"/> か <see cref="ContentControl"/> のもの．
    /// <c>ListBox</c> や <c>Button</c> のような，それを継承した操作する部品は含めない）を，見た目の木からすべて返す（木の順）．
    /// </summary>
    /// <param name="root">たどり始める部品（これ自身は含めない）．</param>
    public static IEnumerable<Control> PlainContainers(DependencyObject root) =>
        Descendants<Control>(root).Where(control => control.GetType() == typeof(ItemsControl) || control.GetType() == typeof(ContentControl));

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
