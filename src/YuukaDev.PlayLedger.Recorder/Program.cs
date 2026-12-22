using YuukaDev.PlayLedger.Core;
using YuukaDev.PlayLedger.Core.Lifecycle;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Core.Storage;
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
                    return RunCommand(arguments, log, "cli.autostart_installed", text =>
                    {
                        var exePath = Environment.ProcessPath ?? throw new InvalidOperationException("exe の場所を取得できません．");
                        new AutostartRegistrar().Install(exePath);

                        // ビルドの出力先でも登録はする（開発中に試すことがある）．消えやすい場所だということは伝える．
                        return new CommandResult(
                            exePath,
                            AutostartRegistrar.IsBuildOutputPath(exePath) ? [text["autostart.warning.build_output"]] : []);
                    });
                case RecorderMode.UninstallAutostart:
                    return RunCommand(arguments, log, "cli.autostart_uninstalled", _ =>
                    {
                        new AutostartRegistrar().Uninstall();
                        return new CommandResult(string.Empty, []);
                    });
                case RecorderMode.ApplySettings:
                    return RunCommand(arguments, log, "cli.settings_applied", text =>
                    {
                        // 動いている記録係は，次の周期でこの設定を読み直す．
                        using var db = PlayLedgerDatabase.Open(AppPaths.DatabasePath);
                        var applied = new SettingsRepository(db).ImportRecorderSettings(File.ReadAllText(arguments.Values[0]), DateTimeOffset.UtcNow);

                        // 保存はしたうえで，書いたとおりには記録されないもの（種類の打ち間違い，見つからない場所）を伝える．
                        return new CommandResult(
                            $"WatchFolders: {applied.WatchFolders.Count}\nExcludedFolders: {applied.ExcludedFolders.Count}\nEmulators: {applied.Emulators.Count}",
                            RecorderSettingsValidator.Validate(applied).Select(warning => warning.Describe(text)).ToList());
                    });
                default:
                    log.Write($"error invalid arguments: {string.Join(' ', args)}");
                    Show(arguments, LoadText(), "cli.invalid_arguments", Usage, MessageBoxIcon.Warning);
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
        if (scheduled)
        {
            // ユーザーが「記録を止めて終了」を選んだあとは，次のログオンまで起動し直さない．
            // 印に書いてあるログオン時刻が，いまのログオン時刻と同じなら，止めたままにする．
            // ログオン時刻がわからないときは，印を無効として扱う（記録が黙って止まったままになるのを避ける）．
            if (StopMarker.ShouldStayStopped(StopMarker.Read(AppPaths.StopMarkerPath), LogonSession.TryGetLogonTimeUtc()))
            {
                return 0;
            }
        }
        else if (!StopMarker.TryClear(AppPaths.StopMarkerPath))
        {
            // 手動の起動は印を見ないので，このまま始める．
            log.Write("error could not clear the stop marker");
        }

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            // すでに動いている．
            return 0;
        }

        log.DeleteOld();
        log.Write("recorder started");

        // データベースは最初の周期で開く．ここで開けなくても終了しない．
        // 終了すると，タスクスケジューラが毎分起動しては同じ失敗を繰り返すだけで，利用者には何も見えない．
        // 開けない間はトレイが「記録できていません」と知らせ，周期ごとに開き直す．
        // （破棄は逆順．先にコンテキストが記録を止め，そのあとデータベースを閉じる．）
        using var database = new LazyDatabase(AppPaths.DatabasePath);
        using var context = new RecorderApplicationContext(database.Get, LoadText(), log);
        Application.Run(context);
        log.Write("recorder exited");
        return 0;
    }

    /// <summary>
    /// 1 回で終わるコマンドを実行し，結果をログとダイアログで伝える．
    /// ウィンドウを持たない exe なので，ダイアログを出さないと成功も失敗も見えない．
    /// 成功しても注意があれば（<see cref="CommandResult.Warnings"/>），ログに残し，ダイアログを警告の表示にする．
    /// </summary>
    private static int RunCommand(RecorderArguments arguments, FileLog log, string successKey, Func<Localizer, CommandResult> action)
    {
        var text = LoadText();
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

    /// <summary>設定してある言語の文言を読む．データベースがまだない・開けないときは日本語にする．</summary>
    private static Localizer LoadText()
    {
        try
        {
            // 言語を読むためだけにデータベースを作らない．まだなければ，言語の設定もない．
            if (!File.Exists(AppPaths.DatabasePath))
            {
                return Localizer.Load(Languages.Japanese);
            }

            using var db = PlayLedgerDatabase.Open(AppPaths.DatabasePath);
            return Localizer.Load(new SettingsRepository(db).GetLanguage());
        }
        catch (Exception)
        {
            return Localizer.Load(Languages.Japanese);
        }
    }
}
