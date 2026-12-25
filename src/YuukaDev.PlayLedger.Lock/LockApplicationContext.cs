using System.Media;
using Microsoft.Win32;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Lifecycle;
using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.DepartureLock;

/// <summary>
/// 止める役の本体．トレイのアイコンは持たず，別のスレッドで <see cref="LockService"/> の周期を回して，
/// 知らせと様子を，UI のスレッドの窓（ダイアログと知らせ）に出す．判断はすべて共通ライブラリにあり，ここは組み合わせるだけ．
/// </summary>
internal sealed class LockApplicationContext : ApplicationContext
{
    /// <summary>終了するときに，回している周期が終わるのを待つ上限．</summary>
    private static readonly TimeSpan LoopStopTimeout = TimeSpan.FromSeconds(10);

    private readonly LockService _service;
    private readonly FileLog _log;
    private readonly SynchronizationContext _ui;

    /// <summary>次の周期までの待ちを，切り上げる（窓の操作，スリープからの復帰，終了）．</summary>
    private readonly AutoResetEvent _wake = new(initialState: false);

    private readonly LoopWatchdog _watchdog = new(LockDefaults.WatchdogLimit, LockDefaults.WatchdogCheckInterval);
    private readonly System.Threading.Timer _watchdogTimer;
    private readonly Thread _loop;
    private volatile bool _stopping;

    /// <summary>周期のスレッドが，ダイアログの中身の変化を見るのに使う文言（変わったかだけを見るので，言語は何でもよい）．</summary>
    private readonly Localizer _comparison = Localizer.Load(Languages.Japanese);

    // ここから _text まで: UI のスレッドだけが触る．
    private readonly NoticeBanner _banner = new(NoticeBanner.PrimaryWorkingArea, WindowDisplay.Real);
    private readonly MessageWindows _messages = new(WindowDisplay.Real);
    private LockDialog? _dialog;

    /// <summary>窓に出す文言．設定の言語が替わると入れ替わる．</summary>
    private Localizer _text;

    /// <summary>破棄が済んだか（0 = まだ，1 = 済み）．</summary>
    private int _disposed;

    /// <summary>周期と見張りを始める．UI のスレッドで作る．</summary>
    /// <param name="service">1 周期ぶんの実行．</param>
    /// <param name="text">窓に出す文言．設定の言語が違えば，最初の周期で入れ替わる．</param>
    /// <param name="log">ログ．</param>
    public LockApplicationContext(LockService service, Localizer text, FileLog log)
    {
        _service = service;
        _text = text;
        _log = log;

        // 窓は UI のスレッドで出す．周期は別のスレッドで回すので，戻り先をここで覚えておく．
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        SystemEvents.SessionEnding += OnSessionEnding;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _watchdog.Beat(Environment.TickCount64);
        _watchdogTimer = new System.Threading.Timer(
            _ => Watch(), null, LockDefaults.WatchdogCheckInterval, LockDefaults.WatchdogCheckInterval);
        _loop = new Thread(Loop) { IsBackground = true, Name = "departure lock" };
        _loop.Start();
    }

    /// <summary>
    /// 知らせを，音と窓に分けて出す．出発の知らせは音と上の端の窓（排他の全画面の最中は音だけ），排他の全画面の音は音だけ，
    /// ほかは閉じられる窓．窓を出せなくても，音は鳴らし，ほかの知らせは続ける．
    /// </summary>
    /// <param name="notices">知らせ．</param>
    /// <param name="zone">時刻を出すタイムゾーン．</param>
    /// <param name="text">文言．</param>
    /// <param name="sound">通知音を鳴らす．</param>
    /// <param name="banner">上の端の窓を出す．</param>
    /// <param name="message">閉じられる窓を出す．</param>
    /// <param name="log">ログに 1 行書く．</param>
    internal static void Announce(
        IReadOnlyList<LockNotice> notices, TimeZoneInfo zone, Localizer text,
        Action sound, Action<string> banner, Action<string> message, Action<string> log)
    {
        foreach (var notice in notices)
        {
            switch (notice)
            {
                case LockNotice.Departure departure:
                    Safely(sound, log);
                    if (!departure.SoundOnly)
                    {
                        Safely(() => banner(LockDialogModel.NoticeText(departure, zone, text)), log);
                    }

                    break;
                case LockNotice.Beep:
                    Safely(sound, log);
                    break;
                default:
                    Safely(() => message(LockDialogModel.NoticeText(notice, zone, text)), log);
                    break;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        // WinForms は Application.Run の終わりにこのコンテキストを破棄し，そのあと Program の using がもう一度破棄する．
        if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            // SystemEvents は static なので，外さないとこのオブジェクトが残り続ける．
            SystemEvents.SessionEnding -= OnSessionEnding;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _watchdogTimer.Dispose();
            _stopping = true;
            _wake.Set();

            // 時間内に終わらなければ，待ちのハンドルは残す（周期のスレッドが，まだ使うため）．
            if (_loop.Join(LoopStopTimeout))
            {
                _wake.Dispose();
            }

            _dialog?.Dispose();
            _banner.Dispose();
            _messages.Dispose();
        }

        base.Dispose(disposing);
    }

    // 窓や音の失敗は握って，ログに残す（周期も，ほかの知らせも止めない）．
    private static void Safely(Action action, Action<string> log)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            log($"error window: {e}");
        }
    }

    /// <summary>周期の繰り返し．周期の中の例外は，<see cref="LockService"/> が握ってログに残す．</summary>
    private void Loop()
    {
        DialogContent? shown = null;
        string? language = null;
        while (!_stopping)
        {
            _watchdog.Beat(Environment.TickCount64);
            var result = _service.Tick();

            // 知らせがあるか，ダイアログの中身か言語が変わったときに，UI のスレッドへ渡す．
            // 残り時間は窓が自分で書き直すので，中身は時刻を固定して比べる．
            var content = LockDialogModel.For(result.View, DateTimeOffset.UnixEpoch, _comparison);
            var current = _service.LanguageId;
            if (result.Notices.Count > 0 || !content.Equals(shown) || current != language)
            {
                shown = content;
                language = current;
                _ui.Post(_ => Present(result, current), null);
            }

            if (result.Exit)
            {
                _log.Write("lock service is asked to quit");
                _ui.Post(_ => ExitThread(), null);
                return;
            }

            _wake.WaitOne(result.NextInterval);
        }
    }

    /// <summary>知らせと様子を窓に出す（UI のスレッドで呼ぶ）．</summary>
    private void Present(TickResult result, string? languageId)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            // 終了処理と重なった．
            return;
        }

        Safely(() => _text = LanguageSwitch.Next(_text, languageId) ?? _text, _log.Write);
        Announce(
            result.Notices,
            LockDialogModel.ZoneOf(result.TimeZoneId),
            _text,
            SystemSounds.Exclamation.Play,
            _banner.Show,
            message => _messages.Show(message, _text["lock.title"], _text["lock.message.close"]),
            _log.Write);

        // ダイアログは，出すものができるまで作らない．
        if (result.View.Mode != DialogMode.None || _dialog is not null)
        {
            Safely(() => Dialog().Present(result.View, _text), _log.Write);
        }

        var notices = string.Join(",", result.Notices.Select(notice => notice.GetType().Name));
        _log.Write($"view {result.View.Mode} fullscreen={result.View.Fullscreen} games={result.View.Games.Count} notices={notices}");
    }

    // Windows の終了の途中で閉じられても（取り消されたあとに）使えるように，破棄されていれば作り直す．
    private LockDialog Dialog()
    {
        if (_dialog is null || _dialog.IsDisposed)
        {
            _dialog = new LockDialog(TimeProvider.System, RequestMinute, RequestResume, WindowDisplay.Real, _log.Write);
        }

        return _dialog;
    }

    // 窓の操作は，周期の待ちを切り上げて，すぐ効くようにする（回の外は，待ちが長いため）．
    private void RequestMinute()
    {
        _service.RequestMinute();
        _wake.Set();
    }

    private void RequestResume(GameKey group)
    {
        _service.RequestResume(group);
        _wake.Set();
    }

    /// <summary>主ループが進んでいなければ，異常終了する（タスクスケジューラが起こし直して，台帳を引き継ぐ）．</summary>
    private void Watch()
    {
        if (!_watchdog.IsStuck(Environment.TickCount64))
        {
            return;
        }

        _log.Write("fatal the main loop is stuck; failing fast");
        Environment.FailFast("PlayLedger departure lock: the main loop is stuck.");
    }

    private void OnSessionEnding(object? sender, SessionEndingEventArgs e)
    {
        // 周期を待たずに，止めたゲームをその場で全部戻す（取り消されたら，あとの周期が止め直す）．
        _service.SessionEnding();
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        // 復帰したら，待ちを切り上げて，すぐ次の周期を回す（眠っている間に，締め切りや始まりを過ぎているかもしれない）．
        if (e.Mode == PowerModes.Resume && !_stopping)
        {
            _wake.Set();
        }
    }
}
