using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

public class LoopWatchdogTests
{
    private static LoopWatchdog Watchdog() => new(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(5));

    // 主ループが進んでいれば，止まっていない
    [Fact]
    public void LoopBeating_IsNotStuck()
    {
        var watchdog = Watchdog();

        for (var now = 0L; now <= 120_000; now += 5_000)
        {
            watchdog.Beat(now);
            Assert.False(watchdog.IsStuck(now));
        }
    }

    // 主ループが 30 秒を超えて止まれば，止まっている
    [Fact]
    public void LoopStalledOver30Seconds_IsStuck()
    {
        var watchdog = Watchdog();
        watchdog.Beat(0);

        for (var now = 5_000L; now <= 30_000; now += 5_000)
        {
            Assert.False(watchdog.IsStuck(now));
        }

        Assert.True(watchdog.IsStuck(35_000));
    }

    // 見張り自身が間をあけて呼ばれたあと（スリープからの復帰）は，基準を取り直す
    [Fact]
    public void AfterWatcherGap_IsNotStuck_AndRebases()
    {
        var watchdog = Watchdog();
        watchdog.Beat(0);
        Assert.False(watchdog.IsStuck(5_000));

        Assert.False(watchdog.IsStuck(65_000));
        for (var now = 70_000L; now <= 95_000; now += 5_000)
        {
            Assert.False(watchdog.IsStuck(now));
        }

        Assert.True(watchdog.IsStuck(100_000));
    }

    // 見張りの間が間隔の 2 倍ちょうどなら，取り直さない
    [Fact]
    public void WatcherGapOfExactlyTwoIntervals_DoesNotRebase()
    {
        var watchdog = Watchdog();
        watchdog.Beat(0);
        Assert.False(watchdog.IsStuck(25_000));

        Assert.True(watchdog.IsStuck(35_000));
    }

    // 1 度も進まなくても，見張り始めてから 30 秒を超えれば，止まっている
    [Fact]
    public void NeverBeating_IsStuckAfterTheLimit()
    {
        var watchdog = Watchdog();
        Assert.False(watchdog.IsStuck(1_000));

        for (var now = 6_000L; now <= 31_000; now += 5_000)
        {
            Assert.False(watchdog.IsStuck(now));
        }

        Assert.True(watchdog.IsStuck(36_000));
    }
}
