using System.Diagnostics;
using Microsoft.Win32;
using YuukaDev.PlayLedger.Core;
using YuukaDev.PlayLedger.Core.Lifecycle;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Recording;
using YuukaDev.PlayLedger.Core.Steam;
using YuukaDev.PlayLedger.Core.Storage;
using YuukaDev.PlayLedger.Platform.Windows;

namespace YuukaDev.PlayLedger.Recorder;

/// <summary>
/// 記録係の本体．ウィンドウは持たず，トレイのアイコンと，5 秒ごとの見張りだけを動かす．
/// 判断はすべて <see cref="RecordingService"/>（共通ライブラリ）にあり，ここは組み合わせるだけ．
/// </summary>
internal sealed class RecorderApplicationContext : ApplicationContext
{
    private const string ViewerExeName = "YuukaDev.PlayLedger.Viewer.exe";

    private readonly RecordingService _service;
    private readonly FileLog _log;
    private readonly Localizer _text;
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly Font _menuFont = new("Meiryo UI", 9f);
    private readonly CancellationTokenSource _stopping = new();

    public RecorderApplicationContext(PlayLedgerDatabase db, FileLog log)
    {
        _log = log;

        // 言語は起動時に 1 回読む．これ以降，この接続を使うのは RecordingService だけ．
        _text = Localizer.Load(new SettingsRepository(db).GetLanguage());

        _service = new RecordingService(
            new Win32ProcessSource(), new Win32WindowTitleSource(), db, LoadSteam, TimeProvider.System, log.Write, OwnExePaths());

        _menu = BuildMenu();
        _icon = new NotifyIcon
        {
            // 専用のアイコンは画面を作るときに用意する．
            Icon = SystemIcons.Application,
            Text = _text["tray.tooltip"],
            ContextMenuStrip = _menu,
            Visible = true,
        };

        SystemEvents.SessionEnding += OnSessionEnding;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _service.Start();
        _ = Task.Run(WatchAsync);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // SystemEvents は static なので，外さないとこのオブジェクトが残り続ける．
            SystemEvents.SessionEnding -= OnSessionEnding;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _stopping.Cancel();

            // 例外で抜けてきた場合も，ここで記録を終える．実行中の周期が終わるのを待ってから戻るので，
            // このあとデータベースを閉じても，見張りが閉じた接続を触ることはない．
            _service.Stop();
            _icon.Visible = false;
            _icon.Dispose();
            _menu.Dispose();
            _menuFont.Dispose();
            _stopping.Dispose();
        }

        base.Dispose(disposing);
    }

    private static SteamLibraryIndex LoadSteam() =>
        SteamPathLocator.TryGetSteamPath() is { } steamPath ? SteamLibraryIndex.Load(steamPath) : SteamLibraryIndex.Empty;

    /// <summary>
    /// PlayLedger 自身の exe（この記録係と，同じフォルダに置く画面）．
    /// 監視フォルダの下に置かれても，ゲームとして記録しないために渡す．
    /// </summary>
    private static IReadOnlyList<string> OwnExePaths()
    {
        var viewer = Path.Combine(AppContext.BaseDirectory, ViewerExeName);
        return Environment.ProcessPath is { } recorder ? [recorder, viewer] : [viewer];
    }

    /// <summary>
    /// 見張りの繰り返し．失敗は RecordingService がログに書いて握る．
    /// それでも漏れた例外でこの繰り返しが止まると，トレイは出たまま記録だけが止まるので，ここでも握って続ける．
    /// </summary>
    private async Task WatchAsync()
    {
        using var timer = new PeriodicTimer(RecorderDefaults.PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(_stopping.Token).ConfigureAwait(false))
            {
                try
                {
                    _service.TickOnce();
                }
                catch (Exception e)
                {
                    _log.Write($"error watch: {e}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 終了．
        }
        catch (ObjectDisposedException)
        {
            // 終了処理と重なった．
        }
    }

    private ContextMenuStrip BuildMenu()
    {
        var viewerPath = Path.Combine(AppContext.BaseDirectory, ViewerExeName);
        var menu = new ContextMenuStrip { Font = _menuFont };
        var openViewer = new ToolStripMenuItem(_text["tray.open_viewer"], null, (_, _) => OpenViewer(viewerPath));
        menu.Items.Add(openViewer);

        // 画面がまだない（同じフォルダに exe がない）ときは選べないようにする．
        // 記録係を動かしたまま画面を入れることがあるので，メニューを開くたびに確かめる．
        menu.Opening += (_, _) => openViewer.Enabled = File.Exists(viewerPath);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(_text["tray.stop_and_exit"], null, (_, _) => StopAndExit()));
        return menu;
    }

    private void OpenViewer(string viewerPath)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(viewerPath) { UseShellExecute = true });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            _log.Write($"error viewer: {e.Message}");
        }
    }

    private void StopAndExit()
    {
        if (MessageBox.Show(_text["tray.stop_confirm"], "PlayLedger", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        // 印（いまのログオン時刻）を先に書く．タスクスケジューラが 1 分以内に起動し直そうとしても，
        // 同じログオンの間はこの印を見て終わる．
        // ログオン時刻がわからない・印を書けないときは終了しない．
        // 終了しても 1 分以内に起動し直され，「止めたつもりが止まっていない」になるため．
        var logon = LogonSession.TryGetLogonTimeUtc();
        if (!StopMarker.TryWrite(AppPaths.StopMarkerPath, logon))
        {
            _log.Write(logon is null
                ? "error could not read the logon time; recording continues"
                : "error could not write the stop marker; recording continues");
            MessageBox.Show(_text["tray.stop_failed"], "PlayLedger", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _service.Stop();
        _log.Write("stopped by user");
        ExitThread();
    }

    private void OnSessionEnding(object? sender, SessionEndingEventArgs e)
    {
        // ログオフ・シャットダウン．取り消されることがあるので，見張りは止めずにセッションだけ閉じる．
        _service.CloseSessions();
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        // スリープに入る前に閉じて，確認できた時刻を残す．
        // 戻ったあとは何もしない（次の周期が，時刻の飛びを見て新しいセッションを始める）．
        if (e.Mode == PowerModes.Suspend)
        {
            _service.CloseSessions();
        }
    }
}
