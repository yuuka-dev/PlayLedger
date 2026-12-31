using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace YuukaDev.PlayLedger.Viewer;

/// <summary>
/// 画面の枠．左にナビ，右に選んでいる画面の中身を出す．<c>DataContext</c> は <see cref="ShellViewModel"/>．
/// 表示の中身は <c>MainWindow.xaml</c> に書いてあり，ここには，選んでいる画面への読み直しの知らせだけを持つ．
/// 選んでいる画面が <see cref="IRefreshable"/> なら，表示されたとき，選ぶ画面が変わったとき，
/// 一定の間隔ごと（<see cref="ViewerDefaults.RefreshInterval"/>），ウィンドウが前に出たときに，その画面へ知らせる．
/// ナビの下の「今日は出発する」（<see cref="ShellViewModel.Declare"/>）は，どの画面を選んでいても，表示されたとき，一定の間隔ごと，
/// 前に出たとき，裏側が入れ替わったときに，読み直す．
/// </summary>
public partial class MainWindow : Window
{
    private readonly ShellViewModel _shell;

    /// <summary>一定の間隔で，選んでいる画面へ知らせる．表示されたら動かし，閉じたら止める．</summary>
    private readonly DispatcherTimer _timer = new() { Interval = ViewerDefaults.RefreshInterval };

    /// <summary>読み直しの知らせ（タイマー，前に出たとき，選ぶ画面の変化）を始めているか．</summary>
    private bool _isFollowing;

    /// <summary>一定の間隔で知らせるタイマー．間隔と，動いているかを，テストが確かめるために <c>internal</c> で見せる．</summary>
    internal DispatcherTimer RefreshTimer => _timer;

    /// <summary>ウィンドウを作る．出すのは呼び出す側（<c>Show()</c>）．</summary>
    /// <param name="shell">枠の裏側．<c>DataContext</c> に入る．</param>
    public MainWindow(ShellViewModel shell)
    {
        _shell = shell;
        InitializeComponent();
        DataContext = shell;

        _timer.Tick += OnTick;
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    /// <summary>
    /// ウィンドウを前に出す．最小化していたら元に戻す．
    /// 別のアプリが前面を握っていると <see cref="Window.Activate"/> だけでは前に出ないことがあるので，一瞬だけ最前面にして戻す．
    /// </summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
    }

    /// <summary>
    /// 選んでいる画面が <see cref="IRefreshable"/> なら <paramref name="notify"/> を呼んで，その結果を返す．違えば何もしない．
    /// </summary>
    private Task NotifySelectedAsync(Func<IRefreshable, Task> notify) =>
        _shell.Selected.ViewModel is IRefreshable screen ? notify(screen) : Task.CompletedTask;

    /// <summary>ナビの下のボタンがあれば，読み直す．</summary>
    private Task RefreshDeclareAsync() => _shell.Declare?.RefreshAsync() ?? Task.CompletedTask;

    // 以下の受け口は async void．結果の Task を捨てずに await するので，中で起きた例外は
    // UI のスレッドの文脈へ戻って投げ直され，起動時に仕掛けた「予期しない例外」の受け口（DispatcherUnhandledException）に届く．

    /// <summary>表示されたとき．選んでいる画面を 1 回読み直し，以降の知らせ（一定の間隔，前に出たとき，選ぶ画面の変化）を始める．</summary>
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_isFollowing)
        {
            return;
        }

        _isFollowing = true;
        _shell.PropertyChanged += OnShellPropertyChanged;
        Activated += OnActivated;
        _timer.Start();

        await Task.WhenAll(NotifySelectedAsync(screen => screen.RefreshAsync()), RefreshDeclareAsync());
    }

    /// <summary>一定の間隔ごと．</summary>
    private async void OnTick(object? sender, EventArgs e) =>
        await Task.WhenAll(NotifySelectedAsync(screen => screen.TickAsync()), RefreshDeclareAsync());

    /// <summary>ウィンドウが前に出たとき．</summary>
    private async void OnActivated(object? sender, EventArgs e) =>
        await Task.WhenAll(NotifySelectedAsync(screen => screen.ActivatedAsync()), RefreshDeclareAsync());

    /// <summary>選ぶ画面が変わったとき．新しい画面を読み直す．ボタンの裏側が入れ替わったときは，新しい裏側を読み直す．</summary>
    private async void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.Selected))
        {
            await NotifySelectedAsync(screen => screen.RefreshAsync());
        }
        else if (e.PropertyName == nameof(ShellViewModel.Declare))
        {
            await RefreshDeclareAsync();
        }
    }

    /// <summary>閉じたとき．タイマーを止め，知らせの受け口を外す．</summary>
    private void OnClosed(object? sender, EventArgs e)
    {
        _timer.Stop();
        _shell.PropertyChanged -= OnShellPropertyChanged;
        Activated -= OnActivated;
        _isFollowing = false;
    }

    /// <summary>
    /// ナビの選択が外れたとき．ナビはいつも 1 つを選んだ状態にしたいので，選び直す．
    /// 外れるのは，項目を Ctrl を押しながらクリックしたとき（選んでいた項目を選び直す）と，
    /// 並びを入れ替えたとき（選んでいた項目が新しい並びになく，<see cref="ShellViewModel.SelectedIndex"/> の位置を選ぶ）．
    /// </summary>
    private void OnNavigationSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count == 0 && e.RemovedItems.Count > 0)
        {
            // SelectedItem への代入では選び直せない．選択が外れると，ShellViewModel.Selected が null を受け付けないので，
            // 結び付けが SelectedItem の値だけを元の項目に戻す．そのため，代入しても値が同じで，何も起きない．位置（SelectedIndex）で選ぶ．
            var list = (ListBox)sender;
            var position = list.Items.IndexOf(e.RemovedItems[0]);

            // 並びを入れ替えた直後は，外れた項目が新しい並びになく，位置が −1 になる．ここで何も選ばないと，ナビはどの項目も選ばれないまま残る
            // （結び付けが SelectedItem の値だけを新しい項目にするので，値は合って見えるが，項目の選択が消える）．
            // ShellViewModel は，並びと選んでいる画面を入れ替えてから知らせるので，その位置を選ぶ．
            list.SelectedIndex = position >= 0 ? position : _shell.SelectedIndex;
        }
    }
}
