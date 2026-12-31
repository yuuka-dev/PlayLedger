using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Declare;
using YuukaDev.PlayLedger.Viewer.Settings;
using static YuukaDev.PlayLedger.Viewer.Tests.SettingsTestData;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// ナビの下の「今日は出発する」の裏側のテスト．時刻は日本時間（<c>Jst</c>）で書き，設定のタイムゾーンも日本にする．
/// 「いま」は 2026-12-31（木）09:10．結果を待つ間の待ちは，渡した代役で進める（本物の時間は待たない）．
/// </summary>
public sealed class DeclareButtonViewModelTests
{
    private const string Pcsx2 = @"E:\Emu\pcsx2-qt.exe";
    private const string Button = "今日は出発する";

    private static readonly DateTimeOffset Morning = Jst(31, 9, 10);

    /// <summary>代役と，裏側．<see cref="Delays"/> は，待つよう頼まれた長さ．<see cref="Waiting"/> で，待ちの 1 回ごとの動きを決める．</summary>
    private sealed class Harness
    {
        public Harness()
        {
            var clock = new FakeTimeProvider(Morning);
            clock.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Tokyo Standard Time"));
            Clock = clock;
            Store = new FakeLockStore
            {
                Settings = Selected(),
                Games = [new Game(1, Folder("Foo"), "フー", null, false, null, null)],
                State = State(),
            };
            Control = new FakeLockControl { Running = true };
            Dialog = new FakeDeclareDialog { Answer = new TimeOnly(17, 30) };
            Vm = new DeclareButtonViewModel(Store, Control, Dialog, Ja, new DisplayFormat(Ja), clock, Delay);
        }

        public FakeTimeProvider Clock { get; }

        public FakeLockStore Store { get; }

        public FakeLockControl Control { get; }

        public FakeDeclareDialog Dialog { get; }

        public DeclareButtonViewModel Vm { get; }

        public List<TimeSpan> Delays { get; } = [];

        /// <summary>待ちの 1 回ごとに呼ぶ（引数は，何回目か．1 から）．返したタスクが終わるまで，次へ進まない．</summary>
        public Func<int, Task> Waiting { get; set; } = _ => Task.CompletedTask;

        /// <summary>置いた宣言の ID．</summary>
        public string PlacedId => Assert.Single(Control.Declarations).RequestId;

        private Task Delay(TimeSpan length)
        {
            int count;
            lock (Delays)
            {
                Delays.Add(length);
                count = Delays.Count;
            }

            return Waiting(count);
        }
    }

    private static DateTimeOffset Jst(int day, int hour, int minute) =>
        new DateTimeOffset(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(9)).ToUniversalTime();

    private static GameKey Folder(string value) => new(GameKind.Folder, value);

    private static LockSettings Selected() =>
        LockSettings.Empty("Tokyo Standard Time") with { DeclaredGames = [Folder("Foo")] };

    /// <summary>09:10 に受け取った，出発 17:30，終わり 18:30 の宣言の回（<paramref name="end"/> で終わりを変えられる）．</summary>
    private static ConfirmedRound Round(DateTimeOffset? end = null) => new(
        "D20261231T001000Z", new DateOnly(2026, 12, 31), Morning, end ?? Jst(31, 18, 30), UntouchedSet.Empty,
        [], [], [], 0, null, null, null, [], false, RoundKind.Declared, (end ?? Jst(31, 18, 30)).AddHours(-1),
        new DeclaredSet([Folder("Foo")], []));

    private static LockStateRead State(ConfirmedRound? round = null, DeclareResult? answer = null) =>
        new LockStateRead.Loaded(LockState.Empty with
        {
            Rounds = round is null ? [] : [round],
            LastDeclare = answer,
            HeartbeatUtc = Morning,
        });

    /// <summary>条件がそろうまで待つ（上限 10 秒）．別のスレッドの続きが進むのを待つのに使う．</summary>
    private static void WaitUntil(Func<bool> condition) =>
        Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10)), "上限の 10 秒までに，条件がそろいませんでした．");

    // ---- 読み直し ----

    // 作っただけでは，何も読まず，押せない
    [Fact]
    public void Constructor_ReadsNothing_CannotDeclare()
    {
        var h = new Harness();

        Assert.Equal(0, h.Store.Reads);
        Assert.Empty(h.Control.Calls);
        Assert.Equal(Button, h.Vm.Label);
        Assert.False(h.Vm.CanDeclare);
        Assert.False(h.Vm.DeclareCommand.CanExecute(null));
        Assert.Null(h.Vm.Reason);
        Assert.Null(h.Vm.Message);
        Assert.False(h.Vm.IsBusy);
    }

    // 止める役が動いていて，止めるものを選んであれば，押せる
    [Fact]
    public async Task Refresh_Ready_CanDeclare()
    {
        var h = new Harness();
        var changes = 0;
        h.Vm.DeclareCommand.CanExecuteChanged += (_, _) => changes++;

        await h.Vm.RefreshAsync();

        Assert.Equal(Button, h.Vm.Label);
        Assert.True(h.Vm.CanDeclare);
        Assert.True(h.Vm.DeclareCommand.CanExecute(null));
        Assert.Null(h.Vm.Reason);
        Assert.Equal(1, changes);
    }

    // エミュレータだけを選んでいても，押せる
    [Fact]
    public async Task Refresh_OnlyDeclaredEmulator_CanDeclare()
    {
        var h = new Harness();
        h.Store.Settings = LockSettings.Empty("Tokyo Standard Time") with { DeclaredEmulators = [Pcsx2] };

        await h.Vm.RefreshAsync();

        Assert.True(h.Vm.CanDeclare);
    }

    // 止める役が動いていなければ，押せない（選んだものがなくても，こちらの理由を先に出す）
    [Fact]
    public async Task Refresh_StopperNotRunning_CannotDeclare_WithReason()
    {
        var h = new Harness();
        h.Control.Running = false;
        h.Store.Settings = null;

        await h.Vm.RefreshAsync();

        Assert.Equal(Button, h.Vm.Label);
        Assert.False(h.Vm.CanDeclare);
        Assert.Equal("出発ロックが動いていません（設定 → 出発ロック）．", h.Vm.Reason);
    }

    // 止めるゲームもエミュレータも選んでいなければ，押せない（設定をまだ保存していないときも）
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Refresh_NoDeclaredGames_CannotDeclare_WithReason(bool saved)
    {
        var h = new Harness();
        h.Store.Settings = saved ? LockSettings.Empty("Tokyo Standard Time") : null;

        await h.Vm.RefreshAsync();

        Assert.False(h.Vm.CanDeclare);
        Assert.Equal("宣言で止めるゲームを，まだ選んでいません（設定 → 出発ロック）．", h.Vm.Reason);
    }

    // 終わっていない宣言の回があれば，終わりの時刻をボタンに出して，押せない（止める役が動いていなくても）
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Refresh_DeclaredRoundUnfinished_ShowsEndInLabel_CannotDeclare(bool running)
    {
        var h = new Harness();
        h.Control.Running = running;
        h.Store.State = State(Round());

        await h.Vm.RefreshAsync();

        Assert.Equal("18:30 まで，選んだゲームを始められません", h.Vm.Label);
        Assert.False(h.Vm.CanDeclare);
        Assert.Null(h.Vm.Reason);
    }

    // 終わりが今日でなければ，日付も出す（時刻だけでは，今日のこととして読まれる）
    [Fact]
    public async Task Refresh_DeclaredRoundEndsAnotherDay_ShowsTheDateInLabel()
    {
        var h = new Harness();
        var tomorrowMorning = new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.FromHours(9)).ToUniversalTime();
        h.Store.State = State(Round(end: tomorrowMorning));

        await h.Vm.RefreshAsync();

        Assert.Equal("2027-01-01（金） 09:00 まで，選んだゲームを始められません", h.Vm.Label);
    }

    // 宣言の回は，終わりの時刻ちょうどで終わり，また押せるようになる
    [Fact]
    public async Task Refresh_DeclaredRoundEnded_CanDeclareAgain()
    {
        var h = new Harness();
        h.Store.State = State(Round());
        await h.Vm.RefreshAsync();

        h.Clock.SetUtcNow(Jst(31, 18, 30));
        await h.Vm.RefreshAsync();

        Assert.Equal(Button, h.Vm.Label);
        Assert.True(h.Vm.CanDeclare);
    }

    // 状態のファイルを読めないときは，押せない（回があるかが分からない）
    [Fact]
    public async Task Refresh_StateUnreadable_CannotDeclare()
    {
        var h = new Harness();
        h.Store.State = new LockStateRead.Broken("読めない");
        h.Control.Running = false;

        await h.Vm.RefreshAsync();

        Assert.Equal(Button, h.Vm.Label);
        Assert.False(h.Vm.CanDeclare);
        Assert.Equal("出発ロックの状態を読めませんでした．", h.Vm.Reason);
    }

    // データベースを読めないときは，選んであるかが分からないので，「選んでいない」とは言わずに，読めなかったと出す
    [Fact]
    public async Task Refresh_DatabaseUnreadable_CannotDeclare_WithUnreadableReason()
    {
        var h = new Harness();
        h.Store.DatabaseUnreadable = true;

        await h.Vm.RefreshAsync();

        Assert.False(h.Vm.CanDeclare);
        Assert.Equal("出発ロックの状態を読めませんでした．", h.Vm.Reason);
    }

    // 前の番の読み直しが終わっていなければ，その番は飛ばす
    [Fact]
    public async Task Refresh_WhileAnotherIsRunning_IsSkipped()
    {
        var h = new Harness();
        using var gate = new ManualResetEventSlim();
        h.Control.HoldNext(nameof(ILockControl.IsRunning), gate);
        var first = h.Vm.RefreshAsync();
        WaitUntil(() => h.Control.CountOf(nameof(ILockControl.IsRunning)) == 1);

        await h.Vm.RefreshAsync();

        Assert.Equal(1, h.Store.Reads);
        gate.Set();
        await first;
        Assert.True(h.Vm.CanDeclare);
    }

    // ---- 宣言する ----

    // 窓に，既定の時刻，選んだゲームとエミュレータの名前，終わりの時刻の出し方を渡す
    [Fact]
    public async Task Declare_AsksWithDefaultNamesAndPreview()
    {
        var h = new Harness();
        h.Store.Settings = Selected() with { DefaultDeparture = new TimeOnly(17, 0), DeclaredEmulators = [Pcsx2] };
        h.Store.Emulators = [new EmulatorRegistration(Pcsx2, "pcsx2-qt")];
        h.Dialog.Answer = null;

        await h.Vm.DeclareAsync();

        var request = Assert.Single(h.Dialog.Requests);
        Assert.Equal(new TimeOnly(17, 0), request.DefaultDeparture);
        Assert.Equal(["フー", "PCSX2（Qt 版）（pcsx2-qt.exe）"], request.GameNames);
        var preview = request.Preview(new TimeOnly(17, 30));
        Assert.Equal(Jst(31, 17, 30), preview.DepartureUtc);
        Assert.Equal(Jst(31, 18, 30), preview.EndUtc);
        Assert.Equal(TimeSpan.FromHours(9), preview.EndUtc.Offset);      // 窓は，この時差の時計の値を出す
        Assert.Equal(new TimeSpan(9, 20, 0), preview.Length);
    }

    // 窓で「やめる」を選んだら，何も置かない
    [Fact]
    public async Task Declare_DialogCancelled_WritesNothing()
    {
        var h = new Harness();
        h.Dialog.Answer = null;

        await h.Vm.DeclareAsync();

        Assert.Single(h.Dialog.Requests);
        Assert.Empty(h.Control.Declarations);
        Assert.Empty(h.Control.Withdrawals);
        Assert.Empty(h.Delays);
        Assert.Equal(0, h.Store.Updates);
        Assert.Null(h.Vm.Message);
        Assert.False(h.Vm.IsBusy);
        Assert.True(h.Vm.CanDeclare);
    }

    // 押した時点で押せない状態になっていたら，窓を出さずに，理由を出す
    [Fact]
    public async Task Declare_NoLongerAvailable_DoesNotAsk()
    {
        var h = new Harness();
        await h.Vm.RefreshAsync();
        h.Control.Running = false;

        await h.Vm.DeclareAsync();

        Assert.Empty(h.Dialog.Requests);
        Assert.Empty(h.Control.Declarations);
        Assert.False(h.Vm.CanDeclare);
        Assert.Equal("出発ロックが動いていません（設定 → 出発ロック）．", h.Vm.Reason);
    }

    // 受け取られたら「宣言しました」を出し，読み直して，ボタンは終わりの時刻の表示になる
    [Fact]
    public async Task Declare_Accepted_ShowsDone_AndRefreshes()
    {
        var h = new Harness();
        h.Waiting = _ =>
        {
            h.Store.State = State(Round(), new DeclareResult(h.PlacedId, DeclareOutcome.Accepted));
            return Task.CompletedTask;
        };

        await h.Vm.DeclareAsync();

        var placed = Assert.Single(h.Control.Declarations);
        Assert.Equal(Jst(31, 17, 30), placed.DepartureUtc);
        Assert.Equal(TimeSpan.Zero, placed.DepartureUtc.Offset);
        Assert.Matches("^[0-9a-f]{32}$", placed.RequestId);
        Assert.Equal([TimeSpan.FromMilliseconds(200)], h.Delays);
        Assert.Equal("宣言しました．18:30 まで，選んだゲームを始められません．", h.Vm.Message);
        Assert.False(h.Vm.CanDeclare);
        Assert.Equal("18:30 まで，選んだゲームを始められません", h.Vm.Label);
        Assert.Empty(h.Control.Withdrawals);
        Assert.False(h.Vm.IsBusy);
    }

    // 「宣言しました」は，その回が終わったら消える（終わった時刻を出したままにしない）
    [Fact]
    public async Task Declare_DoneMessage_IsClearedWhenTheRoundEnds()
    {
        var h = new Harness();
        h.Waiting = _ =>
        {
            h.Store.State = State(Round(), new DeclareResult(h.PlacedId, DeclareOutcome.Accepted));
            return Task.CompletedTask;
        };
        await h.Vm.DeclareAsync();
        await h.Vm.RefreshAsync();
        Assert.NotNull(h.Vm.Message);

        h.Clock.SetUtcNow(Jst(31, 18, 30));
        await h.Vm.RefreshAsync();

        Assert.Null(h.Vm.Message);
    }

    // 断られたら，その理由を出す
    [Theory]
    [InlineData(DeclareOutcome.AlreadyDeclared, "もう宣言しています．")]
    [InlineData(DeclareOutcome.DepartureNotFuture, "出発の時刻が，過ぎています．")]
    [InlineData(DeclareOutcome.DepartureTooFar, "出発の時刻が，24 時間より先です．")]
    [InlineData(DeclareOutcome.NoGames, "宣言で止めるゲームを，まだ選んでいません．")]
    [InlineData(DeclareOutcome.NoSettings, "出発ロックの設定を読めませんでした．")]
    public async Task Declare_Rejected_ShowsReasonOfOutcome(DeclareOutcome outcome, string expected)
    {
        var h = new Harness();
        h.Waiting = _ =>
        {
            h.Store.State = State(answer: new DeclareResult(h.PlacedId, outcome));
            return Task.CompletedTask;
        };

        await h.Vm.DeclareAsync();

        Assert.Equal(expected, h.Vm.Message);
        Assert.Empty(h.Control.Withdrawals);
    }

    // 断る理由の文言は，どの言語にもある（キーは名前から作るので，打ち間違いを，ここで見る）
    [Fact]
    public void RejectedTexts_ExistForEveryOutcomeInEveryLanguage()
    {
        var keys = Enum.GetValues<DeclareOutcome>()
            .Where(outcome => outcome != DeclareOutcome.Accepted)
            .Select(outcome => $"viewer.declare.rejected.{outcome}")
            .ToArray();

        Assert.All(Languages.All, language =>
        {
            var text = Localizer.Load(language);
            Assert.All(keys, key => Assert.NotEqual(key, text[key]));
        });
    }

    // 10 秒たっても結果がなければ，置いた宣言を消してから，「宣言できませんでした」を出す
    [Fact]
    public async Task Declare_NoAnswerIn10Seconds_Withdraws_ThenShowsFailed()
    {
        var h = new Harness();

        await h.Vm.DeclareAsync();

        Assert.Equal(50, h.Delays.Count);
        Assert.All(h.Delays, delay => Assert.Equal(TimeSpan.FromMilliseconds(200), delay));
        Assert.Equal([h.PlacedId], h.Control.Withdrawals);
        Assert.Equal("宣言できませんでした．出発ロックが動いているかを確かめてください．", h.Vm.Message);
        Assert.False(h.Vm.IsBusy);
        Assert.True(h.Vm.CanDeclare);
    }

    // 消そうとしている間に取り込まれていたら，「宣言しました」を出す
    [Fact]
    public async Task Declare_AnswerArrivesDuringWithdraw_ShowsDone()
    {
        var h = new Harness();
        h.Control.OnWithdraw = () => h.Store.State = State(Round(), new DeclareResult(h.PlacedId, DeclareOutcome.Accepted));

        await h.Vm.DeclareAsync();

        Assert.Equal([h.PlacedId], h.Control.Withdrawals);
        Assert.Equal("宣言しました．18:30 まで，選んだゲームを始められません．", h.Vm.Message);
        Assert.False(h.Vm.CanDeclare);
    }

    // 置けなかったら，待たずに「宣言できませんでした」を出す
    [Fact]
    public async Task Declare_WriteFails_ShowsFailed_WithoutWaiting()
    {
        var h = new Harness();
        h.Control.DeclareSucceeds = false;

        await h.Vm.DeclareAsync();

        Assert.Empty(h.Delays);
        Assert.Empty(h.Control.Withdrawals);
        Assert.Equal("宣言できませんでした．出発ロックが動いているかを確かめてください．", h.Vm.Message);
        Assert.False(h.Vm.IsBusy);
    }

    // 待っている間は，もう一度押しても何もしない（窓は 1 回だけ出る）
    [Fact]
    public async Task Declare_WhileBusy_SecondPressIsIgnored()
    {
        var h = new Harness();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Waiting = _ => release.Task;
        var first = h.Vm.DeclareAsync();
        WaitUntil(() => h.Delays.Count == 1);

        Assert.True(h.Vm.IsBusy);
        Assert.False(h.Vm.DeclareCommand.CanExecute(null));
        await h.Vm.DeclareAsync();
        var reads = h.Store.Reads;
        await h.Vm.RefreshAsync();

        Assert.Equal(reads, h.Store.Reads);      // 待っている間の読み直しも飛ばす
        Assert.Single(h.Dialog.Requests);
        Assert.Single(h.Control.Declarations);
        h.Store.State = State(Round(), new DeclareResult(h.PlacedId, DeclareOutcome.Accepted));
        release.SetResult();
        await first;
        Assert.False(h.Vm.IsBusy);
    }

    // 宣言の前に始めた読み直しが，あとから終わっても，宣言の結果を古い表示に戻さない
    [Fact]
    public async Task Declare_OlderRefreshFinishingLater_DoesNotOverwrite()
    {
        var h = new Harness();
        h.Waiting = _ =>
        {
            h.Store.State = State(Round(), new DeclareResult(h.PlacedId, DeclareOutcome.Accepted));
            return Task.CompletedTask;
        };
        using var gate = new ManualResetEventSlim();
        h.Control.HoldNext(nameof(ILockControl.IsRunning), gate);
        var refresh = h.Vm.RefreshAsync();      // 宣言の前の状態を読んだまま，止まっている
        WaitUntil(() => h.Control.CountOf(nameof(ILockControl.IsRunning)) == 1);

        await h.Vm.DeclareAsync();
        gate.Set();
        await refresh;

        Assert.False(h.Vm.CanDeclare);
        Assert.Equal("18:30 まで，選んだゲームを始められません", h.Vm.Label);
    }

    // ほかの ID の結果は，自分のものではないので，待ち続ける
    [Fact]
    public async Task Declare_AnswerOfOtherRequestId_IsNotMine()
    {
        var h = new Harness();
        h.Waiting = count =>
        {
            h.Store.State = State(answer: count < 3
                ? new DeclareResult("other", DeclareOutcome.Accepted)
                : new DeclareResult(h.PlacedId, DeclareOutcome.NoGames));
            return Task.CompletedTask;
        };

        await h.Vm.DeclareAsync();

        Assert.Equal(3, h.Delays.Count);
        Assert.Equal("宣言で止めるゲームを，まだ選んでいません．", h.Vm.Message);
        Assert.Empty(h.Control.Withdrawals);
    }

    // ---- 打ち切ったあとに，結果が現れる ----

    private const string Failed = "宣言できませんでした．出発ロックが動いているかを確かめてください．";
    private const string Uncertain = "宣言が届いたか，分かりませんでした．1 分ほど待って，このボタンの表示を確かめてください．";
    private const string Done = "宣言しました．18:30 まで，選んだゲームを始められません．";

    // 打ち切ったあとで，その宣言の回ができていたら，結果の文を「宣言しました」に替える．回が終われば，その文も消える
    [Fact]
    public async Task Declare_TimedOut_ThenRoundAppearsOnRefresh_MessageBecomesDone()
    {
        var h = new Harness();
        await h.Vm.DeclareAsync();
        Assert.Equal(Failed, h.Vm.Message);

        h.Store.State = State(Round(), new DeclareResult(h.PlacedId, DeclareOutcome.Accepted));
        await h.Vm.RefreshAsync();

        Assert.Equal(Done, h.Vm.Message);
        Assert.Equal("18:30 まで，選んだゲームを始められません", h.Vm.Label);

        h.Clock.SetUtcNow(Jst(31, 18, 30));
        await h.Vm.RefreshAsync();

        Assert.Null(h.Vm.Message);
    }

    // 打ち切ったあとで，断られていたら，その理由に替える
    [Fact]
    public async Task Declare_TimedOut_ThenRejectedAppearsOnRefresh_MessageShowsReason()
    {
        var h = new Harness();
        await h.Vm.DeclareAsync();

        h.Store.State = State(answer: new DeclareResult(h.PlacedId, DeclareOutcome.NoGames));
        await h.Vm.RefreshAsync();

        Assert.Equal("宣言で止めるゲームを，まだ選んでいません．", h.Vm.Message);
    }

    // 置いた宣言を消せなかったときは，取り込まれるかもしれないので，「できませんでした」と言い切らない
    [Fact]
    public async Task Declare_WithdrawFails_ShowsUncertain()
    {
        var h = new Harness();
        h.Control.WithdrawSucceeds = false;

        await h.Vm.DeclareAsync();

        Assert.Equal([h.PlacedId], h.Control.Withdrawals);
        Assert.Equal(Uncertain, h.Vm.Message);
        Assert.False(h.Vm.IsBusy);
    }

    // 消せなかった宣言が，あとから取り込まれたら，「宣言しました」に替える
    [Fact]
    public async Task Declare_WithdrawFails_ThenRoundAppears_MessageBecomesDone()
    {
        var h = new Harness();
        h.Control.WithdrawSucceeds = false;
        await h.Vm.DeclareAsync();

        h.Store.State = State(Round(), new DeclareResult(h.PlacedId, DeclareOutcome.Accepted));
        await h.Vm.RefreshAsync();

        Assert.Equal(Done, h.Vm.Message);
    }

    // 打ち切ったあとで，次に押して窓でやめても，前の宣言の回ができていれば，あとの読み直しで知らせる
    [Fact]
    public async Task Declare_TimedOut_ThenCancelledPress_StillReportsTheFirstRequest()
    {
        var h = new Harness();
        await h.Vm.DeclareAsync();
        var first = h.PlacedId;
        h.Dialog.Answer = null;
        await h.Vm.DeclareAsync();

        h.Store.State = State(Round(), new DeclareResult(first, DeclareOutcome.Accepted));
        await h.Vm.RefreshAsync();

        Assert.Equal(Done, h.Vm.Message);
    }

    // ほかの依頼の結果では，出している文を替えない
    [Fact]
    public async Task Refresh_LastDeclareOfOtherRequest_DoesNotTouchMessage()
    {
        var h = new Harness();
        await h.Vm.DeclareAsync();

        h.Store.State = State(Round(), new DeclareResult("other", DeclareOutcome.Accepted));
        await h.Vm.RefreshAsync();

        Assert.Equal(Failed, h.Vm.Message);
    }

    // 次に押したとき，前の結果は消える
    [Fact]
    public async Task Declare_Again_ClearsThePreviousMessage()
    {
        var h = new Harness();
        h.Control.DeclareSucceeds = false;
        await h.Vm.DeclareAsync();
        h.Dialog.Answer = null;

        await h.Vm.DeclareAsync();

        Assert.Null(h.Vm.Message);
    }
}
