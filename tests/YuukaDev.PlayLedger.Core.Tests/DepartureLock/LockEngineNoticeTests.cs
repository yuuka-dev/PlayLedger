using YuukaDev.PlayLedger.Core.DepartureLock;
using static YuukaDev.PlayLedger.Core.Tests.LockEngineFixture;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>出発の前の知らせ．設定 W の回は 11:00Z に始まる．</summary>
public class LockEngineNoticeTests
{
    private static LockNotice Departure(bool final, int minutesLeft, bool soundOnly = false) =>
        new LockNotice.Departure(final, minutesLeft, At("11:00:00"), soundOnly);

    // 30 分前に，1 回だけ
    [Fact]
    public void Notice_30MinutesBefore_Once()
    {
        var first = LockEngine.Decide(Confirmed(), Unlisted("10:30:00"));
        var second = LockEngine.Decide(first.State, Unlisted("10:30:01"));

        Assert.Equal(Departure(false, 30), Assert.Single(first.Notices));
        Assert.Empty(second.Notices);
    }

    // 30 分前より前は，出さない
    [Fact]
    public void Notice_Before30Minutes_None()
    {
        var decision = LockEngine.Decide(Confirmed(), Unlisted("10:29:59"));

        Assert.Empty(decision.Notices);
    }

    // 残りの分は切り上げる
    [Fact]
    public void Notice_MinutesLeft_IsRoundedUp()
    {
        var decision = LockEngine.Decide(Confirmed(), Unlisted("10:30:30"));

        Assert.Equal(Departure(false, 30), Assert.Single(decision.Notices));
    }

    // 10 分前は最後の知らせで，これも 1 回だけ
    [Fact]
    public void Notice_10MinutesBefore_IsFinal_Once()
    {
        var thirty = LockEngine.Decide(Confirmed(), Unlisted("10:30:00"));
        var ten = LockEngine.Decide(thirty.State, Unlisted("10:50:00"));
        var next = LockEngine.Decide(ten.State, Unlisted("10:50:01"));

        Assert.Equal(Departure(true, 10), Assert.Single(ten.Notices));
        Assert.Empty(next.Notices);
    }

    // 30 分前を過ぎて起きたときも，最初の知らせは出す
    [Fact]
    public void Notice_At29MinutesBefore_StillShowsTheFirst()
    {
        var decision = LockEngine.Decide(Confirmed(), Unlisted("10:31:00"));

        Assert.Equal(Departure(false, 29), Assert.Single(decision.Notices));
    }

    // 両方が当たるときは，最後の知らせだけを出し，両方を出したことにする
    [Fact]
    public void Notice_WakeAt5MinutesBefore_ShowsOnlyTheFinal()
    {
        var decision = LockEngine.Decide(Confirmed(), Unlisted("10:55:00"));
        var next = LockEngine.Decide(decision.State, Unlisted("10:55:01"));

        Assert.Equal(Departure(true, 5), Assert.Single(decision.Notices));
        AssertSet(Assert.Single(decision.State.Rounds).NoticesShown, "30", "10");
        Assert.Empty(next.Notices);
    }

    // 知らせるのは確定した回だけ．設定の写しに予定があっても，確定するまでは知らせない
    [Fact]
    public void Notice_NotBeforeTheRoundIsConfirmed()
    {
        var unconfirmed = LockState.Empty with { LastGoodSettings = LockTestSettings.W() };
        var confirmed = LockConfirmation.Apply(unconfirmed, LockTestSettings.W(), UntouchedSet.Empty, At("10:30:00"));

        Assert.Empty(LockEngine.Decide(unconfirmed, Unlisted("10:30:00")).Notices);
        Assert.Equal(Departure(false, 30), Assert.Single(LockEngine.Decide(confirmed, Unlisted("10:30:00")).Notices));
    }

    // 外した回は，知らせない
    [Fact]
    public void Notice_ReleasedRound_None()
    {
        var confirmed = Confirmed();
        var state = confirmed with { Rounds = [confirmed.Rounds[0] with { Released = true }] };

        var decision = LockEngine.Decide(state, Unlisted("10:50:00"));

        Assert.Empty(decision.Notices);
    }

    // 始まったあとは，知らせない
    [Fact]
    public void Notice_AfterStart_None()
    {
        var decision = LockEngine.Decide(Confirmed(), Unlisted("11:00:00"));

        Assert.Empty(decision.Notices);
    }

    // 排他の全画面の最中は，音だけにする
    [Fact]
    public void Notice_DuringExclusiveFullscreen_IsSoundOnly()
    {
        var decision = LockEngine.Decide(Confirmed(), Unlisted("10:30:00") with { ExclusiveFullscreen = true });

        Assert.Equal(Departure(false, 30, soundOnly: true), Assert.Single(decision.Notices));
    }

    private static LockNotice DeclaredDeparture(bool final, int minutesLeft) =>
        new LockNotice.Departure(final, minutesLeft, At("11:00:00"), false, GamesStop: false);

    // 宣言の回は，出発の時刻の 30 分前と 10 分前に，1 回ずつ．ゲームが止まる話は添えない
    [Fact]
    public void Notice_DeclaredRound_30And10MinutesBeforeDeparture_WithGamesStopFalse()
    {
        var early = LockEngine.Decide(WithRounds(DeclaredRound()), Unlisted("10:29:59"));
        var thirty = LockEngine.Decide(early.State, Unlisted("10:30:00"));
        var ten = LockEngine.Decide(thirty.State, Unlisted("10:50:00"));
        var next = LockEngine.Decide(ten.State, Unlisted("10:50:01"));

        Assert.Empty(early.Notices);
        Assert.Equal(DeclaredDeparture(false, 30), Assert.Single(thirty.Notices));
        Assert.Equal(DeclaredDeparture(true, 10), Assert.Single(ten.Notices));
        Assert.Empty(next.Notices);
    }

    // 宣言の回の始まりでは，何も知らせない
    [Fact]
    public void Notice_DeclaredRound_NothingAtRoundStart()
    {
        var decision = LockEngine.Decide(WithRounds(DeclaredRound()), Unlisted("09:00:00"));

        Assert.Empty(decision.Notices);
    }

    // 出発の 30 分前を過ぎてから宣言したら，その周期に最初の知らせ
    [Fact]
    public void Notice_DeclaredWithin30Minutes_FirstNoticeAtOnce()
    {
        var state = LockState.Empty with
        {
            LastGoodSettings = LockTestSettings.W(),
            LastGoodDeclared = new DeclaredSet([Foo], []),
        };
        var input = Unlisted("10:40:00") with { Commands = [new LockCommand.Declare("d1", At("11:00:00"))] };

        var decision = LockEngine.Decide(state, input);

        Assert.Equal(DeclaredDeparture(false, 20), Assert.Single(decision.Notices));
    }

    // 同じ出発の時刻の曜日の回があれば，曜日の回の知らせだけ
    [Fact]
    public void Notice_DeclaredAndWeeklyAtSameDeparture_OnlyWeeklyNotice()
    {
        var state = WithRounds(Confirmed().Rounds[0], DeclaredRound());

        var thirty = LockEngine.Decide(state, Unlisted("10:30:00"));
        var ten = LockEngine.Decide(thirty.State, Unlisted("10:50:00"));

        Assert.Equal(Departure(false, 30), Assert.Single(thirty.Notices));
        Assert.Equal(Departure(true, 10), Assert.Single(ten.Notices));
        Assert.All(ten.State.Rounds, round => AssertSet(round.NoticesShown, "30", "10"));
    }

    // 同じ時刻の曜日の回が外されていれば，宣言の回の知らせを出す
    [Fact]
    public void Notice_WeeklyAtSameDepartureReleased_ShowsDeclaredNotice()
    {
        var state = WithRounds(Confirmed().Rounds[0] with { Released = true }, DeclaredRound());

        var decision = LockEngine.Decide(state, Unlisted("10:30:00"));

        Assert.Equal(DeclaredDeparture(false, 30), Assert.Single(decision.Notices));
    }
}
