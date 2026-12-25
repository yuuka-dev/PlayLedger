using System.Runtime.ExceptionServices;

namespace YuukaDev.PlayLedger.DepartureLock.Tests;

/// <summary>窓の部品を作るテストのために，STA のスレッドで処理を動かす．窓は作るだけで，画面には出さない．</summary>
internal static class Sta
{
    /// <summary>終わるのを待つ上限．ふだんは数秒もかからない．</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    /// <summary>STA のスレッドで <paramref name="body"/> を動かし，中で起きた例外は，そのまま投げ直す．</summary>
    public static void Run(Action body)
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
        })
        {
            // 終わらなかったときに，テストのプロセスの終了まで引き止めない．
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(Limit))
        {
            throw new TimeoutException($"STA のスレッドが {Limit.TotalSeconds:0} 秒たっても終わりませんでした．");
        }

        failure?.Throw();
    }
}
