namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 予期しない例外のあとの終わり方（<see cref="FatalExit"/>）．
/// <c>App</c> はテストで作れないので，ログ・メッセージ・終了を，呼ばれたことを覚えるだけの関数に差し替えて動かす．
/// </summary>
public sealed class FatalExitTests
{
    // 最初の呼び出しは，ログに fatal と例外を 1 行書き，メッセージを出して，終わる（この順）
    [Fact]
    public void Run_FirstCall_LogsTheExceptionThenShowsTheMessageThenExits()
    {
        var calls = new List<string>();
        var fatal = new FatalExit(line => calls.Add($"log: {line}"), () => calls.Add("message"), () => calls.Add("exit"));

        fatal.Run(new InvalidOperationException("1 つ目"));

        Assert.Equal(["log: fatal System.InvalidOperationException: 1 つ目", "message", "exit"], calls);
    }

    // メッセージを出している間に，同じスレッドでもう一度呼ばれても（メッセージの間もタイマーは動くので，別の例外が届く），
    // 2 つ目のメッセージは出さず，2 回は終わらせない．ログには残す
    [Fact]
    public void Run_CalledAgainWhileTheMessageIsShown_LogsItButShowsNoSecondMessage()
    {
        var calls = new List<string>();
        var messages = 0;
        FatalExit? fatal = null;
        fatal = new FatalExit(
            line => calls.Add($"log: {line}"),
            () =>
            {
                calls.Add("message");

                // メッセージが出ている間に届いた，別の例外．入れ子にするのは 1 回だけ（壊れた実装でも，際限なく入れ子にならないように）．
                if (++messages == 1)
                {
                    fatal!.Run(new InvalidOperationException("2 つ目"));
                }
            },
            () => calls.Add("exit"));

        fatal.Run(new InvalidOperationException("1 つ目"));

        Assert.Equal(
            [
                "log: fatal System.InvalidOperationException: 1 つ目",
                "message",
                "log: fatal System.InvalidOperationException: 2 つ目",
                "exit",
            ],
            calls);
    }
}
