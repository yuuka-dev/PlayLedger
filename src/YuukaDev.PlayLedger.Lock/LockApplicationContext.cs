using Microsoft.Win32;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Lifecycle;

namespace YuukaDev.PlayLedger.DepartureLock;

/// <summary>
/// 止める役の本体．ウィンドウもトレイのアイコンも持たず，別のスレッドで <see cref="LockService"/> の周期を回す．
/// 判断はすべて共通ライブラリにあり，ここは組み合わせるだけ．
/// </summary>
internal sealed class LockApplicationContext : ApplicationContext
{
    /// <summary>終了するときに，回している周期が終わるのを待つ上限．</summary>
    private static readonly TimeSpan LoopStopTimeout = TimeSpan.FromSeconds(10);

    private readonly LockService _service;
    private readonly FileLog _log;
    private readonly SynchronizationContext _ui;

    /// <summary>次の周期までの待ちを，切り上げる（スリープからの復帰，終了）．</summary>
    private readonly AutoResetEvent _wake = new(initialState: false);

    private readonly LoopWatchdog _watchdog = new(LockDefaults.WatchdogLimit, LockDefaults.WatchdogCheckInterval);
    private readonly System.Threading.Timer _watchdogTimer;
    private readonly Thread _loop;
    private volatile bool _stopping;

    /// <summary>破棄が済んだか（0 = まだ，1 = 済み）．</summary>
    private int _disposed;

    /// <summary>周期と見張りを始める．UI のスレッドで作る．</summary>
    /// <param name="service">1 周期ぶんの実行．</param>
    /// <param name="log">ログ．</param>
    public LockApplicationContext(LockService service, FileLog log)
    {
        _service = service;
        _log = log;

        // 知らせと様子は UI のスレッドで出す．周期は別のスレッドで回すので，戻り先をここで覚えておく．
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        SystemEvents.SessionEnding += OnSessionEnding;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _watchdog.Beat(Environment.TickCount64);
        _watchdogTimer = new System.Threading.Timer(
            _ => Watch(), null, LockDefaults.WatchdogCheckInterval, LockDefaults.WatchdogCheckInterval);
        _loop = new Thread(Loop) { IsBackground = true, Name = "departure lock" };
        _loop.Start();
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
        }

        base.Dispose(disposing);
    }

    /// <summary>周期の繰り返し．周期の中の例外は，<see cref="LockService"/> が握ってログに残す．</summary>
    private void Loop()
    {
        var mode = DialogMode.None;
        while (!_stopping)
        {
            _watchdog.Beat(Environment.TickCount64);
            var result = _service.Tick();

            if (result.Notices.Count > 0 || result.View.Mode != mode)
            {
                mode = result.View.Mode;
                _ui.Post(_ => Present(result), null);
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

    /// <summary>知らせと様子を出す（UI のスレッドで呼ぶ）．窓は，まだないので，ログに 1 行書く．</summary>
    private void Present(TickResult result)
    {
        var notices = string.Join(",", result.Notices.Select(notice => notice.GetType().Name));
        _log.Write($"view {result.View.Mode} games={result.View.Games.Count} notices={notices}");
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
