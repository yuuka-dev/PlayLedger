using System.Runtime.ExceptionServices;
using System.Windows.Threading;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// WPF の部品を作って動かすテストのために，STA のスレッドで処理を動かす．
/// 部品は，作ったスレッドからしか触れない．<c>Application</c> は 1 つのプロセスに 1 つしか作れないので，テストでは作らない．
/// </summary>
public static class Sta
{
    /// <summary>終わるのを待つ上限．ふだんは数秒で終わる．</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    /// <summary>
    /// STA のスレッドで <paramref name="body"/> を動かし，終わるまで待つ．
    /// 中で起きた例外は，元のスタックトレースを保ったまま，そのまま投げ直す．
    /// 上限の時間までに終わらなければ <see cref="TimeoutException"/> を投げる．
    /// </summary>
    /// <param name="body">STA のスレッドで動かす処理．</param>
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

        if (!thread.Join(Limit))
        {
            throw new TimeoutException($"STA のスレッドが {Limit.TotalSeconds:0} 秒たっても終わりませんでした．");
        }

        failure?.Throw();
    }
}
