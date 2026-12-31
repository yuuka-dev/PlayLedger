using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>
/// 画面の節に出す，出発ロックのいまの様子の計算のテスト．時刻は UTC で書く（日本時間は 9 時間進んでいる）．
/// 2026-12-23（水）の回は 11:00Z（20:00）に始まり，12:00Z に終わり，締め切りは 08:00Z（17:00）．
/// </summary>
public class LockOverviewTests
{
    private static DateTimeOffset At(string hms) => LockEngineFixture.At(hms);

    private static LockSettings W() => LockTestSettings.W();

    private static LockStateRead Loaded(LockState state) => new LockStateRead.Loaded(state);

    private static LockStateRead Confirmed() => Loaded(LockEngineFixture.Confirmed());

    private static LockStateRead NoState() => new LockStateRead.Missing();

    /// <summary>水曜の回を確定して，そのあと非常口で外した状態．</summary>
    private static LockStateRead Released()
    {
        var state = LockEngineFixture.Confirmed();
        return Loaded(state with { Rounds = [state.Rounds[0] with { Released = true }] });
    }

    // 確定した回があれば，設定を変えたあとでも，確定したほうが次の回
    [Fact]
    public void Overview_Next_PrefersConfirmedRound()
    {
        var changed = W() with { Weekly = new Dictionary<DayOfWeek, TimeOnly> { [DayOfWeek.Wednesday] = new(20, 30) } };

        var overview = LockOverviewBuilder.Build(changed, Confirmed(), At("09:00:00"));

        Assert.Equal("20261223T1100Z", overview.Next?.Id);
        Assert.Equal(At("11:00:00"), overview.Next?.StartUtc);
        Assert.Equal(At("12:00:00"), overview.Next?.EndUtc);
        Assert.True(overview.NextIsConfirmed);
    }

    // 非常口で外した日は飛ばして，次の週が次の回
    [Fact]
    public void Overview_Next_SkipsReleasedRound()
    {
        var overview = LockOverviewBuilder.Build(W(), Released(), At("09:00:00"));

        Assert.Equal("20261230T1100Z", overview.Next?.Id);
        Assert.False(overview.NextIsConfirmed);
    }

    // 済んだ日も飛ばす（同じ日の遅い時刻へ替えても，その日の回はもう足されない）
    [Fact]
    public void Overview_Next_SkipsFinishedDay()
    {
        var later = W() with { Weekly = new Dictionary<DayOfWeek, TimeOnly> { [DayOfWeek.Wednesday] = new(22, 0) } };

        var overview = LockOverviewBuilder.Build(later, Confirmed(), At("12:30:00"));

        Assert.Equal("20261230T1300Z", overview.Next?.Id);
    }

    // 同じ日の宣言の回が済んでいても，その日の曜日の回は，次の回のまま
    [Fact]
    public void Overview_Next_IsNotSkippedByDeclaredRoundOfTheSameDay()
    {
        var finished = LockEngineFixture.DeclaredRound("07:00:00", "08:00:00", "09:00:00");

        var overview = LockOverviewBuilder.Build(W(), Loaded(LockEngineFixture.WithRounds(finished)), At("09:30:00"));

        Assert.Equal("20261223T1100Z", overview.Next?.Id);
        Assert.False(overview.NextIsConfirmed);
    }

    // 休みが何週か続いても，遠い日の「その日だけ」でも，次の回を見落とさない
    [Fact]
    public void Overview_Next_LooksBeyondOneWeek()
    {
        var twoHolidays = W() with
        {
            Overrides = [new DateOverride(new DateOnly(2026, 12, 23), null), new DateOverride(new DateOnly(2026, 12, 30), null)],
        };
        var farOverride = LockSettings.Empty("Tokyo Standard Time") with
        {
            Overrides = [new DateOverride(new DateOnly(2027, 2, 10), new TimeOnly(19, 0))],
        };

        Assert.Equal("20270106T1100Z", LockOverviewBuilder.Build(twoHolidays, NoState(), At("07:00:00")).Next?.Id);
        Assert.Equal("20270210T1000Z", LockOverviewBuilder.Build(farOverride, NoState(), At("07:00:00")).Next?.Id);
    }

    // 締め切りの時刻は，まだ確定していない回にだけ出す
    [Fact]
    public void Overview_NextCutoff_OnlyForUnconfirmed()
    {
        var unconfirmed = LockOverviewBuilder.Build(W(), NoState(), At("07:00:00"));
        var confirmed = LockOverviewBuilder.Build(W(), Confirmed(), At("09:00:00"));

        Assert.False(unconfirmed.NextIsConfirmed);
        Assert.Equal(At("08:00:00"), unconfirmed.NextCutoffUtc);
        Assert.True(confirmed.NextIsConfirmed);
        Assert.Null(confirmed.NextCutoffUtc);
    }

    // 確定した回が終わっていないあいだ（始まる前を含む）は，出発ロックを切れない．終わったあと，外したあとは切れる
    [Fact]
    public void Overview_CanTurnOff_FalseWhileConfirmedRoundIsUnfinished()
    {
        Assert.False(LockOverviewBuilder.Build(W(), Confirmed(), At("09:00:00")).CanTurnOff);
        Assert.False(LockOverviewBuilder.Build(W(), Confirmed(), At("11:30:00")).CanTurnOff);
        Assert.True(LockOverviewBuilder.Build(W(), Confirmed(), At("12:00:00")).CanTurnOff);
        Assert.True(LockOverviewBuilder.Build(W(), Released(), At("09:00:00")).CanTurnOff);
    }

    // 始まる前でも，確定した回があれば，非常口を出す
    [Fact]
    public void Overview_ShowsRelease_BeforeStart() =>
        Assert.True(LockOverviewBuilder.Build(W(), Confirmed(), At("09:00:00")).ShowsRelease);

    // 回が終わったあとでも，止めているゲームがあれば，非常口を出す
    [Fact]
    public void Overview_ShowsRelease_WhenStoppedAfterEnd()
    {
        var state = Loaded(LockEngineFixture.WithLedger(LockEngineFixture.Entry(10, LedgerStage.Suspended, 1)));

        var overview = LockOverviewBuilder.Build(W(), state, At("13:00:00"));

        Assert.True(overview.ShowsRelease);
        Assert.True(overview.CanTurnOff);
    }

    // 台帳を読めなかったと分かっているときは，非常口を出す
    [Fact]
    public void Overview_ShowsRelease_WhenLedgerUnreadable() =>
        Assert.True(LockOverviewBuilder.Build(W(), Loaded(LockState.Empty with { LedgerUnreadable = true }), At("07:00:00")).ShowsRelease);

    // 状態が壊れているときは，非常口を出す
    [Fact]
    public void Overview_ShowsRelease_WhenStateIsBroken() =>
        Assert.True(LockOverviewBuilder.Build(W(), new LockStateRead.Broken("壊れている"), At("07:00:00")).ShowsRelease);

    // 確定した回も，止めているゲームもなければ，非常口は出さない
    [Fact]
    public void Overview_ShowsRelease_NotWhenIdle()
    {
        Assert.False(LockOverviewBuilder.Build(W(), NoState(), At("07:00:00")).ShowsRelease);
        Assert.False(LockOverviewBuilder.Build(W(), Loaded(LockState.Empty), At("07:00:00")).ShowsRelease);
    }

    // 設定がなければ，次の回はない（切ることはできる）
    [Fact]
    public void Overview_NoSettings_HasNoNext()
    {
        var overview = LockOverviewBuilder.Build(null, NoState(), At("07:00:00"));

        Assert.Null(overview.Next);
        Assert.False(overview.NextIsConfirmed);
        Assert.Null(overview.NextCutoffUtc);
        Assert.True(overview.CanTurnOff);
    }

    // 設定が読めなくても，確定した回は出す
    [Fact]
    public void Overview_NoSettings_StillShowsConfirmedRound()
    {
        var overview = LockOverviewBuilder.Build(null, Confirmed(), At("09:00:00"));

        Assert.Equal("20261223T1100Z", overview.Next?.Id);
        Assert.True(overview.NextIsConfirmed);
    }

    // 使った「1 分」の回数は，いまの回のもの．止めているゲームは組ごとに 1 つで，戻している最中のものは数えない
    [Fact]
    public void Overview_ReportsMinutesUsed_AndStoppedGames()
    {
        var state = LockEngineFixture.WithLedger(
            LockEngineFixture.Entry(10, LedgerStage.Suspended, 1),
            LockEngineFixture.Entry(11, LedgerStage.Suspended, 1),
            LockEngineFixture.Entry(12, LedgerStage.BeforeResume, 1, "Bar"),
            LockEngineFixture.Entry(13, LedgerStage.MinuteGrace, 0, "Baz"));
        state = state with { Rounds = [state.Rounds[0] with { MinutesUsed = 2 }] };

        var overview = LockOverviewBuilder.Build(W(), Loaded(state), At("11:30:00"));

        Assert.Equal(2, overview.MinutesUsed);
        Assert.Equal(["Foo", "Baz"], overview.Stopped.Select(game => game.DisplayName));
    }

    /// <summary>金曜 23:00 と土曜 01:00 の回が両方確定した状態（2026-12-25 の 22:00（日本時間）に確定）．</summary>
    private static LockState FridayAndSaturdayConfirmed() => LockConfirmation.Apply(
        LockState.Empty, LockTestSettings.FridayAndSaturday(), UntouchedSet.Empty,
        new DateTimeOffset(2026, 12, 25, 13, 0, 0, TimeSpan.Zero));

    // 確定した回が 2 つあるとき，先の回を外しても，後ろの回が残っていれば切れない．次の回は後ろの回
    [Fact]
    public void Overview_TwoConfirmedRounds_LaterOneLeft_CannotTurnOff()
    {
        var state = FridayAndSaturdayConfirmed();
        state = state with { Rounds = [state.Rounds[0] with { Released = true }, state.Rounds[1]] };

        var overview = LockOverviewBuilder.Build(
            LockTestSettings.FridayAndSaturday(), Loaded(state), new DateTimeOffset(2026, 12, 25, 13, 30, 0, TimeSpan.Zero));

        Assert.False(overview.CanTurnOff);
        Assert.Equal(state.Rounds[1].Id, overview.Next?.Id);
        Assert.True(overview.NextIsConfirmed);
        Assert.True(overview.ShowsRelease);
    }

    // 2 つの回が両方終わっていれば切れる
    [Fact]
    public void Overview_TwoConfirmedRounds_BothFinished_CanTurnOff()
    {
        var overview = LockOverviewBuilder.Build(
            LockTestSettings.FridayAndSaturday(), Loaded(FridayAndSaturdayConfirmed()),
            new DateTimeOffset(2026, 12, 25, 17, 30, 0, TimeSpan.Zero));

        Assert.True(overview.CanTurnOff);
        Assert.False(overview.ShowsRelease);
    }

    // 宣言の回だけが続いているときは，非常口は出さない．出発ロックは切れない
    [Fact]
    public void Build_OnlyDeclaredRound_NoRelease_CannotTurnOff()
    {
        var round = LockEngineFixture.DeclaredRound();
        var state = LockEngineFixture.WithRounds(round) with
        {
            Ledger = [LockEngineFixture.Entry(10, LedgerStage.Suspended, 1, "Foo", round.Id)],
        };

        var overview = LockOverviewBuilder.Build(W(), Loaded(state), At("10:00:00"));

        Assert.False(overview.ShowsRelease);
        Assert.False(overview.CanTurnOff);
        Assert.Equal(0, overview.MinutesUsed);
    }

    // 宣言の回があっても，持ち主のいない行があれば，非常口を出す
    [Fact]
    public void Build_DeclaredAndFreeRow_ShowsRelease()
    {
        var round = LockEngineFixture.DeclaredRound();
        var state = LockEngineFixture.WithRounds(round) with
        {
            Ledger =
            [
                LockEngineFixture.Entry(10, LedgerStage.Suspended, 1, "Foo", round.Id),
                LockEngineFixture.Entry(11, LedgerStage.Suspended, 1, "Bar", "20261222T1100Z"),
            ],
        };

        Assert.True(LockOverviewBuilder.Build(W(), Loaded(state), At("10:00:00")).ShowsRelease);
    }

    // 戻している最中の行だけなら，非常口は出さない
    [Fact]
    public void Build_OnlyRowsBeingResumed_NoRelease()
    {
        var state = LockState.Empty with
        {
            Ledger = [LockEngineFixture.Entry(10, LedgerStage.BeforeResume, 1, "Foo", "20261222T1100Z")],
        };

        Assert.False(LockOverviewBuilder.Build(W(), Loaded(state), At("10:00:00")).ShowsRelease);
    }

    // 止める役が動いていないのに，台帳に行があれば，宣言の回の行でも，非常口を出す
    [Fact]
    public void Build_StopperNotAlive_WithRows_ShowsRelease()
    {
        var round = LockEngineFixture.DeclaredRound();
        var state = LockEngineFixture.WithRounds(round) with
        {
            Ledger = [LockEngineFixture.Entry(10, LedgerStage.Suspended, 1, "Foo", round.Id)],
        };

        Assert.True(LockOverviewBuilder.Build(W(), Loaded(state), At("10:00:00"), stopperAlive: false).ShowsRelease);
    }

    // 止める役が動いていなくても，台帳に行がなければ，非常口は出さない
    [Fact]
    public void Build_StopperNotAlive_NoRows_NoRelease()
    {
        var state = LockEngineFixture.WithRounds(LockEngineFixture.DeclaredRound());

        Assert.False(LockOverviewBuilder.Build(W(), Loaded(state), At("10:00:00"), stopperAlive: false).ShowsRelease);
        Assert.False(LockOverviewBuilder.Build(W(), NoState(), At("07:00:00"), stopperAlive: false).ShowsRelease);
    }

    // 次の回は，宣言の回のほうが早くても，曜日の回
    [Fact]
    public void Build_NextIsWeekly_EvenWhenDeclaredIsEarlier()
    {
        var state = LockEngineFixture.Confirmed();
        state = state with { Rounds = [.. state.Rounds, LockEngineFixture.DeclaredRound()] };

        var overview = LockOverviewBuilder.Build(W(), Loaded(state), At("10:00:00"));

        Assert.Equal("20261223T1100Z", overview.Next?.Id);
        Assert.True(overview.NextIsConfirmed);
        Assert.Null(overview.NextCutoffUtc);
    }

    // 宣言の回だけなら，次の回は，これから確定する曜日の回（締め切りも出る）
    [Fact]
    public void Build_NextWithOnlyDeclaredRound_IsTheUnconfirmedWeekly()
    {
        var state = LockEngineFixture.WithRounds(LockEngineFixture.DeclaredRound("06:00:00", "09:00:00", "10:00:00"));

        var overview = LockOverviewBuilder.Build(W(), Loaded(state), At("07:00:00"));

        Assert.Equal("20261223T1100Z", overview.Next?.Id);
        Assert.False(overview.NextIsConfirmed);
        Assert.Equal(At("08:00:00"), overview.NextCutoffUtc);
    }

    // 終わっていない宣言の回を出す．終われば null
    [Fact]
    public void Build_Declared_IsTheUnfinishedDeclaredRound()
    {
        var round = LockEngineFixture.DeclaredRound();
        var state = LockEngineFixture.Confirmed();
        state = state with { Rounds = [.. state.Rounds, round] };

        Assert.Same(round, LockOverviewBuilder.Build(W(), Loaded(state), At("11:59:59")).Declared);
        Assert.Null(LockOverviewBuilder.Build(W(), Loaded(state), At("12:00:00")).Declared);
        Assert.Null(LockOverviewBuilder.Build(W(), Confirmed(), At("09:00:00")).Declared);
    }

    // 止めているゲームは，組の行がどれも持ち主のいないときだけ「戻せる」
    [Fact]
    public void Build_Stopped_CanResume_OnlyWhenNoRowIsHeld()
    {
        var round = LockEngineFixture.DeclaredRound();
        var state = LockEngineFixture.WithRounds(round) with
        {
            Ledger =
            [
                LockEngineFixture.Entry(10, LedgerStage.Suspended, 1, "Foo", "20261222T1100Z"),
                LockEngineFixture.Entry(11, LedgerStage.Suspended, 1, "Foo", round.Id),
                LockEngineFixture.Entry(12, LedgerStage.Suspended, 1, "Bar", "20261222T1100Z"),
            ],
        };

        var overview = LockOverviewBuilder.Build(W(), Loaded(state), At("10:00:00"));

        Assert.Equal([("Foo", false), ("Bar", true)], overview.Stopped.Select(game => (game.DisplayName, game.CanResume)));
    }

    // いまの回がなければ，使った回数は 0
    [Fact]
    public void Overview_MinutesUsed_IsZeroWithoutCurrentRound()
    {
        var state = LockEngineFixture.Confirmed();
        state = state with { Rounds = [state.Rounds[0] with { MinutesUsed = 2 }] };

        Assert.Equal(0, LockOverviewBuilder.Build(W(), Loaded(state), At("13:00:00")).MinutesUsed);
    }
}
