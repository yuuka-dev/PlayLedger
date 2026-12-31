using YuukaDev.PlayLedger.Viewer.Declare;
using YuukaDev.PlayLedger.Viewer.Mvvm;

namespace YuukaDev.PlayLedger.Viewer;

/// <summary>ナビに並べる画面 1 つ．</summary>
/// <param name="Title">ナビに出す名前．</param>
/// <param name="ViewModel">その画面の裏側．ウィンドウの中身には，この型に当ててある画面が出る（当て方は <c>MainWindow.xaml</c> の <c>DataTemplate</c>）．</param>
public sealed record ScreenEntry(string Title, object ViewModel);

/// <summary>
/// 枠の裏側．並べる画面と，いま選んでいる画面と，ナビの下の宣言のボタンを持つ．並べる画面とボタンは，<see cref="Replace"/> で入れ替えられる．
/// </summary>
public sealed class ShellViewModel : ObservableObject
{
    private ScreenEntry _selected;

    /// <summary>作る．最初の 1 つを選んだ状態で始まる．</summary>
    /// <param name="screens">ナビに並べる画面．1 つ以上．並べる順のとおりに出る．</param>
    /// <param name="declare">ナビの下の「今日は出発する」の裏側．null なら，ボタンを出さない．</param>
    /// <exception cref="ArgumentException"><paramref name="screens"/> が空．</exception>
    public ShellViewModel(IReadOnlyList<ScreenEntry> screens, DeclareButtonViewModel? declare = null)
    {
        RequireAny(screens);
        Declare = declare;

        // 渡された一覧をあとから変えられても，ナビの内容が変わらないよう，写しを持つ．
        Screens = [.. screens];
        _selected = Screens[0];
    }

    /// <summary>ナビの下の「今日は出発する」の裏側．出さないときは null．<see cref="Replace"/> で入れ替わる．</summary>
    public DeclareButtonViewModel? Declare { get; private set; }

    /// <summary>ナビに並べる画面．<see cref="Replace"/> で入れ替わる．</summary>
    public IReadOnlyList<ScreenEntry> Screens { get; private set; }

    /// <summary>いま選んでいる画面の，並びの中の位置（0 から）．並びの中にない画面を選んでいるときは −1．</summary>
    public int SelectedIndex
    {
        get
        {
            for (var index = 0; index < Screens.Count; index++)
            {
                if (Screens[index] == _selected)
                {
                    return index;
                }
            }

            return -1;
        }
    }

    /// <summary>
    /// いま選んでいる画面．変わったら通知する．
    /// null は受け付けない（無視する）．ナビの項目を Ctrl を押しながらクリックすると選択が外れて null が入ってくるが，
    /// そのとき画面が空になったり，選んでいる画面を前提にする処理が落ちたりしないようにするため．
    /// </summary>
    public ScreenEntry Selected
    {
        get => _selected;
        set
        {
            if (value is not null)
            {
                Set(ref _selected, value);
            }
        }
    }

    /// <summary>
    /// 並べる画面を入れ替える．選ぶのは，新しい並びの <paramref name="selectedIndex"/> 番目（範囲の外なら 0 番目）．
    /// <see cref="Screens"/>，<see cref="Selected"/> の順に，変わったことを知らせる（<see cref="Declare"/> が替わったときは，その前に知らせる）．
    /// </summary>
    /// <param name="screens">新しく並べる画面．1 つ以上．並べる順のとおりに出る．</param>
    /// <param name="selectedIndex">新しい並びの中で，選ぶ画面の位置（0 から）．</param>
    /// <param name="declare">新しい「今日は出発する」の裏側．省くと null（ボタンを出さない）で，前のものは引き継がない．</param>
    /// <exception cref="ArgumentException"><paramref name="screens"/> が空．</exception>
    public void Replace(IReadOnlyList<ScreenEntry> screens, int selectedIndex, DeclareButtonViewModel? declare = null)
    {
        RequireAny(screens);

        // コンストラクターと同じく，写しを持つ．
        Screens = [.. screens];
        _selected = Screens[selectedIndex >= 0 && selectedIndex < Screens.Count ? selectedIndex : 0];
        var isDeclareReplaced = !ReferenceEquals(Declare, declare);
        Declare = declare;

        // ボタンの裏側は，替わったときだけ知らせる．
        if (isDeclareReplaced)
        {
            Raise(nameof(Declare));
        }

        // 並びを先に知らせる．ナビは，新しい並びを受け取ってから，選んでいる画面をその中から探す．
        // 選んでいる画面は，前と同じ値になっても知らせる（入れ替えた直後は，新しい画面を読み直してもらうため）．
        Raise(nameof(Screens));
        Raise(nameof(Selected));
    }

    /// <summary>画面が 1 つもなければ例外にする（最初に選ぶ画面がなくなる）．</summary>
    private static void RequireAny(IReadOnlyList<ScreenEntry> screens)
    {
        if (screens.Count == 0)
        {
            throw new ArgumentException("画面は 1 つ以上並べてください．", nameof(screens));
        }
    }
}
