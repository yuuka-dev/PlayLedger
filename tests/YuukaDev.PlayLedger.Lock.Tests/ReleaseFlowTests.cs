using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.DepartureLock.Tests;

public class ReleaseFlowTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 11, 30, 0, TimeSpan.Zero);
    private static readonly Localizer Japanese = Localizer.Load(Languages.Japanese);

    private readonly FakeTimeProvider _time = new(Now);
    private readonly List<LockRequest> _requests = [];
    private readonly List<TimeSpan> _waits = [];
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

    // 終わっていない回がなければ，待たない
    [Fact]
    public void Flow_ReleaseNow_DoesNotWait()
    {
        var outcome = Flow(new LockStateRead.Broken("x")).Run();

        Assert.Equal(ReleaseOutcome.HandledByStopper, outcome);
        Assert.Equal(0, _windows);
        Assert.Single(_requests);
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
        UntouchedSet.Empty, [], [], [], 0, null, null, null, [], false);

    private static LockStateRead RoundInProgress() => new LockStateRead.Loaded(LockState.Empty with { Rounds = [Round()] });

    private ReleaseFlow Flow(
        LockStateRead state, bool proceed = true, bool written = true, bool answers = true, bool takesOver = true) => new(
        () => state,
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
        _time);
}
