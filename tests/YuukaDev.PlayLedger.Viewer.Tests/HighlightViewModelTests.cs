using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Sessions;
using YuukaDev.PlayLedger.Viewer.Highlights;
using YuukaDev.PlayLedger.Viewer.Periods;
using static YuukaDev.PlayLedger.Viewer.Tests.TestData;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class HighlightViewModelTests
{
    /// <summary>合図を待つ時間の上限．合図が来ないとき，テストが止まり続けないようにする．</summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    private static readonly Localizer Text = Localizer.Load(Languages.Japanese);

    private sealed record Harness(HighlightViewModel ViewModel, FakeHighlightReportSource Source, FakeTimeProvider Clock, List<DateOnly> Opened);

    /// <summary>画面の裏側を作る．日本語，UTC，時計は 2026-12-22（火）の 23:00．読み元は，頼まれた年の集計（色は 7 つ）を返す．</summary>
    private static Harness Make(HighlightViewState? initial = null, params Session[] sessions) => MakeAt(Now, initial, sessions);

    /// <summary><see cref="Make"/> と同じで，時計の最初の時刻を指定する．</summary>
    private static Harness MakeAt(DateTimeOffset start, HighlightViewState? initial = null, params Session[] sessions)
    {
        var clock = new FakeTimeProvider(start);
        var source = new FakeHighlightReportSource { OnLoad = Loaded(sessions) };
        var opened = new List<DateOnly>();
        return new Harness(
            new HighlightViewModel(source, new DisplayFormat(Text), Text, clock, TimeZoneInfo.Utc, opened.Add, initial), source, clock, opened);
    }

    /// <summary>読めた結果（渡したセッションを数えた，頼まれた年の集計）．</summary>
    private static Func<int?, DateTimeOffset, HighlightLoadResult> Loaded(params Session[] sessions) =>
        (year, nowUtc) => new HighlightLoadResult.Loaded(HighlightReportOf(year, nowUtc, ViewerDefaults.SeriesCount, sessions));

    private static Func<int?, DateTimeOffset, HighlightLoadResult> NoDatabase { get; } = (_, _) => new HighlightLoadResult.NoDatabase();

    private static Func<int?, DateTimeOffset, HighlightLoadResult> VersionMismatch { get; } = (_, _) => new HighlightLoadResult.VersionMismatch();

    private static Func<int?, DateTimeOffset, HighlightLoadResult> Failed { get; } = (_, _) => new HighlightLoadResult.Failed();

    /// <summary>読み元を，呼ばれた順に，渡した結果を 1 つずつ返すものに替える．</summary>
    private static void ReturnInOrder(Harness x, params Func<int?, DateTimeOffset, HighlightLoadResult>[] results)
    {
        var queue = new Queue<Func<int?, DateTimeOffset, HighlightLoadResult>>(results);
        x.Source.OnLoad = (year, nowUtc) => queue.Dequeue()(year, nowUtc);
    }

    /// <summary>読み元の中で読みを待たせ，テストの側から放すための合図（<c>PeriodViewModelTests</c> と同じ形）．</summary>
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
        x.Source.OnLoad = (year, nowUtc) =>
        {
            if (Interlocked.Increment(ref loads) == 1)
            {
                gate.Enter();
            }

            return load(year, nowUtc);
        };
    }

    /// <summary>
    /// 命令と選択は，読み終わりを待たずに戻るので，条件が成り立つまで待つ．
    /// 待つのは別のスレッドにする（読み終わりの続きが動く所を，ふさがないように）．
    /// </summary>
    private static Task WaitUntil(Func<bool> condition) =>
        Task.Run(() => Assert.True(SpinWait.SpinUntil(condition, WaitLimit)));

    /// <summary>指定した日の時刻（UTC）．</summary>
    private static DateTimeOffset On(int year, int month, int day, string time = "10:00:00") =>
        new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero) + (At(time) - At("00:00:00"));

    /// <summary>指定した日の 10:00 から，指定した時間のセッション．</summary>
    private static Session Play(long id, long gameId, int year, int month, int day, double hours = 1) =>
        Closed(id, gameId, On(year, month, day), On(year, month, day).AddHours(hours));

    /// <summary>ゲーム 1 本に 1 つずつのセッション（順位はゲームの番号の順）．</summary>
    private static Session[] NineSessions(int year, long firstId = 1) =>
        Enumerable.Range(1, 9).Select(game => Play(firstId + game - 1, game, year, 3, game, hours: 10 - game)).ToArray();

    /// <summary>何も出していないときの形（数字は 0 の形，凡例・図・最長連続の枠・行は空）．</summary>
    private static void AssertNothingShown(HighlightViewModel viewModel)
    {
        Assert.Equal(("0 分", "0", "0 回", "0 日"), (viewModel.TotalText, viewModel.GamesPlayedText, viewModel.LaunchesText, viewModel.StreakText));
        Assert.Equal(viewModel.IsAllTime ? null : "うち新しいゲーム 0", viewModel.NewGamesText);
        Assert.Null(viewModel.StreakRangeText);
        Assert.Empty(viewModel.Legend);
        Assert.Empty(viewModel.Games);
        Assert.Null(viewModel.Chart);
        Assert.Null(viewModel.Streak);
        Assert.Null(viewModel.MoreText);
    }

    // ---- 作るとき ----

    // 作った直後は，今年を見て，今年を追いかける
    [Fact]
    public void Constructor_Default_ShowsThisYearAndFollows()
    {
        var x = Make();

        Assert.Equal((2026, true, false), (x.ViewModel.Year, x.ViewModel.IsFollowingThisYear, x.ViewModel.IsAllTime));
        Assert.Equal(2026, x.ViewModel.SelectedYear);
        Assert.Equal(new HighlightViewState(2026, true), x.ViewModel.State);
    }

    // 過去の年を見ていた状態は，そのまま引き継ぐ
    [Fact]
    public void Constructor_PastYearState_KeepsIt()
    {
        var x = Make(new HighlightViewState(2024, IsFollowingThisYear: false));

        Assert.Equal(new HighlightViewState(2024, false), x.ViewModel.State);
    }

    // 追いかけていた状態は，渡された年が古くても，今年
    [Fact]
    public void Constructor_FollowingStateWithAnOldYear_ShowsThisYear()
    {
        var x = Make(new HighlightViewState(2025, IsFollowingThisYear: true));

        Assert.Equal(new HighlightViewState(2026, true), x.ViewModel.State);
    }

    // 年が今年より先なら（時計が戻った），今年
    [Fact]
    public void Constructor_YearAfterThisYear_ShowsThisYear()
    {
        var x = Make(new HighlightViewState(2027, IsFollowingThisYear: false));

        Assert.Equal(new HighlightViewState(2026, true), x.ViewModel.State);
    }

    // 通算を見ていた状態は，通算のまま
    [Fact]
    public void Constructor_AllTimeState_KeepsAllTime()
    {
        var x = Make(new HighlightViewState(null, IsFollowingThisYear: false));

        Assert.Equal((null, true, false), (x.ViewModel.Year, x.ViewModel.IsAllTime, x.ViewModel.IsFollowingThisYear));
        Assert.Null(x.ViewModel.SelectedYear);
    }

    // 作るときは何も読まず，数字は 0 の形，凡例と行は空，図と知らせはない
    [Fact]
    public void Constructor_ReadsNothing()
    {
        var x = Make();

        Assert.Empty(x.Source.Calls);
        AssertNothingShown(x.ViewModel);
        Assert.Null(x.ViewModel.Message);
    }

    // ---- 年の選択肢 ----

    // 読む前の選択肢は，今年だけ
    [Fact]
    public void Years_BeforeLoading_IsThisYearOnly() => Assert.Equal([2026], Make().ViewModel.Years);

    // 記録がなければ，今年だけ
    [Fact]
    public async Task Years_NoRecords_IsThisYearOnly()
    {
        var x = Make();

        await x.ViewModel.RefreshAsync();

        Assert.Equal([2026], x.ViewModel.Years);
    }

    // 今年から，記録のいちばん古い年まで，新しい年が上．間の年に記録がなくても並べる
    [Fact]
    public async Task Years_FirstRecordIn2024_ListsDownTo2024()
    {
        var x = Make(sessions: [Play(1, 1, 2024, 5, 1)]);

        await x.ViewModel.RefreshAsync();

        Assert.Equal([2026, 2025, 2024], x.ViewModel.Years);
    }

    // 記録が全部，今日より先なら，今年だけ
    [Fact]
    public async Task Years_FirstRecordAfterToday_IsThisYearOnly()
    {
        var x = Make(sessions: [Play(1, 1, 2028, 5, 1)]);

        await x.ViewModel.RefreshAsync();

        Assert.Equal([2026], x.ViewModel.Years);
    }

    // 見ている年が記録より古ければ，その年まで並べる（選ぶ部品に，見ている年がないと困る）
    [Fact]
    public async Task Years_ViewedYearOlderThanTheRecords_ListsDownToIt()
    {
        var x = Make(new HighlightViewState(2024, false), Play(1, 1, 2026, 5, 1));
        Assert.Equal([2026, 2025, 2024], x.ViewModel.Years);

        await x.ViewModel.RefreshAsync();

        Assert.Equal([2026, 2025, 2024], x.ViewModel.Years);
    }

    // 読めなかったときは，前の選択肢のまま
    [Fact]
    public async Task Years_AfterAFailedLoad_KeepsTheList()
    {
        var x = Make();
        ReturnInOrder(x, Loaded(Play(1, 1, 2024, 5, 1)), Failed, NoDatabase, VersionMismatch);
        await x.ViewModel.RefreshAsync();
        var years = x.ViewModel.Years;

        await x.ViewModel.RefreshAsync();
        await x.ViewModel.RefreshAsync();
        await x.ViewModel.RefreshAsync();

        Assert.Same(years, x.ViewModel.Years);
    }

    // 中身が同じなら，一覧を入れ替えない（選ぶ部品の選択が，外れないように）
    [Fact]
    public async Task Years_Unchanged_KeepsTheSameInstance()
    {
        var x = Make(sessions: [Play(1, 1, 2025, 5, 1)]);
        await x.ViewModel.RefreshAsync();
        var years = x.ViewModel.Years;

        await x.ViewModel.RefreshAsync();

        Assert.Same(years, x.ViewModel.Years);
    }

    // 一覧を入れ替えたら，そのあとに，選択の変更を知らせる（選ぶ部品は，一覧が替わると選択を外すため）
    [Fact]
    public async Task Years_WhenReplaced_NotifiesSelectedYearAfterwards()
    {
        var x = Make(sessions: [Play(1, 1, 2024, 5, 1)]);
        var notified = new List<string?>();
        x.ViewModel.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        await x.ViewModel.RefreshAsync();

        var years = notified.IndexOf(nameof(HighlightViewModel.Years));
        Assert.True(years >= 0);
        Assert.True(notified.LastIndexOf(nameof(HighlightViewModel.SelectedYear)) > years);
    }

    // ---- 年と通算 ----

    // 過去の年を選ぶと，その年を読み，追いかけない
    [Fact]
    public async Task SelectYearAsync_PastYear_LoadsItWithoutFollowing()
    {
        var x = Make(sessions: [Play(1, 1, 2025, 5, 1, hours: 2)]);

        await x.ViewModel.SelectYearAsync(2025);

        Assert.Equal((2025, false), (x.ViewModel.Year, x.ViewModel.IsFollowingThisYear));
        Assert.Equal((int?)2025, Assert.Single(x.Source.Calls).Year);
        Assert.Equal("2 時間 0 分", x.ViewModel.TotalText);
    }

    // 今年を選ぶと，また追いかける
    [Fact]
    public async Task SelectYearAsync_ThisYear_FollowsAgain()
    {
        var x = Make(new HighlightViewState(2025, false));

        await x.ViewModel.SelectYearAsync(2026);

        Assert.Equal(new HighlightViewState(2026, true), x.ViewModel.State);
        Assert.Equal((int?)2026, Assert.Single(x.Source.Calls).Year);
    }

    // 見ている年と同じなら，何もしない
    [Fact]
    public async Task SelectYearAsync_SameYear_DoesNothing()
    {
        var x = Make();

        await x.ViewModel.SelectYearAsync(2026);

        Assert.Empty(x.Source.Calls);
    }

    // 今年より先は，今年にする
    [Fact]
    public async Task SelectYearAsync_AfterThisYear_ShowsThisYear()
    {
        var x = Make(new HighlightViewState(2025, false));

        await x.ViewModel.SelectYearAsync(2030);

        Assert.Equal(new HighlightViewState(2026, true), x.ViewModel.State);
        Assert.Equal((int?)2026, Assert.Single(x.Source.Calls).Year);
    }

    // 通算は，年なしで読み，選ぶ部品の選択はなくなる
    [Fact]
    public async Task SelectAllTimeAsync_LoadsWithNoYear()
    {
        var x = Make();

        await x.ViewModel.SelectAllTimeAsync();
        await x.ViewModel.SelectAllTimeAsync();

        Assert.Null(Assert.Single(x.Source.Calls).Year);
        Assert.Equal((null, true, false), (x.ViewModel.Year, x.ViewModel.IsAllTime, x.ViewModel.IsFollowingThisYear));
        Assert.Null(x.ViewModel.SelectedYear);
    }

    // 通算から，通算の前に見ていた年を選んでも，戻れる
    [Fact]
    public async Task SelectYearAsync_FromAllTime_ReturnsToTheSameYearAsBefore()
    {
        var x = Make();
        await x.ViewModel.SelectAllTimeAsync();

        await x.ViewModel.SelectYearAsync(2026);

        Assert.Equal(new HighlightViewState(2026, true), x.ViewModel.State);
        Assert.False(x.ViewModel.IsAllTime);
        Assert.Equal([null, 2026], x.Source.Calls.Select(call => call.Year));
    }

    // 選ぶ部品で年を入れると，その年を読む
    [Fact]
    public async Task SelectedYear_Set_LoadsThatYear()
    {
        var x = Make(sessions: [Play(1, 1, 2025, 5, 1, hours: 2)]);

        x.ViewModel.SelectedYear = 2025;
        await WaitUntil(() => x.ViewModel.TotalText == "2 時間 0 分");

        Assert.Equal((2025, 2025), (x.ViewModel.Year, x.ViewModel.SelectedYear));
        Assert.Equal((int?)2025, Assert.Single(x.Source.Calls).Year);
    }

    // 選ぶ部品が null を書き戻しても，何もしない
    [Fact]
    public void SelectedYear_SetToNull_IsIgnored()
    {
        var x = Make();

        x.ViewModel.SelectedYear = null;

        Assert.Equal((2026, 2026), (x.ViewModel.Year, x.ViewModel.SelectedYear));
        Assert.Empty(x.Source.Calls);
    }

    // 「通算」の命令で，通算になる
    [Fact]
    public async Task AllTimeCommand_Executed_SwitchesToAllTime()
    {
        var x = Make();

        x.ViewModel.AllTimeCommand.Execute(null);
        await WaitUntil(() => x.Source.Calls.Count == 1);

        Assert.True(x.ViewModel.IsAllTime);
        Assert.Null(x.Source.Calls[0].Year);
    }

    // ---- 枠と数字 ----

    /// <summary>
    /// 2026 年に 1,204 回の起動．ゲーム 1 は 3/2〜3/24 の毎日（23 日），ゲーム 2 は 3/10 に残りの 1,181 回．
    /// ゲーム 3 は 2025 年にも遊んでいる（新しいゲームではない）が，2026 年の起動はその 1,181 回のうちの 1 回．
    /// </summary>
    private static Session[] TileSessions()
    {
        var sessions = Enumerable.Range(0, 23)
            .Select(offset => Play(offset + 1, 1, 2026, 3, 2 + offset))
            .ToList();
        sessions.AddRange(Enumerable.Range(0, 1180).Select(index =>
        {
            var start = On(2026, 3, 10, "00:00:00").AddSeconds(index * 60);
            return Closed(100 + index, 2, start, start.AddSeconds(30));
        }));
        sessions.Add(Play(2000, 3, 2026, 3, 10));
        sessions.Add(Play(2001, 3, 2025, 3, 10));
        return [.. sessions];
    }

    // 4 つの枠: 合計，遊んだゲーム（と新しいゲーム），起動（桁の区切り），最長連続（と期間）
    [Fact]
    public async Task Loaded_ShowsTheFourTiles()
    {
        var x = Make(sessions: TileSessions());

        await x.ViewModel.RefreshAsync();

        // 23 + 1 時間と，30 秒 × 1,180 回（9 時間 50 分）．
        Assert.Equal("33 時間 50 分", x.ViewModel.TotalText);
        Assert.Equal(("3", "うち新しいゲーム 2"), (x.ViewModel.GamesPlayedText, x.ViewModel.NewGamesText));
        Assert.Equal("1,204 回", x.ViewModel.LaunchesText);
        Assert.Equal(("23 日", "3/2〜3/24"), (x.ViewModel.StreakText, x.ViewModel.StreakRangeText));
    }

    // 通算は，新しいゲームを出さず，最長連続の期間に年を付ける
    [Fact]
    public async Task Loaded_AllTime_HidesNewGamesAndPutsTheYearInTheStreakRange()
    {
        var x = Make(sessions: TileSessions());

        await x.ViewModel.SelectAllTimeAsync();

        Assert.Null(x.ViewModel.NewGamesText);
        Assert.Equal("2026/3/2〜2026/3/24", x.ViewModel.StreakRangeText);
    }

    // 最長連続が 0 日なら，期間も，最長連続の枠も出さない
    [Fact]
    public async Task Loaded_NoStreak_HidesTheRangeAndTheStreakPanel()
    {
        var x = Make();

        await x.ViewModel.RefreshAsync();

        Assert.Equal("0 日", x.ViewModel.StreakText);
        Assert.Null(x.ViewModel.StreakRangeText);
        Assert.Null(x.ViewModel.Streak);
    }

    // 最長連続の枠は，日数，曜日つきの期間，本数，その間のゲーム（時間の多い順．色を持たないゲームは「その他」の色）
    [Fact]
    public async Task Loaded_Streak_ShowsThePanelWithItsGames()
    {
        var x = Make(sessions: [Play(1, 1, 2026, 3, 2, 3), Play(2, 2, 2026, 3, 3, 2), Play(3, 3, 2026, 3, 4, 1)]);

        await x.ViewModel.RefreshAsync();

        var streak = x.ViewModel.Streak!;
        Assert.Equal("最長連続 3 日", streak.TitleText);
        Assert.Equal("2026-03-02（月）〜 2026-03-04（水）", streak.RangeText);
        Assert.Equal("この期間に遊んだゲーム 3 本", streak.GamesText);
        Assert.Equal([new PeriodLegendItem(0, "A"), new PeriodLegendItem(1, "B"), new PeriodLegendItem(null, "C")], streak.Games);
    }

    // ---- 図 ----

    // 年の図は，月の名前の列が 12 本
    [Fact]
    public async Task Chart_Year_HasTwelveColumnsWithMonthNames()
    {
        var x = Make();

        await x.ViewModel.RefreshAsync();

        Assert.Equal(
            Enumerable.Range(1, 12).Select(month => $"{month}月"),
            x.ViewModel.Chart!.Columns.Select(column => column.Label));
    }

    // まだ来ていない月は，数字も命令もない
    [Fact]
    public async Task Chart_FutureMonth_HasNoTopTextAndNoCommand()
    {
        var x = MakeAt(On(2026, 3, 15));

        await x.ViewModel.RefreshAsync();

        var april = x.ViewModel.Chart!.Columns[3];
        Assert.Equal((null, null), (april.TopText, april.Command));
        Assert.NotNull(x.ViewModel.Chart.Columns[2].Command);       // 今月は選べる
    }

    // 記録のない過ぎた月は，0:00 で，選べる
    [Fact]
    public async Task Chart_PastMonthWithoutRecords_ShowsZeroAndCanBeSelected()
    {
        var x = Make();

        await x.ViewModel.RefreshAsync();

        var january = x.ViewModel.Chart!.Columns[0];
        Assert.Equal("0:00", january.TopText);
        Assert.NotNull(january.Command);
    }

    // 棒の下に，その月の 1 位を出す
    [Fact]
    public async Task Chart_Column_ShowsTheTopGameUnderTheBar()
    {
        var x = Make(sessions: [Play(1, 1, 2026, 3, 2, 1), Play(2, 2, 2026, 3, 3, 2)]);

        await x.ViewModel.RefreshAsync();

        Assert.Equal("B", x.ViewModel.Chart!.Columns[2].Caption!.Name);
        Assert.Null(x.ViewModel.Chart.Columns[0].Caption);
    }

    // 年の図で月の棒を選ぶと，その月の 1 日を渡して「週・月」の画面へ移る頼みをする．この画面は変わらない
    [Fact]
    public async Task ChartColumn_OfAMonth_AsksToOpenThatMonth()
    {
        var x = Make();
        await x.ViewModel.RefreshAsync();

        x.ViewModel.Chart!.Columns[2].Command!.Execute(null);

        Assert.Equal([new DateOnly(2026, 3, 1)], x.Opened);
        Assert.Equal(2026, x.ViewModel.Year);
    }

    // 通算で年の棒を選ぶと，同じ画面のまま，その年になって，その年を読む
    [Fact]
    public async Task ChartColumn_OfAYearInAllTime_SwitchesToThatYear()
    {
        var x = Make(sessions: [Closed(1, 1, At("10:00:00").AddYears(-1), At("11:00:00").AddYears(-1)), Closed(2, 1, At("10:00:00"), At("11:00:00"))]);
        await x.ViewModel.SelectAllTimeAsync();

        Assert.Equal(["2025", "2026"], x.ViewModel.Chart!.Columns.Select(column => column.Label));
        x.ViewModel.Chart.Columns[0].Command!.Execute(null);
        await WaitUntil(() => x.ViewModel.Year == 2025 && x.Source.Calls.Count == 2);

        Assert.Equal((2025, false, false), (x.ViewModel.Year, x.ViewModel.IsAllTime, x.ViewModel.IsFollowingThisYear));
        Assert.Equal(2025, x.Source.Calls[^1].Year);
        Assert.Empty(x.Opened);                                          // 「週・月」の画面へは，移らない
    }

    // 題と説明は，年か通算かで変わる
    [Fact]
    public async Task ChartTitle_FollowsYearOrAllTime()
    {
        var x = Make();
        Assert.Equal(("月ごとの移り変わり", Text["viewer.highlight.chart_caption.months"]), (x.ViewModel.ChartTitle, x.ViewModel.ChartCaption));

        await x.ViewModel.SelectAllTimeAsync();

        Assert.Equal(("年ごとの移り変わり", Text["viewer.highlight.chart_caption.years"]), (x.ViewModel.ChartTitle, x.ViewModel.ChartCaption));
    }

    // ---- 表 ----

    // 6 本より多ければ，上位 6 本と，「ほか N 本を表示」
    [Fact]
    public async Task Games_MoreThanSix_ShowsTheTopSixAndTheMoreText()
    {
        var x = Make(sessions: NineSessions(2026));

        await x.ViewModel.RefreshAsync();

        Assert.Equal(["A", "B", "C", "D", "E", "F"], x.ViewModel.Games.Select(row => row.Name));
        Assert.Equal("ほか 3 本を表示", x.ViewModel.MoreText);
        var first = x.ViewModel.Games[0];
        Assert.Equal(("Steam", "9:00", "20%", "1 回", "1 日"), (first.Tag, first.TimeText, first.ShareText, first.LaunchesText, first.StreakText));
    }

    // 「ほか N 本を表示」で全部を出し，もう一度で上位に戻る
    [Fact]
    public async Task ToggleMore_ShowsAllAndThenTheTopAgain()
    {
        var x = Make(sessions: NineSessions(2026));
        await x.ViewModel.RefreshAsync();

        x.ViewModel.ToggleMoreCommand.Execute(null);
        Assert.Equal((9, "上位だけを表示"), (x.ViewModel.Games.Count, x.ViewModel.MoreText));

        x.ViewModel.ToggleMoreCommand.Execute(null);
        Assert.Equal((6, "ほか 3 本を表示"), (x.ViewModel.Games.Count, x.ViewModel.MoreText));
    }

    // 読み直しは，表の開け閉めを変えない
    [Fact]
    public async Task Refresh_KeepsTheTableExpanded()
    {
        var x = Make(sessions: NineSessions(2026));
        await x.ViewModel.RefreshAsync();
        x.ViewModel.ToggleMoreCommand.Execute(null);

        await x.ViewModel.RefreshAsync();

        Assert.Equal((9, "上位だけを表示"), (x.ViewModel.Games.Count, x.ViewModel.MoreText));
    }

    // 年を替えると，表を閉じる（通算へ移るときも同じ）
    [Fact]
    public async Task SelectYearAsync_CollapsesTheTable()
    {
        var x = Make(sessions: [.. NineSessions(2026), .. NineSessions(2025, firstId: 100)]);
        await x.ViewModel.RefreshAsync();
        x.ViewModel.ToggleMoreCommand.Execute(null);

        await x.ViewModel.SelectYearAsync(2025);
        Assert.Equal((6, "ほか 3 本を表示"), (x.ViewModel.Games.Count, x.ViewModel.MoreText));

        x.ViewModel.ToggleMoreCommand.Execute(null);
        await x.ViewModel.SelectAllTimeAsync();
        Assert.Equal((6, "ほか 3 本を表示"), (x.ViewModel.Games.Count, x.ViewModel.MoreText));
    }

    // ちょうど 6 本までなら，「ほか N 本を表示」は出さない
    [Fact]
    public async Task Games_SixOrFewer_HasNoMoreText()
    {
        var x = Make(sessions: NineSessions(2026)[..6]);

        await x.ViewModel.RefreshAsync();

        Assert.Equal(6, x.ViewModel.Games.Count);
        Assert.Null(x.ViewModel.MoreText);
    }

    // その年に初めて遊んだゲームだけに，「新しいゲーム」の札
    [Fact]
    public async Task Games_NewGame_HasTheNewTag()
    {
        var x = Make(sessions: [Play(1, 1, 2025, 3, 2), Play(2, 1, 2026, 3, 2, 2), Play(3, 2, 2026, 3, 3, 1)]);

        await x.ViewModel.RefreshAsync();

        Assert.Equal([("A", false), ("B", true)], x.ViewModel.Games.Select(row => (row.Name, row.IsNew)));
    }

    // 通算には，「新しいゲーム」の札がない
    [Fact]
    public async Task Games_AllTime_HasNoNewTag()
    {
        var x = Make(sessions: [Play(1, 1, 2025, 3, 2), Play(2, 2, 2026, 3, 3)]);

        await x.ViewModel.SelectAllTimeAsync();

        Assert.Equal(2, x.ViewModel.Games.Count);
        Assert.All(x.ViewModel.Games, row => Assert.False(row.IsNew));
    }

    // 色を持たないゲームには，色の印がない
    [Fact]
    public async Task Games_UncoloredGame_HasNoChip()
    {
        var x = Make(sessions: [Play(1, 1, 2026, 3, 2, 3), Play(2, 2, 2026, 3, 3, 2), Play(3, 3, 2026, 3, 4, 1)]);

        await x.ViewModel.RefreshAsync();

        Assert.Equal(
            [(true, (int?)0), (true, 1), (false, null)],
            x.ViewModel.Games.Select(row => (row.HasChip, row.SeriesIndex)));
    }

    // ---- 読み直し ----

    // 今年は，60 秒たったら読み直す
    [Fact]
    public async Task TickAsync_ThisYearAfterSixtySeconds_Reloads()
    {
        var x = Make();
        await x.ViewModel.TickAsync();                          // まだ一度も読んでいなければ，すぐ読む
        Assert.Single(x.Source.Calls);

        x.Clock.Advance(TimeSpan.FromSeconds(60));
        await x.ViewModel.TickAsync();

        Assert.Equal(2, x.Source.Calls.Count);
    }

    // 60 秒になる直前は，読み直さない
    [Fact]
    public async Task TickAsync_ThisYearJustBeforeSixtySeconds_DoesNotReload()
    {
        var x = Make();
        await x.ViewModel.RefreshAsync();

        x.Clock.Advance(TimeSpan.FromMilliseconds(59_999));
        await x.ViewModel.TickAsync();

        Assert.Single(x.Source.Calls);
    }

    // 過去の年は，定期的には読まない
    [Fact]
    public async Task TickAsync_PastYear_DoesNotReload()
    {
        var x = Make(new HighlightViewState(2025, false));
        await x.ViewModel.RefreshAsync();

        x.Clock.Advance(TimeSpan.FromMinutes(10));
        await x.ViewModel.TickAsync();

        Assert.Single(x.Source.Calls);
    }

    // 通算は，60 秒ごとに読み直す
    [Fact]
    public async Task TickAsync_AllTime_Reloads()
    {
        var x = Make();
        await x.ViewModel.SelectAllTimeAsync();

        x.Clock.Advance(TimeSpan.FromSeconds(60));
        await x.ViewModel.TickAsync();

        Assert.Equal([null, null], x.Source.Calls.Select(call => call.Year));
    }

    // 今年を追いかけている間に年が変わったら，60 秒を待たずに新しい年へ移る．選択肢に新しい年が足される
    [Fact]
    public async Task TickAsync_WhenTheYearChanges_MovesToTheNewYear()
    {
        var x = MakeAt(On(2026, 12, 31, "23:59:50"), initial: null, Play(1, 1, 2026, 3, 2));
        await x.ViewModel.RefreshAsync();
        Assert.Equal([2026], x.ViewModel.Years);

        x.Clock.Advance(TimeSpan.FromSeconds(20));
        await x.ViewModel.TickAsync();

        Assert.Equal(new HighlightViewState(2027, true), x.ViewModel.State);
        Assert.Equal(2027, x.ViewModel.SelectedYear);
        Assert.Equal([2027, 2026], x.ViewModel.Years);
        Assert.Equal(2027, x.Source.Calls[^1].Year);
    }

    // 過去の年を見ている間に年が変わっても，動かさない（選択肢だけ作り直す）
    [Fact]
    public async Task TickAsync_WhenTheYearChanges_KeepsThePastYear()
    {
        var x = MakeAt(On(2026, 12, 31, "23:59:50"), new HighlightViewState(2025, false));
        await x.ViewModel.RefreshAsync();

        x.Clock.Advance(TimeSpan.FromMinutes(2));
        await x.ViewModel.TickAsync();

        Assert.Equal(new HighlightViewState(2025, false), x.ViewModel.State);
        Assert.Equal([2027, 2026, 2025], x.ViewModel.Years);
        Assert.Single(x.Source.Calls);
    }

    // 通算を見ている間に年が変わっても，通算のまま
    [Fact]
    public async Task TickAsync_WhenTheYearChanges_KeepsAllTime()
    {
        var x = MakeAt(On(2026, 12, 31, "23:59:50"));
        await x.ViewModel.SelectAllTimeAsync();

        x.Clock.Advance(TimeSpan.FromSeconds(20));
        await x.ViewModel.TickAsync();

        Assert.True(x.ViewModel.IsAllTime);
        Assert.Equal([2027], x.ViewModel.Years);
        Assert.Single(x.Source.Calls);
    }

    // ウィンドウが前に出たら，過去の年でも読み直す
    [Fact]
    public async Task ActivatedAsync_PastYear_Reloads()
    {
        var x = Make(new HighlightViewState(2025, false));
        await x.ViewModel.RefreshAsync();

        await x.ViewModel.ActivatedAsync();

        Assert.Equal(2, x.Source.Calls.Count);
    }

    // ---- 読めないとき ----

    // 同じ年で読めなくなったら，前に読めた内容を残して知らせる
    [Fact]
    public async Task Refresh_FailedAfterLoaded_KeepsTheContentAndTellsIt()
    {
        var x = Make();
        ReturnInOrder(x, Loaded(Play(1, 1, 2026, 3, 2)), Failed);
        await x.ViewModel.RefreshAsync();
        var chart = x.ViewModel.Chart;

        await x.ViewModel.RefreshAsync();

        Assert.Equal(Text["viewer.day.read_failed"], x.ViewModel.Message);
        Assert.Equal("1 時間 0 分", x.ViewModel.TotalText);
        Assert.Same(chart, x.ViewModel.Chart);
    }

    // 別の年を読もうとして失敗したら，前の年の内容は出さない
    [Fact]
    public async Task Refresh_FailedForAnotherYear_ShowsNothing()
    {
        var x = Make();
        ReturnInOrder(x, Loaded(Play(1, 1, 2026, 3, 2)), Failed);
        await x.ViewModel.RefreshAsync();

        await x.ViewModel.SelectYearAsync(2025);

        Assert.Equal(Text["viewer.day.cannot_open"], x.ViewModel.Message);
        AssertNothingShown(x.ViewModel);
    }

    // 何も出していないうちに，通算の読みが失敗したら，「開けません」（「前に読めた内容」は，まだない）
    [Fact]
    public async Task Refresh_AllTimeFailedBeforeAnythingIsShown_TellsItCannotOpen()
    {
        var x = Make(new HighlightViewState(null, false));
        x.Source.OnLoad = Failed;

        await x.ViewModel.RefreshAsync();

        Assert.Equal(Text["viewer.day.cannot_open"], x.ViewModel.Message);
        AssertNothingShown(x.ViewModel);
    }

    // データベースがなくなったら，内容を消して知らせる
    [Fact]
    public async Task Refresh_NoDatabase_ShowsNothing()
    {
        var x = Make();
        ReturnInOrder(x, Loaded(Play(1, 1, 2026, 3, 2)), NoDatabase);
        await x.ViewModel.RefreshAsync();

        await x.ViewModel.RefreshAsync();

        Assert.Equal(Text["viewer.day.no_database"], x.ViewModel.Message);
        AssertNothingShown(x.ViewModel);
    }

    // 版が違えば，内容を消して知らせる
    [Fact]
    public async Task Refresh_VersionMismatch_ShowsNothing()
    {
        var x = Make();
        ReturnInOrder(x, Loaded(Play(1, 1, 2026, 3, 2)), VersionMismatch);
        await x.ViewModel.RefreshAsync();

        await x.ViewModel.RefreshAsync();

        Assert.Equal(Text["viewer.day.version_mismatch"], x.ViewModel.Message);
        AssertNothingShown(x.ViewModel);
    }

    // また読めたら，知らせを消す
    [Fact]
    public async Task Refresh_LoadedAfterFailed_ClearsTheMessage()
    {
        var x = Make();
        ReturnInOrder(x, Failed, Loaded(Play(1, 1, 2026, 3, 2)));
        await x.ViewModel.RefreshAsync();

        await x.ViewModel.RefreshAsync();

        Assert.Null(x.ViewModel.Message);
        Assert.Equal("1 時間 0 分", x.ViewModel.TotalText);
    }

    // その年に記録がなければ，知らせる
    [Fact]
    public async Task Refresh_YearWithoutRecords_TellsIt()
    {
        var x = Make();

        await x.ViewModel.RefreshAsync();

        Assert.Equal("この年の記録はありません．", x.ViewModel.Message);
    }

    // 通算で記録がなければ，通算の知らせ
    [Fact]
    public async Task Refresh_AllTimeWithoutRecords_TellsIt()
    {
        var x = Make();

        await x.ViewModel.SelectAllTimeAsync();

        Assert.Equal("記録はありません．", x.ViewModel.Message);
    }

    // ---- 競合 ----

    // 読んでいる間に年を替えたら，古い年の結果は出さず，新しい年を読んで出す
    [Fact]
    public async Task SelectYearAsync_WhileALoadIsRunning_EndsUpShowingTheNewYear()
    {
        var x = Make(sessions: [Play(1, 1, 2026, 3, 2, 1), Play(2, 2, 2025, 3, 2, 2)]);
        var gate = new Gate();
        BlockTheFirstLoad(x, gate);
        var shownTotals = new List<string>();
        x.ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(HighlightViewModel.TotalText))
            {
                shownTotals.Add(x.ViewModel.TotalText);
            }
        };

        var first = x.ViewModel.RefreshAsync();
        Assert.True(gate.WaitUntilEntered());
        await x.ViewModel.SelectYearAsync(2025);
        gate.Release();
        await first;

        Assert.Equal([2026, 2025], x.Source.Calls.Select(call => call.Year));
        Assert.Equal("2 時間 0 分", x.ViewModel.TotalText);
        Assert.Equal("B", Assert.Single(x.ViewModel.Games).Name);
        Assert.Equal(["2 時間 0 分"], shownTotals);
    }
}
