namespace YuukaDev.PlayLedger.Viewer;

/// <summary>
/// 予期しない例外のあとの終わり方．ログに <c>fatal</c> と例外を 1 行残し，メッセージを出して，終わる．
/// <para>
/// これを行うのは，最初の呼び出しだけ．メッセージを出している間も，読み直しのタイマーなどは動き続けるので，同じ例外が何度も届くことがある．
/// あとの呼び出しは，メッセージを出さず，終わらせもしない．ログも増やさない（メッセージを閉じるまで，同じ行が並び続けないように）．
/// </para>
/// <para>
/// ただし，戻るとプロセスが終わる呼び出しは，あとの呼び出しでも，その例外を 1 行残す．
/// プロセスを終わらせた例外が，ログのどこにもない，ということにしないため（このとき，出していたメッセージは，プロセスと一緒に消える）．
/// </para>
/// <para>
/// メッセージの出し方と，プロセスの終わらせ方は，作るときに渡す（ここでは，ウィンドウにも <see cref="Environment.Exit(int)"/> にも触れない）．
/// <c>App</c> はテストで作れないので，この順番と，呼び出しが重なったときの動きを，ここに分けてテストする．
/// </para>
/// </summary>
/// <param name="log">ログに 1 行書く関数．</param>
/// <param name="showMessage">メッセージを出す処理．閉じられるまで戻らない．</param>
/// <param name="exit">プロセスを終わらせる処理．</param>
public sealed class FatalExit(Action<string> log, Action showMessage, Action exit)
{
    /// <summary><see cref="_hasStarted"/> と，ログの行の書き込みを守る鍵．</summary>
    private readonly Lock _gate = new();

    /// <summary>終わり方に入ったか．</summary>
    private bool _hasStarted;

    /// <summary>
    /// 終わり方を始める．UI のスレッドと，ほかのスレッドの両方から呼ばれる．
    /// 最初の呼び出しだけが，メッセージを出して，終わらせる．
    /// </summary>
    /// <param name="exception">起きた例外．</param>
    /// <param name="isTerminating">
    /// この呼び出しから戻ると，プロセスが終わるか．
    /// <see cref="AppDomain.UnhandledException"/> の受け口では true（戻ると，ランタイムがプロセスを終わらせる）．
    /// 例外を処理済みにして画面を続ける，UI のスレッドの受け口では false．
    /// </param>
    public void Run(object? exception, bool isTerminating)
    {
        var isFirst = false;
        try
        {
            lock (_gate)
            {
                isFirst = !_hasStarted;
                _hasStarted = true;

                // 行は，鍵を持ったまま書く．最初の 1 行を書いている間に来た呼び出しは，書き終わるまで，ここで待つ
                // （戻るとプロセスが終わる呼び出しを先に戻すと，最初の例外の行を書き終える前に，プロセスが終わることがある）．
                // あとの呼び出しが書くのは，戻るとプロセスが終わるときだけ．
                if (isFirst || isTerminating)
                {
                    log($"fatal {exception}");
                }
            }

            // メッセージは，鍵の外で出す．出している間に来た呼び出し（同じスレッドでの入れ子を含む）を，待たせない．
            if (isFirst)
            {
                showMessage();
            }
        }
        finally
        {
            // 最初の呼び出しは，ログやメッセージが失敗しても，必ず終わらせる．
            // 始めた印だけが立って終わらないと，このあとの例外が，どれも黙って捨てられたまま，画面が動き続ける．
            if (isFirst)
            {
                exit();
            }
        }
    }
}
