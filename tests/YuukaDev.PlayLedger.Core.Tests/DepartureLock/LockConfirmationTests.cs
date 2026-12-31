using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

public class LockConfirmationTests
{
    private static readonly DateOnly Wednesday = new(2026, 12, 23);
    private static readonly DateOnly Thursday = new(2026, 12, 24);

    private static readonly UntouchedSet Marked = new([new GameKey(GameKind.Steam, "730")], []);

    /// <summary>2026 年 12 月の，日本の時刻．</summary>
    private static DateTimeOffset Jst(int day, int hour, int minute) =>
        new DateTimeOffset(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(9)).ToUniversalTime();

    private static LockSettings W() => LockTestSettings.W();

    private static LockState Apply(LockState state, LockSettings settings, DateTimeOffset nowUtc) =>
        LockConfirmation.Apply(state, settings, Marked, nowUtc);

    /// <summary>水曜の回を，締め切りの時刻に確定した状態．</summary>
    private static LockState Confirmed() => Apply(LockState.Empty, W(), Jst(23, 17, 0));

    private static ConfirmedRound Round(DateTimeOffset startUtc, bool released = false) => new(
        LockSchedule.RoundId(startUtc), DateOnly.FromDateTime(startUtc.UtcDateTime), startUtc, startUtc.AddHours(1),
        UntouchedSet.Empty, [], [], [], 0, null, null, null, [], released,
        RoundKind.Weekly, startUtc, DeclaredSet.Empty);

    /// <summary>宣言の回（始まりの 1 時間後が出発，2 時間後が終わり）．</summary>
    private static ConfirmedRound Declared(DateTimeOffset startUtc) => Round(startUtc) with
    {
        Id = "D" + startUtc.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture),
        EndUtc = startUtc.AddHours(2),
        Kind = RoundKind.Declared,
        DepartureUtc = startUtc.AddHours(1),
        Declared = new DeclaredSet([new GameKey(GameKind.Folder, "Foo")], []),
    };

    // 締め切り（始まりの 3 時間前）より前は，確定しない
    [Fact]
    public void BeforeCutoff_DoesNotConfirm()
    {
        var state = Apply(LockState.Empty, W(), Jst(23, 16, 59));

        Assert.Empty(state.Rounds);
    }

    // 締め切りの時刻ちょうどに，確定する．触らないゲームの写しは，渡した集合
    [Fact]
    public void AtCutoff_Confirms()
    {
        var round = Assert.Single(Confirmed().Rounds);

        Assert.Equal("20261223T1100Z", round.Id);
        Assert.Equal(Wednesday, round.LocalDate);
        Assert.Equal(Jst(23, 20, 0), round.StartUtc);
        Assert.Equal(Jst(23, 21, 0), round.EndUtc);
        Assert.Same(Marked, round.Untouched);
    }

    // 確定したばかりの回は，何も使っていない
    [Fact]
    public void AtCutoff_ConfirmedRound_StartsClean()
    {
        var round = Assert.Single(Confirmed().Rounds);

        Assert.Empty(round.EmulatorDecisions);
        Assert.Empty(round.HandsOff);
        Assert.Empty(round.Dead);
        Assert.Empty(round.NoticesShown);
        Assert.Equal(0, round.MinutesUsed);
        Assert.Null(round.MinuteEndsUtc);
        Assert.Null(round.BlockedSinceUtc);
        Assert.Null(round.LastBeepUtc);
        Assert.False(round.Released);
    }

    // 締め切りの長さは，設定のとおり
    [Fact]
    public void Cutoff_IsTakenFromTheSettings()
    {
        var settings = W() with { CutoffMinutes = 60 };

        Assert.Empty(Apply(LockState.Empty, settings, Jst(23, 18, 59)).Rounds);
        Assert.Single(Apply(LockState.Empty, settings, Jst(23, 19, 0)).Rounds);
    }

    // 確定したあとで，その日を休みにしても，回はそのまま
    [Fact]
    public void Confirmed_IsKept_WhenTheDayBecomesHoliday()
    {
        var confirmed = Confirmed();
        var holiday = W() with { Overrides = [new(Wednesday, null)] };

        var after = Apply(confirmed, holiday, Jst(23, 18, 0));

        Assert.Same(confirmed, after);
    }

    // 確定したあとで時刻を変えても，確定したとおり．2 つ目の回は足さない
    [Fact]
    public void Confirmed_IsKept_WhenTheTimeChanges()
    {
        var moved = W() with { Overrides = [new(Wednesday, new TimeOnly(20, 30))] };

        var after = Apply(Confirmed(), moved, Jst(23, 18, 0));

        var round = Assert.Single(after.Rounds);
        Assert.Equal(Jst(23, 20, 0), round.StartUtc);
        Assert.Equal(Jst(23, 21, 0), round.EndUtc);
    }

    // 確定したあとで触らないゲームが増えても，写しは変わらない
    [Fact]
    public void Confirmed_KeepsTheSnapshot()
    {
        var after = LockConfirmation.Apply(Confirmed(), W(), UntouchedSet.Empty, Jst(23, 18, 0));

        Assert.Same(Marked, Assert.Single(after.Rounds).Untouched);
    }

    // 締め切りのあとに，回のない日に時刻を入れたら，見つけた時点で確定する
    [Fact]
    public void AfterCutoff_NewTimeOnDayWithoutRound_ConfirmsAtOnce()
    {
        var settings = W() with { Overrides = [new(Thursday, new TimeOnly(19, 0))] };

        var state = Apply(LockState.Empty, settings, Jst(24, 18, 0));

        var round = Assert.Single(state.Rounds);
        Assert.Equal(Jst(24, 19, 0), round.StartUtc);
        Assert.Equal(Jst(24, 20, 0), round.EndUtc);
    }

    // 回が終わったあと，同じ日に時刻を入れても，2 つ目の回はない
    [Fact]
    public void AfterRoundEnded_SameDay_NoSecondRound()
    {
        var settings = W() with { Overrides = [new(Wednesday, new TimeOnly(22, 0))] };

        var after = Apply(Confirmed(), settings, Jst(23, 21, 30));

        Assert.Equal(Jst(23, 20, 0), Assert.Single(after.Rounds).StartUtc);
    }

    // 非常口で外した日は，確定し直さない
    [Fact]
    public void ReleasedRound_SameDay_IsNotConfirmedAgain()
    {
        var confirmed = Confirmed();
        var released = confirmed with { Rounds = [confirmed.Rounds[0] with { Released = true }] };

        var after = Apply(released, W(), Jst(23, 19, 0));

        Assert.True(Assert.Single(after.Rounds).Released);
    }

    // 止める役が動いていなかったときは，起きた時点の設定で確定する
    [Fact]
    public void StopperWasDown_ConfirmsWithSettingsAtWakeTime()
    {
        var moved = W() with { Overrides = [new(Wednesday, new TimeOnly(20, 30))] };

        var state = Apply(LockState.Empty, moved, Jst(23, 19, 30));

        var round = Assert.Single(state.Rounds);
        Assert.Equal(Jst(23, 20, 30), round.StartUtc);
        Assert.Equal(Jst(23, 21, 30), round.EndUtc);
    }

    // 終わりの時刻ちょうどは，もう終わった回
    [Fact]
    public void RoundAlreadyOver_IsNotConfirmed()
    {
        var state = Apply(LockState.Empty, W(), Jst(23, 21, 0));

        Assert.Empty(state.Rounds);
    }

    // 回の最中に，まだ確定していなければ，その場で確定する
    [Fact]
    public void MidRound_NotYetConfirmed_ConfirmsNow()
    {
        var state = Apply(LockState.Empty, W(), Jst(23, 20, 20));

        var round = Assert.Single(state.Rounds);
        Assert.Equal(Jst(23, 20, 0), round.StartUtc);
        Assert.Equal(Jst(23, 21, 0), round.EndUtc);
    }

    // 翌日の 1:00 の回は，前の日の 22:00 に確定する．日付は始まりの日
    [Fact]
    public void EarlyMorningRound_IsConfirmedOnThePreviousEvening()
    {
        var settings = W() with { Overrides = [new(Thursday, new TimeOnly(1, 0))] };

        Assert.Empty(Apply(LockState.Empty, settings, Jst(23, 21, 59)).Rounds);

        var round = Assert.Single(Apply(LockState.Empty, settings, Jst(23, 22, 0)).Rounds);
        Assert.Equal(Thursday, round.LocalDate);
        Assert.Equal(Jst(24, 1, 0), round.StartUtc);
    }

    // 日をまたいで重なる 2 つの回は，まとめない．いまの回は，始まりが早いほう
    [Fact]
    public void OverlappingRoundsAcrossMidnight_StayTwoRounds()
    {
        var settings = W() with
        {
            Overrides = [new(Wednesday, new TimeOnly(23, 30)), new(Thursday, new TimeOnly(0, 15))],
        };

        var state = Apply(LockState.Empty, settings, Jst(23, 23, 40));

        Assert.Equal(2, state.Rounds.Count);
        Assert.Equal(Wednesday, LockConfirmation.Current(state, Jst(23, 23, 40))?.LocalDate);
    }

    // 締め切りのあとに足した触らないゲームは，その回には効かない
    [Fact]
    public void EffectiveUntouched_AddedAfterConfirmation_DoesNotApply()
    {
        var a = new GameKey(GameKind.Folder, "A");
        var b = new GameKey(GameKind.Folder, "B");
        var round = Round(Jst(23, 20, 0)) with { Untouched = new UntouchedSet([a], []) };

        var effective = LockConfirmation.EffectiveUntouched(round, new UntouchedSet([a, b], []));

        Assert.Equal([a], effective.AiKeys);
    }

    // 外した触らないゲームは，すぐ効く
    [Fact]
    public void EffectiveUntouched_RemovedAfterConfirmation_AppliesAtOnce()
    {
        var a = new GameKey(GameKind.Folder, "A");
        var b = new GameKey(GameKind.Folder, "B");
        var round = Round(Jst(23, 20, 0)) with { Untouched = new UntouchedSet([a, b], []) };

        var effective = LockConfirmation.EffectiveUntouched(round, new UntouchedSet([a], []));

        Assert.Equal([a], effective.AiKeys);
    }

    // 終わって 2 日を過ぎた回は捨てる．2 日ちょうどは残る
    [Fact]
    public void Apply_PrunesRoundsEndedMoreThanTwoDaysAgo()
    {
        var confirmed = Confirmed();

        var exactlyTwoDays = Apply(confirmed, W(), Jst(25, 21, 0));
        var justOver = Apply(confirmed, W(), Jst(25, 21, 1));

        Assert.Same(confirmed, exactlyTwoDays);
        Assert.Empty(justOver.Rounds);
    }

    // いまの回は，外していなくて終わっていない回のうち，始まりがいちばん早いもの（始まる前を含む）
    [Fact]
    public void Current_SkipsReleasedAndEnded()
    {
        var ended = Round(Jst(23, 10, 0));
        var released = Round(Jst(23, 13, 0), released: true);
        var later = Round(Jst(23, 20, 0));
        var sooner = Round(Jst(23, 15, 0));
        var state = LockState.Empty with { Rounds = [ended, released, later, sooner] };

        var current = LockConfirmation.Current(state, Jst(23, 12, 0));

        Assert.Same(sooner, current);
    }

    // 当てはまる回がなければ null
    [Fact]
    public void Current_NoRound_IsNull()
    {
        var state = LockState.Empty with { Rounds = [Round(Jst(23, 10, 0))] };

        Assert.Null(LockConfirmation.Current(state, Jst(23, 11, 0)));
    }

    // 変えることがなければ，同じものを返す
    [Fact]
    public void Apply_NothingToDo_ReturnsSameInstance()
    {
        var empty = LockState.Empty;
        var confirmed = Confirmed();

        Assert.Same(empty, Apply(empty, W(), Jst(23, 16, 59)));
        Assert.Same(confirmed, Apply(confirmed, W(), Jst(23, 17, 30)));
    }

    // 回を足しても，台帳などの残りは変えない．渡した状態は書き換えない
    [Fact]
    public void Apply_AddsTheRound_AndKeepsTheRestOfTheState()
    {
        var entry = new LedgerEntry(
            new ProcessIdentity(100, Jst(23, 10, 0)), @"D:\Games\Foo\foo.exe", new GameKey(GameKind.Folder, "Foo"), "Foo", 1,
            LedgerStage.Suspended, []);
        var before = LockState.Empty with { Ledger = [entry], HandledRequests = ["r1"] };

        var after = Apply(before, W(), Jst(23, 17, 0));

        Assert.Empty(before.Rounds);
        Assert.Single(after.Rounds);
        Assert.Same(before.Ledger, after.Ledger);
        Assert.Same(before.HandledRequests, after.HandledRequests);
    }

    // 確定した回は曜日の回で，出発の時刻は始まりと同じ，選んだゲームはない
    [Fact]
    public void Apply_ConfirmedRound_IsWeekly_DepartingAtStart()
    {
        var round = Assert.Single(Confirmed().Rounds);

        Assert.Equal(RoundKind.Weekly, round.Kind);
        Assert.Equal(round.StartUtc, round.DepartureUtc);
        Assert.True(round.Declared.IsEmpty);
    }

    // 同じ日付の宣言の回があっても，締め切りを過ぎた曜日の回は確定する
    [Fact]
    public void Apply_DeclaredRoundOnSameDate_StillConfirmsWeekly()
    {
        var declared = Declared(Jst(23, 10, 0));
        var state = LockState.Empty with { Rounds = [declared] };
        Assert.Equal(Wednesday, declared.LocalDate);

        var after = Apply(state, W(), Jst(23, 17, 0));

        Assert.Equal([declared.Id, "20261223T1100Z"], after.Rounds.Select(round => round.Id));
    }

    // 続いている回は，始まっていて（ちょうどを含む），外していなくて，終わっていない（ちょうどは終わり）回．始まりの早い順
    [Fact]
    public void Active_ReturnsStartedUnreleasedUnfinished_InStartOrder()
    {
        var now = Jst(23, 20, 0);
        var startsNow = Round(now);
        var declared = Declared(now.AddMinutes(-30));
        var ended = Round(now.AddHours(-1));
        var released = Round(now.AddMinutes(-20), released: true);
        var later = Round(now.AddTicks(1));
        var state = LockState.Empty with { Rounds = [later, startsNow, ended, released, declared] };

        Assert.Equal([declared.Id, startsNow.Id], LockConfirmation.Active(state, now).Select(round => round.Id));
    }

    // 曜日のいまの回は，宣言の回のほうが早く始まっていても，曜日の回
    [Fact]
    public void CurrentWeekly_IgnoresDeclared()
    {
        var weekly = Round(Jst(23, 20, 0));
        var state = LockState.Empty with { Rounds = [Declared(Jst(23, 19, 0)), weekly] };

        Assert.Same(weekly, LockConfirmation.CurrentWeekly(state, Jst(23, 19, 30)));
        Assert.Null(LockConfirmation.CurrentWeekly(state with { Rounds = [Declared(Jst(23, 19, 0))] }, Jst(23, 19, 30)));
    }

    // 終わっていない宣言の回だけを返す．終わりの時刻ちょうどからは，ない
    [Fact]
    public void UnfinishedDeclared_ReturnsOnlyTheUnfinishedDeclaredRound()
    {
        var declared = Declared(Jst(23, 10, 0));
        var state = LockState.Empty with { Rounds = [Round(Jst(23, 9, 0)), declared] };

        Assert.Same(declared, LockConfirmation.UnfinishedDeclared(state, declared.EndUtc.AddTicks(-1)));
        Assert.Null(LockConfirmation.UnfinishedDeclared(state, declared.EndUtc));
    }
}
