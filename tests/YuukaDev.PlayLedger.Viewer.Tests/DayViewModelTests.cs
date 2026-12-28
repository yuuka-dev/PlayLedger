using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Core.Sessions;
using YuukaDev.PlayLedger.Viewer.Day;
using static YuukaDev.PlayLedger.Viewer.Tests.TestData;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class DayViewModelTests
{
    private static readonly DateOnly Dec21 = Dec22.AddDays(-1);
    private static readonly DateOnly Dec23 = Dec22.AddDays(1);

    /// <summary>合図を待つ時間の上限．合図が来ないとき，テストが止まり続けないようにする．</summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    /// <summary>
    /// 画面の裏側と読み元と時計の組を作る．日本語．指定しなければ，UTC で，時計は 2026-12-22 の 23:00:00 から．
    /// </summary>
    /// <param name="onLoad">読み元が，日付ごとに返す結果．</param>
    /// <param name="zone">日の区切りと時刻の表示に使うタイムゾーン．</param>
    /// <param name="start">時計の最初の時刻．</param>
    private static (DayViewModel Vm, FakeDayReportSource Source, FakeTimeProvider Clock) MakeWithClock(
        Func<DateOnly, DayLoadResult> onLoad, TimeZoneInfo? zone = null, DateTimeOffset? start = null)
    {
        var source = new FakeDayReportSource { OnLoad = (date, _) => onLoad(date) };
        var clock = new FakeTimeProvider(start ?? Now);
        var text = Localizer.Load(Languages.Japanese);
        return (new DayViewModel(source, new DisplayFormat(text), text, clock, zone ?? TimeZoneInfo.Utc), source, clock);
    }

    private static (DayViewModel Vm, FakeDayReportSource Source) Make(Func<DateOnly, DayLoadResult> onLoad)
    {
        var (vm, source, _) = MakeWithClock(onLoad);
        return (vm, source);
    }

    /// <summary>読み元が呼ばれるたびに立つ合図つきの組．終わりを待てない呼び出し（コマンドの実行）を待つのに使う．</summary>
    private static (DayViewModel Vm, FakeDayReportSource Source, ManualResetEventSlim Loaded) MakeSignaled()
    {
        var loaded = new ManualResetEventSlim();
        var (vm, source) = Make(_ =>
        {
            loaded.Set();
            return new DayLoadResult.NoDatabase();
        });
        return (vm, source, loaded);
    }

    /// <summary>呼ばれるたびに，渡した結果を順に返す関数（日付は見ない）．</summary>
    private static Func<DateOnly, DayLoadResult> Sequence(params DayLoadResult[] results)
    {
        var queue = new Queue<DayLoadResult>(results);
        return _ => queue.Dequeue();
    }

    /// <summary>ゲーム 1（A）とゲーム 2（B）がある 2026-12-22 の集計（作り物は <see cref="TestData"/>）．</summary>
    private static DayReport Report(params Session[] sessions) => ReportOf([Steam(1, "A"), Steam(2, "B")], sessions);

    /// <summary>
    /// 読み元の中で読みを待たせ，テストの側から放すための合図．
    /// 待つ時間には上限があり，合図が来なくてもテストが止まり続けない．
    /// </summary>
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

    // 読めた結果の数字・行・帯・セッションの行が，そのまま文字になって出る
    [Fact]
    public async Task RefreshAsync_Loaded_ShowsTheNumbersAndRows()
    {
        var (vm, _) = Make(_ => new DayLoadResult.Loaded(TwoGames()));
        await vm.RefreshAsync();

        Assert.Equal("2026-12-22（火）", vm.DateText);
        Assert.Equal("4 時間 9 分", vm.TotalText);
        Assert.Equal("2", vm.GamesPlayedText);
        Assert.Equal("2 回", vm.LaunchesText);
        Assert.Null(vm.Message);

        var first = vm.Games[0];
        Assert.Equal(("A", "Steam", false, 0, "2:40", "64%"), (first.Name, first.Tag, first.IsRunning, first.SeriesIndex, first.TimeText, first.ShareText));
        Assert.Equal(1, vm.Games[1].SeriesIndex);
        var segment = Assert.Single(first.Segments);
        Assert.Equal(68531.0 / 86400, segment.Start, 6);     // 19:02:11
        Assert.Equal(78150.0 / 86400, segment.End, 6);       // 21:42:30
        Assert.Equal("A 19:02:11〜21:42:30（2:40:19）", segment.ToolTip);

        Assert.Equal(new DaySessionRowViewModel("B", "12:05:40", "13:35:02", "1:29:22", false), vm.Sessions[0]);
    }

    // 日の区切りと時刻の表示は，渡したタイムゾーンで決まる．UTC+9 で時計が 12-22 16:00Z（現地では 12-23 01:00）なら，今日は 12-23 になり，
    // 12-22 16:10Z に始まったセッションは，現地の時刻（01:10:00）で出る（タイムゾーンを捨てて UTC で出すと，12-22 と 16:10:00 になる）
    [Fact]
    public async Task RefreshAsync_ZoneAheadOfUtc_ShowsTheLocalDayAndTheLocalTimes()
    {
        var (vm, source, _) = MakeWithClock(
            date => new DayLoadResult.Loaded(DayReportBuilder.Build(
                DayRange.For(date, Plus9), [Closed(1, 1, At("16:10:00"), At("17:20:00"))], [Steam(1, "A")], At("17:30:00"), StalledAfter)),
            Plus9,
            At("16:00:00"));

        await vm.RefreshAsync();

        Assert.Equal(Dec23, vm.Date);
        Assert.Equal("2026-12-23（水）", vm.DateText);
        Assert.Equal([Dec23], source.Calls);
        Assert.Equal(new DaySessionRowViewModel("A", "01:10:00", "02:20:00", "1:10:00", false), Assert.Single(vm.Sessions));
        Assert.Equal("A 01:10:00〜02:20:00（1:10:00）", Assert.Single(Assert.Single(vm.Games).Segments).ToolTip);
    }

    // 記録中は「→ いま」，確認が途切れていれば「→ 最後に確認 …」
    [Fact]
    public async Task RefreshAsync_OpenSessions_ShowUntilNowOrLastSeen()
    {
        var (vm, _) = Make(_ => new DayLoadResult.Loaded(Report(
            Open(1, 1, At("22:00:00"), At("22:59:50")),      // 10 秒前に確認 → 記録中
            Open(2, 2, At("20:00:00"), At("20:28:29")))));   // ずっと前に確認 → 途切れている
        await vm.RefreshAsync();

        Assert.Equal(("→ 最後に確認 20:28:29", true), (vm.Sessions[0].EndText, vm.Sessions[0].IsStalled));
        Assert.Equal(("→ いま", false), (vm.Sessions[1].EndText, vm.Sessions[1].IsStalled));
        Assert.True(vm.Games.Single(g => g.Name == "A").IsRunning);
        Assert.Equal("A 22:00:00〜（起動中）", vm.Games.Single(g => g.Name == "A").Segments[0].ToolTip);
    }

    // 作った直後は，今日を見て，今日を追いかけている．次の日へは進めず，まだ何も読んでいない
    [Fact]
    public void Constructor_StartsOnTodayAndFollowsIt()
    {
        var (vm, source) = Make(_ => new DayLoadResult.NoDatabase());

        Assert.Equal(Dec22, vm.Date);
        Assert.True(vm.IsFollowingToday);
        Assert.False(vm.NextCommand.CanExecute(null));
        Assert.Empty(source.Calls);
    }

    // 作り直すとき: 前の日を見ていたなら，その日を見たまま，今日は追いかけない
    [Fact]
    public void Constructor_InitialStateOnAPastDay_ShowsThatDayWithoutFollowing()
    {
        var text = Localizer.Load(Languages.Japanese);
        var vm = new DayViewModel(
            new FakeDayReportSource(), new DisplayFormat(text), text, new FakeTimeProvider(Now), TimeZoneInfo.Utc,
            new DayViewState(Dec21, IsFollowingToday: false));

        Assert.Equal(Dec21, vm.Date);
        Assert.False(vm.IsFollowingToday);
        Assert.Equal(new DayViewState(Dec21, false), vm.State);
    }

    // 作り直すとき: 今日を追いかけていたなら，今日を見て，追いかける（渡された日付が古くても）
    [Fact]
    public void Constructor_InitialStateFollowingToday_ShowsToday()
    {
        var text = Localizer.Load(Languages.Japanese);
        var vm = new DayViewModel(
            new FakeDayReportSource(), new DisplayFormat(text), text, new FakeTimeProvider(Now), TimeZoneInfo.Utc,
            new DayViewState(Dec21, IsFollowingToday: true));

        Assert.Equal(Dec22, vm.Date);
        Assert.True(vm.IsFollowingToday);
    }

    // 作り直すとき: 渡された日が今日より先なら（時計が戻った），今日を見る
    [Fact]
    public void Constructor_InitialStateInTheFuture_ShowsToday()
    {
        var text = Localizer.Load(Languages.Japanese);
        var vm = new DayViewModel(
            new FakeDayReportSource(), new DisplayFormat(text), text, new FakeTimeProvider(Now), TimeZoneInfo.Utc,
            new DayViewState(Dec23, IsFollowingToday: false));

        Assert.Equal(Dec22, vm.Date);
        Assert.True(vm.IsFollowingToday);
    }

    // セッションがなければ，数字は 0 で，「この日の記録はありません」と知らせる
    [Fact]
    public async Task RefreshAsync_NoSessions_ShowsZerosAndTheNoSessionsMessage()
    {
        var (vm, _) = Make(_ => new DayLoadResult.Loaded(Report()));
        await vm.RefreshAsync();

        Assert.Equal("0 分", vm.TotalText);
        Assert.Equal("0", vm.GamesPlayedText);
        Assert.Equal("0 回", vm.LaunchesText);
        Assert.Equal("この日の記録はありません．", vm.Message);
        Assert.Empty(vm.Games);
        Assert.Empty(vm.Sessions);
    }

    // データベースがまだなければ，行は空で，「まだ記録がありません」と知らせる
    [Fact]
    public async Task RefreshAsync_NoDatabase_ShowsTheNoDatabaseMessage()
    {
        var (vm, _) = Make(_ => new DayLoadResult.NoDatabase());
        await vm.RefreshAsync();

        Assert.Equal("まだ記録がありません．記録係を動かすと，ここに出ます．", vm.Message);
        Assert.Empty(vm.Games);
        Assert.Empty(vm.Sessions);
    }

    // 版が違えば，行は空で，版が合っていないことを知らせる
    [Fact]
    public async Task RefreshAsync_VersionMismatch_ShowsTheVersionMessage()
    {
        var (vm, _) = Make(_ => new DayLoadResult.VersionMismatch());
        await vm.RefreshAsync();

        Assert.Equal("記録係と画面の版が合っていません．両方を同じ版に入れ替えてください．", vm.Message);
        Assert.Empty(vm.Games);
        Assert.Empty(vm.Sessions);
    }

    // 最初はデータベースがなくても，あとで読めたら，行が出て，知らせが消える
    [Fact]
    public async Task RefreshAsync_NoDatabaseThenLoaded_ShowsTheRows()
    {
        var (vm, _) = Make(Sequence(new DayLoadResult.NoDatabase(), new DayLoadResult.Loaded(TwoGames())));
        await vm.RefreshAsync();
        await vm.RefreshAsync();

        Assert.Equal(2, vm.Games.Count);
        Assert.Null(vm.Message);
    }

    // 読めたあとに読めなくなっても，前に読めた同じ日の内容を残して，そう知らせる
    [Fact]
    public async Task RefreshAsync_FailedAfterLoaded_KeepsTheRowsAndSaysSo()
    {
        var (vm, _) = Make(Sequence(new DayLoadResult.Loaded(TwoGames()), new DayLoadResult.Failed()));
        await vm.RefreshAsync();
        await vm.RefreshAsync();

        Assert.Equal(2, vm.Games.Count);
        Assert.Equal(2, vm.Sessions.Count);
        Assert.Equal("4 時間 9 分", vm.TotalText);
        Assert.Equal("読めませんでした．前に読めた内容を出しています．", vm.Message);
    }

    // 記録のない日（0 件）を読めたあとに読めなくなっても，同じ日の内容として残し，「読めませんでした」と知らせる（合計は 0 分のまま）．
    // 行がなくても，その日を読めたことには変わりがない
    [Fact]
    public async Task RefreshAsync_FailedAfterAnEmptyDayWasLoaded_SaysReadFailedAndKeepsTheZeros()
    {
        var (vm, _) = Make(Sequence(new DayLoadResult.Loaded(Report()), new DayLoadResult.Failed()));
        await vm.RefreshAsync();
        Assert.Equal("この日の記録はありません．", vm.Message);

        await vm.RefreshAsync();

        Assert.Equal("読めませんでした．前に読めた内容を出しています．", vm.Message);
        Assert.Equal("0 分", vm.TotalText);
        Assert.Empty(vm.Games);
        Assert.Empty(vm.Sessions);
    }

    // 一度も読めていなければ，行は空で，「開けません」と知らせる
    [Fact]
    public async Task RefreshAsync_FailedFirst_ShowsCannotOpen()
    {
        var (vm, _) = Make(_ => new DayLoadResult.Failed());
        await vm.RefreshAsync();

        Assert.Empty(vm.Games);
        Assert.Empty(vm.Sessions);
        Assert.Equal("データベースを開けません．ログを確かめてください．", vm.Message);
    }

    // 「データベースがない」になれば，前に読めた内容は消える．そのあと読めなくても，残す内容はないので「開けません」と知らせる
    [Fact]
    public async Task RefreshAsync_FailedAfterNoDatabase_ShowsCannotOpen()
    {
        var (vm, _) = Make(Sequence(new DayLoadResult.Loaded(TwoGames()), new DayLoadResult.NoDatabase(), new DayLoadResult.Failed()));
        await vm.RefreshAsync();
        await vm.RefreshAsync();
        await vm.RefreshAsync();

        Assert.Empty(vm.Games);
        Assert.Equal("データベースを開けません．ログを確かめてください．", vm.Message);
    }

    // 前の日へ移ったら，別の日の内容は残さない（その日が読めなければ，「開けません」と知らせる）
    [Fact]
    public async Task RefreshAsync_FailedOnAnotherDay_ClearsTheRowsAndShowsCannotOpen()
    {
        var (vm, _) = Make(date => date == Dec22 ? new DayLoadResult.Loaded(TwoGames()) : new DayLoadResult.Failed());
        await vm.RefreshAsync();
        Assert.Equal(2, vm.Games.Count);

        await vm.GoPreviousAsync();

        Assert.Empty(vm.Games);
        Assert.Empty(vm.Sessions);
        Assert.Equal("0 分", vm.TotalText);
        Assert.Equal("データベースを開けません．ログを確かめてください．", vm.Message);
    }

    // 札は，Steam のゲームが「Steam」，エミュレータのゲームが機種，フォルダ置きのゲームは無し
    [Fact]
    public async Task RefreshAsync_GamesOfEachKind_ShowTheTagOfTheirKind()
    {
        var games = new[]
        {
            new Game(1, new GameKey(GameKind.Steam, "1"), "S", null, false, null, null),
            new Game(2, new GameKey(GameKind.Emulator, "PS2|X"), "E", "PS2", false, null, null),
            new Game(3, new GameKey(GameKind.Folder, "F"), "F", null, false, null, null),
        };
        var (vm, _) = Make(_ => new DayLoadResult.Loaded(ReportOf(
            games,
            Closed(1, 1, At("10:00:00"), At("13:00:00")),       // 3 時間
            Closed(2, 2, At("14:00:00"), At("16:00:00")),       // 2 時間
            Closed(3, 3, At("17:00:00"), At("18:00:00")))));    // 1 時間
        await vm.RefreshAsync();

        Assert.Equal(["S", "E", "F"], vm.Games.Select(g => g.Name));
        Assert.Equal(["Steam", "PS2", null], vm.Games.Select(g => g.Tag));
    }

    // 色の番号は，行の番号を 7 で割った余り（8 行目は 0 に戻る）
    [Fact]
    public async Task RefreshAsync_MoreThanSevenGames_SeriesIndexWrapsAround()
    {
        var games = Enumerable.Range(1, 8).Select(i => Steam(i, $"G{i}")).ToArray();

        // ゲーム i は i 分遊んだことにする（時間の多い順に G8，G7，…，G1 と並ぶ）
        var sessions = Enumerable.Range(1, 8).Select(i => Closed(i, i, At("10:00:00"), At("10:00:00").AddMinutes(i))).ToArray();
        var (vm, _) = Make(_ => new DayLoadResult.Loaded(ReportOf(games, sessions)));
        await vm.RefreshAsync();

        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 0], vm.Games.Select(g => g.SeriesIndex));
    }

    // 読み元が例外を投げたら，そのまま伝える．そのあとも，読み直しが止まったままにならない
    [Fact]
    public async Task RefreshAsync_SourceThrows_ThrowsAndCanRefreshAgain()
    {
        var broken = true;
        var (vm, _) = Make(_ => broken ? throw new InvalidOperationException("壊れた") : new DayLoadResult.Loaded(TwoGames()));

        await Assert.ThrowsAsync<InvalidOperationException>(() => vm.RefreshAsync());

        broken = false;
        await vm.RefreshAsync();
        Assert.Equal(2, vm.Games.Count);
    }

    // 出した値が変わったら，変わったと伝える（伝えないと，画面が更新されない）
    [Fact]
    public async Task RefreshAsync_Loaded_RaisesPropertyChangedForTheShownValues()
    {
        var (vm, _) = Make(Sequence(new DayLoadResult.NoDatabase(), new DayLoadResult.Loaded(TwoGames())));
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await vm.RefreshAsync();                                    // 知らせが出る
        Assert.Contains(nameof(DayViewModel.Message), raised);

        raised.Clear();
        await vm.RefreshAsync();                                    // 数字と行が出て，知らせが消える
        foreach (var name in new[]
        {
            nameof(DayViewModel.TotalText), nameof(DayViewModel.GamesPlayedText), nameof(DayViewModel.LaunchesText),
            nameof(DayViewModel.Games), nameof(DayViewModel.Sessions), nameof(DayViewModel.Message),
        })
        {
            Assert.Contains(name, raised);
        }
    }

    // 前の日へ移ると，その日を読み，追いかけるのをやめ，次の日へ進めるようになる
    [Fact]
    public async Task GoPreviousAsync_MovesBackOneDayAndStopsFollowing()
    {
        var (vm, source) = Make(_ => new DayLoadResult.NoDatabase());
        await vm.GoPreviousAsync();

        Assert.Equal(Dec21, vm.Date);
        Assert.False(vm.IsFollowingToday);
        Assert.True(vm.NextCommand.CanExecute(null));
        Assert.Equal(Dec21, source.Calls[^1]);
    }

    // 今日を見ているときは，次の日へ進めない（何も読まない）
    [Fact]
    public async Task GoNextAsync_OnToday_DoesNothing()
    {
        var (vm, source) = Make(_ => new DayLoadResult.NoDatabase());
        await vm.GoNextAsync();

        Assert.Equal(Dec22, vm.Date);
        Assert.Empty(source.Calls);
    }

    // 前の日から次の日へ進んで今日に着いたら，また今日を追いかける
    [Fact]
    public async Task GoNextAsync_BackToToday_FollowsAgain()
    {
        var (vm, _) = Make(_ => new DayLoadResult.NoDatabase());
        await vm.GoPreviousAsync();
        await vm.GoNextAsync();

        Assert.Equal(Dec22, vm.Date);
        Assert.True(vm.IsFollowingToday);
        Assert.False(vm.NextCommand.CanExecute(null));
    }

    // 3 日戻って 1 日だけ進んでも，まだ今日には着いていないので，今日を追いかけない（Tick が来ても読み直さない）
    [Fact]
    public async Task GoNextAsync_NotYetBackToToday_DoesNotFollowToday()
    {
        var (vm, source) = Make(_ => new DayLoadResult.NoDatabase());
        await vm.GoPreviousAsync();
        await vm.GoPreviousAsync();
        await vm.GoPreviousAsync();                                 // 12-19
        await vm.GoNextAsync();                                     // 12-20（今日は 12-22）
        source.Calls.Clear();

        await vm.TickAsync();

        Assert.Equal(Dec22.AddDays(-2), vm.Date);
        Assert.False(vm.IsFollowingToday);
        Assert.True(vm.NextCommand.CanExecute(null));
        Assert.Empty(source.Calls);
    }

    // 前の日を何日分か戻っていても，「今日」で今日へ戻り，また追いかける
    [Fact]
    public async Task GoTodayAsync_FromAPastDay_ReturnsToToday()
    {
        var (vm, source) = Make(_ => new DayLoadResult.NoDatabase());
        await vm.GoPreviousAsync();
        await vm.GoPreviousAsync();
        await vm.GoTodayAsync();

        Assert.Equal(Dec22, vm.Date);
        Assert.True(vm.IsFollowingToday);
        Assert.Equal(Dec22, source.Calls[^1]);
    }

    // 日付が変わると，次の日のコマンドの「実行できるか」が変わったと伝える．日付が変わらない読み直しでは伝えない
    [Fact]
    public async Task GoPreviousAsync_DateChanges_RaisesChangeNotifications()
    {
        var (vm, _) = Make(_ => new DayLoadResult.NoDatabase());
        var raised = new List<string?>();
        var canExecuteChanged = 0;
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.NextCommand.CanExecuteChanged += (_, _) => canExecuteChanged++;

        await vm.GoPreviousAsync();

        Assert.Contains(nameof(DayViewModel.Date), raised);
        Assert.Contains(nameof(DayViewModel.DateText), raised);
        Assert.Contains(nameof(DayViewModel.IsFollowingToday), raised);
        Assert.Equal(1, canExecuteChanged);

        await vm.RefreshAsync();                                    // 日付は変わらない
        Assert.Equal(1, canExecuteChanged);

        await vm.GoNextAsync();                                     // 今日へ戻る
        Assert.Equal(2, canExecuteChanged);
    }

    // 「前の日」のコマンドは，GoPreviousAsync と同じ動きをする（日付を移して，その日を読む）
    [Fact]
    public void PreviousCommand_Execute_MovesBackAndLoadsThatDay()
    {
        var (vm, source, loaded) = MakeSignaled();

        vm.PreviousCommand.Execute(null);

        Assert.Equal(Dec21, vm.Date);
        Assert.False(vm.IsFollowingToday);
        Assert.True(loaded.Wait(WaitLimit, TestContext.Current.CancellationToken));
        Assert.Equal([Dec21], source.Calls);
    }

    // 「次の日」のコマンドは，GoNextAsync と同じ動きをする（日付を進めて，その日を読む）
    [Fact]
    public async Task NextCommand_Execute_MovesForwardAndLoadsThatDay()
    {
        var (vm, source, loaded) = MakeSignaled();
        await vm.GoPreviousAsync();
        source.Calls.Clear();
        loaded.Reset();

        vm.NextCommand.Execute(null);

        Assert.Equal(Dec22, vm.Date);
        Assert.True(vm.IsFollowingToday);
        Assert.True(loaded.Wait(WaitLimit, TestContext.Current.CancellationToken));
        Assert.Equal([Dec22], source.Calls);
    }

    // 「今日」のコマンドは，GoTodayAsync と同じ動きをする（今日へ戻って，今日を読む）
    [Fact]
    public async Task TodayCommand_Execute_ReturnsToTodayAndLoadsIt()
    {
        var (vm, source, loaded) = MakeSignaled();
        await vm.GoPreviousAsync();
        await vm.GoPreviousAsync();
        source.Calls.Clear();
        loaded.Reset();

        vm.TodayCommand.Execute(null);

        Assert.Equal(Dec22, vm.Date);
        Assert.True(vm.IsFollowingToday);
        Assert.True(loaded.Wait(WaitLimit, TestContext.Current.CancellationToken));
        Assert.Equal([Dec22], source.Calls);
    }

    // 今日を追いかけている間は，Tick のたびに読み直す
    [Fact]
    public async Task TickAsync_FollowingToday_Reloads()
    {
        var (vm, source) = Make(_ => new DayLoadResult.NoDatabase());
        await vm.TickAsync();

        Assert.Equal([Dec22], source.Calls);
    }

    // 前の日を見ている間は，Tick が来ても読み直さない
    [Fact]
    public async Task TickAsync_LookingAtAPastDay_DoesNotReload()
    {
        var (vm, source) = Make(_ => new DayLoadResult.NoDatabase());
        await vm.GoPreviousAsync();
        source.Calls.Clear();

        await vm.TickAsync();

        Assert.Empty(source.Calls);
    }

    // 今日を追いかけている間に日が変わったら，新しい今日へ移って，その日を読む
    [Fact]
    public async Task TickAsync_DateChangedWhileFollowing_MovesToTheNewToday()
    {
        var (vm, source, clock) = MakeWithClock(_ => new DayLoadResult.NoDatabase());
        clock.Advance(TimeSpan.FromHours(2));                       // 12-23 の 1:00

        await vm.TickAsync();

        Assert.Equal(Dec23, vm.Date);
        Assert.Equal("2026-12-23（水）", vm.DateText);
        Assert.True(vm.IsFollowingToday);
        Assert.Equal(Dec23, source.Calls[^1]);
    }

    // 前の日を見ている間に日が変わっても，その日にとどまる
    [Fact]
    public async Task TickAsync_DateChangedWhileLookingAtAPastDay_StaysThere()
    {
        var (vm, _, clock) = MakeWithClock(_ => new DayLoadResult.NoDatabase());
        await vm.GoPreviousAsync();
        clock.Advance(TimeSpan.FromHours(2));

        await vm.TickAsync();

        Assert.Equal(Dec21, vm.Date);
    }

    // ウィンドウが前に出たときは，前の日を見ていても読み直す
    [Fact]
    public async Task ActivatedAsync_LookingAtAPastDay_Reloads()
    {
        var (vm, source) = Make(_ => new DayLoadResult.NoDatabase());
        await vm.GoPreviousAsync();
        source.Calls.Clear();

        await vm.ActivatedAsync();

        Assert.Equal([Dec21], source.Calls);
    }

    // 読んでいる途中に Tick が来ても，新しく読み始めない（2 回来ても，読むのは最初の 1 回だけ）
    [Fact]
    public async Task TickAsync_WhileALoadIsRunning_DoesNotStartAnother()
    {
        var gate = new Gate();
        var (vm, source) = Make(_ =>
        {
            gate.Enter();
            return new DayLoadResult.NoDatabase();
        });

        var running = vm.TickAsync();                               // 1 回目: 読み始めて，読み元の中で待たされる
        try
        {
            Assert.True(gate.WaitUntilEntered());
            await vm.TickAsync();
            await vm.TickAsync();
            Assert.Equal([Dec22], source.Calls);
        }
        finally
        {
            gate.Release();
        }

        await running;
        Assert.Equal([Dec22], source.Calls);
    }

    // 読んでいる間に前の日へ移ったら，終わったあとに，移った先の日をもう一度読んで，その内容を出す
    [Fact]
    public async Task GoPreviousAsync_WhileALoadIsRunning_EndsUpShowingTheNewDay()
    {
        var gate = new Gate();
        var loads = 0;
        var (vm, source) = Make(date =>
        {
            if (Interlocked.Increment(ref loads) == 1)
            {
                gate.Enter();                                       // 1 回目だけ待たせる
            }

            // 日付ごとに結果を変える．12-22 は A と B の 2 行，12-21 は A だけの 1 行
            return new DayLoadResult.Loaded(date == Dec21 ? Report(Closed(1, 1, At("10:00:00"), At("10:30:00"))) : TwoGames());
        });

        var running = vm.RefreshAsync();                            // 12-22 を読み始めて，読み元の中で待たされる
        try
        {
            Assert.True(gate.WaitUntilEntered());
            await vm.GoPreviousAsync();                             // 読んでいる途中に，前の日へ移る
            Assert.Equal(Dec21, vm.Date);
        }
        finally
        {
            gate.Release();
        }

        await running;

        Assert.Equal([Dec22, Dec21], source.Calls);
        Assert.Equal(["A"], vm.Games.Select(g => g.Name));
        Assert.Equal("0:30", vm.Games[0].TimeText);
    }

    // 値を書き換えて通知するのは，読み終えて呼び出し元の文脈（UI のスレッド）に戻ってから．読んだ別のスレッドでは書き換えない
    [Fact]
    public void RefreshAsync_WithASynchronizationContext_ChangesValuesOnThatContext()
    {
        // STA の外のテストなので，取り付けた文脈は，終わるときに元へ戻す（共有の PumpContext の説明のとおり）．
        var original = SynchronizationContext.Current;
        var context = PumpContext.Attach();
        try
        {
            var (vm, _) = Make(_ => new DayLoadResult.Loaded(TwoGames()));
            var callerThread = Environment.CurrentManagedThreadId;
            var raisedOn = new List<int>();
            vm.PropertyChanged += (_, _) => raisedOn.Add(Environment.CurrentManagedThreadId);

            var task = vm.RefreshAsync();                           // 読むのは別のスレッド．戻りは，この文脈に Post される
            context.RunUntil(task);

            Assert.True(task.IsCompletedSuccessfully);
            Assert.NotEmpty(raisedOn);
            Assert.All(raisedOn, thread => Assert.Equal(callerThread, thread));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(original);
        }
    }

    // 読んでいる間に日付が変わったら，読めた古い日の内容は出さない（新しい日付の下に，古い日の内容を出さない）
    [Fact]
    public async Task GoPreviousAsync_WhileALoadIsRunning_NeverShowsTheOldDaysResult()
    {
        var gate = new Gate();
        var loads = 0;
        var (vm, _) = Make(date =>
        {
            if (Interlocked.Increment(ref loads) == 1)
            {
                gate.Enter();
            }

            return new DayLoadResult.Loaded(date == Dec21 ? Report(Closed(1, 1, At("10:00:00"), At("10:30:00"))) : TwoGames());
        });

        // 行が差し替わるたびに，そのときの行のゲーム名を覚える
        var shown = new List<string>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DayViewModel.Games))
            {
                shown.Add(string.Join(",", vm.Games.Select(g => g.Name)));
            }
        };

        var running = vm.RefreshAsync();
        try
        {
            Assert.True(gate.WaitUntilEntered());
            await vm.GoPreviousAsync();
        }
        finally
        {
            gate.Release();
        }

        await running;

        Assert.Equal(["A"], shown);                                 // 12-22 の結果（A と B）は，一度も出ていない
    }

    // ここから下は，ほかの画面から，日を指して開く入口（Show）

    // 過ぎた日を指して開くと，その日を見て，今日は追いかけない
    [Fact]
    public void Show_PastDay_ShowsItWithoutFollowing()
    {
        var (vm, _) = Make(_ => new DayLoadResult.NoDatabase());

        vm.Show(Dec21);

        Assert.Equal(Dec21, vm.Date);
        Assert.False(vm.IsFollowingToday);
    }

    // 前の日を見ていても，今日を指して開くと，今日を追いかける
    [Fact]
    public async Task Show_Today_FollowsToday()
    {
        var (vm, _) = Make(_ => new DayLoadResult.NoDatabase());
        await vm.GoPreviousAsync();

        vm.Show(Dec22);

        Assert.Equal(Dec22, vm.Date);
        Assert.True(vm.IsFollowingToday);
        Assert.False(vm.NextCommand.CanExecute(null));
    }

    // 今日より先を指されたら，今日にして，追いかける
    [Fact]
    public async Task Show_DayAfterToday_ShowsToday()
    {
        var (vm, _) = Make(_ => new DayLoadResult.NoDatabase());
        await vm.GoPreviousAsync();

        vm.Show(Dec23);

        Assert.Equal(Dec22, vm.Date);
        Assert.True(vm.IsFollowingToday);
    }

    // 日付が変わったあとに，前の今日を指して開くと，過ぎた日として見せる（追いかけない）
    [Fact]
    public void Show_TheFormerTodayAfterTheDateChanged_ShowsItWithoutFollowing()
    {
        var (vm, _, clock) = MakeWithClock(_ => new DayLoadResult.NoDatabase());
        clock.Advance(TimeSpan.FromHours(2));                       // 12-23 の 1:00

        vm.Show(Dec22);

        Assert.Equal(Dec22, vm.Date);
        Assert.False(vm.IsFollowingToday);
        Assert.True(vm.NextCommand.CanExecute(null));
    }

    // 指して開くだけでは読まない（枠が，この画面を選んだときの読み直しで，指した日を 1 回読む）
    [Fact]
    public async Task Show_ReadsNothing()
    {
        var (vm, source, loaded) = MakeSignaled();

        vm.Show(Dec21);
        // 別のスレッドで読み始めていれば，少し待つ間に呼ばれる（正しければ，何も起きないまま待ち終わる）
        Assert.False(loaded.Wait(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken));
        Assert.Empty(source.Calls);

        await vm.RefreshAsync();
        Assert.Equal([Dec21], source.Calls);
    }

    // 指して開くと，日付の文字が替わり，「次の日」が実行できるようになって，そのことを伝える
    [Fact]
    public void Show_ChangesTheDateTextAndTheNextCommand()
    {
        var (vm, _) = Make(_ => new DayLoadResult.NoDatabase());
        var raised = new List<string?>();
        var canExecuteChanged = 0;
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.NextCommand.CanExecuteChanged += (_, _) => canExecuteChanged++;
        Assert.False(vm.NextCommand.CanExecute(null));

        vm.Show(Dec21);

        Assert.Equal("2026-12-21（月）", vm.DateText);
        Assert.Contains(nameof(DayViewModel.DateText), raised);
        Assert.True(vm.NextCommand.CanExecute(null));
        Assert.Equal(1, canExecuteChanged);
    }

    // 読んでいる間に指して開くと，読めた前の日の内容は出さず，指した日を読み直して，その内容を出す
    [Fact]
    public async Task Show_WhileALoadIsRunning_EndsUpShowingTheShownDay()
    {
        var gate = new Gate();
        var loads = 0;
        var (vm, source) = Make(date =>
        {
            if (Interlocked.Increment(ref loads) == 1)
            {
                gate.Enter();                                       // 1 回目だけ待たせる
            }

            // 日付ごとに結果を変える．12-22 は A と B の 2 行，12-21 は A だけの 1 行
            return new DayLoadResult.Loaded(date == Dec21 ? Report(Closed(1, 1, At("10:00:00"), At("10:30:00"))) : TwoGames());
        });
        var shown = new List<string>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DayViewModel.Games))
            {
                shown.Add(string.Join(",", vm.Games.Select(g => g.Name)));
            }
        };

        var running = vm.RefreshAsync();                            // 12-22 を読み始めて，読み元の中で待たされる
        try
        {
            Assert.True(gate.WaitUntilEntered());
            vm.Show(Dec21);                                         // 読んでいる途中に，指して開く
            await vm.RefreshAsync();                                // 枠の読み直し．読んでいる途中なので，何も読み始めない
            Assert.Equal([Dec22], source.Calls);
        }
        finally
        {
            gate.Release();
        }

        await running;

        Assert.Equal([Dec22, Dec21], source.Calls);
        Assert.Equal(["A"], shown);                                 // 12-22 の結果（A と B）は，一度も出ていない
        Assert.Equal("2026-12-21（月）", vm.DateText);
        Assert.Equal("0:30", Assert.Single(vm.Games).TimeText);
    }
}
