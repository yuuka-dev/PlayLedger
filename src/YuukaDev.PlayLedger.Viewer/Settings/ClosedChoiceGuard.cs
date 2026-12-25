using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 選ぶ部品（<c>ComboBox</c>）の，一覧を閉じたままでは，選びを替えない仕組み．添付プロパティ <see cref="KeepsChoiceWhileClosedProperty"/> を，部品に付けて使う．
/// WPF の <c>ComboBox</c> は，一覧を閉じたままでも，矢印キー，Home，End，マウスのホイールで，次の項目を選ぶ．
/// 選ぶとすぐに保存する欄では，見に来ただけの操作で，設定が替わって保存される．これを防ぐ．
/// 動き（閉じているとき）:
/// 矢印，Home，End，PageUp，PageDown は，一覧を開くだけにする（Shift，Ctrl，Windows を押していれば，開かず，何もしない）．
/// ホイールは，選びに使わず，同じ向きの知らせを，親へ渡す（欄の上でも，画面のスクロールが効くように）．
/// 開いている一覧の動きは，WPF の標準のまま（↑↓ は印を動かすだけで，Enter かクリックで決まり，Esc でやめる）．
/// Alt を押しているとき（Alt+↑↓ は，開く・閉じる），ほかのキー，日本語入力が処理しているキーには，触らない．
/// 打った文字で項目を選ぶ検索は，この仕組みでは防げないので，部品に <c>IsTextSearchEnabled="False"</c> を付ける．
/// UI のスレッドから使う．
/// </summary>
public sealed class ClosedChoiceGuard
{
    /// <summary>閉じたままの部品で，キーを押したときに，すること．</summary>
    internal enum KeyAction
    {
        /// <summary>触らない（WPF の標準の動きに任せる）．</summary>
        LeaveToWpf,

        /// <summary>一覧を開くだけにする（選びは替えない）．</summary>
        Open,

        /// <summary>何もせずに，処理したことにする（選びは替えず，一覧も開かない）．</summary>
        Swallow,
    }

    /// <summary>部品に付ける．真にすると，一覧を閉じたままでは，キーやホイールで選びを替えない．部品は <see cref="ComboBox"/> にする．</summary>
    public static readonly DependencyProperty KeepsChoiceWhileClosedProperty = DependencyProperty.RegisterAttached(
        "KeepsChoiceWhileClosed", typeof(bool), typeof(ClosedChoiceGuard), new PropertyMetadata(false, OnKeepsChoiceWhileClosedChanged));

    /// <summary>部品ごとの仕組み．<see cref="KeepsChoiceWhileClosedProperty"/> が真の間だけ持つ．</summary>
    private static readonly DependencyProperty InstanceProperty = DependencyProperty.RegisterAttached(
        "Instance", typeof(ClosedChoiceGuard), typeof(ClosedChoiceGuard));

    private readonly ComboBox _box;

    private ClosedChoiceGuard(ComboBox box)
    {
        _box = box;
        IsOpen = () => _box.IsDropDownOpen;
        Open = () => _box.SetCurrentValue(ComboBox.IsDropDownOpenProperty, true);
    }

    /// <summary>
    /// キーを押した知らせから，そのとき押している修飾キーを答える所．既定は，知らせを送ったキーボードの状態（実機の状態）．
    /// ウィンドウを出さないテストが，実機で Shift などが押されている間に動いても結果が変わらないよう，テストから差し替える．
    /// </summary>
    internal Func<KeyEventArgs, ModifierKeys> ModifiersOf { get; set; } = static e => e.KeyboardDevice.Modifiers;

    /// <summary>一覧が開いているかを答える所．画面に載せていない部品は開けないので，テストが差し替える．</summary>
    internal Func<bool> IsOpen { get; set; }

    /// <summary>一覧を開く所．画面に載せていない部品は開けないので，テストが差し替える．</summary>
    internal Action Open { get; set; }

    /// <summary>部品に，この仕組みが付いているか（<see cref="KeepsChoiceWhileClosedProperty"/> が真か）を，部品から取る．</summary>
    /// <param name="element">部品．</param>
    public static bool GetKeepsChoiceWhileClosed(DependencyObject element) => (bool)element.GetValue(KeepsChoiceWhileClosedProperty);

    /// <summary>部品に，この仕組みを付ける・外す．</summary>
    /// <param name="element">部品．<see cref="ComboBox"/> にする．</param>
    /// <param name="value">真なら付ける．偽なら外す．</param>
    public static void SetKeepsChoiceWhileClosed(DependencyObject element, bool value) => element.SetValue(KeepsChoiceWhileClosedProperty, value);

    /// <summary>部品に付いている仕組み．付いていなければ null．テストが，受け口を差し替えるために使う．</summary>
    /// <param name="box">部品．</param>
    internal static ClosedChoiceGuard? Of(DependencyObject box) => box.GetValue(InstanceProperty) as ClosedChoiceGuard;

    /// <summary>
    /// 押したキー（<paramref name="key"/>）と，押している修飾キー，一覧が開いているかで，すること（<see cref="KeyAction"/>）を決める．
    /// Alt を押しているときのキーは，<c>KeyEventArgs.Key</c> が <see cref="Key.System"/> になるので，ここでは対象のキーにならない．
    /// </summary>
    /// <param name="key">押したキー（<c>KeyEventArgs.Key</c>）．日本語入力が処理しているキーは <see cref="Key.ImeProcessed"/>．</param>
    /// <param name="modifiers">押している修飾キー．</param>
    /// <param name="isOpen">一覧が開いているか．</param>
    internal static KeyAction ActionFor(Key key, ModifierKeys modifiers, bool isOpen)
    {
        var movesChoice = key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown;
        if (!movesChoice || isOpen || modifiers.HasFlag(ModifierKeys.Alt))
        {
            return KeyAction.LeaveToWpf;
        }

        // WPF は Alt しか見ないので，ほかの修飾キーを押していても，閉じたままの選びが替わる．開きもせず，止める
        return modifiers == ModifierKeys.None ? KeyAction.Open : KeyAction.Swallow;
    }

    private static void OnKeepsChoiceWhileClosedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ComboBox box)
        {
            throw new ArgumentException("閉じたままの選びを守る仕組みは，選ぶ部品（ComboBox）にだけ付けられます．", nameof(d));
        }

        if ((bool)e.NewValue)
        {
            var guard = new ClosedChoiceGuard(box);
            box.SetValue(InstanceProperty, guard);
            box.PreviewKeyDown += guard.OnPreviewKeyDown;
            box.PreviewMouseWheel += guard.OnPreviewMouseWheel;
        }
        else if (Of(box) is { } guard)
        {
            box.PreviewKeyDown -= guard.OnPreviewKeyDown;
            box.PreviewMouseWheel -= guard.OnPreviewMouseWheel;
            box.ClearValue(InstanceProperty);
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var action = ActionFor(e.Key, ModifiersOf(e), IsOpen());
        if (action == KeyAction.LeaveToWpf)
        {
            return;
        }

        e.Handled = true;
        if (action == KeyAction.Open)
        {
            Open();
        }
    }

    /// <summary>
    /// 閉じた部品の上のホイール．処理したことにすると，WPF は，部品へ下りていく知らせのあとの <c>MouseWheel</c> を出さないので，
    /// 部品は選びを替えない．親へ，同じ向きの知らせを上げ直して，画面のスクロールに使えるようにする．
    /// </summary>
    private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (IsOpen())
        {
            return;
        }

        e.Handled = true;
        if (VisualTreeHelper.GetParent(_box) is UIElement parent)
        {
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        }
    }
}
