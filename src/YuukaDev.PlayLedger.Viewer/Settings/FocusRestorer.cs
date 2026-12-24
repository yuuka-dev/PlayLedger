using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 部品を入れた入れ物（保存している間，中の部品をすべて押せなくする <c>Grid</c> など）が，押せなくなって，押せるように戻ったとき，
/// 押せなくなる前にキーボードのフォーカスを持っていた部品へ，フォーカスを戻す．添付プロパティ <see cref="RestoresFocusProperty"/> を，入れ物に付けて使う．
/// WPF は，フォーカスのある部品が押せなくなると，その部品からキーボードのフォーカスを外し，押せるように戻っても，戻さない．
/// そのため，入力欄で Enter を押して足したあと，続けて打てず，クリックか Tab が要る．これを防ぐ（節の画面が，共通で使う）．
/// 動き: 入れ物が押せなくなるとき，その中でフォーカスを持っている部品を覚える（入れ物の外の部品や，どこにもなければ，覚えない）．
/// 押せるように戻ったら，中の部品が押せる状態に直ってから（入力の優先度で頼む），覚えた部品へフォーカスを戻す．
/// ただし，覚えた部品がもう入れ物の中にない（行の「削除」を押して，行が消えた），見えない，その部品だけ押せない，ときは，何もしない．
/// 押せなくなっている間に，利用者が，入れ物の外の，祖先でもない部品（選んだ見出し，枠の上のボタンなど）へフォーカスを移していたときも，何もしない
/// （利用者が選んだものを，奪わない．戻すときに，いまフォーカスを持っているのが，どこにもない，入れ物の中，入れ物の祖先のどれかのときだけ戻す）．
/// UI のスレッドから使う．
/// </summary>
public sealed class FocusRestorer
{
    /// <summary>
    /// 入れ物に付ける．真にすると，入れ物が押せなくなるとき，その中でキーボードのフォーカスを持っている部品を覚え，
    /// 押せるように戻ったとき，その部品へフォーカスを戻す．入れ物は <see cref="UIElement"/> にする．
    /// </summary>
    public static readonly DependencyProperty RestoresFocusProperty = DependencyProperty.RegisterAttached(
        "RestoresFocus", typeof(bool), typeof(FocusRestorer), new PropertyMetadata(false, OnRestoresFocusChanged));

    /// <summary>入れ物ごとの状態（覚えた部品）．<see cref="RestoresFocusProperty"/> が真の間だけ持つ．</summary>
    private static readonly DependencyProperty InstanceProperty = DependencyProperty.RegisterAttached(
        "Instance", typeof(FocusRestorer), typeof(FocusRestorer));

    private readonly UIElement _container;

    /// <summary>入れ物が押せなくなったときに，その中でフォーカスを持っていた部品．なければ null．部品を握り続けないよう，弱い参照で持つ．</summary>
    private WeakReference<IInputElement>? _remembered;

    private FocusRestorer(UIElement container)
    {
        _container = container;
    }

    /// <summary>
    /// いま，キーボードのフォーカスを持っている部品を答える所．入れ物が押せなくなるとき（覚える）と，戻すとき（奪ってよい相手か見る）の両方で呼ぶ．
    /// ウィンドウを出さないテストで，差し替える（本物のフォーカスは，ウィンドウがないと入らない）．
    /// </summary>
    internal Func<IInputElement?> FocusedElement { get; set; } = static () => Keyboard.FocusedElement;

    /// <summary>部品にフォーカスを入れる所．入ったら true．ウィンドウを出さないテストで，差し替える．</summary>
    internal Func<IInputElement, bool> Focus { get; set; } = static element => element.Focus();

    /// <summary>いま覚えている部品（入れ物が押せなくなったときに，その中でフォーカスを持っていたもの）．覚えていない，または部品がもうなければ null．テストが，覚えたかを確かめるために見る．</summary>
    internal IInputElement? Remembered => _remembered is { } remembered && remembered.TryGetTarget(out var element) ? element : null;

    /// <summary>入れ物に，フォーカスを戻す仕組みが付いているか（<see cref="RestoresFocusProperty"/> が真か）を，入れ物から取る．</summary>
    /// <param name="element">入れ物．</param>
    public static bool GetRestoresFocus(DependencyObject element) => (bool)element.GetValue(RestoresFocusProperty);

    /// <summary>入れ物に，フォーカスを戻す仕組みを付ける・外す．</summary>
    /// <param name="element">入れ物．<see cref="UIElement"/> にする．</param>
    /// <param name="value">真なら付ける．偽なら外す．</param>
    public static void SetRestoresFocus(DependencyObject element, bool value) => element.SetValue(RestoresFocusProperty, value);

    /// <summary>入れ物に付いている，フォーカスを戻す仕組み．付いていなければ null．テストが，受け口を差し替えるために使う．</summary>
    /// <param name="container">入れ物．</param>
    internal static FocusRestorer? Of(DependencyObject container) => container.GetValue(InstanceProperty) as FocusRestorer;

    private static void OnRestoresFocusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement container)
        {
            throw new ArgumentException("フォーカスを戻す仕組みは，部品（UIElement）にだけ付けられます．", nameof(d));
        }

        if ((bool)e.NewValue)
        {
            var restorer = new FocusRestorer(container);
            container.SetValue(InstanceProperty, restorer);
            container.IsEnabledChanged += restorer.OnIsEnabledChanged;
        }
        else if (Of(container) is { } restorer)
        {
            container.IsEnabledChanged -= restorer.OnIsEnabledChanged;
            container.ClearValue(InstanceProperty);
        }
    }

    /// <summary>入れ物が，押せなくなった／押せるように戻った．</summary>
    private void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if ((bool)e.NewValue)
        {
            RestoreLater();
        }
        else
        {
            Remember();
        }
    }

    /// <summary>入れ物が押せなくなるとき．中でフォーカスを持っている部品を覚える．入れ物の外の部品や，どこにもなければ，覚えない（前に覚えたものも忘れる）．</summary>
    private void Remember()
    {
        var focused = FocusedElement();
        _remembered = focused is DependencyObject element && IsInside(element)
            ? new WeakReference<IInputElement>(focused)
            : null;
    }

    /// <summary>
    /// 入れ物が押せるように戻ったとき．覚えた部品があれば，あとで戻すよう頼む．
    /// この通知は，入れ物の変化を知らせる時点のもので，中の部品は，まだ押せない状態のまま（入れ物の変化は，このあとで中の部品へ伝わる）．
    /// 入力の優先度で頼むので，伝わったあと（WPF がフォーカスを見直す処理のあと）に動く．
    /// 押せるように戻る前には，必ず押せなくなる通知が来て，覚え直す（覚えたものが，古いまま残って，戻ることはない）．
    /// </summary>
    private void RestoreLater()
    {
        if (_remembered is not { } remembered)
        {
            return;
        }

        _container.Dispatcher.InvokeAsync(() => Restore(remembered), DispatcherPriority.Input);
    }

    /// <summary>
    /// 覚えた部品が，まだ入れ物の中にあり，見えていて，押せて，いまのフォーカスの持ち主が，戻してよい相手（<see cref="MayTakeFocusBack"/>）なら，フォーカスを戻す．
    /// </summary>
    private void Restore(WeakReference<IInputElement> remembered)
    {
        if (remembered.TryGetTarget(out var element)
            && element is DependencyObject target
            && IsInside(target)
            && IsShown(target)
            && IsEnabled(target)
            && MayTakeFocusBack())
        {
            Focus(element);
        }
    }

    /// <summary>
    /// いま，キーボードのフォーカスを持っているのが，戻してよい相手か．戻してよいのは，次のどれか．
    /// どこにもない（null．WPF が，押せなくなった部品から，フォーカスを外したとき），
    /// 入れ物の中（覚えた部品が，まだ持っているときを含む），
    /// 入れ物の祖先（ウィンドウ，ScrollViewer など．WPF が，押せなくなった部品から，フォーカスを，祖先へ移したとき）．
    /// それ以外（入れ物の外の，祖先でもない部品）は，押せなくなっている間に，利用者が選んだものなので，奪わない．
    /// 「どこにもない」のときだけにしないのは，WPF が，押せなくなった部品のフォーカスを，外すのか，祖先へ移すのかが，ウィンドウなしでは確かめられず，
    /// 祖先へ移す場合に，何も戻らなくなるため．
    /// </summary>
    private bool MayTakeFocusBack()
    {
        if (FocusedElement() is not { } current)
        {
            return true;
        }

        return current is DependencyObject owner && (IsInside(owner) || IsAncestor(owner));
    }

    /// <summary>その部品は，入れ物の中（入れ物そのものを含む）にあるか．木の親をたどって調べる．</summary>
    private bool IsInside(DependencyObject element)
    {
        for (DependencyObject? current = element; current is not null; current = ParentOf(current))
        {
            if (ReferenceEquals(current, _container))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>その部品は，入れ物の祖先（親，さらに上の親…）か．入れ物そのものは含まない．</summary>
    private bool IsAncestor(DependencyObject element)
    {
        for (var current = ParentOf(_container); current is not null; current = ParentOf(current))
        {
            if (ReferenceEquals(current, element))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>その部品から入れ物まで（入れ物を含む）に，隠した（Hidden），畳んだ（Collapsed）ものがないか．</summary>
    private bool IsShown(DependencyObject element)
    {
        for (DependencyObject? current = element; current is not null; current = ParentOf(current))
        {
            if (current is UIElement { Visibility: not Visibility.Visible })
            {
                return false;
            }

            if (ReferenceEquals(current, _container))
            {
                break;
            }
        }

        return true;
    }

    /// <summary>その部品が押せるか．</summary>
    private static bool IsEnabled(DependencyObject element) => element switch
    {
        UIElement uiElement => uiElement.IsEnabled,
        ContentElement contentElement => contentElement.IsEnabled,
        _ => true,
    };

    /// <summary>木の親．見た目の木にある部品は見た目の木の親，文章の中の部品（ContentElement）は，文章の木の親．</summary>
    private static DependencyObject? ParentOf(DependencyObject element) =>
        element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
}
