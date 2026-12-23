using System.Collections.Concurrent;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 予期しない例外のあとの終わり方（<see cref="FatalExit"/>）．
/// <c>App</c> はテストで作れないので，ログ・メッセージ・終了を，呼ばれたことを覚えるだけの関数に差し替えて動かす．
/// <para>
/// 呼び出しは 2 種類ある．戻っても画面が続くもの（UI のスレッドの例外の受け口．<c>isTerminating: false</c>）と，
/// 戻るとプロセスが終わるもの（<c>AppDomain.UnhandledException</c> の受け口．主に，UI ではないスレッドの例外．<c>isTerminating: true</c>）．
/// </para>
/// </summary>
public sealed class FatalExitTests
{
    /// <summary>ほかのスレッドの動きを待つ上限．ふだんは一瞬で終わる．</summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    /// <summary>「まだ戻っていない」ことを確かめるために待つ時間．正しい実装なら，この間ずっと待たされている．</summary>
    private static readonly TimeSpan StillWaiting = TimeSpan.FromMilliseconds(300);

    // 最初の呼び出しは，どちらの種類でも，ログに fatal と例外を 1 行書き，メッセージを出して，終わる（この順）
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Run_FirstCall_LogsTheExceptionThenShowsTheMessageThenExits(bool isTerminating)
    {
        var calls = new List<string>();
        var fatal = new FatalExit(line => calls.Add($"log: {line}"), () => calls.Add("message"), () => calls.Add("exit"));

        fatal.Run(new InvalidOperationException("1 つ目"), isTerminating);

        Assert.Equal(["log: fatal System.InvalidOperationException: 1 つ目", "message", "exit"], calls);
    }

    // メッセージを出している間に，同じスレッドで何度呼ばれても（メッセージの間もタイマーは動くので，同じ例外が 5 秒ごとに届く），
    // ログもメッセージも増やさず，2 回は終わらせない
    [Fact]
    public void Run_CalledAgainOnTheSameThreadWhileTheMessageIsShown_AddsNoLineAndNoMessage()
    {
        var calls = new List<string>();
        var messages = 0;
        FatalExit? fatal = null;
        fatal = new FatalExit(
            line => calls.Add($"log: {line}"),
            () =>
            {
                calls.Add("message");

                // メッセージが出ている間に届いた例外．呼ぶのは，最初のメッセージの中だけ（壊れた実装でも，際限なく入れ子にならないように）．
                if (++messages == 1)
                {
                    for (var i = 0; i < 3; i++)
                    {
                        fatal!.Run(new InvalidOperationException("あとから"), isTerminating: false);
                    }
                }
            },
            () => calls.Add("exit"));

        fatal.Run(new InvalidOperationException("1 つ目"), isTerminating: false);

        Assert.Equal(["log: fatal System.InvalidOperationException: 1 つ目", "message", "exit"], calls);
    }

    // UI ではないスレッドの例外でメッセージを出している間は，画面が動き続けるので，UI のスレッドの例外が届く．
    // その呼び出しは，何もせずに戻る（ログもメッセージも増やさず，終わらせもしない）
    [Fact]
    public async Task Run_NonTerminatingCallFromAnotherThreadWhileTheMessageIsShown_DoesNothing()
    {
        var token = TestContext.Current.CancellationToken;
        var calls = new ConcurrentQueue<string>();
        var shown = new ManualResetEventSlim();
        var closed = new ManualResetEventSlim();
        var fatal = new FatalExit(
            line => calls.Enqueue($"log: {line}"),
            () =>
            {
                calls.Enqueue("message");
                shown.Set();
                closed.Wait(WaitLimit, token);                      // メッセージは，閉じられるまで戻らない
            },
            () => calls.Enqueue("exit"));

        var first = Task.Run(() => fatal.Run(new InvalidOperationException("1 つ目"), isTerminating: true), token);
        try
        {
            Assert.True(shown.Wait(WaitLimit, token));
            fatal.Run(new InvalidOperationException("2 つ目"), isTerminating: false);

            Assert.Equal(["log: fatal System.InvalidOperationException: 1 つ目", "message"], calls.ToArray());
        }
        finally
        {
            closed.Set();
        }

        await first.WaitAsync(WaitLimit, token);
        Assert.Equal(["log: fatal System.InvalidOperationException: 1 つ目", "message", "exit"], calls.ToArray());
    }

    // メッセージを出している間に，戻るとプロセスが終わる呼び出しが届いたら，その例外を 1 行残して戻る
    // （プロセスを終わらせた例外が，ログのどこにもない，ということにしない）．メッセージは増やさず，この呼び出しでは終わらせない
    [Fact]
    public async Task Run_TerminatingCallWhileTheMessageIsShown_LogsItsExceptionAndDoesNothingElse()
    {
        var token = TestContext.Current.CancellationToken;
        var calls = new ConcurrentQueue<string>();
        var shown = new ManualResetEventSlim();
        var closed = new ManualResetEventSlim();
        var fatal = new FatalExit(
            line => calls.Enqueue($"log: {line}"),
            () =>
            {
                calls.Enqueue("message");
                shown.Set();
                closed.Wait(WaitLimit, token);                      // メッセージは，閉じられるまで戻らない
            },
            () => calls.Enqueue("exit"));

        var first = Task.Run(() => fatal.Run(new InvalidOperationException("1 つ目"), isTerminating: false), token);
        try
        {
            Assert.True(shown.Wait(WaitLimit, token));
            fatal.Run(new InvalidOperationException("2 つ目"), isTerminating: true);

            Assert.Equal(
                ["log: fatal System.InvalidOperationException: 1 つ目", "message", "log: fatal System.InvalidOperationException: 2 つ目"],
                calls.ToArray());
        }
        finally
        {
            closed.Set();
        }

        await first.WaitAsync(WaitLimit, token);
        Assert.Equal(
            ["log: fatal System.InvalidOperationException: 1 つ目", "message", "log: fatal System.InvalidOperationException: 2 つ目", "exit"],
            calls.ToArray());
    }

    // 最初の 1 行を書いている最中に，戻るとプロセスが終わる呼び出しが届いたら，書き終わるまで戻らない
    // （先に戻すと，最初の例外の行が書かれないまま，プロセスが終わることがある）．自分の 1 行は，そのあとに書く
    [Fact]
    public async Task Run_TerminatingCallWhileTheFirstLineIsBeingWritten_WaitsForItThenLogsItsException()
    {
        var token = TestContext.Current.CancellationToken;
        var lines = new ConcurrentQueue<string>();
        var writes = 0;
        var writing = new ManualResetEventSlim();
        var mayFinish = new ManualResetEventSlim();
        var secondStarted = new ManualResetEventSlim();
        var fatal = new FatalExit(
            line =>
            {
                // 時間がかかるのは，最初の書き込みだけ（2 回目が，ここで止まって「まだ戻っていない」ように見えないように）．
                if (Interlocked.Increment(ref writes) == 1)
                {
                    writing.Set();
                    mayFinish.Wait(WaitLimit, token);
                }

                lines.Enqueue(line);
            },
            () => { },
            () => { });

        var first = Task.Run(() => fatal.Run(new InvalidOperationException("1 つ目"), isTerminating: false), token);
        Task second;
        try
        {
            Assert.True(writing.Wait(WaitLimit, token));
            second = Task.Run(
                () =>
                {
                    secondStarted.Set();
                    fatal.Run(new InvalidOperationException("2 つ目"), isTerminating: true);
                },
                token);
            Assert.True(secondStarted.Wait(WaitLimit, token));

            // 2 つ目は，まだ戻っていない（最初の 1 行が書き終わるのを待っている）．行も，まだ 1 つもない．
            Assert.NotSame(second, await Task.WhenAny(second, Task.Delay(StillWaiting, token)));
            Assert.Empty(lines);
        }
        finally
        {
            mayFinish.Set();
        }

        await Task.WhenAll(first, second).WaitAsync(WaitLimit, token);
        Assert.Equal(
            ["fatal System.InvalidOperationException: 1 つ目", "fatal System.InvalidOperationException: 2 つ目"],
            lines.ToArray());
    }

    // メッセージが出せなくても（出す処理が例外を投げても），終わらせる．
    // 始めた印だけが立って終わらないと，このあとの例外が，どれも黙って捨てられたまま，画面が動き続ける
    [Fact]
    public void Run_WhenTheMessageFails_StillExits()
    {
        var calls = new List<string>();
        var fatal = new FatalExit(
            line => calls.Add($"log: {line}"),
            () => throw new InvalidOperationException("メッセージを出せない"),
            () => calls.Add("exit"));

        Assert.Throws<InvalidOperationException>(() => fatal.Run(new ArgumentException("1 つ目"), isTerminating: false));

        Assert.Equal(["log: fatal System.ArgumentException: 1 つ目", "exit"], calls);
    }

    // ログに書けなくても（書く関数が例外を投げても），終わらせる
    [Fact]
    public void Run_WhenTheLogFails_StillExits()
    {
        var calls = new List<string>();
        var fatal = new FatalExit(
            _ => throw new InvalidOperationException("ログに書けない"),
            () => calls.Add("message"),
            () => calls.Add("exit"));

        Assert.Throws<InvalidOperationException>(() => fatal.Run(new ArgumentException("1 つ目"), isTerminating: false));

        Assert.Single(calls, call => call == "exit");
    }

    // ログに書く関数が投げた例外を，どこも受けないと，同じスレッドで，まだ鍵の中にいるうちに，戻るとプロセスが終わる呼び出しが届く
    // （その受け口は，例外を出したスレッドで，巻き戻す前に動く）．自分の持つ鍵を待って止まらずに，その例外を 1 行残して戻る
    [Fact]
    public async Task Run_TerminatingCallFromInsideTheFailingFirstWrite_LogsItsExceptionWithoutStopping()
    {
        var token = TestContext.Current.CancellationToken;
        var lines = new List<string>();
        var writes = 0;
        var exits = 0;
        FatalExit? fatal = null;
        fatal = new FatalExit(
            line =>
            {
                if (++writes == 1)
                {
                    // 最初の書き込みが失敗する．その例外を受けた受け口が，ここから（同じスレッドで，鍵の中から）呼ぶ．
                    var failure = new InvalidOperationException("ログに書けない");
                    fatal!.Run(failure, isTerminating: true);
                    throw failure;
                }

                lines.Add(line);
            },
            () => { },
            () => exits++);

        // 止まる実装でもテストが終わるように，別のスレッドで動かして，上限つきで待つ．
        var run = Task.Run(() => fatal.Run(new ArgumentException("1 つ目"), isTerminating: false), token);

        await Assert.ThrowsAsync<InvalidOperationException>(() => run.WaitAsync(WaitLimit, token));
        Assert.Equal(["fatal System.InvalidOperationException: ログに書けない"], lines);
        Assert.Equal(1, exits);
    }
}
