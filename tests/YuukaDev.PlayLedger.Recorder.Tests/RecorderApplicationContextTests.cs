using YuukaDev.PlayLedger.Core.Lifecycle;
using YuukaDev.PlayLedger.Core.Localization;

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

    // 監視フォルダの下に置かれても記録しない exe として，動いている記録係自身と，同じフォルダの画面を渡す
    [Fact]
    public void OwnExePaths_AreTheRunningExeAndTheViewerNextToIt()
    {
        Assert.Equal(
            [Environment.ProcessPath!, Path.Combine(AppContext.BaseDirectory, "YuukaDev.PlayLedger.Viewer.exe")],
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
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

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
