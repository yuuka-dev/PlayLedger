using System.Globalization;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Viewer.Charts;
using YuukaDev.PlayLedger.Viewer.Mvvm;
using YuukaDev.PlayLedger.Viewer.Periods;

namespace YuukaDev.PlayLedger.Viewer.Highlights;

/// <summary>
/// 年間ハイライトの画面に出す値（4 つの枠，凡例，図，最長連続の枠，表，知らせの文言）を作り，年と通算の切り替えと読み直しを受け持つ．
/// 画面の部品には触れない（<c>INotifyPropertyChanged</c> と <c>ICommand</c> だけを使う）．
/// UI のスレッドから使う．読むのは別のスレッドで行うが，値を書き換えて通知するのは，読み終えて呼び出し元の文脈に戻ってから．
/// </summary>
public sealed class HighlightViewModel : ObservableObject, IRefreshable
{
    /// <summary>
    /// 行がないときの一覧．XAML が <c>Games.Count</c> を見るので，<c>Count</c> を持つ型にする
    /// （配列には，公開された <c>Count</c> がなく，結び付けが働かない）．
    /// </summary>
    private static readonly IReadOnlyList<HighlightGameRowViewModel> NoGames = new List<HighlightGameRowViewModel>();

    private readonly IHighlightReportSource _source;
    private readonly DisplayFormat _format;
    private readonly Localizer _text;
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _zone;
    private readonly Action<DateOnly> _openMonth;

    /// <summary>読み直しのループ．見ているものは，年（通算は null）．</summary>
    private readonly ReloadLoop<int?, HighlightLoadResult> _reload;

    private int? _year;
    private bool _isFollowingThisYear;
    private IReadOnlyList<int> _years = [];
    private string _totalText;
    private string _gamesPlayedText;
    private string? _newGamesText;
    private string _launchesText;
    private string _streakText;
    private string? _streakRangeText;
    private IReadOnlyList<PeriodLegendItem> _legend = [];
    private StackedBarChartModel? _chart;
    private HighlightStreakViewModel? _streak;
    private IReadOnlyList<HighlightGameRowViewModel> _games = NoGames;
    private string? _moreText;
    private string? _message;

    /// <summary>読めた集計の全部の行．画面に出す行（<see cref="Games"/>）は，ここから取る．</summary>
    private IReadOnlyList<HighlightGameRowViewModel> _allGames = NoGames;

    /// <summary>表を開いて，全部の行を出しているか．</summary>
    private bool _isExpanded;

    /// <summary>最後に読めた集計の，記録のいちばん古い日．まだ読めていないか，記録がなければ null．</summary>
    private DateOnly? _firstRecordedDay;

    /// <summary>読めた内容を出しているか．通算の年（<see cref="_shownYear"/>）は null なので，「何も出していない」と分けて持つ．</summary>
    private bool _isShowingReport;

    /// <summary>いま出している内容は，どの年を読めたものか（通算は null）．<see cref="_isShowingReport"/> が真の間だけ意味がある．</summary>
    private int? _shownYear;

    /// <summary>前の知らせ（<see cref="TickAsync"/>）のときの今年．変わったら，年の選択肢を作り直す．</summary>
    private int _knownThisYear;

    /// <summary>前に読み始めたときの時刻（<see cref="TimeProvider.GetTimestamp"/> の値）．まだ読んでいなければ null．</summary>
    private long? _loadStartedAt;

    /// <summary>
    /// 作る．<paramref name="initial"/> が通算か過去の年を見ていた状態なら，それを引き継ぐ．
    /// それ以外は，今年を見て，今年を追いかける．何も読まない（読むのは <see cref="RefreshAsync"/> から）．
    /// </summary>
    /// <param name="source">年間ハイライトの集計の読み元．</param>
    /// <param name="format">時間・日付・割合の書き方．</param>
    /// <param name="text">画面に出す文言．</param>
    /// <param name="time">いまの時刻の元．</param>
    /// <param name="zone">日の区切りに使うタイムゾーン．</param>
    /// <param name="openMonth">月の棒を選んだときに呼ぶ（「週・月」の画面の，その月へ移る頼み．渡すのは，その月の 1 日）．</param>
    /// <param name="initial">
    /// 作り直す前の状態（<see cref="State"/>）．null なら，今年を見て，追いかける．
    /// 追いかけていたなら，渡された年が古くても，今年．年が今年より先なら（時計が戻った），今年．
    /// </param>
    public HighlightViewModel(
        IHighlightReportSource source, DisplayFormat format, Localizer text, TimeProvider time, TimeZoneInfo zone,
        Action<DateOnly> openMonth, HighlightViewState? initial = null)
    {
        _source = source;
        _format = format;
        _text = text;
        _time = time;
        _zone = zone;
        _openMonth = openMonth;
        _reload = new ReloadLoop<int?, HighlightLoadResult>(() => Year, PrepareLoad, ShowResult);

        var thisYear = ThisYear;
        var keeps = initial is { IsFollowingThisYear: false } && !(initial.Year > thisYear);
        _year = keeps ? initial!.Year : thisYear;
        _isFollowingThisYear = !keeps;
        _knownThisYear = thisYear;

        // 最初は何も読んでいない．数字は 0 の形にしておく（読めたら書き換わる）．
        _totalText = ZeroTotalText;
        _gamesPlayedText = ZeroGamesPlayedText;
        _newGamesText = ZeroNewGamesText;
        _launchesText = ZeroLaunchesText;
        _streakText = ZeroStreakText;
        RefreshYears();

        // コマンドの処理は戻り値のない Action なので，async の例外は握りつぶさずに UI の文脈へ流す
        // （画面全体の，未処理の例外の扱いに任せる）．
        AllTimeCommand = new RelayCommand(async () => await SelectAllTimeAsync());
        ToggleMoreCommand = new RelayCommand(ToggleMore);
    }

    /// <summary>見ている年．通算は null．</summary>
    public int? Year
    {
        get => _year;
        private set => Set(ref _year, value);
    }

    /// <summary>今年を追いかけているか．今年を見ている間は true，過去の年と通算は false．</summary>
    public bool IsFollowingThisYear
    {
        get => _isFollowingThisYear;
        private set => Set(ref _isFollowingThisYear, value);
    }

    /// <summary>見ている年と，今年を追いかけているか．作り直すときに，次の画面へ渡す．</summary>
    public HighlightViewState State => new(Year, IsFollowingThisYear);

    /// <summary>通算を見ているか（「通算」のボタンの選ばれた状態）．</summary>
    public bool IsAllTime => Year is null;

    /// <summary>年の選択肢．今年から，記録のいちばん古い年（それより古い年を見ていれば，その年）まで．新しい年が上．</summary>
    public IReadOnlyList<int> Years
    {
        get => _years;
        private set => Set(ref _years, value);
    }

    /// <summary>
    /// 年を選ぶ部品の選択．通算の間は null．入れると <see cref="SelectYearAsync"/> を呼ぶ．
    /// null は受け付けない（部品は，一覧が替わると null を書き戻すため．通算へ移るのは <see cref="AllTimeCommand"/> だけ）．
    /// </summary>
    public int? SelectedYear
    {
        get => Year;
        set
        {
            if (value is { } year)
            {
                SelectFromBox(year);
            }
        }
    }

    /// <summary>通算へ移る．<see cref="SelectAllTimeAsync"/> を呼ぶ．</summary>
    public RelayCommand AllTimeCommand { get; }

    /// <summary>期間の合計（「812 時間 14 分」）．</summary>
    public string TotalText
    {
        get => _totalText;
        private set => Set(ref _totalText, value);
    }

    /// <summary>遊んだゲームの数（「41」）．</summary>
    public string GamesPlayedText
    {
        get => _gamesPlayedText;
        private set => Set(ref _gamesPlayedText, value);
    }

    /// <summary>そのうちの新しいゲームの数（「うち新しいゲーム 12」）．通算は null．</summary>
    public string? NewGamesText
    {
        get => _newGamesText;
        private set => Set(ref _newGamesText, value);
    }

    /// <summary>期間の中で起動した回数（「1,204 回」）．</summary>
    public string LaunchesText
    {
        get => _launchesText;
        private set => Set(ref _launchesText, value);
    }

    /// <summary>最長の連続日数（「23 日」）．</summary>
    public string StreakText
    {
        get => _streakText;
        private set => Set(ref _streakText, value);
    }

    /// <summary>最長連続の期間（「3/2〜3/24」．通算は年つき）．0 日なら null．</summary>
    public string? StreakRangeText
    {
        get => _streakRangeText;
        private set => Set(ref _streakRangeText, value);
    }

    /// <summary>図の題（「月ごとの移り変わり」「年ごとの移り変わり」）．</summary>
    public string ChartTitle => IsAllTime ? _text["viewer.highlight.chart_title.years"] : _text["viewer.highlight.chart_title.months"];

    /// <summary>図の説明．</summary>
    public string ChartCaption =>
        IsAllTime ? _text["viewer.highlight.chart_caption.years"] : _text["viewer.highlight.chart_caption.months"];

    /// <summary>凡例．色を持つゲームを色の番号の順に，そのあと「その他」（どこかの棒に「その他」の区分があるときだけ）．</summary>
    public IReadOnlyList<PeriodLegendItem> Legend
    {
        get => _legend;
        private set => Set(ref _legend, value);
    }

    /// <summary>月ごと（通算は年ごと）の積み上げ棒の図．読めた集計を出している間だけあり，それ以外は null．</summary>
    public StackedBarChartModel? Chart
    {
        get => _chart;
        private set => Set(ref _chart, value);
    }

    /// <summary>最長連続の枠．最長連続が 0 日か，読めた集計がなければ null．</summary>
    public HighlightStreakViewModel? Streak
    {
        get => _streak;
        private set => Set(ref _streak, value);
    }

    /// <summary>いま出している表の行（上位だけ，または全部）．時間の多い順．</summary>
    public IReadOnlyList<HighlightGameRowViewModel> Games
    {
        get => _games;
        private set => Set(ref _games, value);
    }

    /// <summary>表の開け閉めのボタンの文字（「ほか 35 本を表示」「上位だけを表示」）．行が少なくて要らないときは null．</summary>
    public string? MoreText
    {
        get => _moreText;
        private set => Set(ref _moreText, value);
    }

    /// <summary>表の開け閉めを入れ替える．</summary>
    public RelayCommand ToggleMoreCommand { get; }

    /// <summary>記録がない・読めない，の知らせ．出すものがなければ null．</summary>
    public string? Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    /// <summary>いまの時刻が，タイムゾーンで何年にあたるか．</summary>
    private int ThisYear => DayRange.DateOf(_time.GetUtcNow(), _zone).Year;

    /// <summary>まだ一度も読んでいないか，前に読み始めてから <see cref="ViewerDefaults.PeriodRefreshInterval"/> 以上たった．</summary>
    private bool IsRefreshDue =>
        _loadStartedAt is not { } startedAt || _time.GetElapsedTime(startedAt) >= ViewerDefaults.PeriodRefreshInterval;

    private string ZeroTotalText => _format.DurationLong(TimeSpan.Zero);

    private string ZeroGamesPlayedText => _format.Count(0);

    private string? ZeroNewGamesText => IsAllTime ? null : NewGamesTextOf(0);

    private string ZeroLaunchesText => LaunchesTextOf(0);

    private string ZeroStreakText => DaysTextOf(0);

    /// <summary>
    /// 年を替えて，その年を読む．今年より先は今年にする．見ている年と同じなら何もしない．
    /// 今年なら追いかけ，過去の年なら追いかけない．表は閉じる．
    /// </summary>
    /// <param name="year">新しい年．</param>
    public async Task SelectYearAsync(int year)
    {
        var thisYear = ThisYear;
        var target = Math.Min(year, thisYear);
        if (target == Year)
        {
            return;
        }

        MoveTo(target, following: target == thisYear);
        Collapse();
        await RefreshAsync();
    }

    /// <summary>通算へ移って，読む．表は閉じる．すでに通算なら何もしない．</summary>
    public async Task SelectAllTimeAsync()
    {
        if (IsAllTime)
        {
            return;
        }

        MoveTo(null, following: false);
        Collapse();
        await RefreshAsync();
    }

    /// <summary>
    /// 見ている年（か通算）を読み直す．読んでいる途中に呼ばれたら，新しく読み始めない．
    /// ただし，読んでいる間に見ている年が変わっていたら，その結果は出さずに，終わったあとにいまの年をもう一度読む．
    /// </summary>
    public Task RefreshAsync() => _reload.RunAsync();

    /// <summary>
    /// 一定の間隔で呼ぶ．今年が変わっていたら，年の選択肢を作り直す．今年を追いかけていて，見ている年が今年と違えば，新しい今年へ移って読む．
    /// そうでなければ，今年か通算を見ていて，前に読み始めてから <see cref="ViewerDefaults.PeriodRefreshInterval"/> 以上たっていれば，読み直す．
    /// </summary>
    public async Task TickAsync()
    {
        var thisYear = ThisYear;
        if (thisYear != _knownThisYear)
        {
            _knownThisYear = thisYear;
            RefreshYears();
        }

        if (IsFollowingThisYear && Year != thisYear)
        {
            MoveTo(thisYear, following: true);
        }
        else if ((!IsAllTime && Year != thisYear) || !IsRefreshDue)
        {
            return;
        }

        await RefreshAsync();
    }

    /// <summary>ウィンドウが前に出たときに呼ぶ．どの年を見ていても，読み直す．</summary>
    public Task ActivatedAsync() => RefreshAsync();

    /// <summary>年を選ぶ部品の選択を受ける．setter は待てないので，例外は UI の文脈へ流す（命令と同じ扱い）．</summary>
    private async void SelectFromBox(int year) => await SelectYearAsync(year);

    /// <summary>見る年（通算は null）と，追いかけるかを変える．年が変わったら，年で決まる値を伝える．</summary>
    private void MoveTo(int? year, bool following)
    {
        var changed = year != Year;
        Year = year;
        IsFollowingThisYear = following;

        if (!changed)
        {
            return;
        }

        // 選択肢を先に直してから，選択を伝える（選ぶ部品の一覧に，選ぶ年があるように）．
        RefreshYears();
        Raise(nameof(SelectedYear));
        Raise(nameof(IsAllTime));
        Raise(nameof(ChartTitle));
        Raise(nameof(ChartCaption));
    }

    /// <summary>
    /// 年の選択肢を作り直す．中身が前と同じなら入れ替えない（選ぶ部品の選択が，外れないように）．
    /// 入れ替えたら，そのあとに選択の変更を伝える（部品は，一覧が替わると選択を外すので，入れ直してもらう）．
    /// </summary>
    private void RefreshYears()
    {
        var thisYear = ThisYear;
        var oldest = Math.Min(_firstRecordedDay?.Year ?? thisYear, thisYear);
        oldest = Math.Min(Year ?? oldest, oldest);

        var years = Enumerable.Range(0, thisYear - oldest + 1).Select(offset => thisYear - offset).ToArray();
        if (years.SequenceEqual(Years))
        {
            return;
        }

        Years = years;
        Raise(nameof(SelectedYear));
    }

    /// <summary>読む前の支度．いまの時刻と読み始めの時刻を取って，別のスレッドで呼ぶ読む関数を返す．</summary>
    /// <param name="year">読む年．通算は null．</param>
    private Func<HighlightLoadResult> PrepareLoad(int? year)
    {
        var nowUtc = _time.GetUtcNow();
        _loadStartedAt = _time.GetTimestamp();
        return () => _source.Load(year, nowUtc);
    }

    /// <summary>読んだ結果を，出す値にする．</summary>
    /// <param name="year">読んだ年．通算は null．</param>
    /// <param name="result">読んだ結果．</param>
    private void ShowResult(int? year, HighlightLoadResult result)
    {
        if (result is HighlightLoadResult.Loaded loaded)
        {
            ShowReport(loaded.Report);
            _isShowingReport = true;
            _shownYear = year;
            Message = loaded.Report.Games.Count == 0 && loaded.Report.Launches == 0
                ? _text[year is null ? "viewer.highlight.no_sessions_all" : "viewer.highlight.no_sessions"]
                : null;
            return;
        }

        // 同じ年の内容を出しているなら，それを残す（読めない間も，前に読めた内容は役に立つ）．
        var keepsShown = LoadFailure.KeepsShown(result.Kind, _isShowingReport && _shownYear == year);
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

    /// <summary>集計の選択肢，4 つの枠，凡例，図，最長連続の枠，表を出す．</summary>
    private void ShowReport(HighlightReport report)
    {
        _firstRecordedDay = report.FirstRecordedDay;
        RefreshYears();

        TotalText = _format.DurationLong(report.Total);
        GamesPlayedText = _format.Count(report.Games.Count);
        NewGamesText = report.NewGames is { } newGames ? NewGamesTextOf(newGames) : null;
        LaunchesText = LaunchesTextOf(report.Launches);
        StreakText = DaysTextOf(report.LongestStreak?.Days ?? 0);
        StreakRangeText = report.LongestStreak is { } range
            ? _format.DateRangeShort(range.First, range.Last, withYear: report.Year is null)
            : null;
        Legend = HighlightChart.Legend(report, _text);
        Chart = HighlightChart.Build(report, _format, _text, CommandFor(report));
        Streak = BuildStreak(report);
        _allGames = report.Games.Select(BuildGameRow).ToList();
        ApplyRows();
    }

    /// <summary>棒を選んだときの命令を作る関数．年の集計は月の「週・月」の画面へ，通算はその年へ．</summary>
    private Func<DateOnly, RelayCommand> CommandFor(HighlightReport report) =>
        report.Year is null
            ? first => new RelayCommand(async () => await SelectYearAsync(first.Year))
            : first => new RelayCommand(() => _openMonth(first));

    /// <summary>数字を 0 の形にし，凡例・図・最長連続の枠・行を空にして，知らせだけを出す．</summary>
    private void ShowNothing(string message)
    {
        _isShowingReport = false;
        TotalText = ZeroTotalText;
        GamesPlayedText = ZeroGamesPlayedText;
        NewGamesText = ZeroNewGamesText;
        LaunchesText = ZeroLaunchesText;
        StreakText = ZeroStreakText;
        StreakRangeText = null;
        Legend = [];
        Chart = null;
        Streak = null;
        _allGames = NoGames;
        ApplyRows();
        Message = message;
    }

    /// <summary>最長連続の枠を作る．連続がなければ null．</summary>
    private HighlightStreakViewModel? BuildStreak(HighlightReport report)
    {
        if (report.LongestStreak is not { } streak)
        {
            return null;
        }

        var games = report.StreakGames
            .Select(index => new PeriodLegendItem(report.Games[index].SeriesIndex, report.Games[index].Game.DisplayName))
            .ToList();
        return new HighlightStreakViewModel(
            Format("viewer.highlight.streak_title", DaysTextOf(streak.Days)),
            _format.DateRange(streak.First, streak.Last),
            Format("viewer.highlight.streak_games", _format.Count(games.Count)),
            games);
    }

    private HighlightGameRowViewModel BuildGameRow(HighlightGameRow row) => new(
        row.Game.DisplayName, GameTag.Of(row.Game, _text), row.IsNew, row.SeriesIndex is not null, row.SeriesIndex,
        _format.DurationShort(row.Time), _format.Percent(row.SharePercent), LaunchesTextOf(row.Launches),
        DaysTextOf(row.LongestStreak));

    private void ToggleMore()
    {
        _isExpanded = !_isExpanded;
        ApplyRows();
    }

    /// <summary>表を閉じる（上位だけを出す）．</summary>
    private void Collapse()
    {
        _isExpanded = false;
        ApplyRows();
    }

    /// <summary>開け閉めに合わせて，出す行と，ボタンの文字を作る．</summary>
    private void ApplyRows()
    {
        var rest = _allGames.Count - ViewerDefaults.HighlightTopGames;
        Games = rest <= 0 || _isExpanded ? _allGames : _allGames.Take(ViewerDefaults.HighlightTopGames).ToList();
        MoreText = rest <= 0 ? null
            : _isExpanded ? _text["viewer.highlight.show_less"]
            : Format("viewer.highlight.show_more", _format.Count(rest));
    }

    private string NewGamesTextOf(int count) => Format("viewer.highlight.new_games", _format.Count(count));

    private string LaunchesTextOf(int count) => Format("viewer.day.launch_count", _format.Count(count));

    private string DaysTextOf(int count) => Format("viewer.period.day_count", _format.Count(count));

    /// <summary>文言のキーを引き，値を差し込む（Core と同じ書き方）．</summary>
    private string Format(string key, params object[] values) =>
        string.Format(CultureInfo.InvariantCulture, _text[key], values);
}
