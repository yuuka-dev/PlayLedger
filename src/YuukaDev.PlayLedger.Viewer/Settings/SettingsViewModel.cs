using YuukaDev.PlayLedger.Viewer.Mvvm;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>設定の画面の節 1 つ．</summary>
/// <param name="Key">節を見分けるキー（作り直したあとに，見ていた節を探すために使う）．</param>
/// <param name="Title">見出しと，右の上に出す節の名前．</param>
/// <param name="ViewModel">その節の裏側．右の中身には，この型に当ててある画面が出る（当て方は <c>SettingsView.xaml</c> の <c>DataTemplate</c>）．</param>
public sealed record SettingsSection(string Key, string Title, object ViewModel);

/// <summary>
/// 設定の画面の裏側．節の並びと，いま見ている節を持つ．
/// 読み直しの知らせ（読み直し，一定の間隔，ウィンドウが前に出たとき）は，いま見ている節だけに配る．見ていない節は読まない．
/// </summary>
public sealed class SettingsViewModel : ObservableObject, IRefreshable
{
    /// <summary>「記録するもの」の節のキー．</summary>
    public const string RecordingKey = "recording";

    /// <summary>「エミュレータ」の節のキー．</summary>
    public const string EmulatorsKey = "emulators";

    /// <summary>「起動」の節のキー．</summary>
    public const string StartupKey = "startup";

    /// <summary>「出発ロック」の節のキー．</summary>
    public const string LockKey = "lock";

    /// <summary>「表示」の節のキー．</summary>
    public const string DisplayKey = "display";

    private SettingsSection _selected;

    /// <summary>作る．</summary>
    /// <param name="sections">節．1 つ以上．並べる順．</param>
    /// <param name="selectedKey">最初に見せる節のキー．null か，知らないキーなら，最初の節．</param>
    /// <exception cref="ArgumentException"><paramref name="sections"/> が空．</exception>
    public SettingsViewModel(IReadOnlyList<SettingsSection> sections, string? selectedKey = null)
    {
        if (sections.Count == 0)
        {
            throw new ArgumentException("節は 1 つ以上並べてください．", nameof(sections));
        }

        // 渡された一覧をあとから変えられても，見出しの内容が変わらないよう，写しを持つ．
        Sections = [.. sections];
        _selected = Sections.FirstOrDefault(section => section.Key == selectedKey) ?? Sections[0];
    }

    /// <summary>節．並べる順．</summary>
    public IReadOnlyList<SettingsSection> Sections { get; }

    /// <summary>
    /// いま見ている節．変わったら通知する．
    /// null は受け付けない（無視する）．見出しの項目を Ctrl を押しながらクリックすると選択が外れて null が入ってくるが，
    /// そのとき中身が空になったり，見ている節を前提にする処理が落ちたりしないようにするため．
    /// </summary>
    public SettingsSection Selected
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

    /// <summary>見ている節が <see cref="IRefreshable"/> なら，その節を読み直す．違えば何もしない．</summary>
    public Task RefreshAsync() => NotifySelectedAsync(section => section.RefreshAsync());

    /// <summary>一定の間隔の知らせ．見ている節が <see cref="IRefreshable"/> なら，その節へ渡す．違えば何もしない．</summary>
    public Task TickAsync() => NotifySelectedAsync(section => section.TickAsync());

    /// <summary>ウィンドウが前に出たときの知らせ．見ている節が <see cref="IRefreshable"/> なら，その節へ渡す．違えば何もしない．</summary>
    public Task ActivatedAsync() => NotifySelectedAsync(section => section.ActivatedAsync());

    /// <summary>見ている節が <see cref="IRefreshable"/> なら <paramref name="notify"/> を呼んで，その結果を返す．違えば何もしない．</summary>
    private Task NotifySelectedAsync(Func<IRefreshable, Task> notify) =>
        Selected.ViewModel is IRefreshable section ? notify(section) : Task.CompletedTask;
}
