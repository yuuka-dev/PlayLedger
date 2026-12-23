namespace YuukaDev.PlayLedger.Viewer;

/// <summary>
/// 同じ名前で動いているのは 1 つだけにする．2 つ目は，先に動いているものへ合図して引き下がる．
/// <para>
/// 最初の 1 つかどうかは，名前つきの <see cref="Mutex"/> を，自分が新しく作れたかで決める．
/// 持ち主にはならない（<c>initiallyOwned: true</c> にすると，作ったスレッドが持ち主になり，別のスレッドで離したときに例外になる）．
/// 動いている間はこのハンドルを持ち続け，名前が残ることで，ほかの起動に「もう動いている」と伝える．
/// </para>
/// <para>
/// 合図は，名前つきの <see cref="EventWaitHandle"/>（自動で戻る種類）で送る．
/// 最初の 1 つは，専用のスレッドで合図を待ち続け，届くたびに <c>activate</c> を呼ぶ．
/// </para>
/// WPF には触れない（<see cref="Mutex"/> と <see cref="EventWaitHandle"/> だけを使う）．
/// </summary>
public sealed class SingleInstance : IDisposable
{
    /// <summary>名前の頭．<c>Local\</c> は，いまのログオンのセッションの中だけで通じる名前にする（記録係の Mutex と同じ）．</summary>
    private const string NamePrefix = @"Local\";

    /// <summary>合図の名前の終わり．同じ名前の Mutex と区別する．</summary>
    private const string SignalSuffix = ".Activate";

    /// <summary>動いている印．持ち主にはならず，ハンドルを持ち続けるだけ（離すのは <see cref="Dispose"/>）．</summary>
    private readonly Mutex _mutex;

    /// <summary>2 つ目の起動が立てる合図．待つスレッドが受け取ると，自動で戻る．</summary>
    private readonly EventWaitHandle _signal;

    /// <summary>待つのをやめる印．<see cref="Dispose"/> が立てる．</summary>
    private readonly ManualResetEvent _stop = new(initialState: false);

    /// <summary>合図が届いたときに呼ぶ処理．</summary>
    private readonly Action _activate;

    /// <summary>合図を待つ専用のスレッド．</summary>
    private readonly Thread _waiter;

    /// <summary>破棄が済んだか（0 = まだ，1 = 済み）．</summary>
    private int _disposed;

    private SingleInstance(Mutex mutex, EventWaitHandle signal, Action activate)
    {
        _mutex = mutex;
        _signal = signal;
        _activate = activate;

        // 背景のスレッドにする．Dispose し忘れても，プロセスの終わりを引き止めない．
        _waiter = new Thread(WaitForSignals) { IsBackground = true, Name = "PlayLedger.SingleInstance" };
        _waiter.Start();
    }

    /// <summary>最初の 1 つなら，それを返す（あとから来た合図で <paramref name="activate"/> が呼ばれる）．すでに動いていれば，合図を送って null を返す．</summary>
    /// <param name="name">見分ける名前．同じ名前どうしで，動いているのは 1 つだけになる．</param>
    /// <param name="activate">
    /// 合図が届いたときに呼ぶ処理．合図を待つ専用のスレッドから呼ばれるので，UI の部品には直接触れず，UI のスレッドへ渡すこと．
    /// 時間のかかる処理や <see cref="Dispose"/> は，ここでしない（<see cref="Dispose"/> は，この処理が終わってから戻るので，止まってしまう）．
    /// 例外を投げると，そのスレッドの予期しない例外になる．
    /// </param>
    public static SingleInstance? TryAcquire(string name, Action activate)
    {
        var mutex = new Mutex(initiallyOwned: false, NamePrefix + name, out var createdNew);
        if (!createdNew)
        {
            // 2 つ目．この Mutex のハンドルは要らない．先に動いている 1 つへ合図して，引き下がる．
            mutex.Dispose();
            using var signal = OpenSignal(name);
            signal.Set();
            return null;
        }

        EventWaitHandle? ownSignal = null;
        try
        {
            ownSignal = OpenSignal(name);
            return new SingleInstance(mutex, ownSignal, activate);
        }
        catch
        {
            // 合図の受け口を用意できなかった．動いている印だけが残ると，次の起動が「もう動いている」と思い込むので，離して投げ直す．
            ownSignal?.Dispose();
            mutex.Dispose();
            throw;
        }
    }

    /// <summary>合図を待つのをやめ，名前つきの印を離す．待つスレッドが終わってから戻る．2 回呼んでもよい．</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        // 待つスレッドに終わりを知らせ，終わるのを待つ（activate の途中なら，それが済むのを待つ）．
        // スレッドが終わってから離すので，待っている最中のハンドルを閉じて，例外になることはない．
        _stop.Set();
        _waiter.Join();

        _stop.Dispose();
        _signal.Dispose();
        _mutex.Dispose();
    }

    /// <summary>
    /// 合図の受け口を開く（なければ作る）．最初の 1 つも，2 つ目も，同じ名前で開く．
    /// 開くだけにしない理由: 2 つ目が，最初の 1 つの Mutex のあと・受け口を作る前に来ても，例外にしないため．
    /// そのとき合図は消えるが，最初の 1 つはまだ起動の途中で，ウィンドウはこれから出るので，困らない．
    /// </summary>
    private static EventWaitHandle OpenSignal(string name) =>
        new(initialState: false, EventResetMode.AutoReset, NamePrefix + name + SignalSuffix);

    /// <summary>合図が届くか，<see cref="Dispose"/> で終わりを知らされるまで待ち，届くたびに <c>activate</c> を呼ぶ．</summary>
    private void WaitForSignals()
    {
        // 終わりの印を先に並べる．両方が立っているときは，先の方（終わり）の番号が返るので，終わったあとに activate を呼ばない．
        WaitHandle[] handles = [_stop, _signal];
        while (WaitHandle.WaitAny(handles) == 1)
        {
            _activate();
        }
    }
}
