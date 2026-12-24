using System.Collections.Concurrent;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// <see cref="Sta"/> の，上限まわりの決まりと，中身を 1 つずつ動かす決まり．
/// 上限と印は，テストごとに別のものを渡す（30 秒待たない．上限に達した印が，ほかのテストに漏れない）．
/// </summary>
public sealed class StaTests
{
    /// <summary>止まる処理を待つ，短い上限．</summary>
    private static readonly TimeSpan ShortLimit = TimeSpan.FromMilliseconds(200);

    // 終わらない処理は，上限のところで TimeoutException になり，上限に達した印が立つ
    [Fact]
    public void Run_BodyDoesNotFinishInTime_ThrowsTimeoutAndMarksTheLimitReached()
    {
        var mark = new Sta.TimeoutMark();
        var release = new ManualResetEventSlim();
        try
        {
            Assert.Throws<TimeoutException>(() => Sta.Run(() => release.Wait(TimeSpan.FromSeconds(30)), ShortLimit, mark));

            Assert.True(mark.IsReached);
        }
        finally
        {
            // 止めておいたスレッドを放す（テストの後に，スレッドを残さない）．
            release.Set();
        }
    }

    // 前に上限に達していれば，次の呼び出しは，待たず，処理も動かさずに失敗にする．メッセージで，前のテストが上限に達したことが分かる
    [Fact]
    public void Run_AfterTheLimitWasReached_FailsWithoutRunningTheBody()
    {
        var mark = new Sta.TimeoutMark();
        mark.Reach();
        var ran = false;

        var exception = Assert.Throws<TimeoutException>(() => Sta.Run(() => ran = true, TimeSpan.FromMinutes(5), mark));

        Assert.False(ran);
        Assert.Contains("前の STA のテストが上限に達した", exception.Message);
    }

    // 上限までに終われば，印は立たず，次の呼び出しもふつうに動く
    [Fact]
    public void Run_BodyFinishesInTime_DoesNotMarkTheLimitReached()
    {
        var mark = new Sta.TimeoutMark();
        var ran = 0;

        Sta.Run(() => ran++, TimeSpan.FromSeconds(10), mark);
        Sta.Run(() => ran++, TimeSpan.FromSeconds(10), mark);

        Assert.Equal(2, ran);
        Assert.False(mark.IsReached);
    }

    // 2 つの呼び出しを同時に始めても，中身は同時には動かない（WPF の読み出しが，並列だと壊れることがあるため，1 つずつ動かす）
    [Fact]
    public void Run_TwoCallsAtTheSameTime_RunTheBodiesOneAtATime()
    {
        var mark = new Sta.TimeoutMark();
        var running = 0;
        var overlapped = false;
        var failures = new ConcurrentQueue<Exception>();
        using var start = new Barrier(2);

        void Body()
        {
            if (Interlocked.Increment(ref running) > 1)
            {
                overlapped = true;
            }

            // 動かしている間に，もう一方が入ってこられるなら重なる．重なれるだけの時間，中にとどまる．
            Thread.Sleep(100);
            Interlocked.Decrement(ref running);
        }

        // 呼ぶ側を 2 つのスレッドにして，合図をそろえて同時に呼ぶ．呼ぶ側の例外は，スレッドの外へ出さずに集めて，あとで確かめる．
        var callers = Enumerable.Range(0, 2).Select(_ => new Thread(() =>
        {
            try
            {
                start.SignalAndWait();
                Sta.Run(Body, TimeSpan.FromSeconds(10), mark);
            }
            catch (Exception e)
            {
                failures.Enqueue(e);
            }
        })).ToArray();
        foreach (var caller in callers)
        {
            caller.Start();
        }

        foreach (var caller in callers)
        {
            caller.Join();
        }

        Assert.Empty(failures);
        Assert.False(overlapped, "2 つの処理が，同時に動いた");
    }
}
