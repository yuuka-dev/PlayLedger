using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>
/// 保存の前に，設定の変更の効き方を調べる計算のテスト．時刻は UTC で書く（日本時間は 9 時間進んでいる）．
/// 2026-12-23（水）の回は 11:00Z（20:00）に始まり，締め切りは 08:00Z（17:00）．
/// </summary>
public class LockEditPreviewTests
{
    /// <summary>2026-12-24（木）の 18:00（日本時間）．</summary>
    private static readonly DateTimeOffset ThursdayEvening = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset At(string hms) => LockEngineFixture.At(hms);

    /// <summary>2026 年 12 月の，日本の時刻．</summary>
    private static DateTimeOffset Jst(int day, int hour, int minute) =>
        new DateTimeOffset(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(9)).ToUniversalTime();

    /// <summary>その時刻に，締め切りを過ぎた回を全部確定した状態．</summary>
    private static LockState ConfirmedAt(LockSettings settings, DateTimeOffset nowUtc) =>
        LockConfirmation.Apply(LockState.Empty, settings, UntouchedSet.Empty, nowUtc);

    private static LockSettings W() => LockTestSettings.W();

    /// <summary>曜日の出発の時刻を足す（替える）．</summary>
    private static LockSettings Weekly(LockSettings settings, DayOfWeek day, int hour, int minute) =>
        settings with { Weekly = new Dictionary<DayOfWeek, TimeOnly>(settings.Weekly) { [day] = new(hour, minute) } };

    /// <summary>2026-12 のその日を休みにする．</summary>
    private static LockSettings Holiday(LockSettings settings, int day) =>
        settings with { Overrides = [new DateOverride(new DateOnly(2026, 12, day), null)] };

    private static LockSettings WithAi(params string[] names) =>
        W() with { AiGames = [.. names.Select(name => new GameKey(GameKind.Folder, name))] };

    /// <summary>水曜の回を確定して，そのあと非常口で外した状態．</summary>
    private static LockState Released()
    {
        var state = LockEngineFixture.Confirmed();
        return state with { Rounds = [state.Rounds[0] with { Released = true }] };
    }

    // 17:00 に確定した回がある日を，18:00 に休みにしても，今日の回には効かない
    [Fact]
    public void Holiday_AfterCutoff_IsNotForToday() =>
        Assert.Equal(
            EditEffect.NotForToday,
            LockEditPreview.For(W(), Holiday(W(), 23), LockEngineFixture.Confirmed(), At("09:00:00")));

    // 確定した回の日の時刻を替えても，今日の回には効かない
    [Fact]
    public void TimeChange_AfterCutoff_IsNotForToday() =>
        Assert.Equal(
            EditEffect.NotForToday,
            LockEditPreview.For(
                W(), Weekly(W(), DayOfWeek.Wednesday, 20, 30), LockEngineFixture.Confirmed(), At("09:00:00")));

    // 締め切りの前（16:00．回は未確定）なら，休みはふつうに効く
    [Fact]
    public void Holiday_BeforeCutoff_IsNormal() =>
        Assert.Equal(EditEffect.Normal, LockEditPreview.For(W(), Holiday(W(), 23), LockState.Empty, At("07:00:00")));

    // 確定した回があるあいだに AI 用の印を足しても，今日の回には効かない
    [Fact]
    public void AddAiGame_WhileRoundConfirmed_IsNotForToday() =>
        Assert.Equal(
            EditEffect.NotForToday,
            LockEditPreview.For(W(), WithAi("Foo"), LockEngineFixture.Confirmed(), At("09:00:00")));

    // AI 用の印を外すのは，すぐ効く
    [Fact]
    public void RemoveAiGame_IsNormal() =>
        Assert.Equal(
            EditEffect.Normal,
            LockEditPreview.For(WithAi("Foo"), W(), LockEngineFixture.Confirmed(), At("09:00:00")));

    // 印の大文字小文字が違うだけなら，足したことにしない
    [Fact]
    public void AiGame_SameKeyDifferentCase_IsNormal() =>
        Assert.Equal(
            EditEffect.Normal,
            LockEditPreview.For(WithAi("Foo"), WithAi("foo"), LockEngineFixture.Confirmed(), At("09:00:00")));

    // ほかの日を変えるだけなら，今日の回には関わらない
    [Fact]
    public void ChangeAnotherDay_WhileRoundConfirmed_IsNormal() =>
        Assert.Equal(
            EditEffect.Normal,
            LockEditPreview.For(
                W(), Weekly(W(), DayOfWeek.Friday, 22, 0), LockEngineFixture.Confirmed(), At("09:00:00")));

    // 木曜 18:00 に，木曜 19:00 を入れると，締め切り（16:00）を過ぎているので，すぐ確定する
    [Fact]
    public void NewTimeToday_AfterItsCutoff_IsConfirmsNow() =>
        Assert.Equal(
            EditEffect.ConfirmsNow,
            LockEditPreview.For(W(), Weekly(W(), DayOfWeek.Thursday, 19, 0), LockState.Empty, ThursdayEvening));

    // 木曜 18:00 に，金曜 22:00 を入れるのは，締め切りの前なので，ふつうに効く
    [Fact]
    public void NewTimeTomorrow_BeforeItsCutoff_IsNormal() =>
        Assert.Equal(
            EditEffect.Normal,
            LockEditPreview.For(W(), Weekly(W(), DayOfWeek.Friday, 22, 0), LockState.Empty, ThursdayEvening));

    // はじめて保存する設定でも，締め切りを過ぎた回があれば，すぐ確定する
    [Fact]
    public void FirstSettings_WithRoundInsideCutoff_IsConfirmsNow() =>
        Assert.Equal(EditEffect.ConfirmsNow, LockEditPreview.For(null, W(), LockState.Empty, At("09:00:00")));

    // 同じ日の宣言の回があっても，締め切りを過ぎた曜日の回は，保存するとすぐ確定する
    [Fact]
    public void RoundInsideCutoff_WithDeclaredRoundOnSameDate_IsConfirmsNow() =>
        Assert.Equal(
            EditEffect.ConfirmsNow,
            LockEditPreview.For(null, W(), LockEngineFixture.WithRounds(LockEngineFixture.DeclaredRound()), At("09:00:00")));

    // 締め切りを過ぎた回でも，その日の時刻が変わらなければ，確かめない（止める役が動いていなくて，状態が空のとき）
    [Fact]
    public void UnchangedRound_AlreadyPastCutoff_IsNormal() =>
        Assert.Equal(
            EditEffect.Normal,
            LockEditPreview.For(W(), Weekly(W(), DayOfWeek.Friday, 22, 0), LockState.Empty, At("09:00:00")));

    // 非常口で外した回は，いまの回ではない．時刻を替えても，ふつうに効く（同じ日の回は，もう足されない）
    [Fact]
    public void ReleasedRound_ChangeIsNormal() =>
        Assert.Equal(
            EditEffect.Normal,
            LockEditPreview.For(W(), Weekly(W(), DayOfWeek.Wednesday, 20, 30), Released(), At("09:00:00")));

    // 今日の回が終わったあとに，今日の遅い時刻へ替えても，同じ日の回はもう足されないので，ふつうに効く
    [Fact]
    public void FinishedRound_LaterTimeToday_IsNormal() =>
        Assert.Equal(
            EditEffect.Normal,
            LockEditPreview.For(
                W(), Weekly(W(), DayOfWeek.Wednesday, 22, 0), LockEngineFixture.Confirmed(), At("12:30:00")));

    // 確定した回への変更と，すぐ確定する変更が重なるときは，すぐ確定するほうを優先する
    [Fact]
    public void BothApply_IsConfirmsNow()
    {
        var before = W() with { CutoffMinutes = 1440 };
        var confirmed = LockConfirmation.Apply(LockState.Empty, before, UntouchedSet.Empty, At("09:00:00"));

        // 木曜 08:00 の回（締め切りは水曜 08:00）を足して，AI 用の印も足す
        var after = Weekly(before, DayOfWeek.Thursday, 8, 0) with { AiGames = [new GameKey(GameKind.Folder, "Foo")] };

        Assert.Equal(EditEffect.ConfirmsNow, LockEditPreview.For(before, after, confirmed, At("09:00:00")));
    }

    private static GameKey Folder(string value) => new(GameKind.Folder, value);

    private const string Pcsx2 = @"E:\Emu\pcsx2-qt.exe";

    private static LockSettings Declaring(params string[] names) => W() with { DeclaredGames = [.. names.Select(Folder)] };

    /// <summary>Foo とエミュレータを持つ宣言の回（09:00Z〜12:00Z）だけがある状態．</summary>
    private static LockState DeclaredOnly()
    {
        var round = LockEngineFixture.DeclaredRound() with { Declared = new DeclaredSet([Folder("Foo")], [Pcsx2]) };
        return LockEngineFixture.WithRounds(round);
    }

    // 宣言の回の相手を一覧から外しても，いまの回には効かない
    [Fact]
    public void For_RemovingDeclaredGame_DuringDeclaredRound_IsNotForDeclared() =>
        Assert.Equal(
            EditEffect.NotForDeclared,
            LockEditPreview.For(Declaring("foo"), Declaring(), DeclaredOnly(), At("09:30:00")));

    // エミュレータも同じ（場所の書き方が違っていても，同じものとして扱う）
    [Fact]
    public void For_RemovingDeclaredEmulator_DuringDeclaredRound_IsNotForDeclared() =>
        Assert.Equal(
            EditEffect.NotForDeclared,
            LockEditPreview.For(
                W() with { DeclaredEmulators = ["E:/EMU/pcsx2-qt.exe"] }, W(), DeclaredOnly(), At("09:30:00")));

    // 宣言のあとに足したゲーム（回の写しにないもの）を外すのは，止めていなければ，すぐ効く
    [Fact]
    public void For_RemovingGameNotInTheRound_IsNormal() =>
        Assert.Equal(
            EditEffect.Normal,
            LockEditPreview.For(Declaring("Foo", "Bar"), Declaring("Foo"), DeclaredOnly(), At("09:30:00")));

    /// <summary>宣言の回の ID（<see cref="DeclaredOnly"/> の回）．</summary>
    private static string DeclaredId => DeclaredOnly().Rounds[0].Id;

    /// <summary><see cref="DeclaredOnly"/> に，止めている行を足した状態．</summary>
    private static LockState DeclaredStopping(params LedgerEntry[] ledger) => DeclaredOnly() with { Ledger = ledger };

    private static LedgerEntry Held(string game, params string[] holders) =>
        LockEngineFixture.Entry(10, LedgerStage.Suspended, 1, game, holders);

    // 宣言のあとに足して，もう止まっているゲームは，外しても，回の終わりまで止まったまま
    [Fact]
    public void For_RemovingGameAddedAfterDeclare_WhoseRowIsHeld_IsNotForDeclared() =>
        Assert.Equal(
            EditEffect.NotForDeclared,
            LockEditPreview.For(
                Declaring("Foo", "Bar"), Declaring("Foo"), DeclaredStopping(Held("Bar", DeclaredId)), At("10:30:00")));

    // 足しただけで，宣言の回が止めていなければ（行がない），外すのは，すぐ効く
    [Fact]
    public void For_RemovingGameAddedAfterDeclare_NotStopped_IsNormal() =>
        Assert.Equal(
            EditEffect.Normal,
            LockEditPreview.For(Declaring("Foo", "Bar"), Declaring("Foo"), DeclaredOnly(), At("10:30:00")));

    // 止めているのが，続いているほかの回（曜日の回）だけなら，宣言の回には関わらないので，外すのは，すぐ効く
    [Fact]
    public void For_RemovingGameAddedAfterDeclare_HeldByWeeklyRoundOnly_IsNormal()
    {
        var weekly = LockEngineFixture.DeclaredRound(start: "10:00:00", departure: "10:00:00") with
        {
            Id = "W20261223", Kind = RoundKind.Weekly, Declared = DeclaredSet.Empty,
        };
        var state = DeclaredOnly() with { Ledger = [Held("Bar", weekly.Id)] };
        state = state with { Rounds = [.. state.Rounds, weekly] };

        // 前提: その行は，曜日の回が持っている（持ち主のない行ではない）．
        Assert.Equal([weekly.Id], LockHolds.HoldersOf(state, state.Ledger[0], At("10:30:00")).Select(round => round.Id));
        Assert.Equal(
            EditEffect.Normal,
            LockEditPreview.For(Declaring("Foo", "Bar"), Declaring("Foo"), state, At("10:30:00")));
    }

    // 止めている行が，外すゲームと統合でつながった別の鍵でも，同じ
    [Fact]
    public void For_RemovingGameAddedAfterDeclare_MergedRowIsHeld_IsNotForDeclared()
    {
        Game[] games =
        [
            new(1, Folder("Bar"), "Bar", null, false, null, null),
            new(2, Folder("BarOld"), "BarOld", null, false, 1, null),
        ];

        Assert.Equal(
            EditEffect.NotForDeclared,
            LockEditPreview.For(
                Declaring("Foo", "Bar"), Declaring("Foo"), DeclaredStopping(Held("BarOld", DeclaredId)), At("10:30:00"),
                games));
    }

    // エミュレータは exe の場所で当てる
    [Fact]
    public void For_RemovingEmulatorAddedAfterDeclare_WhoseRowIsHeld_IsNotForDeclared()
    {
        var row = Held("Bar", DeclaredId) with { Group = new GameKey(GameKind.Emulator, @"E:\Emu\ppsspp.exe") };

        Assert.Equal(
            EditEffect.NotForDeclared,
            LockEditPreview.For(
                W() with { DeclaredEmulators = ["E:/EMU/ppsspp.exe"] }, W(), DeclaredStopping(row), At("10:30:00")));
    }

    // 宣言の回がなければ（終わったあとも），外すのは，ふつうに効く
    [Fact]
    public void For_RemovingDeclaredGame_NoRound_IsNormal()
    {
        Assert.Equal(
            EditEffect.Normal,
            LockEditPreview.For(Declaring("Foo"), Declaring(), LockState.Empty, At("07:00:00")));
        Assert.Equal(
            EditEffect.Normal,
            LockEditPreview.For(Declaring("Foo"), Declaring(), DeclaredOnly(), At("12:00:00")));
    }

    // 足すのは，すぐ効く
    [Fact]
    public void For_AddingDeclaredGame_DuringDeclaredRound_IsNormal() =>
        Assert.Equal(
            EditEffect.Normal,
            LockEditPreview.For(Declaring("Foo"), Declaring("Foo", "Bar"), DeclaredOnly(), At("09:30:00")));

    // 宣言の回の相手に AI 用の印を足しても，いまの回には効かない．相手でないゲームの印は，ふつうに効く
    [Fact]
    public void For_AddingAiMarkToGameInRound_IsNotForDeclared()
    {
        Assert.Equal(
            EditEffect.NotForDeclared,
            LockEditPreview.For(W(), WithAi("Foo"), DeclaredOnly(), At("09:30:00")));
        Assert.Equal(
            EditEffect.Normal,
            LockEditPreview.For(W(), WithAi("Bar"), DeclaredOnly(), At("09:30:00")));
    }

    // 宣言の回だけが続いているときは，今日の曜日の時刻を変えても「今日の回に効かない」ではない
    [Fact]
    public void For_OnlyDeclaredRound_ChangingWeeklyTime_IsNotNotForToday()
    {
        var state = LockEngineFixture.WithRounds(LockEngineFixture.DeclaredRound("06:00:00", "07:00:00", "08:00:00"));

        Assert.Equal(
            EditEffect.Normal,
            LockEditPreview.For(W(), Holiday(W(), 23), state, At("07:00:00")));
    }

    // 曜日の回と宣言の回の両方に当たるときは，曜日の回（今日の回に効かない）を先に出す
    [Fact]
    public void For_NotForToday_WinsOverNotForDeclared()
    {
        var state = LockEngineFixture.Confirmed();
        state = state with { Rounds = [.. state.Rounds, .. DeclaredOnly().Rounds] };

        Assert.Equal(
            EditEffect.NotForToday,
            LockEditPreview.For(W(), WithAi("Foo"), state, At("09:30:00")));
    }

    // すぐ確定する変更が重なるときは，すぐ確定するほうを出す
    [Fact]
    public void For_ConfirmsNow_WinsOverNotForDeclared()
    {
        var before = Declaring("Foo");
        var after = Weekly(W(), DayOfWeek.Wednesday, 19, 0);

        Assert.Equal(EditEffect.ConfirmsNow, LockEditPreview.For(before, after, DeclaredOnly(), At("09:30:00")));
    }

    // 金曜 23:00 と土曜 01:00 が両方確定しているとき，後ろの回の日（土曜）を休みにしても，その回には効かない
    [Fact]
    public void TwoConfirmedRounds_HolidayOnTheLaterOne_IsNotForToday()
    {
        var settings = LockTestSettings.FridayAndSaturday();
        var state = ConfirmedAt(settings, Jst(25, 22, 0));
        Assert.Equal(2, state.Rounds.Count);

        Assert.Equal(EditEffect.NotForToday, LockEditPreview.For(settings, Holiday(settings, 26), state, Jst(25, 22, 30)));
    }

    // 締め切りを 24 時間にすると，回の最中に翌日の回も確定している．翌日を変えても，その回には効かない
    [Fact]
    public void LongCutoff_ChangingTomorrowDuringTheRound_IsNotForToday()
    {
        var settings = Weekly(W() with { CutoffMinutes = 1440 }, DayOfWeek.Thursday, 20, 0);
        var state = ConfirmedAt(settings, Jst(23, 20, 30));
        Assert.Equal(2, state.Rounds.Count);

        var after = Weekly(settings, DayOfWeek.Thursday, 21, 0);

        Assert.Equal(EditEffect.NotForToday, LockEditPreview.For(settings, after, state, Jst(23, 20, 30)));
    }

    // 先の回を非常口で外していても，後ろの回が確定していれば，後ろの回の日の変更は効かない
    [Fact]
    public void EarlierRoundReleased_ChangeOnTheLaterOne_IsNotForToday()
    {
        var settings = LockTestSettings.FridayAndSaturday();
        var state = ConfirmedAt(settings, Jst(25, 22, 0));
        state = state with { Rounds = [state.Rounds[0] with { Released = true }, state.Rounds[1]] };

        Assert.Equal(EditEffect.NotForToday, LockEditPreview.For(settings, Holiday(settings, 26), state, Jst(25, 22, 30)));
    }

    // 確定した回が両方終わっていれば，その日の変更はふつうに効く（同じ日の回は，もう足されない）
    [Fact]
    public void BothRoundsFinished_ChangeIsNormal()
    {
        var settings = LockTestSettings.FridayAndSaturday();
        var state = ConfirmedAt(settings, Jst(25, 22, 0));

        Assert.Equal(EditEffect.Normal, LockEditPreview.For(settings, Holiday(settings, 26), state, Jst(26, 2, 30)));
    }
}
