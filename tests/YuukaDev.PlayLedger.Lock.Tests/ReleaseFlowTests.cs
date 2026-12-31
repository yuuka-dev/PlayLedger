using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.DepartureLock.Tests;

public class ReleaseFlowTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 11, 30, 0, TimeSpan.Zero);
    private static readonly Localizer Japanese = Localizer.Load(Languages.Japanese);

    private readonly FakeTimeProvider _time = new(Now);
    private readonly List<LockRequest> _requests = [];
    private readonly List<TimeSpan> _waits = [];
    private readonly List<TimeSpan> _sleeps = [];
    private readonly List<string> _takeOvers = [];
    private int _windows;

    // することがなければ，依頼を置かない
    [Fact]
    public void Flow_Nothing_WritesNoRequest()
    {
        var outcome = Flow(new LockStateRead.Missing()).Run();

        Assert.Equal(ReleaseOutcome.NothingToDo, outcome);
        Assert.Empty(_requests);
        Assert.Equal(0, _windows);
    }

    // 待っている間にやめたら，依頼を置かない
    [Fact]
    public void Flow_Cancelled_WritesNoRequest()
    {
        var outcome = Flow(RoundInProgress(), proceed: false).Run();

        Assert.Equal(ReleaseOutcome.Cancelled, outcome);
        Assert.Equal(1, _windows);
        Assert.Empty(_requests);
        Assert.Empty(_takeOvers);
    }

    // 終わっていない回がなければ，待たない（状態が壊れていても，止める役が書き直せば，戻ったと分かる）
    [Fact]
    public void Flow_ReleaseNow_DoesNotWait()
    {
        var outcome = Flow(new LockStateRead.Broken("x"), later: [Resumed()]).Run();

        Assert.Equal(ReleaseOutcome.HandledByStopper, outcome);
        Assert.Equal(0, _windows);
        Assert.Single(_requests);
    }

    // 取り込まれたあとは，台帳が空になる（戻し終わる）まで，0.5 秒おきに待つ
    [Fact]
    public void Flow_StopperAnswers_WaitsUntilTheLedgerIsEmpty()
    {
        var outcome = Flow(RoundInProgress(), later: [StillStopped(), StillStopped(), Resumed()]).Run();

        Assert.Equal(ReleaseOutcome.HandledByStopper, outcome);
        Assert.Equal([TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(0.5)], _sleeps);
    }

    // 台帳に行が残り続けたら失敗．止める役は応えているので，自分では戻さない
    [Fact]
    public void Flow_StopperAnswers_ButRowsStay_IsFailed_WithoutTakeOver()
    {
        var outcome = Flow(RoundInProgress(), later: [StillStopped()]).Run();

        Assert.Equal(ReleaseOutcome.Failed, outcome);
        Assert.Empty(_takeOvers);
        Assert.Equal(LockDefaults.ResumeConfirmWait, TimeSpan.FromTicks(_sleeps.Sum(wait => wait.Ticks)));
    }

    // 曜日の回を外したあと，宣言の回が持つ行は止めたままなので，残っていても戻し終わりと見る
    [Fact]
    public void Flow_WeeklyReleased_RowHeldByDeclaredStays_IsHandledByStopper()
    {
        var row = Row(Round().Id, DeclaredRound().Id);
        var before = new LockStateRead.Loaded(LockState.Empty with { Rounds = [Round(), DeclaredRound()], Ledger = [row] });
        var after = new LockStateRead.Loaded(LockState.Empty with
        {
            Rounds = [Round() with { Released = true }, DeclaredRound()],
            Ledger = [row],
        });

        var outcome = Flow(before, later: [after]).Run();

        Assert.Equal(ReleaseOutcome.HandledByStopper, outcome);
        Assert.Equal(1, _windows);
        Assert.Empty(_sleeps);
        Assert.Empty(_takeOvers);
    }

    // 止めているゲームが，全部，宣言の回のもので，止める役が応えれば，何も戻さずに終わる（待たない．戻し終わりも待たない）
    [Fact]
    public void Flow_HeldByDeclared_StopperAnswers_IsHeldByDeclared_WithoutTakeOver()
    {
        var outcome = Flow(HeldByDeclared()).Run();

        Assert.Equal(ReleaseOutcome.HeldByDeclared, outcome);
        Assert.Equal(0, _windows);
        Assert.Equal(LockRequestKind.Release, Assert.Single(_requests).Kind);
        Assert.Equal([TimeSpan.FromSeconds(10)], _waits);
        Assert.Empty(_sleeps);
        Assert.Empty(_takeOvers);
    }

    // 止める役が応えなければ，宣言の回の相手でも，自分で戻す（故障のときの戻し道）
    [Theory]
    [InlineData(true, nameof(ReleaseOutcome.TakenOver))]
    [InlineData(false, nameof(ReleaseOutcome.Failed))]
    public void Flow_HeldByDeclared_StopperSilent_TakesOver(bool takesOver, string expected)
    {
        var outcome = Flow(HeldByDeclared(), answers: false, takesOver: takesOver).Run();

        Assert.Equal(Enum.Parse<ReleaseOutcome>(expected), outcome);
        Assert.Equal(0, _windows);
        Assert.Equal([Assert.Single(_requests).Id], _takeOvers);
    }

    // 宣言の回が続いているときの結果は，専用の文言
    [Fact]
    public void MessageKey_HeldByDeclared_IsItsOwnKey()
    {
        var key = ReleaseFlow.MessageKey(ReleaseOutcome.HeldByDeclared);

        Assert.Equal("lock.release.heldByDeclared", key);
        Assert.Equal("宣言のロックが続いているので，止めているゲームは戻せません．", Japanese[key]);
    }

    // 台帳を読めなかった印が残っていれば，止まったままのものがあるかもしれないので，失敗
    [Fact]
    public void Flow_StopperAnswers_ButLedgerStaysUnreadable_IsFailed()
    {
        var unreadable = new LockStateRead.Loaded(LockState.Empty with { LedgerUnreadable = true });

        var outcome = Flow(RoundInProgress(), later: [unreadable]).Run();

        Assert.Equal(ReleaseOutcome.Failed, outcome);
        Assert.Empty(_takeOvers);
    }

    // 非常口が終わらせるのは，自分ではなく，自分と同じ場所の exe で動くものだけ（大文字小文字と区切りの違いは同じと見る）
    [Fact]
    public void OtherStoppers_SameExeOnly_ExceptMyself()
    {
        const string Own = @"D:\Apps\PlayLedger\YuukaDev.PlayLedger.Lock.exe";

        var targets = ReleaseFlow.OtherStoppers(
            [
                (1, Own),
                (2, Own),
                (3, @"D:\Build\YuukaDev.PlayLedger.Lock.exe"),
                (4, "d:/apps/playledger/yuukadev.playledger.lock.exe"),
                (5, null),
            ],
            ownPid: 1,
            ownExePath: Own);

        Assert.Equal([2, 4], targets);
    }

    // 自分が止める役の exe でなければ（dotnet.exe で起こしたときなど），何も終わらせない
    [Fact]
    public void OtherStoppers_NotTheStopperExe_StopsNothing()
    {
        const string Host = @"D:\Tools\dotnet\dotnet.exe";

        Assert.Empty(ReleaseFlow.OtherStoppers([(2, Host)], ownPid: 1, ownExePath: Host));
        Assert.Empty(ReleaseFlow.OtherStoppers([(2, Host)], ownPid: 1, ownExePath: null));
    }

    // 止める役が応えれば，自分では戻さない．待つのは 10 秒
    [Fact]
    public void Flow_StopperAnswers_DoesNotTakeOver()
    {
        var outcome = Flow(RoundInProgress()).Run();

        Assert.Equal(ReleaseOutcome.HandledByStopper, outcome);
        Assert.Equal([TimeSpan.FromSeconds(10)], _waits);
        Assert.Empty(_takeOvers);
    }

    // 応えがなければ，置いた依頼と同じ ID で，自分で戻す
    [Fact]
    public void Flow_StopperSilent_TakesOver_WithTheSameRequestId()
    {
        var outcome = Flow(RoundInProgress(), answers: false).Run();

        Assert.Equal(ReleaseOutcome.TakenOver, outcome);
        Assert.Equal([Assert.Single(_requests).Id], _takeOvers);
    }

    // 依頼を置けなければ，待たずに自分で戻す
    [Fact]
    public void Flow_RequestCannotBeWritten_TakesOver()
    {
        var outcome = Flow(RoundInProgress(), written: false).Run();

        Assert.Equal(ReleaseOutcome.TakenOver, outcome);
        Assert.Empty(_waits);
    }

    [Fact]
    public void Flow_TakeOverFails_IsFailed() =>
        Assert.Equal(ReleaseOutcome.Failed, Flow(RoundInProgress(), answers: false, takesOver: false).Run());

    // 依頼は「外す」で，待ったあとの時刻で作る（古い依頼として捨てられないように）
    [Fact]
    public void Flow_Request_IsReleaseKind_CreatedAfterTheWait()
    {
        Flow(RoundInProgress()).Run();

        var request = Assert.Single(_requests);
        Assert.Equal(LockRequestKind.Release, request.Kind);
        Assert.Equal(Now.AddSeconds(30), request.CreatedUtc);
        Assert.NotEmpty(request.Id);
    }

    // 結果は，利用者にその言葉で伝える（列挙は internal なので，名前で渡す）
    [Theory]
    [InlineData(nameof(ReleaseOutcome.NothingToDo), "止めているゲームも，外す回も，ありません．")]
    [InlineData(nameof(ReleaseOutcome.Cancelled), "やめました．")]
    [InlineData(nameof(ReleaseOutcome.HandledByStopper), "止めたゲームを戻しました．")]
    [InlineData(nameof(ReleaseOutcome.TakenOver), "止めたゲームを戻しました．")]
    [InlineData(nameof(ReleaseOutcome.Failed), "戻せませんでした．ログを確かめてください．")]
    public void Flow_EachOutcome_HasItsMessage(string outcome, string message) =>
        Assert.Equal(message, Japanese[ReleaseFlow.MessageKey(Enum.Parse<ReleaseOutcome>(outcome))]);

    // 止める役が取り込んだ（状態の取り込み済みに ID が入った）ら，応えがあった
    [Fact]
    public void WaitUntilHandled_ReturnsTrue_WhenTheIdAppears()
    {
        var reads = 0;

        var answered = ReleaseFlow.WaitUntilHandled(
            () => new LockStateRead.Loaded(LockState.Empty with { HandledRequests = ++reads < 3 ? [] : ["r1"] }),
            "r1", TimeSpan.FromSeconds(10), _time, _time.Advance);

        Assert.True(answered);
        Assert.Equal(3, reads);
    }

    // 時間内に取り込まれなければ，応えはない（状態を読めない間も同じ）
    [Fact]
    public void WaitUntilHandled_ReturnsFalse_AfterTheTimeout()
    {
        var started = _time.GetTimestamp();

        var answered = ReleaseFlow.WaitUntilHandled(
            () => new LockStateRead.Broken("x"), "r1", TimeSpan.FromSeconds(10), _time, _time.Advance);

        Assert.False(answered);
        Assert.Equal(TimeSpan.FromSeconds(10), _time.GetElapsedTime(started));
    }

    // 窓に出す回は，設定のタイムゾーンで「月/日（曜日）始まり〜終わり」
    [Fact]
    public void RoundText_IsShownInTheSettingsZone()
    {
        var text = ReleaseWindow.RoundText(
            Round(), TimeZoneInfo.FindSystemTimeZoneById("Tokyo Standard Time"), Japanese);

        Assert.Equal("12/23（水）20:00〜21:00", text);
    }

    // 結果の文の 1 行は，止める役が戻したときだけ足す（自分で戻したときは，全部戻っている）
    [Theory]
    [InlineData("HandledByStopper", true)]
    [InlineData("TakenOver", false)]
    [InlineData("HeldByDeclared", false)]
    [InlineData("Failed", false)]
    public void ResultNote_DeclaredRound_IsAddedOnlyWhenTheStopperHandledIt(string outcome, bool added)
    {
        var note = ReleaseFlow.ResultNote(Enum.Parse<ReleaseOutcome>(outcome), HeldByDeclared(), Now, Japanese);

        Assert.Equal(added ? "宣言のロックが止めているゲームは，戻りません．" : string.Empty, note);
    }

    // 窓の説明のあとに，渡した 1 行を足す
    [Fact]
    public void ReleaseWindow_WithNote_ShowsItAfterTheDescription() => Sta.Run(() =>
    {
        using var window = new ReleaseWindow("12/23（水）20:00〜21:00", Japanese, new FakeTimeProvider(Now), "note");

        var labels = window.Controls[0].Controls.OfType<Label>().Select(label => label.Text).ToList();

        Assert.Equal(["12/23（水）20:00〜21:00 の回を外して，止めたゲームを全部戻します", "note", "あと 30 秒"], labels);
    });

    // 30 秒たったら，閉じて進む．その前は，残りの秒を出す
    [Fact]
    public void ReleaseWindow_ProceedsAfter30Seconds() => Sta.Run(() =>
    {
        var time = new FakeTimeProvider(Now);
        using var window = new ReleaseWindow("12/23（水）20:00〜21:00", Japanese, time);
        var labels = window.Controls[0].Controls.OfType<Label>().ToList();
        Assert.Contains(labels, label => label.Text == "12/23（水）20:00〜21:00 の回を外して，止めたゲームを全部戻します");
        Assert.Contains(labels, label => label.Text == "あと 30 秒");

        time.Advance(TimeSpan.FromSeconds(29));
        window.UpdateClock();
        Assert.Contains(labels, label => label.Text == "あと 1 秒");
        Assert.Equal(DialogResult.None, window.DialogResult);

        time.Advance(TimeSpan.FromSeconds(1));
        window.UpdateClock();
        Assert.Equal(DialogResult.OK, window.DialogResult);
    });

    // 「やめる」は，取りやめ（Esc でも）
    [Fact]
    public void ReleaseWindow_CancelButton_IsCancel() => Sta.Run(() =>
    {
        using var window = new ReleaseWindow("12/23（水）20:00〜21:00", Japanese, new FakeTimeProvider(Now));

        var cancel = Assert.Single(window.Controls[0].Controls.OfType<Button>());

        Assert.Equal("やめる", cancel.Text);
        Assert.Equal(DialogResult.Cancel, cancel.DialogResult);
        Assert.Same(cancel, window.CancelButton);
    });

    private static ConfirmedRound Round() => new(
        "20261223T1100Z", new DateOnly(2026, 12, 23), Now.AddMinutes(-30), Now.AddMinutes(30),
        UntouchedSet.Empty, [], [], [], 0, null, null, null, [], false,
        RoundKind.Weekly, Now.AddMinutes(-30), DeclaredSet.Empty);

    private static ConfirmedRound DeclaredRound() => new(
        "D20261223T103000Z", new DateOnly(2026, 12, 23), Now.AddHours(-1), Now.AddHours(2),
        UntouchedSet.Empty, [], [], [], 0, null, null, null, [], false,
        RoundKind.Declared, Now.AddHours(1), new DeclaredSet([new GameKey(GameKind.Folder, "Foo")], []));

    private static LedgerEntry Row(params string[] holders) => new(
        new ProcessIdentity(1, Now.AddMinutes(-60)), @"D:\Games\Foo\foo.exe", new GameKey(GameKind.Folder, "Foo"),
        "Foo", 1, LedgerStage.Suspended, holders);

    /// <summary>止めているゲームを，宣言の回だけが持っている状態．</summary>
    private static LockStateRead HeldByDeclared() => new LockStateRead.Loaded(
        LockState.Empty with { Rounds = [DeclaredRound()], Ledger = [Row(DeclaredRound().Id)] });

    private static LockStateRead RoundInProgress() => new LockStateRead.Loaded(LockState.Empty with { Rounds = [Round()] });

    /// <summary>戻し終わった状態（台帳が空で，台帳を読めなかった印もない）．</summary>
    private static LockStateRead Resumed() => new LockStateRead.Loaded(LockState.Empty);

    /// <summary>まだ戻していない行がある状態．</summary>
    private static LockStateRead StillStopped() => new LockStateRead.Loaded(LockState.Empty with
    {
        Ledger =
        [
            new LedgerEntry(
                new ProcessIdentity(1, Now.AddMinutes(-60)), @"D:\Games\Foo\foo.exe", new GameKey(GameKind.Folder, "Foo"),
                "Foo", 1, LedgerStage.BeforeResume, []),
        ],
    });

    // 最初の読み込みは state（することを決める）．later があれば，そのあとの読み込み（戻し終わりの確かめ）は，順に later を返し，
    // 最後の値を返し続ける．
    private ReleaseFlow Flow(
        LockStateRead state, bool proceed = true, bool written = true, bool answers = true, bool takesOver = true,
        LockStateRead[]? later = null)
    {
        var reads = 0;
        return new ReleaseFlow(
            () => reads++ == 0 || later is null ? state : later[Math.Min(reads - 2, later.Length - 1)],
            request =>
            {
                _requests.Add(request);
                return written;
            },
            _ =>
            {
                _windows++;
                _time.Advance(TimeSpan.FromSeconds(30));
                return proceed;
            },
            timeout =>
            {
                _waits.Add(timeout);
                return answers;
            },
            id =>
            {
                _takeOvers.Add(id);
                return takesOver;
            },
            _time,
            wait =>
            {
                _sleeps.Add(wait);
                _time.Advance(wait);
            });
    }
}
