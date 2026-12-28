using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Core.Sessions;
using YuukaDev.PlayLedger.Viewer.Mvvm;
using YuukaDev.PlayLedger.Viewer.Periods;
using static YuukaDev.PlayLedger.Viewer.Tests.TestData;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class PeriodViewModelTests
{
    private static readonly DateOnly Dec15 = new(2026, 12, 15);
    private static readonly DateOnly Dec23 = Dec22.AddDays(1);
    private static readonly DateOnly Nov22 = new(2026, 11, 22);

    /// <summary>合図を待つ時間の上限．合図が来ないとき，テストが止まり続けないようにする．</summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    private sealed record Harness(PeriodViewModel ViewModel, FakePeriodReportSource Source, FakeTimeProvider Clock, List<DateOnly> Opened);

    /// <summary>画面の裏側を作る．日本語，UTC，時計は 2026-12-22（火）の 23:00．読み元は，頼まれた期間の集計（色は 7 つ）を返す．</summary>
    private static Harness Make(PeriodViewState? initial = null, params Session[] sessions) => MakeAt(Now, initial, sessions);

    /// <summary><see cref="Make"/> と同じで，時計の最初の時刻を指定する．</summary>
    private static Harness MakeAt(DateTimeOffset start, PeriodViewState? initial = null, params Session[] sessions)
    {
        var clock = new FakeTimeProvider(start);
        var source = new FakePeriodReportSource
        {
            OnLoad = (period, nowUtc) => new PeriodLoadResult.Loaded(PeriodReportOf(period, nowUtc, ViewerDefaults.SeriesCount, sessions)),
        };
        var opened = new List<DateOnly>();
        var text = Localizer.Load(Languages.Japanese);
        return new Harness(
            new PeriodViewModel(source, new DisplayFormat(text), text, clock, TimeZoneInfo.Utc, opened.Add, initial), source, clock, opened);
    }

    /// <summary>読み元を，呼ばれた順に，渡した結果を 1 つずつ返すものに替える．</summary>
    private static void ReturnInOrder(Harness x, params Func<Period, DateTimeOffset, PeriodLoadResult>[] results)
    {
        var queue = new Queue<Func<Period, DateTimeOffset, PeriodLoadResult>>(results);
        x.Source.OnLoad = (period, nowUtc) => queue.Dequeue()(period, nowUtc);
    }

    /// <summary>読めた結果（渡したセッションを数えた，頼まれた期間の集計）．</summary>
    private static Func<Period, DateTimeOffset, PeriodLoadResult> Loaded(params Session[] sessions) =>
        (period, nowUtc) => new PeriodLoadResult.Loaded(PeriodReportOf(period, nowUtc, ViewerDefaults.SeriesCount, sessions));

    private static Func<Period, DateTimeOffset, PeriodLoadResult> NoDatabase { get; } = (_, _) => new PeriodLoadResult.NoDatabase();

    private static Func<Period, DateTimeOffset, PeriodLoadResult> VersionMismatch { get; } = (_, _) => new PeriodLoadResult.VersionMismatch();

    private static Func<Period, DateTimeOffset, PeriodLoadResult> Failed { get; } = (_, _) => new PeriodLoadResult.Failed();

    /// <summary>読み元の中で読みを待たせ，テストの側から放すための合図（<c>DayViewModelTests</c> と同じ形）．</summary>
    private sealed class Gate
    {
        private readonly ManualResetEventSlim _entered = new();
        private readonly ManualResetEventSlim _released = new();

        /// <summary>読み元の中で呼ぶ．読みに入ったことを知らせ，放されるまで待つ．</summary>
        public void Enter()
        {
            _entered.Set();
            _released.Wait(WaitLimit);
        }

        /// <summary>テストの側で呼ぶ．読みが読み元に入るまで待つ．上限までに入れば true．</summary>
        public bool WaitUntilEntered() => _entered.Wait(WaitLimit);

        /// <summary>待たせている読みを放す．</summary>
        public void Release() => _released.Set();
    }

    /// <summary>読み元を，最初の 1 回だけ <paramref name="gate"/> で待たせるものに替える（返す結果は，替える前と同じ）．</summary>
    private static void BlockTheFirstLoad(Harness x, Gate gate)
    {
        var load = x.Source.OnLoad;
        var loads = 0;
        x.Source.OnLoad = (period, nowUtc) =>
        {
            if (Interlocked.Increment(ref loads) == 1)
            {
                gate.Enter();
            }

            return load(period, nowUtc);
        };
    }

    /// <summary>何も出していないときの形（合計は 0，1 日あたりと遊んだ日は「—」，起動は 0，凡例と行は空，図はない）．</summary>
    private static void AssertNothingShown(PeriodViewModel viewModel)
    {
        Assert.Equal(("0 分", "—", "—", "0 回"), (viewModel.TotalText, viewModel.PerDayText, viewModel.DaysPlayedText, viewModel.LaunchesText));
        Assert.Empty(viewModel.Legend);
        Assert.Empty(viewModel.Games);
        Assert.Null(viewModel.Chart);
    }

    // ---- 最初の状態 ----

    // 作った直後は，週で，今日を見て，今日を追いかける
    [Fact]
    public void Constructor_StartsOnThisWeekAndFollowsToday()
    {
        var x = Make();

        Assert.Equal((PeriodUnit.Week, Dec22, true), (x.ViewModel.Unit, x.ViewModel.Anchor, x.ViewModel.IsFollowingToday));
        Assert.Equal(Period.Containing(PeriodUnit.Week, Dec22), x.ViewModel.Period);
        Assert.Equal((true, false), (x.ViewModel.IsWeek, x.ViewModel.IsMonth));
        Assert.Equal("2026-12-21（月）〜 12-27（日）", x.ViewModel.PeriodText);
        Assert.Equal(("前の週", "次の週", "今週"), (x.ViewModel.PreviousToolTip, x.ViewModel.NextToolTip, x.ViewModel.CurrentText));
        Assert.False(x.ViewModel.NextCommand.CanExecute(null));
    }

    // 作るときは何も読まず，数字は 0 か「—」，凡例と行は空，図と知らせはない
    [Fact]
    public void Constructor_ReadsNothing()
    {
        var x = Make();

        Assert.Empty(x.Source.Calls);
        AssertNothingShown(x.ViewModel);
        Assert.Null(x.ViewModel.Message);
    }

    // 作り直すとき: 前の期間を見ていたなら，単位と基準の日をそのまま引き継ぎ，今日は追いかけない（基準の日が今日でも同じ）
    [Fact]
    public void Constructor_InitialStateOnAPastPeriod_KeepsIt()
    {
        var past = new PeriodViewState(PeriodUnit.Month, new DateOnly(2026, 11, 10), IsFollowingToday: false);

        var x = Make(past);

        Assert.Equal(past, x.ViewModel.State);
        Assert.Equal("2026 年 11 月", x.ViewModel.PeriodText);

        var onToday = new PeriodViewState(PeriodUnit.Week, Dec22, IsFollowingToday: false);
        Assert.Equal(onToday, Make(onToday).ViewModel.State);
    }

    // 作り直すとき: 追いかけていたなら，単位だけを引き継いで，今日を見て追いかける（渡された日付が古くても）
    [Fact]
    public void Constructor_InitialStateFollowing_KeepsOnlyTheUnit()
    {
        var x = Make(new PeriodViewState(PeriodUnit.Month, new DateOnly(2026, 11, 10), IsFollowingToday: true));

        Assert.Equal(new PeriodViewState(PeriodUnit.Month, Dec22, true), x.ViewModel.State);
    }

    // 作り直すとき: 基準の日が今日より先なら（時計が戻った），単位だけを引き継いで，今日を見る
    [Fact]
    public void Constructor_InitialAnchorAfterToday_StartsOnToday()
    {
        var x = Make(new PeriodViewState(PeriodUnit.Month, Dec23, IsFollowingToday: false));

        Assert.Equal(new PeriodViewState(PeriodUnit.Month, Dec22, true), x.ViewModel.State);
    }

    // 今日は，渡したタイムゾーンで決まる．UTC+9 で時計が 12-22 16:00Z（現地では 12-23 01:00）なら，基準の日は 12-23
    [Fact]
    public void Constructor_ZoneAheadOfUtc_StartsOnTheLocalDay()
    {
        var text = Localizer.Load(Languages.Japanese);

        var viewModel = new PeriodViewModel(
            new FakePeriodReportSource(), new DisplayFormat(text), text, new FakeTimeProvider(At("16:00:00")), Plus9, _ => { });

        Assert.Equal(Dec23, viewModel.Anchor);
    }

    // ---- 読んだ結果 ----

    // 読めたら，期間の名前，上の数字，凡例，行を出す
    [Fact]
    public async Task RefreshAsync_Loaded_ShowsTheNumbersTheLegendAndTheRows()
    {
        var x = Make(null,
            Closed(1, 1, At("10:00:00"), At("13:00:00")), Closed(2, 2, At("14:00:00"), At("15:00:00")), Closed(3, 1, At("20:00:00"), At("20:30:00")));

        await x.ViewModel.RefreshAsync();

        Assert.Equal("2026-12-21（月）〜 12-27（日）", x.ViewModel.PeriodText);
        Assert.Equal("4 時間 30 分", x.ViewModel.TotalText);
        Assert.Equal("2 時間 15 分", x.ViewModel.PerDayText);              // 数える日は，12-21 と 12-22 の 2 日
        Assert.Equal("1 / 2 日", x.ViewModel.DaysPlayedText);
        Assert.Equal("3 回", x.ViewModel.LaunchesText);
        Assert.Equal(new (int?, string)[] { (0, "A"), (1, "B") }, x.ViewModel.Legend.Select(item => (item.SeriesIndex, item.Name)));
        Assert.Equal(
            [
                new PeriodGameRowViewModel("A", "Steam", 0, "3:30", "78%", "2 回", "1 日"),
                new PeriodGameRowViewModel("B", "Steam", 1, "1:00", "22%", "1 回", "1 日"),
            ],
            x.ViewModel.Games);
        Assert.Null(x.ViewModel.Message);
        Assert.Equal(7, x.ViewModel.Chart!.Columns.Count);
    }

    // 色を持つゲームは 7 本まで．8 本目からは色の番号がなく，凡例の最後は「その他」
    [Fact]
    public async Task RefreshAsync_MoreThanSevenGames_GivesTheRestNoSeriesIndex()
    {
        var sessions = Enumerable.Range(1, 9).Select(id => Closed(id, id, At("10:00:00"), At("10:00:00").AddMinutes(100 - id))).ToArray();
        var x = Make(null, sessions);

        await x.ViewModel.RefreshAsync();

        Assert.Equal(new int?[] { 0, 1, 2, 3, 4, 5, 6, null, null }, x.ViewModel.Games.Select(game => game.SeriesIndex));
        Assert.Equal("その他", x.ViewModel.Legend[^1].Name);
        Assert.Equal(8, x.ViewModel.Legend.Count);
    }

    // 記録がまったくなければ，知らせを出し，図の列（7 日ぶん）は出す
    [Fact]
    public async Task RefreshAsync_NoRecords_ShowsTheNoSessionsMessageAndStillTheColumns()
    {
        var x = Make();

        await x.ViewModel.RefreshAsync();

        Assert.Equal("この期間の記録はありません．", x.ViewModel.Message);
        Assert.Equal(7, x.ViewModel.Chart!.Columns.Count);
        Assert.Empty(x.ViewModel.Games);
        Assert.Empty(x.ViewModel.Legend);
        Assert.Equal(("0 分", "0 分", "0 / 2 日", "0 回"), (x.ViewModel.TotalText, x.ViewModel.PerDayText, x.ViewModel.DaysPlayedText, x.ViewModel.LaunchesText));
    }

    // 長さが 0 のセッションだけでも，起動はあったので，知らせは出さない
    [Fact]
    public async Task RefreshAsync_OnlyAZeroLengthSession_ShowsNoMessage()
    {
        var x = Make(null, Closed(1, 1, At("10:00:00"), At("10:00:00")));

        await x.ViewModel.RefreshAsync();

        Assert.Equal("1 回", x.ViewModel.LaunchesText);
        Assert.Empty(x.ViewModel.Games);
        Assert.Null(x.ViewModel.Message);
    }

    // 記録のいちばん古い日（12-01）より前の期間は，数える日がないので，1 日あたりと遊んだ日は「—」
    [Fact]
    public async Task RefreshAsync_BeforeTheFirstRecordedDay_ShowsDashes()
    {
        var x = Make(new PeriodViewState(PeriodUnit.Week, new DateOnly(2026, 11, 10), IsFollowingToday: false));

        await x.ViewModel.RefreshAsync();

        Assert.Equal(("—", "—"), (x.ViewModel.PerDayText, x.ViewModel.DaysPlayedText));
        Assert.Equal("0 分", x.ViewModel.TotalText);
    }

    // データベースがまだなければ，何も出さず（前に読めた内容も消して），そう知らせる
    [Fact]
    public async Task RefreshAsync_NoDatabase_ShowsTheNoDatabaseMessage()
    {
        var x = Make();
        ReturnInOrder(x, Loaded(Closed(1, 1, At("10:00:00"), At("13:00:00"))), NoDatabase);
        await x.ViewModel.RefreshAsync();

        await x.ViewModel.RefreshAsync();

        Assert.Equal("まだ記録がありません．記録係を動かすと，ここに出ます．", x.ViewModel.Message);
        AssertNothingShown(x.ViewModel);
    }

    // 版が違えば，何も出さず，版が合っていないことを知らせる
    [Fact]
    public async Task RefreshAsync_VersionMismatch_ShowsTheVersionMessage()
    {
        var x = Make();
        ReturnInOrder(x, Loaded(Closed(1, 1, At("10:00:00"), At("13:00:00"))), VersionMismatch);
        await x.ViewModel.RefreshAsync();

        await x.ViewModel.RefreshAsync();

        Assert.Equal("記録係と画面の版が合っていません．両方を同じ版に入れ替えてください．", x.ViewModel.Message);
        AssertNothingShown(x.ViewModel);
    }

    // 一度も読めていなければ，何も出さず，「開けません」と知らせる
    [Fact]
    public async Task RefreshAsync_FailedFirst_ShowsCannotOpen()
    {
        var x = Make();
        ReturnInOrder(x, Failed);

        await x.ViewModel.RefreshAsync();

        Assert.Equal("データベースを開けません．ログを確かめてください．", x.ViewModel.Message);
        AssertNothingShown(x.ViewModel);
    }

    // 「データベースがない」になれば，前に読めた内容は消える．そのあと読めなくても，残す内容はないので「開けません」
    [Fact]
    public async Task RefreshAsync_FailedAfterNoDatabase_ShowsCannotOpen()
    {
        var x = Make();
        ReturnInOrder(x, Loaded(Closed(1, 1, At("10:00:00"), At("13:00:00"))), NoDatabase, Failed);
        await x.ViewModel.RefreshAsync();
        await x.ViewModel.RefreshAsync();

        await x.ViewModel.RefreshAsync();

        Assert.Equal("データベースを開けません．ログを確かめてください．", x.ViewModel.Message);
        AssertNothingShown(x.ViewModel);
    }

    // 読めたあとに読めなくなっても，同じ期間の内容を残して，そう知らせる
    [Fact]
    public async Task RefreshAsync_FailedAfterLoaded_KeepsTheContentAndSaysSo()
    {
        var x = Make();
        ReturnInOrder(x, Loaded(Closed(1, 1, At("10:00:00"), At("13:00:00"))), Failed);
        await x.ViewModel.RefreshAsync();
        var chart = x.ViewModel.Chart;

        await x.ViewModel.RefreshAsync();

        Assert.Equal("読めませんでした．前に読めた内容を出しています．", x.ViewModel.Message);
        Assert.Equal("3 時間 0 分", x.ViewModel.TotalText);
        Assert.Single(x.ViewModel.Games);
        Assert.Single(x.ViewModel.Legend);
        Assert.Same(chart, x.ViewModel.Chart);
    }

    // 記録のない期間を読めたあとに読めなくなっても，同じ期間の内容として残し，「読めませんでした」と知らせる
    [Fact]
    public async Task RefreshAsync_FailedAfterAnEmptyPeriodWasLoaded_SaysReadFailedAndKeepsTheColumns()
    {
        var x = Make();
        ReturnInOrder(x, Loaded(), Failed);
        await x.ViewModel.RefreshAsync();

        await x.ViewModel.RefreshAsync();

        Assert.Equal("読めませんでした．前に読めた内容を出しています．", x.ViewModel.Message);
        Assert.Equal(7, x.ViewModel.Chart!.Columns.Count);
    }

    // 読めなくなったあと，同じ期間をまた読めたら，「読めませんでした」の知らせは消える
    [Fact]
    public async Task RefreshAsync_LoadedAfterAFailure_ClearsTheMessage()
    {
        var x = Make();
        var session = Closed(1, 1, At("10:00:00"), At("13:00:00"));
        ReturnInOrder(x, Loaded(session), Failed, Loaded(session));
        await x.ViewModel.RefreshAsync();

        await x.ViewModel.RefreshAsync();

        Assert.Equal("読めませんでした．前に読めた内容を出しています．", x.ViewModel.Message);
        Assert.Equal("3 時間 0 分", x.ViewModel.TotalText);
        Assert.Single(x.ViewModel.Games);

        await x.ViewModel.RefreshAsync();

        Assert.Null(x.ViewModel.Message);
        Assert.Equal("3 時間 0 分", x.ViewModel.TotalText);
        Assert.Single(x.ViewModel.Games);
    }

    // 別の期間へ移ったら（前の週でも，単位の切り替えでも），前の期間の内容は残さず，読めなければ「開けません」
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefreshAsync_FailedOnAnotherPeriod_ClearsTheContent(bool switchUnit)
    {
        var x = Make();
        ReturnInOrder(x, Loaded(Closed(1, 1, At("10:00:00"), At("13:00:00"))), Failed);
        await x.ViewModel.RefreshAsync();
        Assert.Single(x.ViewModel.Games);

        if (switchUnit)
        {
            await x.ViewModel.SelectUnitAsync(PeriodUnit.Month);
        }
        else
        {
            await x.ViewModel.GoPreviousAsync();
        }

        Assert.Equal("データベースを開けません．ログを確かめてください．", x.ViewModel.Message);
        AssertNothingShown(x.ViewModel);
    }

    // 図の列を選ぶと，その日を開くように頼む
    [Fact]
    public async Task Column_Selected_AsksToOpenThatDay()
    {
        var x = Make();
        await x.ViewModel.RefreshAsync();

        x.ViewModel.Chart!.Columns[0].Command!.Execute(null);

        Assert.Equal([new DateOnly(2026, 12, 21)], x.Opened);
    }

    // ---- 期間の移動 ----

    // 月 → 週 → 月と切り替えても，基準の日は変わらず，同じ月に戻る
    [Fact]
    public async Task SelectUnitAsync_BackAndForth_KeepsTheAnchor()
    {
        var x = Make();
        await x.ViewModel.SelectUnitAsync(PeriodUnit.Month);
        await x.ViewModel.GoPreviousAsync();                        // 11 月．基準の日は 11-22

        await x.ViewModel.SelectUnitAsync(PeriodUnit.Week);
        await x.ViewModel.SelectUnitAsync(PeriodUnit.Month);

        Assert.Equal(new DateOnly(2026, 11, 22), x.ViewModel.Anchor);
        Assert.Equal("2026 年 11 月", x.ViewModel.PeriodText);
        Assert.False(x.ViewModel.IsFollowingToday);
    }

    // 同じ単位を選び直しても，何もしない（読まない）
    [Fact]
    public async Task SelectUnitAsync_SameUnit_DoesNothing()
    {
        var x = Make();

        await x.ViewModel.SelectUnitAsync(PeriodUnit.Week);

        Assert.Empty(x.Source.Calls);
    }

    // 単位を替えると，期間の名前やボタンの文言が変わり，変わったことを伝える
    [Fact]
    public async Task SelectUnitAsync_ChangesTheTextsAndRaisesNotifications()
    {
        var x = Make();
        var raised = new List<string?>();
        x.ViewModel.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await x.ViewModel.SelectUnitAsync(PeriodUnit.Month);

        foreach (var name in new[]
        {
            nameof(PeriodViewModel.Unit), nameof(PeriodViewModel.IsWeek), nameof(PeriodViewModel.IsMonth), nameof(PeriodViewModel.PeriodText),
            nameof(PeriodViewModel.CurrentText), nameof(PeriodViewModel.PreviousToolTip), nameof(PeriodViewModel.NextToolTip),
        })
        {
            Assert.Contains(name, raised);
        }

        Assert.Equal((false, true), (x.ViewModel.IsWeek, x.ViewModel.IsMonth));
        Assert.Equal("2026 年 12 月", x.ViewModel.PeriodText);
        Assert.Equal(("前の月", "次の月", "今月"), (x.ViewModel.PreviousToolTip, x.ViewModel.NextToolTip, x.ViewModel.CurrentText));
    }

    // 月の画面で前へ動くと，同じ日がない月では末日になる
    [Fact]
    public async Task GoPreviousAsync_Month_FallsBackToTheLastDay()
    {
        var x = MakeAt(new DateTimeOffset(2026, 3, 31, 12, 0, 0, TimeSpan.Zero));
        await x.ViewModel.SelectUnitAsync(PeriodUnit.Month);

        await x.ViewModel.GoPreviousAsync();

        Assert.Equal(new DateOnly(2026, 2, 28), x.ViewModel.Anchor);
        Assert.False(x.ViewModel.IsFollowingToday);
        Assert.Equal("2026 年 2 月", x.ViewModel.PeriodText);
    }

    // 今日を含む期間より先へは，進めない．前の期間から進んで，今日を含む期間に着いたら，基準の日は今日に戻り，また追いかける
    [Fact]
    public async Task GoNextAsync_StopsAtThePeriodThatContainsToday()
    {
        var x = Make();
        Assert.False(x.ViewModel.NextCommand.CanExecute(null));

        await x.ViewModel.GoPreviousAsync();                        // 12-14 〜 12-20．基準の日は 12-15
        Assert.True(x.ViewModel.NextCommand.CanExecute(null));
        Assert.Equal((new DateOnly(2026, 12, 15), false), (x.ViewModel.Anchor, x.ViewModel.IsFollowingToday));

        await x.ViewModel.GoNextAsync();
        Assert.Equal((Dec22, true), (x.ViewModel.Anchor, x.ViewModel.IsFollowingToday));

        await x.ViewModel.GoNextAsync();                            // これ以上は進まない
        Assert.Equal(Dec22, x.ViewModel.Anchor);
    }

    // 進んだ先が今日を含むなら，動かした先の日ではなく，今日を基準の日にする
    [Fact]
    public async Task GoNextAsync_ArrivingAtTheCurrentPeriod_SetsTheAnchorToToday()
    {
        var x = Make(new PeriodViewState(PeriodUnit.Week, new DateOnly(2026, 12, 18), IsFollowingToday: false));

        await x.ViewModel.GoNextAsync();                            // 7 日先の 12-25 ではなく，今日の 12-22

        Assert.Equal((Dec22, true), (x.ViewModel.Anchor, x.ViewModel.IsFollowingToday));
    }

    // 期間の最後の日が今日なら，まだ進めない．追いかけていなくても，翌日になれば進める
    [Fact]
    public async Task GoNextAsync_OnTheLastDayOfTheViewedPeriod_DoesNothing()
    {
        var x = MakeAt(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero), new PeriodViewState(PeriodUnit.Month, Dec15, IsFollowingToday: false));
        Assert.False(x.ViewModel.NextCommand.CanExecute(null));

        await x.ViewModel.GoNextAsync();

        Assert.Equal(Dec15, x.ViewModel.Anchor);
        Assert.Empty(x.Source.Calls);
        x.Clock.Advance(TimeSpan.FromDays(1));                      // 2027-01-01
        Assert.True(x.ViewModel.NextCommand.CanExecute(null));
    }

    // 「今週」「今月」は，今日へ戻って，また追いかける
    [Fact]
    public async Task GoCurrentAsync_ReturnsToTodayAndFollows()
    {
        var x = Make();
        await x.ViewModel.GoPreviousAsync();
        await x.ViewModel.GoPreviousAsync();

        await x.ViewModel.GoCurrentAsync();

        Assert.Equal((Dec22, true), (x.ViewModel.Anchor, x.ViewModel.IsFollowingToday));
        Assert.Equal(Period.Containing(PeriodUnit.Week, Dec22), x.Source.Calls[^1].Period);
    }

    // 5 つのコマンドは，対応するメソッドと同じ動きをする（移して，読む）
    [Fact]
    public void Commands_Execute_DoTheSameAsTheMethods()
    {
        // 読みの続きは，このスレッドで動かす（コマンドは終わりを待てないので，図が入れ替わるまで待つ）．終わったら，元の文脈へ戻す．
        var original = SynchronizationContext.Current;
        var pump = PumpContext.Attach();
        try
        {
            var x = Make();

            (PeriodUnit Unit, DateOnly Anchor, bool IsFollowingToday) Execute(RelayCommand command)
            {
                var before = x.ViewModel.Chart;
                command.Execute(null);
                pump.RunUntil(() => !ReferenceEquals(before, x.ViewModel.Chart));
                return (x.ViewModel.Unit, x.ViewModel.Anchor, x.ViewModel.IsFollowingToday);
            }

            Assert.Equal((PeriodUnit.Month, Dec22, true), Execute(x.ViewModel.MonthCommand));
            Assert.Equal((PeriodUnit.Month, Nov22, false), Execute(x.ViewModel.PreviousCommand));
            Assert.Equal((PeriodUnit.Month, Dec22, true), Execute(x.ViewModel.NextCommand));
            Assert.Equal((PeriodUnit.Month, Nov22, false), Execute(x.ViewModel.PreviousCommand));
            Assert.Equal((PeriodUnit.Month, Dec22, true), Execute(x.ViewModel.CurrentCommand));
            Assert.Equal((PeriodUnit.Week, Dec22, true), Execute(x.ViewModel.WeekCommand));

            Assert.Equal(6, x.Source.Calls.Count);
            Assert.Equal(Period.Containing(PeriodUnit.Week, Dec22), x.Source.Calls[^1].Period);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(original);
        }
    }

    // 前の期間へ動くと，「▶」が使えるかが変わったと伝える．日も単位も変わらない読み直しでは伝えない
    [Fact]
    public async Task GoPreviousAsync_RaisesCanExecuteChangedOfTheNextCommand()
    {
        var x = Make();
        var changed = 0;
        x.ViewModel.NextCommand.CanExecuteChanged += (_, _) => changed++;

        await x.ViewModel.GoPreviousAsync();
        Assert.Equal(1, changed);

        await x.ViewModel.RefreshAsync();
        Assert.Equal(1, changed);

        await x.ViewModel.SelectUnitAsync(PeriodUnit.Month);        // 単位が変わる
        Assert.Equal(2, changed);
    }

    // ---- 一定の間隔の知らせ ----

    // 今日を含む期間は，60 秒ごとに読み直す（5 秒ごとの知らせでは，60 秒たつまで読まない）．今日を含まない期間は，定期的には読まない
    [Fact]
    public async Task TickAsync_ReadsAgainOnlyAfter60SecondsAndOnlyForThePeriodWithToday()
    {
        var x = Make();
        await x.ViewModel.RefreshAsync();

        x.Clock.Advance(TimeSpan.FromSeconds(55));
        await x.ViewModel.TickAsync();
        Assert.Single(x.Source.Calls);                              // まだ 60 秒たっていない

        x.Clock.Advance(TimeSpan.FromSeconds(5));
        await x.ViewModel.TickAsync();
        Assert.Equal(2, x.Source.Calls.Count);

        await x.ViewModel.GoPreviousAsync();                        // 今日を含まない週
        var calls = x.Source.Calls.Count;
        x.Clock.Advance(TimeSpan.FromMinutes(5));
        await x.ViewModel.TickAsync();
        Assert.Equal(calls, x.Source.Calls.Count);
    }

    // 60 秒ちょうどで読み直す．1 ミリ秒でも手前では読まない．手で読み直したとき（前に出たときなど）から，数え直す
    [Fact]
    public async Task TickAsync_ExactlyAt60SecondsAfterTheLastRead_ReadsAgain()
    {
        var x = Make();
        await x.ViewModel.RefreshAsync();

        x.Clock.Advance(TimeSpan.FromSeconds(60) - TimeSpan.FromMilliseconds(1));
        await x.ViewModel.TickAsync();
        Assert.Single(x.Source.Calls);

        x.Clock.Advance(TimeSpan.FromMilliseconds(1));
        await x.ViewModel.TickAsync();
        Assert.Equal(2, x.Source.Calls.Count);

        x.Clock.Advance(TimeSpan.FromSeconds(30));
        await x.ViewModel.ActivatedAsync();                         // ここから数え直す
        x.Clock.Advance(TimeSpan.FromSeconds(59));
        await x.ViewModel.TickAsync();
        Assert.Equal(3, x.Source.Calls.Count);

        x.Clock.Advance(TimeSpan.FromSeconds(1));
        await x.ViewModel.TickAsync();
        Assert.Equal(4, x.Source.Calls.Count);
    }

    // 60 秒は，読み終えたときではなく，読み始めたときから数える（読むのに時間がかかっても，間隔が延びない）
    [Fact]
    public async Task TickAsync_CountsFromTheStartOfTheLastRead()
    {
        var x = Make();
        var load = x.Source.OnLoad;
        x.Source.OnLoad = (period, nowUtc) =>
        {
            x.Clock.Advance(TimeSpan.FromSeconds(10));             // 読むのに 10 秒かかる
            return load(period, nowUtc);
        };
        await x.ViewModel.RefreshAsync();
        x.Source.OnLoad = load;

        x.Clock.Advance(TimeSpan.FromSeconds(50));                  // 読み始めから 60 秒，読み終わりから 50 秒
        await x.ViewModel.TickAsync();

        Assert.Equal(2, x.Source.Calls.Count);
    }

    // 今日を追いかけている間に日付が変わったら，基準の日も新しい今日になり，週が替われば，新しい週を読む
    [Fact]
    public async Task TickAsync_WhenTheDateChangesWhileFollowing_MovesToTheNewWeek()
    {
        var x = Make();
        await x.ViewModel.RefreshAsync();

        x.Clock.Advance(TimeSpan.FromDays(6));                      // 12-28（月）の 23:00．次の週
        await x.ViewModel.TickAsync();

        Assert.Equal(new DateOnly(2026, 12, 28), x.ViewModel.Anchor);
        Assert.Equal("2026-12-28（月）〜 2027-01-03（日）", x.ViewModel.PeriodText);
        Assert.Equal(new DateOnly(2026, 12, 28), x.Source.Calls[^1].Period.First);
    }

    // 週の中で日付が変わっても，読み直して，新しい今日の列を選べるようにする
    [Fact]
    public async Task TickAsync_WhenTheDateChangesWithinTheWeek_EnablesTheColumnOfTheNewToday()
    {
        var x = Make();
        await x.ViewModel.RefreshAsync();
        Assert.Null(x.ViewModel.Chart!.Columns[2].Command);         // 12-23 は，まだ先の日

        x.Clock.Advance(TimeSpan.FromDays(1));
        await x.ViewModel.TickAsync();

        Assert.Equal(Dec23, x.ViewModel.Anchor);
        Assert.NotNull(x.ViewModel.Chart!.Columns[2].Command);
        Assert.Equal(2, x.Source.Calls.Count);
    }

    // 前の期間を見ている間は，日付が変わっても，そこにとどまる（読まない）
    [Fact]
    public async Task TickAsync_WhenTheDateChangesWhileOnAPastPeriod_Stays()
    {
        var x = Make();
        await x.ViewModel.GoPreviousAsync();
        x.Source.Calls.Clear();

        x.Clock.Advance(TimeSpan.FromDays(1));
        await x.ViewModel.TickAsync();

        Assert.Equal((Dec15, false), (x.ViewModel.Anchor, x.ViewModel.IsFollowingToday));
        Assert.Empty(x.Source.Calls);
    }

    // 追いかけていなくても，見ている期間が今日を含むなら，60 秒ごとに読み直す（日付が変わっても，基準の日は変えない）
    [Fact]
    public async Task TickAsync_NotFollowingButThePeriodContainsToday_StillReadsEvery60Seconds()
    {
        var x = Make();
        await x.ViewModel.GoPreviousAsync();                        // 12-15 を含む週．追いかけない
        await x.ViewModel.SelectUnitAsync(PeriodUnit.Month);        // 12 月．今日を含むが，追いかけていないまま
        Assert.False(x.ViewModel.IsFollowingToday);
        x.Source.Calls.Clear();

        x.Clock.Advance(TimeSpan.FromSeconds(60));
        await x.ViewModel.TickAsync();
        Assert.Single(x.Source.Calls);

        x.Clock.Advance(TimeSpan.FromDays(1));
        await x.ViewModel.TickAsync();
        Assert.Equal((Dec15, false), (x.ViewModel.Anchor, x.ViewModel.IsFollowingToday));
        Assert.Equal(2, x.Source.Calls.Count);
    }

    // 追いかけていない期間が今日を含まなくなったら，「▶」が使えるようになったことを伝える（読まない）
    [Fact]
    public async Task TickAsync_WhenTodayLeavesTheViewedPeriod_EnablesNext()
    {
        var x = Make(new PeriodViewState(PeriodUnit.Month, Dec15, IsFollowingToday: false));
        var changed = 0;
        x.ViewModel.NextCommand.CanExecuteChanged += (_, _) => changed++;
        Assert.False(x.ViewModel.NextCommand.CanExecute(null));

        x.Clock.Advance(TimeSpan.FromDays(10));                     // 2027-01-01
        await x.ViewModel.TickAsync();

        Assert.True(x.ViewModel.NextCommand.CanExecute(null));
        Assert.Equal(1, changed);
        Assert.Empty(x.Source.Calls);

        await x.ViewModel.TickAsync();                              // 今日は変わっていないので，もう伝えない
        Assert.Equal(1, changed);
    }

    // ウィンドウが前に出たときは，どの期間でも読み直す
    [Fact]
    public async Task ActivatedAsync_OnAPastPeriod_Reads()
    {
        var x = Make();
        await x.ViewModel.GoPreviousAsync();
        x.Source.Calls.Clear();

        await x.ViewModel.ActivatedAsync();

        Assert.Equal(new DateOnly(2026, 12, 14), Assert.Single(x.Source.Calls).Period.First);
    }

    // ---- ほかの画面から，月を指して開く ----

    // 今月より前の月を指すと，月の単位で，その月の 1 日を基準の日にして見せる．追いかけない（前の月の末日，前の年の同じ月も，過去）
    [Theory]
    [InlineData(2026, 3, 1)]
    [InlineData(2026, 3, 31)]
    [InlineData(2026, 11, 30)]
    [InlineData(2025, 12, 15)]
    public void ShowMonth_PastMonth_ShowsItAsAMonthWithoutFollowing(int year, int month, int day)
    {
        var x = Make();

        x.ViewModel.ShowMonth(new DateOnly(year, month, day));

        Assert.Equal(new PeriodViewState(PeriodUnit.Month, new DateOnly(year, month, 1), IsFollowingToday: false), x.ViewModel.State);
    }

    // 今月を指すと（今日より前の日でも，先の日でも），今日を基準の日にして，追いかける
    [Theory]
    [InlineData(1)]
    [InlineData(22)]
    [InlineData(31)]
    public void ShowMonth_ThisMonth_FollowsToday(int day)
    {
        var x = Make(new PeriodViewState(PeriodUnit.Month, new DateOnly(2026, 11, 10), IsFollowingToday: false));

        x.ViewModel.ShowMonth(new DateOnly(2026, 12, day));

        Assert.Equal(new PeriodViewState(PeriodUnit.Month, Dec22, IsFollowingToday: true), x.ViewModel.State);
    }

    // 今月より先の月を指すと，今月にする（次の月の 1 日も，次の年の同じ月も，先）
    [Theory]
    [InlineData(2027, 1, 1)]
    [InlineData(2027, 12, 1)]
    public void ShowMonth_MonthAfterThisMonth_ShowsThisMonth(int year, int month, int day)
    {
        var x = Make(new PeriodViewState(PeriodUnit.Month, new DateOnly(2026, 11, 10), IsFollowingToday: false));

        x.ViewModel.ShowMonth(new DateOnly(year, month, day));

        Assert.Equal(new PeriodViewState(PeriodUnit.Month, Dec22, IsFollowingToday: true), x.ViewModel.State);
    }

    // 週の単位から開くと，月の単位に切り替わる．期間の名前，ボタンの文言，「▶」が使えるかも，月のものになって，伝わる
    [Fact]
    public void ShowMonth_FromTheWeekUnit_SwitchesToTheMonthUnit()
    {
        var x = Make();
        var raised = new List<string?>();
        x.ViewModel.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        var canExecuteChanged = 0;
        x.ViewModel.NextCommand.CanExecuteChanged += (_, _) => canExecuteChanged++;

        x.ViewModel.ShowMonth(new DateOnly(2026, 3, 1));

        foreach (var name in new[]
        {
            nameof(PeriodViewModel.Unit), nameof(PeriodViewModel.IsWeek), nameof(PeriodViewModel.IsMonth), nameof(PeriodViewModel.PeriodText),
            nameof(PeriodViewModel.CurrentText), nameof(PeriodViewModel.PreviousToolTip), nameof(PeriodViewModel.NextToolTip),
        })
        {
            Assert.Contains(name, raised);
        }

        Assert.Equal((false, true), (x.ViewModel.IsWeek, x.ViewModel.IsMonth));
        Assert.Equal("2026 年 3 月", x.ViewModel.PeriodText);
        Assert.Equal(("前の月", "次の月", "今月"), (x.ViewModel.PreviousToolTip, x.ViewModel.NextToolTip, x.ViewModel.CurrentText));
        Assert.Equal(1, canExecuteChanged);
        Assert.True(x.ViewModel.NextCommand.CanExecute(null));
    }

    // 開くだけでは，何も読まない（読むのは，枠が，この画面を選んだとき）
    [Fact]
    public void ShowMonth_ReadsNothing()
    {
        var x = Make();

        x.ViewModel.ShowMonth(new DateOnly(2026, 3, 1));
        x.ViewModel.ShowMonth(Dec22);

        Assert.Empty(x.Source.Calls);
    }

    // ---- 読んでいる間の出来事 ----

    // 週を読んでいる途中に月を指されたら，週の結果は出さずに，読み終わったあと，その月を読み直して出す
    [Fact]
    public async Task ShowMonth_WhileALoadIsRunning_EndsUpShowingThatMonth()
    {
        var gate = new Gate();
        var x = Make();
        BlockTheFirstLoad(x, gate);
        var columnCounts = new List<int>();
        x.ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PeriodViewModel.Chart) && x.ViewModel.Chart is { } chart)
            {
                columnCounts.Add(chart.Columns.Count);
            }
        };

        var running = x.ViewModel.RefreshAsync();                   // 今週を読み始めて，読み元の中で待たされる
        try
        {
            Assert.True(gate.WaitUntilEntered());
            x.ViewModel.ShowMonth(new DateOnly(2026, 3, 1));        // 読んでいる途中に，3 月を指される
            await x.ViewModel.RefreshAsync();                       // 枠が，この画面を選んだときの読み直し（新しく読み始めない）
            Assert.Single(x.Source.Calls);
        }
        finally
        {
            gate.Release();
        }

        await running;

        Assert.Equal([PeriodUnit.Week, PeriodUnit.Month], x.Source.Calls.Select(call => call.Period.Unit));
        Assert.Equal(new DateOnly(2026, 3, 1), x.Source.Calls[^1].Period.First);
        Assert.Equal([31], columnCounts);                           // 週の図は，一度も出ていない
        Assert.Equal("2026 年 3 月", x.ViewModel.PeriodText);
    }

    // 読んでいる途中に，一定の間隔の知らせや，前に出た知らせが来ても，新しく読み始めない
    [Fact]
    public async Task TickAsync_WhileALoadIsRunning_DoesNotStartAnother()
    {
        var gate = new Gate();
        var x = Make();
        BlockTheFirstLoad(x, gate);

        var running = x.ViewModel.RefreshAsync();
        try
        {
            Assert.True(gate.WaitUntilEntered());
            x.Clock.Advance(TimeSpan.FromSeconds(60));              // 読み直す番になっても
            await x.ViewModel.TickAsync();
            await x.ViewModel.ActivatedAsync();
            Assert.Single(x.Source.Calls);
        }
        finally
        {
            gate.Release();
        }

        await running;
        Assert.Single(x.Source.Calls);
    }

    // 読んでいる間に期間が変わったら，前の期間の結果は出さずに，いまの期間を読み直して出す
    [Fact]
    public async Task RefreshAsync_WhenThePeriodChangesWhileLoading_ShowsOnlyTheNewPeriod()
    {
        var gate = new Gate();
        var x = Make(null,
            Closed(1, 1, At("10:00:00"), At("11:00:00")),                               // 今週は A
            Closed(2, 2, At("10:00:00").AddDays(-7), At("12:00:00").AddDays(-7)));      // 前の週は B
        BlockTheFirstLoad(x, gate);
        var shown = new List<string>();
        x.ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PeriodViewModel.Games))
            {
                shown.Add(string.Join(",", x.ViewModel.Games.Select(game => game.Name)));
            }
        };

        var running = x.ViewModel.RefreshAsync();                   // 今週を読み始めて，読み元の中で待たされる
        try
        {
            Assert.True(gate.WaitUntilEntered());
            await x.ViewModel.GoPreviousAsync();                    // 読んでいる途中に，前の週へ
        }
        finally
        {
            gate.Release();
        }

        await running;

        Assert.Equal([new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 14)], x.Source.Calls.Select(call => call.Period.First));
        Assert.Equal("2026-12-14（月）〜 12-20（日）", x.ViewModel.PeriodText);
        Assert.Equal(["B"], x.ViewModel.Games.Select(game => game.Name));
        Assert.Equal(["B"], shown);                                 // 今週の結果（A）は，一度も出ていない
    }

    // 読んでいる間に単位を替えたら，週の結果は出さずに，月を読み直して出す
    [Fact]
    public async Task RefreshAsync_WhenTheUnitChangesWhileLoading_ShowsOnlyTheNewUnit()
    {
        var gate = new Gate();
        var x = Make();
        BlockTheFirstLoad(x, gate);
        var columnCounts = new List<int>();
        x.ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PeriodViewModel.Chart) && x.ViewModel.Chart is { } chart)
            {
                columnCounts.Add(chart.Columns.Count);
            }
        };

        var running = x.ViewModel.RefreshAsync();                   // 週を読み始めて待たされる
        try
        {
            Assert.True(gate.WaitUntilEntered());
            await x.ViewModel.SelectUnitAsync(PeriodUnit.Month);
        }
        finally
        {
            gate.Release();
        }

        await running;

        Assert.Equal([PeriodUnit.Week, PeriodUnit.Month], x.Source.Calls.Select(call => call.Period.Unit));
        Assert.Equal([31], columnCounts);                           // 週の図は，一度も出ていない
        Assert.Equal("2026 年 12 月", x.ViewModel.PeriodText);
    }

    // 読んでいる間に日付が変わったら，新しい今日といまの時刻で読み直す
    [Fact]
    public async Task TickAsync_WhenTheDateChangesWhileLoading_ReadsTheNewDay()
    {
        var gate = new Gate();
        var x = Make();
        BlockTheFirstLoad(x, gate);

        var running = x.ViewModel.RefreshAsync();                   // 12-22 として読み始めて待たされる
        try
        {
            Assert.True(gate.WaitUntilEntered());
            x.Clock.Advance(TimeSpan.FromDays(1));
            await x.ViewModel.TickAsync();                          // 基準の日が 12-23 になる
        }
        finally
        {
            gate.Release();
        }

        await running;

        Assert.Equal([Now, Now.AddDays(1)], x.Source.Calls.Select(call => call.NowUtc));
        Assert.Equal(Dec23, x.ViewModel.Anchor);
        Assert.NotNull(x.ViewModel.Chart!.Columns[2].Command);      // 12-23 の列が選べる
    }

    // 読み元が例外を投げたら，そのまま伝える．そのあとも，読み直しが止まったままにならない
    [Fact]
    public async Task RefreshAsync_SourceThrows_ThrowsAndCanRefreshAgain()
    {
        var x = Make();
        ReturnInOrder(x, (_, _) => throw new InvalidOperationException("壊れた"), Loaded());

        await Assert.ThrowsAsync<InvalidOperationException>(() => x.ViewModel.RefreshAsync());

        await x.ViewModel.RefreshAsync();
        Assert.NotNull(x.ViewModel.Chart);
    }
}
