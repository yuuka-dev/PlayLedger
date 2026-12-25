using YuukaDev.PlayLedger.Core.Detection;
using YuukaDev.PlayLedger.Core.Lifecycle;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Storage;
using YuukaDev.PlayLedger.Platform.Windows;

namespace YuukaDev.PlayLedger.Recorder.Tests;

public class RecorderApplicationContextTests
{
    // WinForms は Application.Run の終わりにコンテキストを破棄し，そのあと Program の using がもう一度破棄する．
    // 2 回目で例外が出ると，正常に終了するたびに fatal のログと終了コード 1 になる．
    [Fact]
    public void Dispose_CalledTwice_DoesNotThrow()
    {
        var error = OnUiThread(directory =>
        {
            using var database = new LazyDatabase(Path.Combine(directory, "playledger.db"));
            var context = new RecorderApplicationContext(
                database.Get, Localizer.Load(Languages.Japanese), new FileLog(Path.Combine(directory, "logs"), TimeProvider.System), Stop(directory));
            context.Dispose();
            context.Dispose();
        });
        Assert.Null(error);
    }

    // 監視フォルダの下に置かれても記録しない exe として，動いている記録係自身と，同じフォルダの画面と止める役を渡す
    [Fact]
    public void OwnExePaths_AreTheRunningExeAndTheViewerAndTheLockNextToIt()
    {
        Assert.Equal(
            [
                Environment.ProcessPath!,
                Path.Combine(AppContext.BaseDirectory, "YuukaDev.PlayLedger.Viewer.exe"),
                Path.Combine(AppContext.BaseDirectory, "YuukaDev.PlayLedger.Lock.exe"),
            ],
            RecorderApplicationContext.OwnExePaths());
    }

    // 起動してから終了するまでを，Program と同じ順番（Run のあとに using の破棄）で通す
    [Fact]
    public void RunUntilExit_ThenDisposeAgain_DoesNotThrow()
    {
        string[] logs = [];
        var error = OnUiThread(directory =>
        {
            var ui = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(ui);
            var logDirectory = Path.Combine(directory, "logs");
            using (var database = new LazyDatabase(Path.Combine(directory, "playledger.db")))
            using (var context = new RecorderApplicationContext(
                database.Get, Localizer.Load(Languages.Japanese), new FileLog(logDirectory, TimeProvider.System), Stop(directory)))
            {
                // メッセージの処理が始まったら，すぐ終了する．
                ui.Post(_ => context.ExitThread(), null);
                Application.Run(context);
            }

            // 何も書かなければ，ログのフォルダもできない．
            if (Directory.Exists(logDirectory))
            {
                logs = Directory.EnumerateFiles(logDirectory).SelectMany(File.ReadAllLines).ToArray();
            }
        });
        Assert.Null(error);

        // 起動から終了までの間に，失敗をログに書いていない（行は「時刻 種類 …」の形）．
        Assert.DoesNotContain(logs, line => line.Split(' ') is [_, "error" or "fatal", ..]);
    }

    // 記録の部品には，全スレッドが止まっているプロセスの調べ役（本物）を渡す．このテストからは呼ばない
    [Fact]
    public void Constructor_Always_GivesTheRecordingServiceTheThreadStateProbe()
    {
        ISuspensionProbe? probe = null;
        var error = OnUiThread(directory =>
        {
            using var database = new LazyDatabase(Path.Combine(directory, "playledger.db"));
            using var context = new RecorderApplicationContext(
                database.Get, Localizer.Load(Languages.Japanese), new FileLog(Path.Combine(directory, "logs"), TimeProvider.System), Stop(directory));
            probe = context.SuspensionProbe;
        });

        Assert.Null(error);
        Assert.IsType<ThreadStateProbe>(probe);
    }

    // 言語を替えると，メニューとツールチップが，その言語になる
    [Fact]
    public void ApplyLanguage_ReplacesTheMenuAndTheTooltip()
    {
        IReadOnlyList<string> before = [], after = [];
        var tooltip = string.Empty;
        var error = OnUiThread(directory =>
        {
            using var database = new LazyDatabase(Path.Combine(directory, "playledger.db"));
            using var context = new RecorderApplicationContext(
                database.Get, Localizer.Load(Languages.Japanese), new FileLog(Path.Combine(directory, "logs"), TimeProvider.System), Stop(directory));
            before = context.MenuTexts;
            context.ApplyLanguage(Localizer.Load(Languages.English));
            after = context.MenuTexts;
            tooltip = context.TooltipText;
        });

        Assert.Null(error);
        var ja = Localizer.Load(Languages.Japanese);
        var en = Localizer.Load(Languages.English);
        Assert.Equal([ja["tray.open_viewer"], ja["tray.open_logs"], ja["tray.stop_and_exit"]], before);
        Assert.Equal([en["tray.open_viewer"], en["tray.open_logs"], en["tray.stop_and_exit"]], after);
        Assert.Equal(en["tray.tooltip"], tooltip);
    }

    // 起動のとき，設定の言語が，渡された文言と違えば（起動時に読めなかった場合など），設定の言語に入れ替わる
    [Fact]
    public void Constructor_SettingHasAnotherLanguage_UsesThatLanguage()
    {
        var tooltip = string.Empty;
        var error = OnUiThread(directory =>
        {
            var path = Path.Combine(directory, "playledger.db");
            using (var db = PlayLedgerDatabase.Open(path))
            {
                new SettingsRepository(db).SetLanguage(Languages.Menhera, DateTimeOffset.UnixEpoch);
            }

            using var database = new LazyDatabase(path);
            using var context = new RecorderApplicationContext(
                database.Get, Localizer.Load(Languages.Japanese), new FileLog(Path.Combine(directory, "logs"), TimeProvider.System), Stop(directory));
            tooltip = context.TooltipText;
        });

        Assert.Null(error);
        Assert.Equal(Localizer.Load(Languages.Menhera)["tray.tooltip"], tooltip);
    }

    /// <summary>UI のスレッドが終わるのを待つ上限．ふだんは数秒で終わる．</summary>
    private static readonly TimeSpan UiThreadTimeout = TimeSpan.FromSeconds(60);

    /// <summary>テスト用の「止めた印」．利用者のフォルダではなく，一時フォルダに置く．</summary>
    private static StopSwitch Stop(string directory) => new(Path.Combine(directory, "stop-marker.txt"), () => null);

    /// <summary>
    /// トレイのアイコンとメニューを作るので，UI 用のスレッド（STA）で動かす．
    /// 中で起きた例外を返す（なければ null）．一時フォルダは終わったら消す．
    /// </summary>
    private static Exception? OnUiThread(Action<string> body)
    {
        var directory = Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                body(directory);
            }
            catch (Exception e)
            {
                error = e;
            }
        })
        {
            // 終わらなかったときに，テストのプロセスの終了まで引き止めない．
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        // メッセージの処理が終わらないと，待ち続けてテスト全体が止まる．上限を付けて，失敗として返す
        // （画面のないところで動かしたときに，トレイやメッセージの処理がどう動くかは確かめきれていない）．
        if (!thread.Join(UiThreadTimeout))
        {
            return new TimeoutException($"UI のスレッドが {UiThreadTimeout.TotalSeconds:0} 秒たっても終わりませんでした．");
        }

        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // 消せなくてもテストの結果には関係しない．
        }

        return error;
    }
}
