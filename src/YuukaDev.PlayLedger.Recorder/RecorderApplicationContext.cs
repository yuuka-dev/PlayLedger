using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;
using YuukaDev.PlayLedger.Core;
using YuukaDev.PlayLedger.Core.Detection;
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
    private const string LockExeName = "YuukaDev.PlayLedger.Lock.exe";

    private readonly RecordingService _service;
    private readonly FailureStreak _health = new(RecorderDefaults.FailuresBeforeWarning);
    private readonly FileLog _log;
    private readonly StopSwitch _stop;
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly Font _menuFont = new("Meiryo UI", 9f);
    private readonly SynchronizationContext _ui;
    private readonly CancellationTokenSource _stopping = new();

    // 次の 3 つは，UI のスレッドだけが触る（見張りのスレッドは，_ui.Post で頼む）．

    /// <summary>トレイに出す文言．設定の言語が替わると入れ替わる．</summary>
    private Localizer _text;

    /// <summary>
    /// メニューの項目と，その文言のキー．設定の言語が替わったとき，メニューは作り直さず，項目の文言だけを書き換えるために覚えておく．
    /// </summary>
    private readonly List<(ToolStripMenuItem Item, string TextKey)> _menuItems = [];

    /// <summary>記録できていないとトレイに出しているか．ツールチップの文言を選ぶのに使う．</summary>
    private bool _failing;

    /// <summary>破棄が済んだか（0 = まだ，1 = 済み）．</summary>
    private int _disposed;

    /// <summary>トレイを出して，見張りを始める．</summary>
    /// <param name="openDatabase">
    /// データベースを返す関数．開けないときは例外を出してよい（終了せず，周期ごとに呼び直す）．
    /// </param>
    /// <param name="text">
    /// トレイに出す文言．起動の直後に設定の言語を読めて，これと違えば，その言語に入れ替わる．
    /// 動いている間も，設定の言語が替われば入れ替わる．
    /// </param>
    /// <param name="log">ログ．</param>
    /// <param name="stop">「記録を止めて終了」の印．起動時に確かめたものと同じものを渡す．</param>
    public RecorderApplicationContext(Func<PlayLedgerDatabase> openDatabase, Localizer text, FileLog log, StopSwitch stop)
    {
        _log = log;
        _text = text;
        _stop = stop;

        // 全スレッドが止まっているゲームは，プレイ時間に数えない（プロセスは開かず，スレッドの状態を見るだけ）．
        _service = new RecordingService(
            new Win32ProcessSource(), new Win32WindowTitleSource(), openDatabase, LoadSteam, TimeProvider.System, log.Write, OwnExePaths(),
            new ThreadStateProbe());

        _menu = BuildMenu();
        _icon = new NotifyIcon
        {
            // 専用のアイコンは画面を作るときに用意する．
            Icon = SystemIcons.Application,
            Text = CurrentTooltip(),
            ContextMenuStrip = _menu,
            Visible = true,
        };

        // トレイの表示は UI のスレッドで変える．見張りは別のスレッドで動くので，戻り先をここで覚えておく．
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        SystemEvents.SessionEnding += OnSessionEnding;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _service.Start();

        // 設定の言語を，ここで 1 回見る（Start が設定を読んだ直後．UI のスレッド）．
        // 渡された文言と違えば入れ替える．起動時に読めなかった場合の取りこぼしを拾う．
        // 見張りには，ここで見た値を渡す．見張りは，これと違う値になったときだけ UI のスレッドへ知らせる．
        var seenLanguageId = _service.LanguageId;
        SwitchLanguage(seenLanguageId);
        _ = Task.Run(() => WatchAsync(seenLanguageId));
    }

    protected override void Dispose(bool disposing)
    {
        // WinForms は Application.Run の終わりにこのコンテキストを破棄し，そのあと Program の using がもう一度破棄する．
        // 2 回目は何もしない（破棄済みの部品に触ると例外になり，正常な終了が失敗として記録される）．
        if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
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
    /// PlayLedger 自身の exe（この記録係と，同じフォルダに置く画面と止める役）．
    /// 監視フォルダの下に置かれても，ゲームとして記録しないために渡す．
    /// </summary>
    internal static IReadOnlyList<string> OwnExePaths()
    {
        var viewer = Path.Combine(AppContext.BaseDirectory, ViewerExeName);
        var lockExe = Path.Combine(AppContext.BaseDirectory, LockExeName);
        return Environment.ProcessPath is { } recorder ? [recorder, viewer, lockExe] : [viewer, lockExe];
    }

    /// <summary>
    /// 見張りの繰り返し．失敗は RecordingService がログに書いて握る．
    /// それでも漏れた例外でこの繰り返しが止まると，トレイは出たまま記録だけが止まるので，ここでも握って続ける．
    /// 失敗が続いたとき（データベースを開けない，書けない）は，トレイで利用者に知らせる．
    /// 設定の言語が替わったときは，UI のスレッドへ知らせて，トレイの文言を入れ替えさせる．
    /// </summary>
    /// <param name="lastSeenLanguageId">コンストラクタが見た，設定の言語の ID（まだ読めていなければ null）．</param>
    private async Task WatchAsync(string? lastSeenLanguageId)
    {
        using var timer = new PeriodicTimer(RecorderDefaults.PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(_stopping.Token).ConfigureAwait(false))
            {
                var succeeded = false;
                try
                {
                    succeeded = _service.TickOnce();
                }
                catch (Exception e)
                {
                    _log.Write($"error watch: {e}");
                }

                // 設定の言語は，TickOnce を呼んだ直後に，同じスレッドで 1 回だけ読む（ロックなしの自動プロパティなので，周期と関係なく，別のスレッドからは読まない）．
                // 前に見た値と違うときだけ UI のスレッドへ渡す．言語ファイルを読む LanguageSwitch.Next は，毎周期は呼ばない．
                // 健康状態の知らせより先に渡す（同じ周期で両方起きても，通知が新しい言語で出る）．
                if (_service.LanguageId is { } languageId && languageId != lastSeenLanguageId)
                {
                    lastSeenLanguageId = languageId;
                    _ui.Post(_ => SwitchLanguage(languageId), null);
                }

                if (_health.Record(succeeded))
                {
                    var failing = _health.IsFailing;
                    _log.Write(failing ? "health: recording is failing" : "health: recording recovered");
                    _ui.Post(_ => ShowHealth(failing), null);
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

    /// <summary>記録できているかどうかを，トレイのアイコンと文言に出す．UI のスレッドで呼ぶ．</summary>
    private void ShowHealth(bool failing)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            // 終了処理と重なった．
            return;
        }

        // 表示を変えられなくても，状態は覚えておく（あとで言語が替わったとき，合うツールチップを出すため）．
        _failing = failing;
        try
        {
            _icon.Icon = failing ? SystemIcons.Warning : SystemIcons.Application;
            _icon.Text = CurrentTooltip();
            if (failing)
            {
                // トレイのアイコンは隠れていることが多いので，通知でも 1 回知らせる．
                _icon.ShowBalloonTip(10_000, "PlayLedger", _text["tray.failing_notice"], ToolTipIcon.Warning);
            }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or ObjectDisposedException)
        {
            // 表示を変えられなくても，見張りは続ける．
            _log.Write($"error tray: {e.Message}");
        }
    }

    /// <summary>いまの状態（記録できているか）に合う，ツールチップの文言．</summary>
    private string CurrentTooltip() => _text[_failing ? "tray.tooltip_failing" : "tray.tooltip"];

    /// <summary>
    /// 設定の言語が，いま使っている文言と違えば，トレイの文言を入れ替える．UI のスレッドで呼ぶ．
    /// 見張りのスレッドからは，<c>_ui.Post</c> でここを呼んでもらう（<c>_text</c> に触るのを，UI のスレッドだけにするため）．
    /// 破棄のあとに届いたときは，何もしない．
    /// </summary>
    /// <param name="settingLanguageId">設定にある表示言語の ID．まだ読めていなければ null．</param>
    private void SwitchLanguage(string? settingLanguageId)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            // 終了処理と重なった．
            return;
        }

        if (LanguageSwitch.Next(_text, settingLanguageId) is not { } next)
        {
            return;
        }

        try
        {
            ApplyLanguage(next);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or ObjectDisposedException)
        {
            // 文言を入れ替えられなくても，見張りは続ける．
            _log.Write($"error tray: {e.Message}");
        }
    }

    /// <summary>トレイの文言（メニュー，ツールチップ，以後の通知）を，渡した文言に入れ替える．UI のスレッドで呼ぶ．</summary>
    internal void ApplyLanguage(Localizer text)
    {
        _text = text;

        // メニューは作り直さず，項目の文言だけを書き換える．
        // 作り直して古いほうを破棄すると，押された項目の処理が途中のメニューまで破棄してしまう
        // （「記録を止めて終了」の確認のダイアログを出している間も，画面で言語を替えられる）．
        foreach (var (item, textKey) in _menuItems)
        {
            item.Text = _text[textKey];
        }

        _icon.Text = CurrentTooltip();
    }

    /// <summary>いまのメニューの項目の文言（上から．区切り線は除く）．テストが確かめるために見せる．</summary>
    internal IReadOnlyList<string> MenuTexts =>
        _menu.Items.OfType<ToolStripMenuItem>().Select(item => item.Text ?? string.Empty).ToList();

    /// <summary>いまのツールチップの文言．テストが確かめるために見せる．</summary>
    internal string TooltipText => _icon.Text;

    /// <summary>記録の部品が使う，全スレッドが止まっているプロセスの調べ役．テストが確かめるために見せる．</summary>
    internal ISuspensionProbe? SuspensionProbe => _service.SuspensionProbe;

    private ContextMenuStrip BuildMenu()
    {
        var viewerPath = Path.Combine(AppContext.BaseDirectory, ViewerExeName);
        var menu = new ContextMenuStrip { Font = _menuFont };
        var openViewer = AddMenuItem(menu, "tray.open_viewer", (_, _) => Open(viewerPath, "viewer"));

        // 画面がまだない（同じフォルダに exe がない）ときは選べないようにする．
        // 記録係を動かしたまま画面を入れることがあるので，メニューを開くたびに確かめる．
        menu.Opening += (_, _) => openViewer.Enabled = File.Exists(viewerPath);

        // 記録できていないときに，原因を確かめる入口．
        AddMenuItem(menu, "tray.open_logs", (_, _) => Open(AppPaths.LogDirectory, "logs"));
        menu.Items.Add(new ToolStripSeparator());
        AddMenuItem(menu, "tray.stop_and_exit", (_, _) => StopAndExit());
        return menu;
    }

    /// <summary>
    /// 文言のキーから項目を作ってメニューに足し，項目とキーを覚える．
    /// 項目のキーは，メニューを作るここにだけ書く（<see cref="ApplyLanguage"/> は，覚えたキーで文言を書き換える）．
    /// </summary>
    private ToolStripMenuItem AddMenuItem(ContextMenuStrip menu, string textKey, EventHandler onClick)
    {
        var item = new ToolStripMenuItem(_text[textKey], null, onClick);
        menu.Items.Add(item);
        _menuItems.Add((item, textKey));
        return item;
    }

    /// <summary>ファイルやフォルダを，関連づけられたプログラムで開く．開けなくても落ちない．</summary>
    private void Open(string path, string what)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException)
        {
            _log.Write($"error {what}: {e.Message}");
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
        if (_stop.TryStop() is { } reason)
        {
            _log.Write($"error {reason}; recording continues");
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
