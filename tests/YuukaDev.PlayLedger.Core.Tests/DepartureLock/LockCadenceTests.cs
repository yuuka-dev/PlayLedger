using YuukaDev.PlayLedger.Core.DepartureLock;
using static YuukaDev.PlayLedger.Core.Tests.LockEngineFixture;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>次の周期の間隔と，調べるもの．設定 W の回は 11:00Z〜12:00Z．</summary>
public class LockCadenceTests
{
    private static Cadence For(LockState state, string now, DateTimeOffset? lastThreadCheck = null) =>
        LockCadence.For(state, At(now), lastThreadCheck);

    private static LockState Stopped() => WithLedger(Entry(100, LedgerStage.Suspended, 1));

    private static LockState With(LockState state, Func<ConfirmedRound, ConfirmedRound> change) =>
        state with { Rounds = [change(state.Rounds[0])] };

    // 何もないときは 5 秒で，一覧を取らない
    [Theory]
    [InlineData("10:00:00")]
    [InlineData("10:28:59")]
    [InlineData("12:00:00")]
    public void Idle_Is5Seconds_WithoutListing(string now)
    {
        Assert.Equal(new Cadence(TimeSpan.FromSeconds(5), false, false), For(Confirmed(), now));
        Assert.Equal(new Cadence(TimeSpan.FromSeconds(5), false, false), For(LockState.Empty, now));
    }

    // 始まりの 31 分前から 1 分前までは 2 秒で，一覧を取る
    [Theory]
    [InlineData("10:29:00")]
    [InlineData("10:58:59")]
    public void From31To1MinutesBefore_Is2Seconds_WithListing(string now)
    {
        Assert.Equal(new Cadence(TimeSpan.FromSeconds(2), true, false), For(Confirmed(), now));
    }

    // 始まりの 1 分前から終わりまでは 0.5 秒
    [Theory]
    [InlineData("10:59:00", true)]
    [InlineData("11:00:00", true)]
    [InlineData("11:59:59", true)]
    [InlineData("12:00:00", false)]
    public void From1MinuteBefore_ToEnd_IsHalfSecond(string now, bool half)
    {
        var expected = half
            ? new Cadence(TimeSpan.FromSeconds(0.5), true, false)
            : new Cadence(TimeSpan.FromSeconds(5), false, false);

        Assert.Equal(expected, For(Confirmed(), now));
    }

    // 回の外でも，台帳か確かめの予定があれば，5 秒ごとに一覧を取る
    [Fact]
    public void OutsideRound_WithLedger_Is5Seconds_WithListing()
    {
        var withCheck = Confirmed() with { ResumeChecks = [new(Id(100), "Foo", At("13:00:00"))] };

        Assert.Equal(new Cadence(TimeSpan.FromSeconds(5), true, true), For(Stopped(), "12:10:00"));
        Assert.Equal(new Cadence(TimeSpan.FromSeconds(5), true, true), For(withCheck, "12:10:00"));
    }

    // 外した回は，ないのと同じ
    [Fact]
    public void ReleasedRound_IsIdle()
    {
        var state = With(Confirmed(), round => round with { Released = true });

        Assert.Equal(new Cadence(TimeSpan.FromSeconds(5), false, false), For(state, "11:10:00"));
    }

    // 全スレッドの調べは，台帳があるときに 2 秒ごと
    [Fact]
    public void ThreadCheck_Every2Seconds_WhenLedgerIsNotEmpty()
    {
        var now = At("11:10:00");

        Assert.True(For(Stopped(), "11:10:00").CheckThreads);
        Assert.False(For(Stopped(), "11:10:00", now.AddSeconds(-1.9)).CheckThreads);
        Assert.True(For(Stopped(), "11:10:00", now.AddSeconds(-2)).CheckThreads);
        Assert.False(For(Confirmed(), "11:10:00").CheckThreads);
    }

    // 「1 分」を始めて 3 秒の間は，毎周期調べる
    [Fact]
    public void ThreadCheck_EveryTick_InFirst3SecondsOfMinute()
    {
        var state = With(
            WithLedger(Entry(100, LedgerStage.MinuteGrace, 0)),
            round => round with { MinutesUsed = 1, MinuteEndsUtc = At("11:11:00") });

        Assert.True(For(state, "11:10:00", At("11:09:59.9")).CheckThreads);
        Assert.True(For(state, "11:10:02.9", At("11:10:02.4")).CheckThreads);
        Assert.False(For(state, "11:10:03", At("11:10:02.9")).CheckThreads);
    }

    // 確かめの時刻が来ている予定がある間は，毎周期調べる
    [Fact]
    public void ThreadCheck_EveryTick_WhenResumeCheckIsDue()
    {
        var state = Confirmed() with { ResumeChecks = [new(Id(100), "Foo", At("12:10:00"))] };

        Assert.False(For(state, "12:09:59.9", At("12:09:59.8")).CheckThreads);
        Assert.True(For(state, "12:10:00", At("12:09:59.9")).CheckThreads);
    }

    // 「1 分」の終わりの周期は調べる（ほかのアプリが止めているものを，見分けるため）
    [Fact]
    public void ThreadCheck_AtTheEndOfTheMinute()
    {
        var state = With(
            WithLedger(Entry(100, LedgerStage.MinuteGrace, 0)),
            round => round with { MinutesUsed = 1, MinuteEndsUtc = At("11:11:00") });

        Assert.False(For(state, "11:10:59.9", At("11:10:59")).CheckThreads);
        Assert.True(For(state, "11:11:00", At("11:10:59.9")).CheckThreads);
    }

    // 排他の全画面で止め直すのを待っている間は，毎周期調べる（外れた周期に止め直せるように）
    [Fact]
    public void ThreadCheck_EveryTick_WhileWaitingForFullscreen()
    {
        var state = With(Stopped(), round => round with { BlockedSinceUtc = At("11:10:00") });

        Assert.True(For(state, "11:10:01", At("11:10:00.5")).CheckThreads);
    }

    // 宣言の回が続いている間は，1 秒ごとに一覧を取る（台帳がなくても）
    [Theory]
    [InlineData("09:00:00")]
    [InlineData("11:59:59")]
    public void DeclaredRoundActive_ListsEverySecond(string now)
    {
        Assert.Equal(new Cadence(TimeSpan.FromSeconds(1), true, false), For(WithRounds(DeclaredRound()), now));
    }

    // 曜日の回の間隔が当たるときは，短いほう
    [Theory]
    [InlineData("10:28:59", 1.0)]
    [InlineData("10:29:00", 1.0)]
    [InlineData("10:58:59", 1.0)]
    [InlineData("10:59:00", 0.5)]
    public void DeclaredAndWeeklyNear_UsesShorterInterval(string now, double seconds)
    {
        var state = WithRounds(Confirmed().Rounds[0], DeclaredRound());

        Assert.Equal(new Cadence(TimeSpan.FromSeconds(seconds), true, false), For(state, now));
    }

    // 宣言の回が終わったら（始まる前も），ふだんの間隔
    [Theory]
    [InlineData("08:59:59")]
    [InlineData("12:00:00")]
    public void DeclaredRoundEnded_FallsBackToIdle(string now)
    {
        Assert.Equal(new Cadence(TimeSpan.FromSeconds(5), false, false), For(WithRounds(DeclaredRound()), now));
    }

    // 全スレッドを調べる周期は，必ず一覧も取る（止め直しには，同じ周期に両方が要る）
    [Fact]
    public void ThreadCheck_AlwaysComesWithListing()
    {
        var minute = With(Stopped(), round => round with { MinutesUsed = 1, MinuteEndsUtc = At("11:11:00") });
        var waiting = With(Stopped(), round => round with { BlockedSinceUtc = At("11:00:00") });
        var released = With(Stopped(), round => round with { Released = true });
        LockState[] states =
        [
            LockState.Empty,
            Confirmed(),
            Stopped(),
            Confirmed() with { ResumeChecks = [new(Id(100), "Foo", At("11:30:00"))] },
            minute,
            waiting,
            released,
        ];

        foreach (var state in states)
        {
            for (var now = At("07:00:00"); now < At("13:00:00"); now = now.AddSeconds(7))
            {
                foreach (var last in new DateTimeOffset?[] { null, now.AddSeconds(-1), now.AddSeconds(-3) })
                {
                    var cadence = LockCadence.For(state, now, last);

                    Assert.True(!cadence.CheckThreads || cadence.ListProcesses, $"{now:HH:mm:ss}");
                }
            }
        }
    }
}
