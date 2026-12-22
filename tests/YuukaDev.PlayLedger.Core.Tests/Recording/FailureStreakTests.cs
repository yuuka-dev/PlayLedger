namespace YuukaDev.PlayLedger.Core.Tests;

public class FailureStreakTests
{
    private static void Fail(FailureStreak streak, int times)
    {
        for (var i = 0; i < times; i++)
        {
            streak.Record(succeeded: false);
        }
    }

    // 1 回や 2 回の失敗（データベースのロックなど）では騒がない
    [Fact]
    public void FewerFailuresThanTheThreshold_AreNotFailing()
    {
        var streak = new FailureStreak(threshold: 12);
        Fail(streak, 11);
        Assert.False(streak.IsFailing);
    }

    [Fact]
    public void FailuresReachingTheThreshold_TurnFailing_AndReportTheChangeOnce()
    {
        var streak = new FailureStreak(threshold: 12);
        Fail(streak, 11);
        Assert.True(streak.Record(succeeded: false));           // 12 回目で変わる
        Assert.True(streak.IsFailing);
        Assert.False(streak.Record(succeeded: false));          // 13 回目は，もう変わらない
        Assert.True(streak.IsFailing);
    }

    // 「続けて」失敗したときだけ数える．間に成功があれば数え直す
    [Fact]
    public void Success_ResetsTheCount()
    {
        var streak = new FailureStreak(threshold: 12);
        Fail(streak, 11);
        Assert.False(streak.Record(succeeded: true));
        Fail(streak, 11);
        Assert.False(streak.IsFailing);
    }

    [Fact]
    public void Success_AfterFailing_RecoversAtOnce()
    {
        var streak = new FailureStreak(threshold: 12);
        Fail(streak, 12);
        Assert.True(streak.Record(succeeded: true));
        Assert.False(streak.IsFailing);
        Assert.False(streak.Record(succeeded: true));
    }

    // 長く失敗し続けたあとでも，戻ってからまた失敗が続けば，もう一度知らせる
    [Fact]
    public void FailingAgainAfterRecovery_IsReportedAgain()
    {
        var streak = new FailureStreak(threshold: 2);
        Fail(streak, 50);
        streak.Record(succeeded: true);
        Assert.False(streak.Record(succeeded: false));
        Assert.True(streak.Record(succeeded: false));
        Assert.True(streak.IsFailing);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ThresholdBelowOne_Throws(int threshold) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new FailureStreak(threshold));
}
