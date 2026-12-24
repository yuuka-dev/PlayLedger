using System.Collections.Concurrent;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 画面のスレッドの代わりの同期の文脈．await の続きとして Post された処理を，<see cref="RunUntil"/> を呼んだスレッド（STA のスレッド）で動かす
/// （製品では，続きが UI のスレッドで動く．ここでも，値の書き換えと画面の更新が，同じスレッドで起きるようにする）．
/// <see cref="Attach"/> で，STA のスレッドに取り付けて使う．取り付けたあとに，そのスレッドで始めた await の続きが，ここへ Post される．
/// </summary>
public sealed class PumpContext : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];

    private PumpContext()
    {
    }

    /// <summary>
    /// 作って，呼んだスレッドの同期の文脈にする．
    /// STA のテストは，呼び出しごとに専用のスレッドで動く（<see cref="Sta"/>）ので，取り付けたものが，ほかのテストに残ることはない．
    /// STA の外のテストで使うときは，呼ぶ前の同期の文脈を覚えておいて，終わるときに <see cref="SynchronizationContext.SetSynchronizationContext"/> で戻す．
    /// </summary>
    /// <returns>取り付けた同期の文脈．</returns>
    public static PumpContext Attach()
    {
        var pump = new PumpContext();
        SetSynchronizationContext(pump);
        return pump;
    }

    /// <inheritdoc />
    public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

    /// <summary>条件がそろうまで，Post された処理をこのスレッドで動かし続ける．上限は 10 秒．</summary>
    /// <param name="condition">そろったら true を返す条件．処理を 1 つ動かすたびに確かめる．</param>
    public void RunUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("上限の時間までに，条件がそろいませんでした．");
            }

            if (_queue.TryTake(out var item, TimeSpan.FromMilliseconds(20)))
            {
                item.Callback(item.State);
            }
        }
    }

    /// <summary>タスクが終わるまで，Post された処理をこのスレッドで動かし続ける．上限は 10 秒．</summary>
    /// <param name="task">終わるのを待つタスク．</param>
    public void RunUntil(Task task) => RunUntil(() => task.IsCompleted);
}
