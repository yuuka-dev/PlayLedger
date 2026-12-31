using System.ComponentModel;
using System.Diagnostics;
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
/// <item><term><c>--release</c></term><description>非常口: 確定した曜日の回を外して（30 秒待つ），止めたゲームを戻す．宣言の回は外さない．</description></item>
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
                    return Release(arguments, log);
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

        // PC の終了のとき，ゲームより先に合図を受けて，止めたゲームを戻せるようにする．できなくても，常駐は続ける．
        if (!ShutdownPriority.TryNotifyBeforeGames(out var error))
        {
            log.Write($"error could not set the shutdown priority: {error}");
        }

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
            new FullscreenProbe(log.Write),
            new AntiCheatFolderScanner(LockDefaults.MarkRescanInterval, LockDefaults.MarkScanTimeout, time, log.Write),
            () => PlayLedgerDatabase.OpenReadOnly(AppPaths.DatabasePath),
            LoadSteam,
            new LockServiceOptions(
                AppPaths.LockStatePath, AppPaths.LockRequestPath, LockCommands.OwnExePaths(), AppPaths.LockDeclarePath),
            time,
            log.Write);
    }

    /// <summary>
    /// 非常口: 確定した曜日の回が終わっていなければ 30 秒待ってから，止める役に依頼する．10 秒応えがなければ，自分で戻す．
    /// <c>--quiet</c> でも 30 秒の窓は出す（結果の知らせだけを省く）．終了コードは，戻せなければ 1，ほかは 0．
    /// </summary>
    private static int Release(LockArguments arguments, FileLog log)
    {
        var text = LockCommands.LoadText(AppPaths.DatabasePath, log.Write);
        var stateFile = new LockStateFile(AppPaths.LockStatePath);
        var requestFile = new LockRequestFile(AppPaths.LockRequestPath);
        var zone = TimeZoneInfo.Local; // 状態に設定があれば，そのタイムゾーンにする
        var requestId = string.Empty;
        var flow = new ReleaseFlow(
            () =>
            {
                var read = stateFile.Load();
                if (read is LockStateRead.Loaded { State.LastGoodSettings.TimeZoneId: var id })
                {
                    zone = LockDialogModel.ZoneOf(id);
                }

                return read;
            },
            request =>
            {
                requestId = request.Id;
                var written = requestFile.TryWrite(request);
                if (!written)
                {
                    log.Write($"error release: could not write the request: {requestFile.LastError}");
                }

                return written;
            },
            round => ReleaseWindow.Confirm(
                ReleaseWindow.RoundText(round, zone, text), text,
                LockDialogModel.DeclaredNote(stateFile.Load(), TimeProvider.System.GetUtcNow(), text)),
            timeout => ReleaseFlow.WaitUntilHandled(stateFile.Load, requestId, timeout, TimeProvider.System, Thread.Sleep),
            id => TakeOver(id, requestFile, log),
            TimeProvider.System);

        ReleaseOutcome outcome;
        try
        {
            outcome = flow.Run();
        }
        catch (Exception e)
        {
            log.Write($"error release: {e}");
            outcome = ReleaseOutcome.Failed;
        }

        log.Write($"release: {outcome}");
        Show(
            arguments, text, ReleaseFlow.MessageKey(outcome),
            ReleaseFlow.ResultNote(outcome, stateFile.Load(), TimeProvider.System.GetUtcNow(), text),
            outcome == ReleaseOutcome.Failed ? MessageBoxIcon.Error : MessageBoxIcon.Information);
        return outcome == ReleaseOutcome.Failed ? 1 : 0;
    }

    /// <summary>止める役が応えないので，自分で戻す: 固まった役を終わらせて，多重起動の印を持ってから，戻す．</summary>
    private static bool TakeOver(string requestId, LockRequestFile requestFile, FileLog log)
    {
        // 先に印を開いておくと，起こし直された止める役は，印がもうあるので，すぐ終わる．
        using var mutex = new Mutex(initiallyOwned: false, LockInstance.MutexName);
        StopOtherInstances(log);
        if (!Acquire(mutex))
        {
            log.Write("error release: another lock service is still running");
            return false;
        }

        try
        {
            var done = CreateService(log).TakeOver(requestId);

            // 状態に書けて戻し切れたときだけ，依頼を消す（書けなければ，残した依頼を次に起きた役が読む）．
            if (done)
            {
                requestFile.TryDelete();
            }

            return done;
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    // 固まっている止める役（相手の決め方は ReleaseFlow.OtherStoppers）を終わらせる．
    private static void StopOtherInstances(FileLog log)
    {
        if (Environment.ProcessPath is not { } own)
        {
            return;
        }

        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(own));
        try
        {
            var targets = ReleaseFlow.OtherStoppers(
                [.. processes.Select(process => (process.Id, ExePathOf(process, log)))], Environment.ProcessId, own);
            foreach (var process in processes.Where(process => targets.Contains(process.Id)))
            {
                try
                {
                    process.Kill();
                    process.WaitForExit(LockDefaults.TakeOverMutexWait);
                    log.Write($"release: stopped another lock service pid={process.Id}");
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                {
                    log.Write($"error release: could not stop pid={process.Id}: {e.Message}");
                }
            }
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    private static string? ExePathOf(Process process, FileLog log)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            log.Write($"error release: could not read the exe of pid={process.Id}: {e.Message}");
            return null;
        }
    }

    // 印を，少し待って取る．前の持ち主（終わらせた止める役）が手放さずに終わっていても，取れたものとする．
    private static bool Acquire(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(LockDefaults.TakeOverMutexWait);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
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
