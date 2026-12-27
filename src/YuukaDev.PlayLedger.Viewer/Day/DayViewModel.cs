using System.Globalization;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Viewer.Mvvm;

namespace YuukaDev.PlayLedger.Viewer.Day;

/// <summary>
/// 日の画面に出す値（日付，合計，行，知らせの文言）を作り，日付の移動と読み直しを受け持つ．
/// 画面の部品には触れない（<c>INotifyPropertyChanged</c> と <c>ICommand</c> だけを使う）．
/// UI のスレッドから使う．読むのは別のスレッドで行うが，値を書き換えて通知するのは，読み終えて呼び出し元の文脈に戻ってから．
/// </summary>
public sealed class DayViewModel : ObservableObject, IRefreshable
{
    private const string ZeroGamesPlayedText = "0";

    private readonly IDayReportSource _source;
    private readonly DisplayFormat _format;
    private readonly Localizer _text;
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _zone;

    private DateOnly _date;
    private bool _isFollowingToday;
    private string _dateText;
    private string _totalText;
    private string _gamesPlayedText;
    private string _launchesText;
    private IReadOnlyList<DayGameRowViewModel> _games = [];
    private IReadOnlyList<DaySessionRowViewModel> _sessions = [];
    private string? _message;

    /// <summary>いま出している内容は，どの日を読めたものか．まだ読めていない，または読めなかったときは null．</summary>
    private DateOnly? _shownDate;

    /// <summary>読んでいる途中か．</summary>
    private bool _isLoading;

    /// <summary>
    /// 作る．<paramref name="initial"/> が前の日を見ていた状態なら，その日を見て，今日は追いかけない．
    /// そうでなければ，今日を見て，今日を追いかける．何も読まない（読むのは <see cref="RefreshAsync"/> から）．
    /// </summary>
    /// <param name="source">1 日ぶんの集計の読み元．</param>
    /// <param name="format">時間・日付・割合の書き方．</param>
    /// <param name="text">画面に出す文言．</param>
    /// <param name="time">いまの時刻の元．</param>
    /// <param name="zone">日の区切りと，時刻の表示に使うタイムゾーン．</param>
    /// <param name="initial">
    /// 作り直す前の画面の状態（<see cref="State"/>）．null なら，今日を見て，追いかける．
    /// 今日を追いかけていたなら，渡された日付が古くても，今日を見て，追いかける．
    /// その日が今日より先なら（時計が戻った），今日を見て，追いかける．
    /// </param>
    public DayViewModel(
        IDayReportSource source, DisplayFormat format, Localizer text, TimeProvider time, TimeZoneInfo zone, DayViewState? initial = null)
    {
        _source = source;
        _format = format;
        _text = text;
        _time = time;
        _zone = zone;

        // 前の日を見ていた状態だけを，そのまま引き継ぐ．それ以外は，今日を見て，今日を追いかける．
        var today = Today;
        var start = initial is { IsFollowingToday: false } && initial.Date <= today
            ? initial
            : new DayViewState(today, IsFollowingToday: true);

        // 最初は何も読んでいない．数字は 0 にしておく（読めたら書き換わる）．
        _date = start.Date;
        _isFollowingToday = start.IsFollowingToday;
        _dateText = format.Date(_date);
        _totalText = ZeroTotalText;
        _gamesPlayedText = ZeroGamesPlayedText;
        _launchesText = ZeroLaunchesText;

        // コマンドの処理は戻り値のない Action なので，async の例外は握りつぶさずに UI の文脈へ流す
        // （画面全体の，未処理の例外の扱いに任せる）．
        PreviousCommand = new RelayCommand(async () => await GoPreviousAsync());
        NextCommand = new RelayCommand(async () => await GoNextAsync(), () => Date < Today);
        TodayCommand = new RelayCommand(async () => await GoTodayAsync());
    }

    /// <summary>見ている日．最初は今日（作り直したときは，引き継いだ日）．</summary>
    public DateOnly Date
    {
        get => _date;
        private set => Set(ref _date, value);
    }

    /// <summary>今日を追いかけているか．最初は true（作り直したときは，引き継いだ状態）．前の日へ移ると false，今日へ着くと true．</summary>
    public bool IsFollowingToday
    {
        get => _isFollowingToday;
        private set => Set(ref _isFollowingToday, value);
    }

    /// <summary>見ている日と，今日を追いかけているか．作り直すときに，次の画面へ渡す．</summary>
    public DayViewState State => new(Date, IsFollowingToday);

    /// <summary>見ている日の，曜日つきの日付（「2026-12-22（火）」）．</summary>
    public string DateText
    {
        get => _dateText;
        private set => Set(ref _dateText, value);
    }

    /// <summary>その日に遊んだ時間の合計（「4 時間 9 分」）．</summary>
    public string TotalText
    {
        get => _totalText;
        private set => Set(ref _totalText, value);
    }

    /// <summary>その日に遊んだゲームの数（「2」）．</summary>
    public string GamesPlayedText
    {
        get => _gamesPlayedText;
        private set => Set(ref _gamesPlayedText, value);
    }

    /// <summary>その日に起動した回数（「2 回」）．</summary>
    public string LaunchesText
    {
        get => _launchesText;
        private set => Set(ref _launchesText, value);
    }

    /// <summary>帯の表の行．時間の多い順．</summary>
    public IReadOnlyList<DayGameRowViewModel> Games
    {
        get => _games;
        private set => Set(ref _games, value);
    }

    /// <summary>セッションの表の行．始まった順．</summary>
    public IReadOnlyList<DaySessionRowViewModel> Sessions
    {
        get => _sessions;
        private set => Set(ref _sessions, value);
    }

    /// <summary>記録がない・読めない，の知らせ．出すものがなければ null．</summary>
    public string? Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    /// <summary>前の日へ移る．<see cref="GoPreviousAsync"/> を呼ぶ．</summary>
    public RelayCommand PreviousCommand { get; }

    /// <summary>次の日へ移る．<see cref="GoNextAsync"/> を呼ぶ．今日より先へは進めない．</summary>
    public RelayCommand NextCommand { get; }

    /// <summary>今日へ移る．<see cref="GoTodayAsync"/> を呼ぶ．</summary>
    public RelayCommand TodayCommand { get; }

    /// <summary>いまの時刻が，タイムゾーンで何日にあたるか．</summary>
    private DateOnly Today => DayRange.DateOf(_time.GetUtcNow(), _zone);

    private string ZeroTotalText => _format.DurationLong(TimeSpan.Zero);

    private string ZeroLaunchesText => LaunchesTextOf(0);

    /// <summary>前の日へ移って，その日を読む．今日を追いかけるのはやめる．</summary>
    public async Task GoPreviousAsync()
    {
        MoveTo(Date.AddDays(-1), following: false);
        await RefreshAsync();
    }

    /// <summary>次の日へ移って，その日を読む．今日より先へは進めない（何もしない）．今日に着いたら，また追いかける．</summary>
    public async Task GoNextAsync()
    {
        var today = Today;
        if (Date >= today)
        {
            return;
        }

        var next = Date.AddDays(1);
        MoveTo(next, following: next == today);
        await RefreshAsync();
    }

    /// <summary>今日へ移って，今日を読む．また今日を追いかける．</summary>
    public async Task GoTodayAsync()
    {
        MoveTo(Today, following: true);
        await RefreshAsync();
    }

    /// <summary>
    /// 見ている日を読み直す．読んでいる途中に呼ばれたら，新しく読み始めない．
    /// ただし，読んでいる間に日付が変わっていたら，その結果は出さずに，終わったあとにいまの日付をもう一度読む．
    /// </summary>
    public async Task RefreshAsync()
    {
        if (_isLoading)
        {
            return;
        }

        _isLoading = true;
        try
        {
            while (true)
            {
                var date = Date;
                var nowUtc = _time.GetUtcNow();

                // 読むのは別のスレッドで行い，画面を止めない．ConfigureAwait(false) は付けない（戻ってから値を書き換えるため）．
                var result = await Task.Run(() => _source.Load(date, nowUtc));

                // 古い日の内容を，新しい日付の下に出さない．
                if (date == Date)
                {
                    ShowResult(date, result);
                    return;
                }
            }
        }
        finally
        {
            _isLoading = false;
        }
    }

    /// <summary>一定の間隔で呼ぶ．今日を追いかけている間だけ働く．今日が変わっていたら新しい今日へ移り，読み直す．</summary>
    public async Task TickAsync()
    {
        if (!IsFollowingToday)
        {
            return;
        }

        MoveTo(Today, following: true);
        await RefreshAsync();
    }

    /// <summary>ウィンドウが前に出たときに呼ぶ．どの日を見ていても，読み直す．</summary>
    public Task ActivatedAsync() => RefreshAsync();

    /// <summary>
    /// ほかの画面から，日を指して開く入口．その日を見せる．今日なら，今日を追いかける．今日より先を指されたら，今日にする．
    /// ここでは読まない（枠が，この画面を選んだときの読み直しで読む）．
    /// </summary>
    /// <param name="date">見せる日．</param>
    public void Show(DateOnly date)
    {
        var today = Today;
        var shown = date < today ? date : today;
        MoveTo(shown, following: shown == today);
    }

    /// <summary>見る日を変える．日付が変わったら，次の日のコマンドの「実行できるか」が変わったことを伝える．</summary>
    private void MoveTo(DateOnly date, bool following)
    {
        var changed = date != Date;
        Date = date;
        IsFollowingToday = following;
        DateText = _format.Date(date);

        if (changed)
        {
            NextCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>読んだ結果を，出す値にする．</summary>
    /// <param name="date">読んだ日．</param>
    /// <param name="result">読んだ結果．</param>
    private void ShowResult(DateOnly date, DayLoadResult result)
    {
        switch (result)
        {
            case DayLoadResult.Loaded loaded:
                ShowReport(loaded.Report);
                _shownDate = date;
                Message = loaded.Report.Sessions.Count == 0 ? _text["viewer.day.no_sessions"] : null;
                break;

            case DayLoadResult.Failed when _shownDate == date:
                // 同じ日の内容を出しているなら，それを残す（読めない間も，前に読めた内容は役に立つ）．
                Message = _text["viewer.day.read_failed"];
                break;

            case DayLoadResult.Failed:
                ShowNothing(_text["viewer.day.cannot_open"]);
                break;

            case DayLoadResult.NoDatabase:
                ShowNothing(_text["viewer.day.no_database"]);
                break;

            case DayLoadResult.VersionMismatch:
                ShowNothing(_text["viewer.day.version_mismatch"]);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(result), result, "知らない読み込みの結果です．");
        }
    }

    /// <summary>集計の数字と行を出す．</summary>
    private void ShowReport(DayReport report)
    {
        var shownDay = report.Range.Date;
        TotalText = _format.DurationLong(report.Total);
        GamesPlayedText = report.GamesPlayed.ToString(CultureInfo.InvariantCulture);
        LaunchesText = LaunchesTextOf(report.Launches);
        Games = report.Games.Select((row, index) => BuildGameRow(report, row, index)).ToArray();
        Sessions = report.Sessions.Select(row => BuildSessionRow(row, shownDay)).ToArray();
    }

    /// <summary>行と数字を空（0）にして，知らせだけを出す．</summary>
    private void ShowNothing(string message)
    {
        _shownDate = null;
        TotalText = ZeroTotalText;
        GamesPlayedText = ZeroGamesPlayedText;
        LaunchesText = ZeroLaunchesText;
        Games = [];
        Sessions = [];
        Message = message;
    }

    private DayGameRowViewModel BuildGameRow(DayReport report, DayGameRow row, int index)
    {
        var name = row.Game.DisplayName;
        var segments = row.Segments
            .Select(segment => new TimelineSegment(
                report.Range.Fraction(segment.StartUtc),
                report.Range.Fraction(segment.EndUtc),
                ToolTipOf(name, segment, report.Range.Date)))
            .ToArray();

        return new DayGameRowViewModel(
            name, GameTag.Of(row.Game, _text), row.IsRunning, index % ViewerDefaults.SeriesCount,
            _format.DurationShort(row.Time), _format.Percent(row.SharePercent), segments);
    }

    private DaySessionRowViewModel BuildSessionRow(DaySessionRow row, DateOnly shownDay)
    {
        var session = row.Session;
        var endText = row.State switch
        {
            // 閉じたセッションには，終わりの時刻がいつもある（?? の右側は使われない．型の上で null がありうるための受け皿）．
            SessionState.Closed => TimeText(session.EndUtc ?? session.LastSeenUtc, shownDay),
            SessionState.Running => _text["viewer.day.until_now"],
            SessionState.Stalled => Format("viewer.day.last_seen", TimeText(session.LastSeenUtc, shownDay)),
            _ => throw new ArgumentOutOfRangeException(nameof(row), row.State, "知らないセッションの状態です．"),
        };

        return new DaySessionRowViewModel(
            row.Game.DisplayName,
            TimeText(session.StartUtc, shownDay),
            endText,
            _format.DurationExact(row.TimeInDay),
            row.State == SessionState.Stalled);
    }

    /// <summary>帯にマウスを載せたときの文言．記録中の帯は終わりがないので，開始だけを出す．</summary>
    private string ToolTipOf(string name, DaySegment segment, DateOnly shownDay)
    {
        var start = TimeText(segment.StartUtc, shownDay);
        return segment.State == SessionState.Running
            ? Format("viewer.day.segment_running", name, start)
            : Format("viewer.day.segment", name, start, TimeText(segment.EndUtc, shownDay), _format.DurationExact(segment.EndUtc - segment.StartUtc));
    }

    private string TimeText(DateTimeOffset instant, DateOnly shownDay) => _format.Time(instant, _zone, shownDay);

    private string LaunchesTextOf(int count) => Format("viewer.day.launch_count", count);

    /// <summary>文言のキーを引き，値を差し込む（Core と同じ書き方）．</summary>
    private string Format(string key, params object[] values) =>
        string.Format(CultureInfo.InvariantCulture, _text[key], values);
}
