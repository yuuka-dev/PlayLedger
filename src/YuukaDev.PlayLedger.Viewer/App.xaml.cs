using System.IO;
using System.Windows;
using YuukaDev.PlayLedger.Core;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Lifecycle;
using YuukaDev.PlayLedger.Core.Sessions;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Platform.Windows;
using YuukaDev.PlayLedger.Viewer.Day;
using YuukaDev.PlayLedger.Viewer.Declare;
using YuukaDev.PlayLedger.Viewer.Highlights;
using YuukaDev.PlayLedger.Viewer.Localization;
using YuukaDev.PlayLedger.Viewer.Periods;
using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer;

/// <summary>
/// 画面のアプリ．起動の手順（ログ，予期しない例外の受け口，引数，二重起動の確認，文言とテーマ，枠の中の画面，ウィンドウ）は <see cref="OnStartup"/> に書く．
/// <see cref="Application"/> は 1 つのプロセスに 1 つしか作れないので，テストでは作らない（この手順は手で動かして確かめる）．
/// 本物の窓口（自動起動と記録係への <see cref="WindowsRecorderControl"/>，出発ロックの止める役への <see cref="WindowsLockControl"/>），
/// 本物の窓（<see cref="WindowsSettingsDialogs"/>），自動起動の部品（<see cref="AutostartRegistrar"/>）を，本物の場所と名前で作るのは，ここだけ
/// （テストからは作らない．どれも，本物の自動起動のタスク，記録係，止める役，Windows の窓に触れる）．
/// </summary>
public partial class App : Application
{
    /// <summary>引数が正しくないまま終わるときの，終了コード．記録係の「引数が正しくない」と同じ値．</summary>
    private const int InvalidArgumentsExitCode = 2;

    /// <summary>
    /// 画面を 1 つだけ開くための印と，2 つ目の起動からの合図の受け口．最初の 1 つだけが持ち，終わるとき（<see cref="OnExit"/>）に離す．
    /// 2 つ目の起動と，<c>--database</c> を付けた起動は持たない（null）．
    /// </summary>
    private SingleInstance? _singleInstance;

    /// <summary>
    /// 画面のウィンドウ．作る前と，閉じたあとは null（そのあいだに合図が届いても，何もしないため）．UI のスレッドからだけ触る．
    /// </summary>
    private MainWindow? _window;

    /// <inheritdoc />
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 1. ログ．記録係のログと同じフォルダに，viewer-yyyyMMdd.log の名前で書く．
        var log = new FileLog(AppPaths.LogDirectory, TimeProvider.System, ViewerDefaults.LogName);
        log.DeleteOld();

        // 2. 予期しない例外の受け口．UI のスレッドの例外は，握りつぶさず（Handled にして），こちらの終わり方で終わる．
        //    終わり方は，ログに fatal を残し，メッセージを出して，終了コード 1 で終わる．
        //    順番と，例外が重なったときの動き（ランタイムが先にプロセスを終わらせ，終了コードが 1 にならない場合を含む）は，FatalExit に書いてある．
        var fatal = new FatalExit(
            log.Write,
            () => MessageBox.Show(Texts.Current["viewer.error.fatal"], "PlayLedger", MessageBoxButton.OK, MessageBoxImage.Error),
            () => Environment.Exit(1));
        DispatcherUnhandledException += (_, args) =>
        {
            // Handled にするので，ここから戻っても画面は続く（メッセージを出している間に届いた，2 回目からの例外）．
            args.Handled = true;
            fatal.Run(args.Exception, isTerminating: false);
        };

        // 上の受け口を通らなかった例外（主に，UI ではないスレッドの例外）．こちらは，受け口から戻ると，ランタイムがプロセスを終わらせる．
        AppDomain.CurrentDomain.UnhandledException += (_, args) => fatal.Run(args.ExceptionObject, args.IsTerminating);

        // 3. 引数．正しくなければ，ログに残して，メッセージを出して，画面を開かずに終わる（終了コード 2）．
        //    二重起動の確認も，文言とテーマの読み込みも，ウィンドウも，作らない．
        //    画面は，設定の画面から，本物の設定を書き換えられる．確認用のつもりで付けた引数（--database のつづり違いなど）で，そのまま本物の設定を変えてしまわないようにするため．
        var arguments = ViewerArguments.Parse(e.Args);
        if (!arguments.IsValid)
        {
            log.Write($"error invalid arguments: {string.Join(' ', e.Args)}");
            ShowInvalidArguments(log);
            Shutdown(InvalidArgumentsExitCode);
            return;
        }

        // 4. 二重起動の確認．画面は 1 つだけ開く．2 つ目は，先に開いている画面を前に出して，ウィンドウも文言もテーマも作らずに，終了コード 0 で終わる．
        //    --database を付けた起動は対象にしない（確認用のデータを，いつもの画面と並べて開けるようにする）．
        if (arguments.DatabasePath is null)
        {
            _singleInstance = SingleInstance.TryAcquire(ViewerDefaults.InstanceName, RequestBringToFront);
            if (_singleInstance is null)
            {
                Shutdown(0);
                return;
            }
        }

        // 5. データベースの場所．--database があればそのファイル，なければいつもの場所．
        var databasePath = arguments.DatabasePath ?? AppPaths.DatabasePath;

        // 6. 文言とテーマ．データベースの設定から読む（読めなければ，日本語とダーク）．
        var text = ViewerStartup.LoadText(databasePath, log.Write);
        var theme = ViewerStartup.LoadTheme(databasePath, log.Write);

        // 7. 枠の中の画面．言語かテーマが替わるたびに，ここが作り直す．色の一覧と，XAML が引く文言も，ここが入れる．
        //    日の区切りと時刻の表示のタイムゾーンは，読む側と出す側で同じ値を使う（1 回だけ取る）．
        //    開いたままのセッションを「確認が途切れている」とみなす時間は，記録係の「スリープとみなす間隔」と同じ値を使う．
        //    日，週・月，年間ハイライトの画面の読み元，表示の設定の保存先，記録の設定の入口は，どれも同じ databasePath を使う．
        //    記録係と自動起動への窓口は，--database を付けていない起動だけに渡す（付けた起動は確認用なので，本物の自動起動と記録係には触れない．起動の節も出ない）．
        //    出発ロックの止める役への窓口も同じ（出発ロックの節も出ない）．
        var zone = TimeZoneInfo.Local;
        IRecorderControl? recorderControl = arguments.DatabasePath is null
            ? new WindowsRecorderControl(Path.Combine(AppContext.BaseDirectory, ViewerDefaults.RecorderExeName), new AutostartRegistrar(), log.Write)
            : null;
        ILockControl? lockControl = arguments.DatabasePath is null
            ? new WindowsLockControl(
                Path.Combine(AppContext.BaseDirectory, ViewerDefaults.LockExeName),
                new AutostartRegistrar(LockInstance.TaskName, LockInstance.TaskDescription),
                new LockRequestFile(AppPaths.LockRequestPath),
                new LockRequestFile(AppPaths.LockDeclarePath),
                TimeProvider.System,
                log.Write)
            : null;
        var composer = new ViewerComposer(
            Resources,
            current => Texts.Current = current,
            new DatabaseDayReportSource(databasePath, zone, TrackerOptions.Default.SleepGap, log.Write),
            new DatabasePeriodReportSource(databasePath, zone, TrackerOptions.Default.SleepGap, ViewerDefaults.SeriesCount, log.Write),
            new DatabaseHighlightReportSource(databasePath, zone, TrackerOptions.Default.SleepGap, ViewerDefaults.SeriesCount, log.Write),
            new DatabaseDisplaySettingsStore(databasePath, TimeProvider.System, log.Write),
            new DatabaseRecorderSettingsStore(databasePath, TimeProvider.System, log.Write),
            new WindowsSettingsDialogs(),
            recorderControl,
            new DatabaseLockStore(databasePath, AppPaths.LockStatePath, TimeProvider.System, log.Write),
            lockControl,
            new WindowsDeclareDialog(),
            new BroadFolderRoots(
                FolderOrNull(Environment.SpecialFolder.Windows),
                FolderOrNull(Environment.SpecialFolder.ProgramFiles),
                FolderOrNull(Environment.SpecialFolder.ProgramFilesX86),
                FolderOrNull(Environment.SpecialFolder.UserProfile)),
            TimeProvider.System,
            zone,
            text,
            theme);

        // 8. ウィンドウ．閉じたあとに合図が届いても何もしないよう，閉じたら覚えているウィンドウを手放す．
        var window = new MainWindow(composer.Shell);
        window.Closed += (_, _) => _window = null;
        _window = window;
        window.Show();
    }

    /// <summary>
    /// 引数が正しくないことを，メッセージの窓（OK だけ，注意の印）で知らせる．
    /// 文言は，いつものデータベースの言語で読む（正しくない引数からは，データベースの場所を取らない．読めなければ日本語）．
    /// </summary>
    /// <param name="log">ログ．言語を読めなかったときの記録に使う．</param>
    private static void ShowInvalidArguments(FileLog log)
    {
        var text = ViewerStartup.LoadText(AppPaths.DatabasePath, log.Write);
        MessageBox.Show(text["viewer.error.invalid_arguments"], "PlayLedger", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>
    /// Windows の特別なフォルダの場所．その PC にない（空の文字が返る）ときは null．
    /// 設定の画面が，監視フォルダにするには広すぎる場所を見分けるために使う．
    /// </summary>
    /// <param name="folder">調べる特別なフォルダ．</param>
    private static string? FolderOrNull(Environment.SpecialFolder folder)
    {
        var path = Environment.GetFolderPath(folder);
        return path.Length == 0 ? null : path;
    }

    /// <inheritdoc />
    protected override void OnExit(ExitEventArgs e)
    {
        // 合図を待つスレッドと，名前つきの印を離す．持っていない起動（2 つ目，--database を付けた起動）では，何もしない．
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    /// <summary>
    /// 2 つ目の起動から合図が届いたとき，ウィンドウを前に出すよう，UI のスレッドへ頼む．
    /// 合図を待つ専用のスレッドから呼ばれるので，ウィンドウには直接触れない．
    /// ウィンドウを作る前や，閉じたあとに届いたときは，頼まれた側で見て，何もしない．
    /// </summary>
    private void RequestBringToFront() => Dispatcher.BeginInvoke(() => _window?.BringToFront());
}
