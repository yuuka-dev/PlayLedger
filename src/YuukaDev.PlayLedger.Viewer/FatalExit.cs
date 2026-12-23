namespace YuukaDev.PlayLedger.Viewer;

/// <summary>
/// 予期しない例外のあとの終わり方．ログに <c>fatal</c> と例外を 1 行残し，メッセージを出して，終わる．
/// <para>
/// メッセージの出し方と，プロセスの終わらせ方は，作るときに渡す（ここでは，ウィンドウにも <see cref="Environment.Exit(int)"/> にも触れない）．
/// <c>App</c> はテストで作れないので，この順番と，メッセージを出している間に別の例外が来たときの動きを，ここに分けてテストする．
/// </para>
/// </summary>
/// <param name="log">ログに 1 行書く関数．</param>
/// <param name="showMessage">メッセージを出す処理．閉じられるまで戻らない．</param>
/// <param name="exit">プロセスを終わらせる処理．</param>
public sealed class FatalExit(Action<string> log, Action showMessage, Action exit)
{
    /// <summary>終わり方に入ったか（入ったら 1）．メッセージを出している間に別の例外が来ても，2 つ目を出さないための印．</summary>
    private int _hasStarted;

    /// <summary>終わり方を始める．UI のスレッドと，ほかのスレッドの両方から呼ばれる．</summary>
    /// <param name="exception">起きた例外．</param>
    public void Run(object? exception)
    {
        log($"fatal {exception}");

        // メッセージを出している間に，別の例外が来ることがある．ログには残すが，2 つ目のメッセージは出さない．
        if (Interlocked.Exchange(ref _hasStarted, 1) != 0)
        {
            return;
        }

        showMessage();
        exit();
    }
}
