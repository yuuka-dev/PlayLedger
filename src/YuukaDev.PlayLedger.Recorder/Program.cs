using YuukaDev.PlayLedger.Core;
using YuukaDev.PlayLedger.Core.Lifecycle;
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
/// </list>
/// </summary>
internal static class Program
{
    /// <summary>多重起動を防ぐための名前．同じログオンセッションの中で 1 つだけ動かす．</summary>
    private const string MutexName = @"Local\YuukaDev.PlayLedger.Recorder";

    [STAThread]
    private static int Main(string[] args)
    {
        var log = new FileLog(AppPaths.LogDirectory, TimeProvider.System);
        try
        {
            switch (args.FirstOrDefault())
            {
                case "--dump-windows":
                    return args.Length == 3 ? WindowDump.Run(args[1], args[2]) : 2;
                case "--install-autostart":
                    new AutostartRegistrar().Install(Environment.ProcessPath ?? throw new InvalidOperationException("exe の場所を取得できません．"));
                    log.Write("autostart installed");
                    return 0;
                case "--uninstall-autostart":
                    new AutostartRegistrar().Uninstall();
                    log.Write("autostart uninstalled");
                    return 0;
                case "--apply-settings":
                    if (args.Length != 2)
                    {
                        return 2;
                    }

                    // 動いている記録係は，次の周期でこの設定を読み直す．
                    using (var settingsDb = PlayLedgerDatabase.Open(AppPaths.DatabasePath))
                    {
                        var applied = new SettingsRepository(settingsDb).ImportRecorderSettings(File.ReadAllText(args[1]), DateTimeOffset.UtcNow);
                        log.Write($"settings applied: watch={applied.WatchFolders.Count} excluded={applied.ExcludedFolders.Count} emulators={applied.Emulators.Count}");
                    }

                    return 0;
            }

            if (args.Contains("--scheduled"))
            {
                // ユーザーが「記録を止めて終了」を選んだあとは，次のログオンまで起動し直さない．
                if (StopMarker.ShouldStayStopped(StopMarker.Read(AppPaths.StopMarkerPath), LogonSession.GetLogonTimeUtc()))
                {
                    return 0;
                }
            }
            else
            {
                StopMarker.Clear(AppPaths.StopMarkerPath);
            }

            using var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
            if (!createdNew)
            {
                // すでに動いている．
                return 0;
            }

            // 例外をダイアログで止めず，下の catch まで届かせる．終了コード 1 で終われば，タスクスケジューラが起動し直す．
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            ApplicationConfiguration.Initialize();

            log.DeleteOld();
            log.Write("recorder started");
            using var db = PlayLedgerDatabase.Open(AppPaths.DatabasePath);
            using var context = new RecorderApplicationContext(db, log);
            Application.Run(context);
            log.Write("recorder exited");
            return 0;
        }
        catch (Exception e)
        {
            log.Write($"fatal {e}");
            return 1;
        }
    }
}
