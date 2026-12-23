using System.Windows;
using YuukaDev.PlayLedger.Core;
using YuukaDev.PlayLedger.Core.Lifecycle;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Sessions;
using YuukaDev.PlayLedger.Viewer.Day;
using YuukaDev.PlayLedger.Viewer.Localization;
using YuukaDev.PlayLedger.Viewer.Themes;

namespace YuukaDev.PlayLedger.Viewer;

/// <summary>
/// 画面のアプリ．起動の手順（ログ，予期しない例外の受け口，引数，文言，テーマ，日の画面，ウィンドウ）は <see cref="OnStartup"/> に書く．
/// <see cref="Application"/> は 1 つのプロセスに 1 つしか作れないので，テストでは作らない（この手順は手で動かして確かめる）．
/// </summary>
public partial class App : Application
{
    /// <summary>予期しない例外のあとの終わり方に入ったか（入ったら 1）．メッセージを出している間に別の例外が来ても，2 つ目を出さないための印．</summary>
    private static int _isTerminating;

    /// <inheritdoc />
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 1. ログ．記録係のログと同じフォルダに，viewer-yyyyMMdd.log の名前で書く．
        var log = new FileLog(AppPaths.LogDirectory, TimeProvider.System, ViewerDefaults.LogName);
        log.DeleteOld();

        // 2. 予期しない例外の受け口．UI のスレッドの例外は，握りつぶさず（Handled にして），こちらの終わり方で終わる．
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            Terminate(log, args.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Terminate(log, args.ExceptionObject);

        // 3. 引数．正しくなければ，ログに残して，引数なしとして続ける（Parse は，このとき DatabasePath を null にする）．
        var arguments = ViewerArguments.Parse(e.Args);
        if (!arguments.IsValid)
        {
            log.Write($"error invalid arguments: {string.Join(' ', e.Args)}");
        }

        // 4. データベースの場所．--database があればそのファイル，なければいつもの場所．
        var databasePath = arguments.DatabasePath ?? AppPaths.DatabasePath;

        // 5. 文言．画面を作る前に入れる（XAML の {l:Text} は，画面を読み込むときに引く）．
        Texts.Current = ViewerStartup.LoadText(databasePath, log.Write);

        // 6. テーマ．画面は色を名前で引くので，画面を作る前に入れる．
        Resources.MergedDictionaries.Add(ThemeLoader.Load(ThemeLoader.Dark));

        // 7. 日の画面の裏側．開いたままのセッションを「確認が途切れている」とみなす時間は，記録係の「スリープとみなす間隔」と同じ値を使う．
        var day = new DayViewModel(
            new DatabaseDayReportSource(databasePath, TimeZoneInfo.Local, TrackerOptions.Default.SleepGap, log.Write),
            new DisplayFormat(Texts.Current),
            Texts.Current,
            TimeProvider.System,
            TimeZoneInfo.Local);

        // 8. 枠の裏側．この区切りで並べるのは「日」だけ．
        var shell = new ShellViewModel([new ScreenEntry(Texts.Current["viewer.nav.day"], day)]);

        // 9. ウィンドウ．
        new MainWindow(shell).Show();
    }

    /// <summary>
    /// 予期しない例外のあとの終わり方．ログに <c>fatal</c> を残し，メッセージを出して，終了コード 1 で終わる．
    /// UI のスレッドと，ほかのスレッドの両方から呼ばれる．
    /// </summary>
    /// <param name="log">ログ．</param>
    /// <param name="exception">起きた例外．</param>
    private static void Terminate(FileLog log, object? exception)
    {
        log.Write($"fatal {exception}");

        // メッセージを出している間に，別の例外が来ることがある．ログには残すが，2 つ目のメッセージは出さない．
        if (Interlocked.Exchange(ref _isTerminating, 1) != 0)
        {
            return;
        }

        MessageBox.Show(Texts.Current["viewer.error.fatal"], "PlayLedger", MessageBoxButton.OK, MessageBoxImage.Error);
        Environment.Exit(1);
    }
}
