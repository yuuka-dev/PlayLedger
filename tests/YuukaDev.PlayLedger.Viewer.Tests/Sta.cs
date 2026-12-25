using System.Runtime.ExceptionServices;
using System.Windows.Threading;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// WPF の部品を作って動かすテストのために，STA のスレッドで処理を動かす．
/// 部品は，作ったスレッドからしか触れない．<c>Application</c> は 1 つのプロセスに 1 つしか作れないので，テストでは作らない．
/// 動かす処理は，プロセスの中で 1 つずつ動かす（<see cref="Gate"/>）．
/// プロセス全体で 1 つの値（<c>Texts.Current</c>）は，読むのも書くのも <see cref="Run(Action)"/> の中で行う（書き換えている間に，ほかのテストが読まないように）．
/// </summary>
public static class Sta
{
    /// <summary>
    /// 終わるのを待つ上限．ふだんは数秒で終わる．
    /// 呼び出しは多数あり，本当に止まったときに 1 回ずつこの時間を待つと，CI のジョブの上限（15 分）で切られて，どのテストが止まったのか残らない．
    /// そのため短くし，さらに，一度上限に達したら，あとの呼び出しは待たずに失敗にする（<see cref="Shared"/>）．
    /// </summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    /// <summary>プロセス全体で 1 つの印．上限に達したら立ち，以降の <see cref="Run(Action)"/> は待たずに失敗する．</summary>
    private static readonly TimeoutMark Shared = new();

    /// <summary>
    /// プロセス全体で 1 つの鍵．<see cref="Run(Action, TimeSpan, TimeoutMark)"/> の中身を，プロセスの中で 1 つずつ動かす．
    /// WPF は，同じ XAML を複数のスレッドから同時に読むと，内部の一覧（<c>System.IO.Packaging.PackagePart</c> の読み出しの記録）が壊れて，
    /// <see cref="ArgumentOutOfRangeException"/> で落ちることがある．xUnit はテストのクラスを並列に動かすので，
    /// 鍵のない状態で <c>Viewer.Tests</c> の全部を 10 回動かしたところ，2 回，テーマの読み出しで落ちた（例外の中身を取れた 1 回は，上の例外）．
    /// 製品は，テーマも画面も UI のスレッドからしか読まないので，鍵が要るのはテストだけ．そのため，鍵は製品のコードではなく，ここに置く．
    /// </summary>
    private static readonly Lock Gate = new();

    /// <summary>
    /// STA のスレッドで <paramref name="body"/> を動かし，終わるまで待つ．
    /// 中で起きた例外は，元のスタックトレースを保ったまま，そのまま投げ直す．
    /// 上限の時間までに終わらなければ <see cref="TimeoutException"/> を投げる．
    /// ほかの呼び出しの中身が動いているときは，それが終わるのを待ってから動かす（<see cref="Gate"/>）．待つ時間は，上限に数えない．
    /// 前に上限に達した呼び出しがあれば，動かさずに，すぐ <see cref="TimeoutException"/> を投げる（鍵を待っている間に達したときも，鍵が空いたところで，動かさずに投げる）．
    /// <paramref name="body"/> の中から，もう一度 <see cref="Run(Action)"/> を呼ばないこと（入れ子にしない）．
    /// 中の呼び出しは，別のスレッドからの呼び出しになり，外側が鍵を持ったまま待ち続けるので，上限まで止まる．
    /// </summary>
    /// <param name="body">STA のスレッドで動かす処理．</param>
    public static void Run(Action body) => Run(body, Limit, Shared);

    /// <summary>
    /// 上限と印を指定して動かす．上限や印の振る舞いを，30 秒待たずに，ほかのテストに影響を出さずに確かめるための入口
    /// （テストごとに別の印を渡せば，上限に達した印が，ほかのテストに漏れない）．入れ子にしないこと（<see cref="Run(Action)"/> と同じ）．
    /// 鍵は，呼んだ側のスレッドで，STA のスレッドを起こす前に取り，待ち（<see cref="Thread.Join(TimeSpan)"/>）が終わったあとに離す．
    /// 上限は，鍵を取って STA のスレッドを起こしたところから数える．鍵を待つ時間は数えない
    /// （順番待ちが長いだけで，止まっていないテストが，時間切れにならないように）．
    /// 上限に達したときは，例外で抜けるので，鍵も離れる（次の呼び出しが，鍵を待ち続けずに，印を見て失敗できる）．
    /// </summary>
    /// <param name="body">STA のスレッドで動かす処理．</param>
    /// <param name="limit">終わるのを待つ上限．</param>
    /// <param name="mark">上限に達したことの印．達していれば待たずに失敗し，今回達したら立てる．</param>
    internal static void Run(Action body, TimeSpan limit, TimeoutMark mark)
    {
        // 印が立っていれば，鍵も待たずに失敗する．
        ThrowIfReached(mark);

        lock (Gate)
        {
            // 鍵を待っている間に，前の呼び出しが上限に達したかもしれない．そのときも，動かさずに失敗する．
            ThrowIfReached(mark);

            RunOnStaThread(body, limit, mark);
        }
    }

    /// <summary>上限に達した印が立っていれば，処理を動かさずに <see cref="TimeoutException"/> を投げる．</summary>
    private static void ThrowIfReached(TimeoutMark mark)
    {
        if (mark.IsReached)
        {
            throw new TimeoutException(
                "前の STA のテストが上限に達したので（止まっている見込み），このテストは待たず，動かさずに失敗にします．最初に失敗したテストを先に見てください．");
        }
    }

    /// <summary>STA のスレッドを起こして <paramref name="body"/> を動かし，<paramref name="limit"/> まで待つ．鍵（<see cref="Gate"/>）を持ったまま呼ぶ．</summary>
    private static void RunOnStaThread(Action body, TimeSpan limit, TimeoutMark mark)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                body();
            }
            catch (Exception e)
            {
                failure = ExceptionDispatchInfo.Capture(e);
            }
            finally
            {
                // このスレッドのディスパッチャを止めて，部品が残した後片付けを済ませる．
                try
                {
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
                catch (Exception e)
                {
                    failure ??= ExceptionDispatchInfo.Capture(e);
                }
            }
        })
        {
            // 終わらなかったときに，テストのプロセスの終了まで引き止めない．
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        if (!thread.Join(limit))
        {
            // 先に印を立ててから投げる．次の呼び出しが，待たずに失敗できるようにする．
            mark.Reach();
            throw new TimeoutException($"STA のスレッドが {limit.TotalSeconds:0.##} 秒たっても終わりませんでした．");
        }

        failure?.Throw();
    }

    /// <summary>STA のテストが，上限までに終わらなかったことの印．スレッドをまたいで見えるようにしてある．</summary>
    internal sealed class TimeoutMark
    {
        private volatile bool _isReached;

        /// <summary>上限に達したか．</summary>
        public bool IsReached => _isReached;

        /// <summary>上限に達したことを覚える．</summary>
        public void Reach() => _isReached = true;
    }
}
