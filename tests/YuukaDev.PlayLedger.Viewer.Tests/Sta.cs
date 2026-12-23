using System.Runtime.ExceptionServices;
using System.Windows.Threading;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// WPF の部品を作って動かすテストのために，STA のスレッドで処理を動かす．
/// 部品は，作ったスレッドからしか触れない．<c>Application</c> は 1 つのプロセスに 1 つしか作れないので，テストでは作らない．
/// </summary>
public static class Sta
{
    /// <summary>
    /// 終わるのを待つ上限．ふだんは数秒で終わる．
    /// 呼び出しは 60 回あまりあり，本当に止まったときに 1 回ずつこの時間を待つと，CI のジョブの上限（15 分）で切られて，どのテストが止まったのか残らない．
    /// そのため短くし，さらに，一度上限に達したら，あとの呼び出しは待たずに失敗にする（<see cref="Shared"/>）．
    /// </summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    /// <summary>プロセス全体で 1 つの印．上限に達したら立ち，以降の <see cref="Run(Action)"/> は待たずに失敗する．</summary>
    private static readonly TimeoutMark Shared = new();

    /// <summary>
    /// STA のスレッドで <paramref name="body"/> を動かし，終わるまで待つ．
    /// 中で起きた例外は，元のスタックトレースを保ったまま，そのまま投げ直す．
    /// 上限の時間までに終わらなければ <see cref="TimeoutException"/> を投げる．
    /// 前に上限に達した呼び出しがあれば，待たず，動かさずに，すぐ <see cref="TimeoutException"/> を投げる．
    /// </summary>
    /// <param name="body">STA のスレッドで動かす処理．</param>
    public static void Run(Action body) => Run(body, Limit, Shared);

    /// <summary>
    /// 上限と印を指定して動かす．上限や印の振る舞いを，30 秒待たずに，ほかのテストに影響を出さずに確かめるための入口
    /// （テストごとに別の印を渡せば，上限に達した印が，ほかのテストに漏れない）．
    /// </summary>
    /// <param name="body">STA のスレッドで動かす処理．</param>
    /// <param name="limit">終わるのを待つ上限．</param>
    /// <param name="mark">上限に達したことの印．達していれば待たずに失敗し，今回達したら立てる．</param>
    internal static void Run(Action body, TimeSpan limit, TimeoutMark mark)
    {
        if (mark.IsReached)
        {
            throw new TimeoutException(
                "前の STA のテストが上限に達したので（止まっている見込み），このテストは待たず，動かさずに失敗にします．最初に失敗したテストを先に見てください．");
        }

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
