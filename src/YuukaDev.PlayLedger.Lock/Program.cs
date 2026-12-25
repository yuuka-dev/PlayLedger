using YuukaDev.PlayLedger.Core;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Lifecycle;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Steam;
using YuukaDev.PlayLedger.Core.Storage;
using YuukaDev.PlayLedger.Platform.Windows;
using YuukaDev.PlayLedger.Platform.Windows.DepartureLock;

namespace YuukaDev.PlayLedger.DepartureLock;

/// <summary>
/// 止める役の入口．
/// <list type="table">
/// <item><term>引数なし / <c>--scheduled</c></term><description>止める役を動かす（もう動いていれば，すぐ終わる）．</description></item>
/// <item><term><c>--install-autostart</c> / <c>--uninstall-autostart</c></term><description>自動起動の登録と解除．</description></item>
/// <item><term><c>--release</c></term><description>非常口: 止めたゲームを戻す（まだ使えない）．</description></item>
/// <item><term><c>--apply-settings JSON ファイル</c></term><description>出発ロックの設定を JSON から入れる．</description></item>
/// <item><term><c>--quiet</c></term><description>結果のダイアログを出さない．</description></item>
/// </list>
/// 終了コード: 0 は成功，1 は失敗，2 は引数の誤り．
/// </summary>
internal static class Program
{
    private const string Usage =
        "YuukaDev.PlayLedger.Lock.exe\n"
        + "  --install-autostart\n"
        + "  --uninstall-autostart\n"
        + "  --release\n"
        + "  --apply-settings <JSON>\n"
        + "  --quiet";

    [STAThread]
    private static int Main(string[] args)
    {
        var log = new FileLog(AppPaths.LogDirectory, TimeProvider.System, LockInstance.LogName);

        // UI スレッド以外で起きた未処理の例外も，ログに残してから落ちる．
        AppDomain.CurrentDomain.UnhandledException += (_, e) => log.Write($"fatal (unhandled) {e.ExceptionObject}");

        try
        {
            // 例外をダイアログで止めず，下の catch まで届かせる．終了コード 1 で終われば，タスクスケジューラが起動し直す．
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            ApplicationConfiguration.Initialize();

            var arguments = LockArguments.Parse(args);
            switch (arguments.Mode)
            {
                case LockMode.Run:
                    return Run(log);
                case LockMode.InstallAutostart:
                    return RunCommand(arguments, log, "lock.cli.autostart_installed", text => LockCommands.InstallAutostart(
                        Environment.ProcessPath ?? throw new InvalidOperationException("exe の場所を取得できません．"),
                        Autostart().Install,
                        text));
                case LockMode.UninstallAutostart:
                    return RunCommand(arguments, log, "lock.cli.autostart_uninstalled", _ =>
                    {
                        Autostart().Uninstall();
                        return new CommandResult(string.Empty, []);
                    });
                case LockMode.ApplySettings:
                    return RunCommand(arguments, log, "lock.cli.settings_applied", text => LockCommands.ApplySettings(
                        AppPaths.DatabasePath, File.ReadAllText(arguments.Values[0]), DateTimeOffset.UtcNow, text));
                case LockMode.Release:
                    // 非常口の流れは，まだない．
                    log.Write("error release is not available yet");
                    Show(arguments, LockCommands.LoadText(AppPaths.DatabasePath, log.Write), "cli.failed", string.Empty, MessageBoxIcon.Error);
                    return 1;
                default:
                    log.Write($"error invalid arguments: {string.Join(' ', args)}");
                    Show(arguments, LockCommands.LoadText(AppPaths.DatabasePath, log.Write), "cli.invalid_arguments", Usage, MessageBoxIcon.Warning);
                    return 2;
            }
        }
        catch (Exception e)
        {
            log.Write($"fatal {e}");
            return 1;
        }
    }

    /// <summary>止める役を動かす．終わるまで戻らない．</summary>
    private static int Run(FileLog log)
    {
        // 同じ名前の Mutex をこのプロセスが新しく作れなければ，ほかの止める役が動いている（待たずに終わる）．
        using var mutex = new Mutex(initiallyOwned: true, LockInstance.MutexName, out var createdNew);
        if (!createdNew)
        {
            return 0;
        }

        log.DeleteOld();
        log.Write("lock service started");
        using var context = new LockApplicationContext(
            CreateService(log), LockCommands.LoadText(AppPaths.DatabasePath, log.Write), log);
        Application.Run(context);
        log.Write("lock service exited");
        return 0;
    }

    /// <summary>本物の部品で，1 周期ぶんの実行を作る．</summary>
    private static LockService CreateService(FileLog log)
    {
        var time = TimeProvider.System;
        return new LockService(
            new IncrementalProcessSource(time),
            new Win32WindowTitleSource(),
            new Win32ProcessController(),
            new ThreadStateProbe(),
            new FullscreenProbe(),
            new AntiCheatFolderScanner(LockDefaults.MarkRescanInterval, LockDefaults.MarkScanTimeout, time, log.Write),
            () => PlayLedgerDatabase.OpenReadOnly(AppPaths.DatabasePath),
            LoadSteam,
            new LockServiceOptions(AppPaths.LockStatePath, AppPaths.LockRequestPath, LockCommands.OwnExePaths()),
            time,
            log.Write);
    }

    private static SteamLibraryIndex LoadSteam() =>
        SteamPathLocator.TryGetSteamPath() is { } steamPath ? SteamLibraryIndex.Load(steamPath) : SteamLibraryIndex.Empty;

    private static AutostartRegistrar Autostart() => new(LockInstance.TaskName, LockInstance.TaskDescription);

    /// <summary>
    /// 1 回で終わるコマンドを実行し，結果をログとダイアログで伝える（ウィンドウを持たない exe なので，ダイアログを出さないと結果が見えない）．
    /// </summary>
    private static int RunCommand(LockArguments arguments, FileLog log, string successKey, Func<Localizer, CommandResult> action)
    {
        var text = LockCommands.LoadText(AppPaths.DatabasePath, log.Write);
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

    private static void Show(LockArguments arguments, Localizer text, string key, string detail, MessageBoxIcon icon)
    {
        if (arguments.Quiet)
        {
            return;
        }

        var message = text[key];
        MessageBox.Show(detail.Length == 0 ? message : $"{message}\n\n{detail}", "PlayLedger", MessageBoxButtons.OK, icon);
    }
}
