using YuukaDev.PlayLedger.Core;
using YuukaDev.PlayLedger.Core.Lifecycle;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Platform.Windows;

namespace YuukaDev.PlayLedger.Recorder;

/// <summary>
/// 記録係の入口．
/// <list type="table">
/// <item><term>引数なし</term><description>手動の起動．止めた印を消して，記録を始める．</description></item>
/// <item><term><c>--scheduled</c></term><description>タスクスケジューラからの起動．ユーザーが止めたあとなら，すぐ終わる．</description></item>
/// <item><term><c>--install-autostart</c> / <c>--uninstall-autostart</c></term><description>自動起動の登録と解除．</description></item>
/// <item><term><c>--apply-settings JSON ファイル</c></term><description>記録の設定を JSON から入れる（設定の画面ができるまでの入れ方）．</description></item>
/// <item><term><c>--dump-windows 文字列 出力ファイル</c></term><description>調査用．exe のパスに文字列を含むプロセスのウィンドウタイトルを書き出す．</description></item>
/// <item><term><c>--quiet</c></term><description>結果のダイアログを出さない．</description></item>
/// </list>
/// 終了コード: 0 は成功，1 は失敗，2 は引数の誤り．
/// </summary>
internal static class Program
{
    /// <summary>多重起動を防ぐための名前．同じログオンセッションの中で 1 つだけ動かす．</summary>
    private const string MutexName = @"Local\YuukaDev.PlayLedger.Recorder";

    private const string Usage =
        "YuukaDev.PlayLedger.Recorder.exe\n"
        + "  --install-autostart\n"
        + "  --uninstall-autostart\n"
        + "  --apply-settings <JSON>\n"
        + "  --dump-windows <text> <output file>\n"
        + "  --quiet";

    [STAThread]
    private static int Main(string[] args)
    {
        var log = new FileLog(AppPaths.LogDirectory, TimeProvider.System);

        // UI スレッド以外で起きた未処理の例外も，ログに残してから落ちる．
        AppDomain.CurrentDomain.UnhandledException += (_, e) => log.Write($"fatal (unhandled) {e.ExceptionObject}");

        try
        {
            // 例外をダイアログで止めず，下の catch まで届かせる．終了コード 1 で終われば，タスクスケジューラが起動し直す．
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            ApplicationConfiguration.Initialize();

            var arguments = RecorderArguments.Parse(args);
            switch (arguments.Mode)
            {
                case RecorderMode.Run:
                    return Record(scheduled: false, log);
                case RecorderMode.Scheduled:
                    return Record(scheduled: true, log);
                case RecorderMode.DumpWindows:
                    return WindowDump.Run(arguments.Values[0], arguments.Values[1]);
                case RecorderMode.InstallAutostart:
                    return RunCommand(arguments, log, "cli.autostart_installed", text => RecorderCommands.InstallAutostart(
                        Environment.ProcessPath ?? throw new InvalidOperationException("exe の場所を取得できません．"),
                        new AutostartRegistrar().Install,
                        text));
                case RecorderMode.UninstallAutostart:
                    return RunCommand(arguments, log, "cli.autostart_uninstalled", _ =>
                    {
                        new AutostartRegistrar().Uninstall();
                        return new CommandResult(string.Empty, []);
                    });
                case RecorderMode.ApplySettings:
                    return RunCommand(arguments, log, "cli.settings_applied", text => RecorderCommands.ApplySettings(
                        AppPaths.DatabasePath, File.ReadAllText(arguments.Values[0]), DateTimeOffset.UtcNow, text));
                default:
                    log.Write($"error invalid arguments: {string.Join(' ', args)}");
                    Show(arguments, RecorderCommands.LoadText(AppPaths.DatabasePath, log.Write), "cli.invalid_arguments", Usage, MessageBoxIcon.Warning);
                    return 2;
            }
        }
        catch (Exception e)
        {
            log.Write($"fatal {e}");
            return 1;
        }
    }

    /// <summary>記録を始める．終わるまで戻らない．</summary>
    private static int Record(bool scheduled, FileLog log)
    {
        // 印を確かめる側（ここ）と書く側（トレイの「記録を止めて終了」）は，同じものを使う．
        var stop = StopSwitch.ForThisLogon();
        Mutex? mutex = null;
        try
        {
            // 始めてよいか（止めた印と多重起動．確かめる順番を含む）は，StopSwitch が決める．
            // ユーザーが「記録を止めて終了」を選んだあとは，次のログオンまで起動し直さない．手動の起動は，印を消して始める．
            if (!stop.MayStart(scheduled, BecomeOnlyInstance, log.Write))
            {
                return 0;
            }

            log.DeleteOld();
            log.Write("recorder started");

            // データベースは最初の周期で開く．ここで開けなくても終了しない．
            // 終了すると，タスクスケジューラが毎分起動しては同じ失敗を繰り返すだけで，利用者には何も見えない．
            // 開けない間はトレイが「記録できていません」と知らせ，周期ごとに開き直す．
            // （破棄は逆順．先にコンテキストが記録を止め，そのあとデータベースを閉じる．Mutex は最後に離す．）
            using var database = new LazyDatabase(AppPaths.DatabasePath);
            using var context = new RecorderApplicationContext(
                database.Get, RecorderCommands.LoadText(AppPaths.DatabasePath, log.Write), log, stop);
            Application.Run(context);
            log.Write("recorder exited");
            return 0;
        }
        finally
        {
            mutex?.Dispose();
        }

        // 多重起動の確認．同じ名前の Mutex をこのプロセスが新しく作れたら，ほかの記録係は動いていない．
        // すでにあれば待たずに false を返す（すでに動いている）．
        bool BecomeOnlyInstance()
        {
            mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
            return createdNew;
        }
    }

    /// <summary>
    /// 1 回で終わるコマンドを実行し，結果をログとダイアログで伝える．
    /// ウィンドウを持たない exe なので，ダイアログを出さないと成功も失敗も見えない．
    /// 成功しても注意があれば（<see cref="CommandResult.Warnings"/>），ログに残し，ダイアログを警告の表示にする．
    /// </summary>
    private static int RunCommand(RecorderArguments arguments, FileLog log, string successKey, Func<Localizer, CommandResult> action)
    {
        var text = RecorderCommands.LoadText(AppPaths.DatabasePath, log.Write);
        try
        {
            var result = action(text);
            log.Write($"{successKey} {result.Detail}");
            foreach (var warning in result.Warnings)
            {
                log.Write($"warning {successKey}: {warning}");
            }

            Show(
                arguments, text, successKey, result.ToMessage(text["cli.warnings"]),
                result.Warnings.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            return 0;
        }
        catch (Exception e)
        {
            log.Write($"error {successKey}: {e.Message}");
            Show(arguments, text, "cli.failed", e.Message, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static void Show(RecorderArguments arguments, Localizer text, string key, string detail, MessageBoxIcon icon)
    {
        if (arguments.Quiet)
        {
            return;
        }

        var message = text[key];
        MessageBox.Show(detail.Length == 0 ? message : $"{message}\n\n{detail}", "PlayLedger", MessageBoxButtons.OK, icon);
    }
}
