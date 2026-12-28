using System.Globalization;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Viewer.Charts;
using YuukaDev.PlayLedger.Viewer.Mvvm;

namespace YuukaDev.PlayLedger.Viewer.Periods;

/// <summary>
/// 週・月の画面に出す値（期間の名前，上の数字，凡例，図，行，知らせの文言）を作り，期間の移動と読み直しを受け持つ．
/// 画面の部品には触れない（<c>INotifyPropertyChanged</c> と <c>ICommand</c> だけを使う）．
/// UI のスレッドから使う．読むのは別のスレッドで行うが，値を書き換えて通知するのは，読み終えて呼び出し元の文脈に戻ってから．
/// </summary>
public sealed class PeriodViewModel : ObservableObject, IRefreshable
{
    /// <summary>出せる数字がないところの書き方．どの言語でも同じなので，文言のファイルには置かない．</summary>
    private const string NoValueText = "—";

    /// <summary>
    /// 行がないときの一覧．XAML が <c>Games.Count</c> を見るので，<c>Count</c> を持つ型にする
    /// （配列には，公開された <c>Count</c> がなく，結び付けが働かない）．
    /// </summary>
    private static readonly IReadOnlyList<PeriodGameRowViewModel> NoGames = new List<PeriodGameRowViewModel>();

    private readonly IPeriodReportSource _source;
    private readonly DisplayFormat _format;
    private readonly Localizer _text;
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _zone;
    private readonly Action<DateOnly> _openDay;

    /// <summary>読み直しのループ．見ているものは，単位と基準の日（期間そのものではない）．</summary>
    private readonly ReloadLoop<(PeriodUnit Unit, DateOnly Anchor), PeriodLoadResult> _reload;

    private PeriodUnit _unit;
    private DateOnly _anchor;
    private bool _isFollowingToday;
    private string _totalText;
    private string _perDayText = NoValueText;
    private string _daysPlayedText = NoValueText;
    private string _launchesText;
    private IReadOnlyList<PeriodLegendItem> _legend = [];
    private StackedBarChartModel? _chart;
    private IReadOnlyList<PeriodGameRowViewModel> _games = NoGames;
    private string? _message;

    /// <summary>いま出している内容は，どの期間を読めたものか．まだ読めていない，または読めなかったときは null．</summary>
    private Period? _shownPeriod;

    /// <summary>前の知らせ（<see cref="TickAsync"/>）のときの今日．変わったら，「▶」が使えるかどうかを伝え直す．</summary>
    private DateOnly _knownToday;

    /// <summary>前に読み始めたときの時刻（<see cref="TimeProvider.GetTimestamp"/> の値）．まだ読んでいなければ null．</summary>
    private long? _loadStartedAt;

    /// <summary>
    /// 作る．<paramref name="initial"/> が前の期間を見ていた状態なら，それを引き継いで，今日は追いかけない．
    /// それ以外は，単位だけを引き継いで（なければ週），今日を見て，今日を追いかける．何も読まない（読むのは <see cref="RefreshAsync"/> から）．
    /// </summary>
    /// <param name="source">期間の集計の読み元．</param>
    /// <param name="format">時間・日付・割合の書き方．</param>
    /// <param name="text">画面に出す文言．</param>
    /// <param name="time">いまの時刻の元．</param>
    /// <param name="zone">日の区切りに使うタイムゾーン．</param>
    /// <param name="openDay">日の棒を選んだときに呼ぶ（その日の「日」の画面へ移る頼み）．</param>
    /// <param name="initial">
    /// 作り直す前の状態（<see cref="State"/>）．null なら，週で，今日を見て，追いかける．
    /// 追いかけていたなら，渡された基準の日が古くても，今日を見て，追いかける．基準の日が今日より先なら（時計が戻った），今日を見て，追いかける．
    /// </param>
    public PeriodViewModel(
        IPeriodReportSource source, DisplayFormat format, Localizer text, TimeProvider time, TimeZoneInfo zone,
        Action<DateOnly> openDay, PeriodViewState? initial = null)
    {
        _source = source;
        _format = format;
        _text = text;
        _time = time;
        _zone = zone;
        _openDay = openDay;
        _reload = new ReloadLoop<(PeriodUnit Unit, DateOnly Anchor), PeriodLoadResult>(
            () => (Unit, Anchor),
            PrepareLoad,
            (key, result) => ShowResult(Period.Containing(key.Unit, key.Anchor), result));

        var today = Today;
        var start = initial is { IsFollowingToday: false } && initial.Anchor <= today
            ? initial
            : new PeriodViewState(initial?.Unit ?? PeriodUnit.Week, today, IsFollowingToday: true);

        // 最初は何も読んでいない．数字は，出せるものがないときの形にしておく（読めたら書き換わる）．
        _unit = start.Unit;
        _anchor = start.Anchor;
        _isFollowingToday = start.IsFollowingToday;
        _knownToday = today;
        _totalText = ZeroTotalText;
        _launchesText = ZeroLaunchesText;

        // コマンドの処理は戻り値のない Action なので，async の例外は握りつぶさずに UI の文脈へ流す
        // （画面全体の，未処理の例外の扱いに任せる）．
        WeekCommand = new RelayCommand(async () => await SelectUnitAsync(PeriodUnit.Week));
        MonthCommand = new RelayCommand(async () => await SelectUnitAsync(PeriodUnit.Month));
        PreviousCommand = new RelayCommand(async () => await GoPreviousAsync());
        NextCommand = new RelayCommand(async () => await GoNextAsync(), () => CanGoNext);
        CurrentCommand = new RelayCommand(async () => await GoCurrentAsync());
    }

    /// <summary>期間の単位（週か月）．</summary>
    public PeriodUnit Unit
    {
        get => _unit;
        private set => Set(ref _unit, value);
    }

    /// <summary>基準の日．この日を含む期間を見ている．</summary>
    public DateOnly Anchor
    {
        get => _anchor;
        private set => Set(ref _anchor, value);
    }

    /// <summary>今日を追いかけているか．最初は true（作り直したときは，引き継いだ状態）．前の期間へ移ると false，今日を含む期間へ着くと true．</summary>
    public bool IsFollowingToday
    {
        get => _isFollowingToday;
        private set => Set(ref _isFollowingToday, value);
    }

    /// <summary>見ている期間（基準の日を含む週か月）．</summary>
    public Period Period => Period.Containing(Unit, Anchor);

    /// <summary>単位，基準の日，今日を追いかけているか．作り直すときに，次の画面へ渡す．</summary>
    public PeriodViewState State => new(Unit, Anchor, IsFollowingToday);

    /// <summary>単位が週か（「週」のボタンの選ばれた状態）．</summary>
    public bool IsWeek => Unit == PeriodUnit.Week;

    /// <summary>単位が月か（「月」のボタンの選ばれた状態）．</summary>
    public bool IsMonth => Unit == PeriodUnit.Month;

    /// <summary>見ている期間の名前（「2026-12-21（月）〜 12-27（日）」「2026 年 12 月」）．</summary>
    public string PeriodText => Unit == PeriodUnit.Week ? _format.WeekRange(Period.First, Period.Last) : _format.Month(Period.First);

    /// <summary>「◀」のツールチップ（「前の週」「前の月」）．</summary>
    public string PreviousToolTip => Unit == PeriodUnit.Week ? _text["viewer.period.previous.week"] : _text["viewer.period.previous.month"];

    /// <summary>「▶」のツールチップ（「次の週」「次の月」）．</summary>
    public string NextToolTip => Unit == PeriodUnit.Week ? _text["viewer.period.next.week"] : _text["viewer.period.next.month"];

    /// <summary>今日を含む期間へ移るボタンの文字（「今週」「今月」）．</summary>
    public string CurrentText => Unit == PeriodUnit.Week ? _text["viewer.period.current.week"] : _text["viewer.period.current.month"];

    /// <summary>期間の合計（「4 時間 30 分」）．</summary>
    public string TotalText
    {
        get => _totalText;
        private set => Set(ref _totalText, value);
    }

    /// <summary>1 日あたり（「2 時間 15 分」）．数える日がなければ「—」．</summary>
    public string PerDayText
    {
        get => _perDayText;
        private set => Set(ref _perDayText, value);
    }

    /// <summary>遊んだ日（「1 / 2 日」）．数える日がなければ「—」．</summary>
    public string DaysPlayedText
    {
        get => _daysPlayedText;
        private set => Set(ref _daysPlayedText, value);
    }

    /// <summary>期間の中で起動した回数（「3 回」）．</summary>
    public string LaunchesText
    {
        get => _launchesText;
        private set => Set(ref _launchesText, value);
    }

    /// <summary>凡例．色を持つゲームを順位の順に，そのあと「その他」．</summary>
    public IReadOnlyList<PeriodLegendItem> Legend
    {
        get => _legend;
        private set => Set(ref _legend, value);
    }

    /// <summary>日ごとの積み上げ棒の図．読めた集計を出している間だけあり，それ以外は null．</summary>
    public StackedBarChartModel? Chart
    {
        get => _chart;
        private set => Set(ref _chart, value);
    }

    /// <summary>表の行．時間の多い順．</summary>
    public IReadOnlyList<PeriodGameRowViewModel> Games
    {
        get => _games;
        private set => Set(ref _games, value);
    }

    /// <summary>記録がない・読めない，の知らせ．出すものがなければ null．</summary>
    public string? Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    /// <summary>単位を週にする．<see cref="SelectUnitAsync"/> を呼ぶ．</summary>
    public RelayCommand WeekCommand { get; }

    /// <summary>単位を月にする．<see cref="SelectUnitAsync"/> を呼ぶ．</summary>
    public RelayCommand MonthCommand { get; }

    /// <summary>前の期間へ移る．<see cref="GoPreviousAsync"/> を呼ぶ．</summary>
    public RelayCommand PreviousCommand { get; }

    /// <summary>次の期間へ移る．<see cref="GoNextAsync"/> を呼ぶ．今日を含む期間を見ている間は，実行できない．</summary>
    public RelayCommand NextCommand { get; }

    /// <summary>今日を含む期間へ移る．<see cref="GoCurrentAsync"/> を呼ぶ．</summary>
    public RelayCommand CurrentCommand { get; }

    /// <summary>いまの時刻が，タイムゾーンで何日にあたるか．</summary>
    private DateOnly Today => DayRange.DateOf(_time.GetUtcNow(), _zone);

    /// <summary>次の期間へ進めるか（見ている期間が，今日より前に終わっているか）．</summary>
    private bool CanGoNext => Period.Last < Today;

    /// <summary>まだ一度も読んでいないか，前に読み始めてから <see cref="ViewerDefaults.PeriodRefreshInterval"/> 以上たった．</summary>
    private bool IsRefreshDue =>
        _loadStartedAt is not { } startedAt || _time.GetElapsedTime(startedAt) >= ViewerDefaults.PeriodRefreshInterval;

    private string ZeroTotalText => _format.DurationLong(TimeSpan.Zero);

    private string ZeroLaunchesText => LaunchesTextOf(0);

    /// <summary>単位を替えて，その期間を読む．基準の日と，今日を追いかけるかは変えない．同じ単位なら何もしない．</summary>
    /// <param name="unit">新しい単位．</param>
    public async Task SelectUnitAsync(PeriodUnit unit)
    {
        if (unit == Unit)
        {
            return;
        }

        MoveTo(unit, Anchor, IsFollowingToday);
        await RefreshAsync();
    }

    /// <summary>前の期間へ移って，その期間を読む．</summary>
    public Task GoPreviousAsync() => ShiftAsync(-1);

    /// <summary>次の期間へ移って，その期間を読む．今日を含む期間を見ている間は，何もしない．</summary>
    public async Task GoNextAsync()
    {
        if (!CanGoNext)
        {
            return;
        }

        await ShiftAsync(1);
    }

    /// <summary>今日を含む期間へ移って，読む．また今日を追いかける．</summary>
    public async Task GoCurrentAsync()
    {
        MoveTo(Unit, Today, following: true);
        await RefreshAsync();
    }

    /// <summary>
    /// ほかの画面から，月を指して開く入口．単位を月にして，その月を見せる．今月なら，今日を基準の日にして，追いかける．今月より先を指されたら，今月にする．
    /// それ以外は，その月の 1 日を基準の日にして，追いかけない．ここでは読まない（枠が，この画面を選んだときの読み直しで読む）．
    /// </summary>
    /// <param name="dayInTheMonth">開く月の中の日（どの日でもよい）．</param>
    public void ShowMonth(DateOnly dayInTheMonth)
    {
        var today = Today;
        var first = Period.Containing(PeriodUnit.Month, dayInTheMonth).First;
        var isPast = first < Period.Containing(PeriodUnit.Month, today).First;
        MoveTo(PeriodUnit.Month, isPast ? first : today, following: !isPast);
    }

    /// <summary>
    /// 見ている期間を読み直す．読んでいる途中に呼ばれたら，新しく読み始めない．
    /// ただし，読んでいる間に単位か基準の日が変わっていたら，その結果は出さずに，終わったあとにいまの期間をもう一度読む．
    /// </summary>
    public Task RefreshAsync() => _reload.RunAsync();

    /// <summary>
    /// 一定の間隔で呼ぶ．今日を追いかけていて，今日が基準の日と違えば，新しい今日へ移って読む．
    /// そうでなければ，見ている期間が今日を含み，前に読み始めてから <see cref="ViewerDefaults.PeriodRefreshInterval"/> 以上たっていれば，読み直す．
    /// </summary>
    public async Task TickAsync()
    {
        var today = Today;

        // 今日が変わると，追いかけていなくても，「▶」が使えるかどうかが変わりうる（見ている期間が今日を含まなくなる）．
        if (today != _knownToday)
        {
            _knownToday = today;
            NextCommand.RaiseCanExecuteChanged();
        }

        if (IsFollowingToday && Anchor != today)
        {
            MoveTo(Unit, today, following: true);
        }
        else if (!Period.Contains(today) || !IsRefreshDue)
        {
            return;
        }

        await RefreshAsync();
    }

    /// <summary>ウィンドウが前に出たときに呼ぶ．どの期間を見ていても，読み直す．</summary>
    public Task ActivatedAsync() => RefreshAsync();

    /// <summary>
    /// 基準の日を <paramref name="steps"/> 期間ぶん動かして読む．動かした先の期間が今日を含むなら，基準の日を今日にして追いかけ，
    /// 含まなければ追いかけない．
    /// </summary>
    private async Task ShiftAsync(int steps)
    {
        var today = Today;
        var anchor = Period.Shift(Unit, Anchor, steps);
        var containsToday = Period.Containing(Unit, anchor).Contains(today);
        MoveTo(Unit, containsToday ? today : anchor, containsToday);
        await RefreshAsync();
    }

    /// <summary>見る期間（単位と基準の日）と，追いかけるかを変える．単位か基準の日が変わったら，期間で決まる値と，「▶」が使えるかを伝える．</summary>
    private void MoveTo(PeriodUnit unit, DateOnly anchor, bool following)
    {
        var changed = unit != Unit || anchor != Anchor;
        Unit = unit;
        Anchor = anchor;
        IsFollowingToday = following;

        if (!changed)
        {
            return;
        }

        Raise(nameof(Period));
        Raise(nameof(IsWeek));
        Raise(nameof(IsMonth));
        Raise(nameof(PeriodText));
        Raise(nameof(PreviousToolTip));
        Raise(nameof(NextToolTip));
        Raise(nameof(CurrentText));
        NextCommand.RaiseCanExecuteChanged();
    }

    /// <summary>読む前の支度．いまの時刻と読み始めの時刻を取って，別のスレッドで呼ぶ読む関数を返す．</summary>
    /// <param name="key">読む期間の，単位と基準の日．</param>
    private Func<PeriodLoadResult> PrepareLoad((PeriodUnit Unit, DateOnly Anchor) key)
    {
        var period = Period.Containing(key.Unit, key.Anchor);
        var nowUtc = _time.GetUtcNow();
        _loadStartedAt = _time.GetTimestamp();
        return () => _source.Load(period, nowUtc);
    }

    /// <summary>読んだ結果を，出す値にする．</summary>
    /// <param name="period">読んだ期間．</param>
    /// <param name="result">読んだ結果．</param>
    private void ShowResult(Period period, PeriodLoadResult result)
    {
        if (result is PeriodLoadResult.Loaded loaded)
        {
            ShowReport(loaded.Report);
            _shownPeriod = period;
            Message = loaded.Report.Games.Count == 0 && loaded.Report.Launches == 0 ? _text["viewer.period.no_sessions"] : null;
            return;
        }

        // 同じ期間の内容を出しているなら，それを残す（読めない間も，前に読めた内容は役に立つ）．
        var keepsShown = LoadFailure.KeepsShown(result.Kind, _shownPeriod == period);
        var message = LoadFailure.MessageOf(result.Kind, keepsShown, _text);
        if (keepsShown)
        {
            Message = message;
        }
        else
        {
            ShowNothing(message);
        }
    }

    /// <summary>集計の数字，凡例，図，行を出す．</summary>
    private void ShowReport(PeriodReport report)
    {
        TotalText = _format.DurationLong(report.Total);
        PerDayText = report.PerDay is { } perDay ? _format.DurationLong(perDay) : NoValueText;
        DaysPlayedText = report.CountedDays == 0 ? NoValueText : Format("viewer.period.days_of", report.DaysPlayed, report.CountedDays);
        LaunchesText = LaunchesTextOf(report.Launches);
        Legend = PeriodChart.Legend(report, _text);
        Games = report.Games.Select(row => BuildGameRow(row)).ToList();
        Chart = PeriodChart.Build(report, _format, _text, date => new RelayCommand(() => _openDay(date)));
    }

    /// <summary>数字を出せないときの形にし，凡例・図・行を空にして，知らせだけを出す．</summary>
    private void ShowNothing(string message)
    {
        _shownPeriod = null;
        TotalText = ZeroTotalText;
        PerDayText = NoValueText;
        DaysPlayedText = NoValueText;
        LaunchesText = ZeroLaunchesText;
        Legend = [];
        Games = NoGames;
        Chart = null;
        Message = message;
    }

    private PeriodGameRowViewModel BuildGameRow(PeriodGameRow row) => new(
        row.Game.DisplayName, GameTag.Of(row.Game, _text), row.SeriesIndex, _format.DurationShort(row.Time),
        _format.Percent(row.SharePercent), LaunchesTextOf(row.Launches), Format("viewer.period.day_count", row.DaysPlayed));

    private string LaunchesTextOf(int count) => Format("viewer.day.launch_count", count);

    /// <summary>文言のキーを引き，値を差し込む（Core と同じ書き方）．</summary>
    private string Format(string key, params object[] values) =>
        string.Format(CultureInfo.InvariantCulture, _text[key], values);
}
