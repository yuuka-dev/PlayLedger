using YuukaDev.PlayLedger.Viewer.Mvvm;

namespace YuukaDev.PlayLedger.Viewer;

/// <summary>ナビに並べる画面 1 つ．</summary>
/// <param name="Title">ナビに出す名前．</param>
/// <param name="ViewModel">その画面の裏側．ウィンドウの中身には，この型に当ててある画面が出る（当て方は <c>MainWindow.xaml</c> の <c>DataTemplate</c>）．</param>
public sealed record ScreenEntry(string Title, object ViewModel);

/// <summary>枠の裏側．並べる画面と，いま選んでいる画面を持つ．</summary>
public sealed class ShellViewModel : ObservableObject
{
    private ScreenEntry _selected;

    /// <summary>作る．最初の 1 つを選んだ状態で始まる．</summary>
    /// <param name="screens">ナビに並べる画面．1 つ以上．並べる順のとおりに出る．</param>
    /// <exception cref="ArgumentException"><paramref name="screens"/> が空．</exception>
    public ShellViewModel(IReadOnlyList<ScreenEntry> screens)
    {
        if (screens.Count == 0)
        {
            throw new ArgumentException("画面は 1 つ以上並べてください．", nameof(screens));
        }

        // 渡された一覧をあとから変えられても，ナビの内容が変わらないよう，写しを持つ．
        Screens = [.. screens];
        _selected = Screens[0];
    }

    /// <summary>ナビに並べる画面．</summary>
    public IReadOnlyList<ScreenEntry> Screens { get; }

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
}
