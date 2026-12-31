using System.Collections.ObjectModel;
using System.Globalization;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Detection;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Mvvm;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 「出発ロック」の節の裏側．使う・使わない（自動起動と止める役），曜日ごとの出発の時刻，「その日だけ」，AI に遊ばせるゲーム，非常口（出発ロック先行版の設計書 11 章）と，
/// 宣言のロックの欄（既定の出発の時刻，宣言で止めるゲーム，いまの宣言．宣言のロックの設計書 11 章）．
/// 保存は，項目ごとに，その場で行う（保存のボタンはない）．設定の読み書きは <see cref="ILockStore"/>，止める役と自動起動は <see cref="ILockControl"/> を通す．
/// <list type="bullet">
/// <item><description>調べる: 節を選んだとき（<see cref="RefreshAsync"/>）と，ウィンドウが前に出たとき（<see cref="ActivatedAsync"/>）は，全部を調べる．
/// 一定の間隔（<see cref="TickAsync"/>）では，設定と状態を読み，止める役が動いているかを調べる（自動起動は，Windows のプログラムを起こすので，調べない）．
/// 前の番の調べか，操作が終わっていなければ，その番は飛ばす．打ちかけの欄は，読み直しで上書きしない．</description></item>
/// <item><description>変える: 保存の直前に読み直して，確定した回への効き方を調べる（<see cref="LockEditPreview"/>）．確定した今日の回に効かない変更，
/// すぐ確定する変更，いまの宣言の回に効かない変更は，確かめてから保存する．断られたら，保存せず，欄を元に戻す．保存のたびに，タイムゾーンを PC のものにする．
/// 保存できたら，続けて読み直す．状態のファイルがあるのに読めないときは，確定した回があるかが分からないので，保存も切ることもしない
/// （非常口と「起こす」は使える）．</description></item>
/// <item><description>操作: 処理中の印（<see cref="IsBusy"/>）を立て，UI のスレッドの外で行う．処理中は，次の操作を受け付けない．
/// 使う・使わないの切り替えでは，終わったら，全部を調べ直す．</description></item>
/// <item><description>知らせ: 操作の結果の知らせ（保存できなかった，切れない，など）は，次の操作を始めるまで残る．
/// 読めなかった知らせは，次に読めたとき消える．両方あるときは，操作の結果の知らせを出す．</description></item>
/// </list>
/// UI のスレッドから使う．別のスレッドで動くのは，窓口の呼び出しだけ（画面を止めないため）．
/// 値の書き換え，通知，確かめる窓は，呼んだ側の文脈（UI のスレッド）で行う．
/// </summary>
public sealed class LockSectionViewModel : ObservableObject, IRefreshable, ISectionMessage
{
    // 状態と一覧の文言のキー．
    private const string RunningKey = "viewer.settings.lock.running";
    private const string StoppedKey = "viewer.settings.lock.stopped";
    private const string ExeMissingKey = "viewer.settings.lock.exe_missing";
    private const string NextKey = "viewer.settings.lock.next";
    private const string NextConfirmedKey = "viewer.settings.lock.next_confirmed";
    private const string NextNoneKey = "viewer.settings.lock.next_none";
    private const string HolidayKey = "viewer.settings.lock.holiday";
    private const string MinutesUsedKey = "viewer.settings.lock.minutes_used";
    private const string StoppedGamesKey = "viewer.settings.lock.stopped_games";
    private const string ListSeparatorKey = "viewer.settings.lock.list_separator";
    private const string DeclaredCurrentKey = "viewer.settings.lock.declared.current";

    // 確かめる窓の文言のキー．
    private const string ConfirmNotTodayKey = "viewer.settings.lock.confirm_not_today";
    private const string ConfirmNowKey = "viewer.settings.lock.confirm_now";
    private const string ConfirmNotForDeclaredKey = "viewer.settings.lock.confirm.notForDeclared";

    // 知らせの文言のキー．
    private const string CannotTurnOffKey = "viewer.settings.lock.cannot_turn_off";
    private const string CannotTurnOffDeclaredKey = "viewer.settings.lock.cannot_turn_off_declared";
    private const string BadTimeKey = "viewer.settings.lock.bad_time";
    private const string BadDateKey = "viewer.settings.lock.bad_date";
    private const string PastDateKey = "viewer.settings.lock.past_date";
    private const string SaveFailedKey = "viewer.settings.lock.save_failed";
    private const string AutostartFailedKey = "viewer.settings.lock.autostart_failed";
    private const string StartFailedKey = "viewer.settings.lock.start_failed";
    private const string QuitFailedKey = "viewer.settings.lock.quit_failed";
    private const string ReleaseFailedKey = "viewer.settings.lock.release_failed";
    private const string ReadFailedKey = "viewer.settings.read_failed";

    /// <summary>曜日の並び（月曜から）．</summary>
    private static readonly DayOfWeek[] WeekOrder =
    [
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
        DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday,
    ];

    private readonly ILockStore _store;
    private readonly ILockControl _control;
    private readonly ISettingsDialogs _dialogs;
    private readonly Localizer _text;
    private readonly DisplayFormat _format;
    private readonly TimeProvider _time;

    /// <summary>全部の調べ（exe，自動起動）を，1 回でも終えたか．</summary>
    private bool _hasChecked;

    /// <summary>自動起動が登録されているかを，1 回でも調べられたか．まだの間は，スイッチは押せない．</summary>
    private bool _autostartKnown;

    /// <summary>自動起動が登録されているか（最後に調べられたときの状態）．</summary>
    private bool _isInstalled;

    private bool _exeExists;
    private bool _isRunning;
    private bool _autostartReadFailed;
    private bool _storeReadFailed;

    /// <summary>最後に読めた設定（データベースを読めなかったときの，効き方の確かめに使う）．</summary>
    private LockSettings? _lastSettings;

    /// <summary>切り替えている間に，スイッチが出す向き（押したあとの向き）．切り替えていなければ null．</summary>
    private bool? _pendingPosition;

    /// <summary>操作の結果の知らせの，文言のキー．なければ null．</summary>
    private string? _noticeKey;

    /// <summary>いま動いている調べの数（結果を待っているもの）．</summary>
    private int _checksInFlight;

    /// <summary>いちばん新しく始めた調べの番号．これより古い番号の調べの結果は，出さない．</summary>
    private int _latestCheck;

    private bool _isOn;
    private bool _canToggle;
    private bool _showsStart;
    private bool _showsRelease;
    private bool _showsEmulatorNote;
    private bool _isBusy;
    private bool _newIsHoliday;
    private string _stateText;
    private string _nextRoundText = string.Empty;
    private string _newDateText = string.Empty;
    private string _newTimeText = string.Empty;
    private string? _exeMissingNote;
    private string? _minutesUsedText;
    private string? _stoppedText;
    private string? _message;
    private IReadOnlyList<OverrideRow> _overrides = [];
    private IReadOnlyList<AiGameRow> _aiGames = [];
    private IReadOnlyList<AiGameCandidate> _candidates = [];
    private AiGameCandidate? _selectedCandidate;
    private IReadOnlyList<DeclaredCandidate> _declaredCandidates = [];
    private DeclaredCandidate? _selectedDeclaredCandidate;
    private string _defaultDepartureText = string.Empty;

    /// <summary>最後に読んだ（保存されている）既定の出発の時刻の書き方．</summary>
    private string _savedDefaultDeparture = string.Empty;

    private string? _declaredRoundText;
    private bool _showsDeclaredEmulatorNote;

    /// <summary>AI 用の印があるエミュレータのゲームがあるか（最後に読めた設定）．</summary>
    private bool _hasAiEmulatorGame;

    /// <summary>宣言で止めるエミュレータを選んであるか（最後に読めた設定）．</summary>
    private bool _hasDeclaredEmulator;

    /// <summary>作る．何も読まず，何も起こさない（読むのは，読み直しの知らせが来てから）．</summary>
    /// <param name="store">出発ロックの設定と状態の入口．</param>
    /// <param name="control">止める役と自動起動への窓口．</param>
    /// <param name="dialogs">確かめる窓．</param>
    /// <param name="text">画面に出す文言．</param>
    /// <param name="format">日付の書き方．</param>
    /// <param name="time">いまの時刻と，PC のタイムゾーン．</param>
    public LockSectionViewModel(
        ILockStore store, ILockControl control, ISettingsDialogs dialogs, Localizer text, DisplayFormat format, TimeProvider time)
    {
        _store = store;
        _control = control;
        _dialogs = dialogs;
        _text = text;
        _format = format;
        _time = time;
        _stateText = text[StoppedKey];

        Weekdays = [.. WeekOrder.Select(day => new WeekdayRow(
            day, text[$"format.weekday.{(int)day}"], CommitWeekdayAsync))];

        // コマンドの処理は戻り値のない Action なので，async の例外は握りつぶさずに UI の文脈へ流す
        // （画面全体の，未処理の例外の扱いに任せる．DisplaySectionViewModel のコマンドと同じ書き方）．
        ToggleCommand = new RelayCommand(async () => await ToggleAsync());
        StartCommand = new RelayCommand(async () => await StartAsync(), () => _exeExists);
        AddOverrideCommand = new RelayCommand(async () => await AddOverrideAsync());
        AddAiGameCommand = new RelayCommand(async () => await AddAiGameAsync());
        AddDeclaredCommand = new RelayCommand(async () => await AddDeclaredAsync());
        ReleaseCommand = new RelayCommand(async () => await ReleaseAsync());
    }

    /// <summary>「出発ロックを使う」のスイッチの向き．自動起動が登録されていれば入っている．切り替えている間は，押したあとの向き．</summary>
    public bool IsOn
    {
        get => _isOn;
        private set => Set(ref _isOn, value);
    }

    /// <summary>スイッチを押せるか．処理中でなく，自動起動を調べられていて，止める役の exe があるとき真．</summary>
    public bool CanToggle
    {
        get => _canToggle;
        private set => Set(ref _canToggle, value);
    }

    /// <summary>スイッチを押したとき．<see cref="ToggleAsync"/> を呼ぶ．</summary>
    public RelayCommand ToggleCommand { get; }

    /// <summary>止める役の状態の文（動いている，止まっている）．</summary>
    public string StateText
    {
        get => _stateText;
        private set => Set(ref _stateText, value);
    }

    /// <summary>「起こす」を出すか．使っていて，止める役が止まっているとき真．</summary>
    public bool ShowsStart
    {
        get => _showsStart;
        private set => Set(ref _showsStart, value);
    }

    /// <summary>「起こす」を押したとき．<see cref="StartAsync"/> を呼ぶ．止める役の exe がなければ押せない．</summary>
    public RelayCommand StartCommand { get; }

    /// <summary>止める役の exe が，画面と同じフォルダにないときの文．あるとき，まだ調べていないときは null．</summary>
    public string? ExeMissingNote
    {
        get => _exeMissingNote;
        private set => Set(ref _exeMissingNote, value);
    }

    /// <summary>次の回の文．まだ読めていない間は空．</summary>
    public string NextRoundText
    {
        get => _nextRoundText;
        private set => Set(ref _nextRoundText, value);
    }

    /// <summary>いまの回で使った「1 分」の回数の文．使っていなければ null．</summary>
    public string? MinutesUsedText
    {
        get => _minutesUsedText;
        private set => Set(ref _minutesUsedText, value);
    }

    /// <summary>止めているゲームの文．なければ null．</summary>
    public string? StoppedText
    {
        get => _stoppedText;
        private set => Set(ref _stoppedText, value);
    }

    /// <summary>保存や，止める役と自動起動の操作をしている間は真．その間，この節の部品は押せず，次の操作は受け付けない．</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set => Set(ref _isBusy, value);
    }

    /// <summary>節の上に出す知らせ．なければ null．</summary>
    public string? Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    /// <summary>曜日ごとの出発の時刻の行（月曜から日曜の 7 行）．</summary>
    public IReadOnlyList<WeekdayRow> Weekdays { get; }

    /// <summary>「その日だけ」の行．日付の順．</summary>
    public IReadOnlyList<OverrideRow> Overrides
    {
        get => _overrides;
        private set => Set(ref _overrides, value);
    }

    /// <summary>足す「その日だけ」の日付の欄．</summary>
    public string NewDateText
    {
        get => _newDateText;
        set => Set(ref _newDateText, value);
    }

    /// <summary>足す「その日だけ」が休みか．真なら，時刻の欄は見ない．</summary>
    public bool NewIsHoliday
    {
        get => _newIsHoliday;
        set => Set(ref _newIsHoliday, value);
    }

    /// <summary>足す「その日だけ」の時刻の欄．</summary>
    public string NewTimeText
    {
        get => _newTimeText;
        set => Set(ref _newTimeText, value);
    }

    /// <summary>「その日だけ」を足す．<see cref="AddOverrideAsync"/> を呼ぶ．</summary>
    public RelayCommand AddOverrideCommand { get; }

    /// <summary>AI に遊ばせるゲームの行．保存されている順．</summary>
    public IReadOnlyList<AiGameRow> AiGames
    {
        get => _aiGames;
        private set => Set(ref _aiGames, value);
    }

    /// <summary>足せるゲームの候補（名前の順）．</summary>
    public IReadOnlyList<AiGameCandidate> Candidates
    {
        get => _candidates;
        private set => Set(ref _candidates, value);
    }

    /// <summary>選んでいる候補．なければ null．</summary>
    public AiGameCandidate? SelectedCandidate
    {
        get => _selectedCandidate;
        set
        {
            if (Set(ref _selectedCandidate, value))
            {
                ShowsEmulatorNote = value?.IsEmulator == true;
            }
        }
    }

    /// <summary>選んでいる候補を足す．<see cref="AddAiGameAsync"/> を呼ぶ．</summary>
    public RelayCommand AddAiGameCommand { get; }

    /// <summary>エミュレータのゲームの注意（出発の時刻の前に起動しておく）を出すか．選んでいる候補がエミュレータのゲームのとき真．</summary>
    public bool ShowsEmulatorNote
    {
        get => _showsEmulatorNote;
        private set => Set(ref _showsEmulatorNote, value);
    }

    /// <summary>
    /// 宣言の窓に，はじめに入れる時刻の欄の文字（打ちかけを含む）．空は「なし」．変わったら通知する．
    /// 読み直しでは，打ちかけの欄は上書きしない（曜日の欄と同じ）．
    /// </summary>
    public string DefaultDepartureText
    {
        get => _defaultDepartureText;
        set => Set(ref _defaultDepartureText, value);
    }

    /// <summary>宣言で止めるゲームの行．ゲーム，エミュレータの順で，それぞれ保存されている順．</summary>
    public ObservableCollection<DeclaredGameRow> DeclaredGames { get; } = [];

    /// <summary>宣言で止めるものに足せる候補（ゲームが先，エミュレータが後）．</summary>
    public IReadOnlyList<DeclaredCandidate> DeclaredCandidates
    {
        get => _declaredCandidates;
        private set => Set(ref _declaredCandidates, value);
    }

    /// <summary>選んでいる，宣言の候補．なければ null．</summary>
    public DeclaredCandidate? SelectedDeclaredCandidate
    {
        get => _selectedDeclaredCandidate;
        set
        {
            if (Set(ref _selectedDeclaredCandidate, value))
            {
                UpdateDeclaredEmulatorNote();
            }
        }
    }

    /// <summary>選んでいる候補を足す．<see cref="AddDeclaredAsync"/> を呼ぶ．</summary>
    public RelayCommand AddDeclaredCommand { get; }

    /// <summary>
    /// 選んだエミュレータは AI に遊ばせるゲームを読み込んでいても止める，という注意を出すか．
    /// AI 用の印のあるエミュレータのゲームがあって，エミュレータを選んでいる（候補で選んでいる，または一覧にある）とき真．
    /// </summary>
    public bool ShowsDeclaredEmulatorNote
    {
        get => _showsDeclaredEmulatorNote;
        private set => Set(ref _showsDeclaredEmulatorNote, value);
    }

    /// <summary>終わっていない宣言の回の文（終わりの時刻と，残り）．なければ null．</summary>
    public string? DeclaredRoundText
    {
        get => _declaredRoundText;
        private set => Set(ref _declaredRoundText, value);
    }

    /// <summary>非常口を出すか（<see cref="LockOverview.ShowsRelease"/>）．</summary>
    public bool ShowsRelease
    {
        get => _showsRelease;
        private set => Set(ref _showsRelease, value);
    }

    /// <summary>非常口を押したとき．<see cref="ReleaseAsync"/> を呼ぶ．</summary>
    public RelayCommand ReleaseCommand { get; }

    /// <summary>節を選んだとき．全部を調べて，入れ替える．前の番の調べか，操作が終わっていなければ，この番は飛ばす．</summary>
    public Task RefreshAsync() => CheckAsync(CheckScope.Everything);

    /// <summary>一定の間隔の知らせ．設定と状態と，止める役が動いているかを調べる．前の番の調べか，操作が終わっていなければ，この番は飛ばす．</summary>
    public Task TickAsync() => CheckAsync(CheckScope.Status);

    /// <summary>ウィンドウが前に出たとき．<see cref="RefreshAsync"/> と同じ．</summary>
    public Task ActivatedAsync() => CheckAsync(CheckScope.Everything);

    /// <summary>
    /// スイッチを押す．切れていれば，自動起動を登録して，止める役を起こす．
    /// 入っていれば，自動起動を解除して，止める役に終わるよう頼む．ただし，確定した回が終わっていないあいだは，切らずに知らせる．
    /// 押せないとき（<see cref="CanToggle"/> が偽）は，何もしない．
    /// </summary>
    public Task ToggleAsync()
    {
        if (!CanToggle)
        {
            return Task.CompletedTask;
        }

        return _isInstalled ? OperateAsync(TurnOff, pendingPosition: false) : OperateAsync(TurnOn, pendingPosition: true);
    }

    /// <summary>「起こす」を押す．止める役を起こす．押せないときは，何もしない．動いているかは，次の調べで替わる．</summary>
    public Task StartAsync()
    {
        if (IsBusy || !ShowsStart || !_exeExists)
        {
            return Task.CompletedTask;
        }

        return OperateAsync(
            () => new Operated(_control.TryStart() ? null : StartFailedKey, Recheck: false, Installed: null), pendingPosition: null);
    }

    /// <summary>非常口を押す．非常口（<c>--release</c>）の止める役を起こす（戻すのは，起こしたものが行う）．出していないときは，何もしない．</summary>
    public Task ReleaseAsync()
    {
        if (IsBusy || !ShowsRelease)
        {
            return Task.CompletedTask;
        }

        return OperateAsync(
            () => new Operated(_control.TryStartRelease() ? null : ReleaseFailedKey, Recheck: false, Installed: null),
            pendingPosition: null);
    }

    /// <summary>
    /// 曜日の欄を確定する．空なら，その曜日の時刻を消す．読めない文字なら，知らせて，欄を元に戻す．
    /// 保存されている値と同じなら，保存せず（書き方だけを整える），前の知らせも消さない（欄を通り過ぎただけで呼ばれることがあるため）．
    /// </summary>
    /// <param name="row">確定する行．</param>
    public Task CommitWeekdayAsync(WeekdayRow row)
    {
        if (IsBusy)
        {
            return Task.CompletedTask;
        }

        if (!TimeText.TryParseTime(row.TimeText, out var time))
        {
            row.Revert();
            Tell(BadTimeKey);
            return Task.CompletedTask;
        }

        var text = time is { } parsed ? Clock(parsed) : string.Empty;
        if (text == row.SavedText)
        {
            row.Accept(text);
            return Task.CompletedTask;
        }

        ClearNotice();
        return ChangeAsync(
            settings => WithDeparture(settings, row.Day, time),
            whenSaved: () => row.Accept(text),
            whenNotSaved: row.Revert);
    }

    /// <summary>
    /// 欄の日付と，休みか時刻で，「その日だけ」を足す．同じ日付があれば置き換える．過ぎた日付（PC の日付で）と，読めない欄は，知らせて足さない．
    /// </summary>
    public Task AddOverrideAsync()
    {
        if (IsBusy)
        {
            return Task.CompletedTask;
        }

        ClearNotice();
        if (!TimeText.TryParseDate(NewDateText, out var date))
        {
            Tell(BadDateKey);
            return Task.CompletedTask;
        }

        if (date < DateOnly.FromDateTime(_time.GetLocalNow().DateTime))
        {
            Tell(PastDateKey);
            return Task.CompletedTask;
        }

        TimeOnly? departure = null;
        if (!NewIsHoliday && (!TimeText.TryParseTime(NewTimeText, out departure) || departure is null))
        {
            Tell(BadTimeKey);
            return Task.CompletedTask;
        }

        return ChangeAsync(
            settings => settings with
            {
                Overrides = [.. settings.Overrides.Where(o => o.Date != date), new DateOverride(date, departure)],
            },
            whenSaved: () =>
            {
                NewDateText = string.Empty;
                NewTimeText = string.Empty;
            });
    }

    /// <summary>その日の「その日だけ」を消す．</summary>
    /// <param name="date">消す日付．</param>
    public Task RemoveOverrideAsync(DateOnly date)
    {
        if (IsBusy)
        {
            return Task.CompletedTask;
        }

        ClearNotice();
        return ChangeAsync(settings => settings with { Overrides = [.. settings.Overrides.Where(o => o.Date != date)] });
    }

    /// <summary>選んでいる候補を，AI に遊ばせるゲームに足す．選んでいなければ，何もしない．</summary>
    public Task AddAiGameAsync()
    {
        if (IsBusy || SelectedCandidate is not { } candidate)
        {
            return Task.CompletedTask;
        }

        ClearNotice();
        // 候補を出したあとで，宣言で止めるゲームに入っていたら，足さない（両方は付けられない）．
        return ChangeAsync(
            settings => settings.DeclaredGames.Contains(candidate.Key, GameKeyComparer.Instance)
                ? settings
                : settings with { AiGames = [.. settings.AiGames.Where(key => !Same(key, candidate.Key)), candidate.Key] },
            whenSaved: () => SelectedCandidate = null);
    }

    /// <summary>AI に遊ばせるゲームから外す．</summary>
    /// <param name="key">外すゲームの鍵．</param>
    public Task RemoveAiGameAsync(GameKey key)
    {
        if (IsBusy)
        {
            return Task.CompletedTask;
        }

        ClearNotice();
        return ChangeAsync(settings => settings with { AiGames = [.. settings.AiGames.Where(other => !Same(other, key))] });
    }

    /// <summary>
    /// 既定の出発の時刻の欄を確定する．空なら，なしにする．読めない文字なら，知らせて，欄を元に戻す．
    /// 保存されている値と同じなら，保存しない（曜日の欄と同じ）．
    /// </summary>
    public Task CommitDefaultDepartureAsync()
    {
        if (IsBusy)
        {
            return Task.CompletedTask;
        }

        if (!TimeText.TryParseTime(DefaultDepartureText, out var time))
        {
            RevertDefaultDeparture();
            Tell(BadTimeKey);
            return Task.CompletedTask;
        }

        var text = time is { } parsed ? Clock(parsed) : string.Empty;
        if (text == _savedDefaultDeparture)
        {
            DefaultDepartureText = text;
            return Task.CompletedTask;
        }

        ClearNotice();
        return ChangeAsync(
            settings => settings with { DefaultDeparture = time },
            whenSaved: () => DefaultDepartureText = _savedDefaultDeparture = text,
            whenNotSaved: RevertDefaultDeparture);
    }

    /// <summary>選んでいる宣言の候補を足す．選んでいなければ，何もしない．</summary>
    public Task AddDeclaredAsync()
    {
        if (IsBusy || SelectedDeclaredCandidate is not { } candidate)
        {
            return Task.CompletedTask;
        }

        ClearNotice();
        return ChangeAsync(
            settings => WithDeclared(settings, candidate),
            whenSaved: () => SelectedDeclaredCandidate = null);
    }

    /// <summary>宣言で止めるゲームから外す．</summary>
    /// <param name="row">外す行．</param>
    public Task RemoveDeclaredAsync(DeclaredGameRow row)
    {
        if (IsBusy)
        {
            return Task.CompletedTask;
        }

        ClearNotice();
        return ChangeAsync(settings => row.Game is { } game
            ? settings with { DeclaredGames = [.. settings.DeclaredGames.Where(key => !Same(key, game))] }
            : settings with
            {
                DeclaredEmulators = [.. settings.DeclaredEmulators.Where(exe => !PathNormalizer.IsSamePlace(exe, row.EmulatorExe!))],
            });
    }

    private static LockSettings WithDeclared(LockSettings settings, DeclaredCandidate candidate)
    {
        if (candidate.Game is { } game)
        {
            // 候補を出したあとで，AI 用の印が付いていたら，足さない（両方は付けられない）．
            return settings.AiGames.Contains(game, GameKeyComparer.Instance)
                ? settings
                : settings with { DeclaredGames = [.. settings.DeclaredGames.Where(key => !Same(key, game)), game] };
        }

        var exe = candidate.EmulatorExe!;
        return settings with
        {
            DeclaredEmulators = [.. settings.DeclaredEmulators.Where(other => !PathNormalizer.IsSamePlace(other, exe)), exe],
        };
    }

    private void RevertDefaultDeparture() => DefaultDepartureText = _savedDefaultDeparture;

    private static bool Same(GameKey x, GameKey y) => GameKeyComparer.Instance.Equals(x, y);

    private static string Clock(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static string Clock(DateTimeOffset local) => local.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static LockSettings WithDeparture(LockSettings settings, DayOfWeek day, TimeOnly? departure)
    {
        var weekly = new Dictionary<DayOfWeek, TimeOnly>(settings.Weekly);
        if (departure is { } time)
        {
            weekly[day] = time;
        }
        else
        {
            weekly.Remove(day);
        }

        return settings with { Weekly = weekly };
    }

    // 「使う」にする．UI のスレッドの外で呼ばれる．
    private Operated TurnOn()
    {
        if (!_control.TryInstallAutostart())
        {
            return new Operated(AutostartFailedKey, Recheck: true, Installed: null);
        }

        return new Operated(_control.TryStart() ? null : StartFailedKey, Recheck: true, Installed: true);
    }

    // 「使わない」にする．UI のスレッドの外で呼ばれる．確定した回が終わっていないあいだは切らない（止める役も断る）．
    // 画面が前に読んだ状態ではなく，いま読んだ状態で確かめる．状態のファイルを読めないときは，切れるかどうかが分からないので，切らない．
    private Operated TurnOff()
    {
        var read = _store.Read();
        if (read.StateUnreadable)
        {
            return new Operated(ReadFailedKey, Recheck: false, Installed: null);
        }

        var overview = LockOverviewBuilder.Build(read.Settings, read.State, _time.GetUtcNow());
        if (!overview.CanTurnOff)
        {
            // 残っているのが宣言の回だけなら，今日の回とは言わない（宣言の回は，次の日に終わることがある）．
            // NextIsConfirmed は，終わっていない曜日の回があるとき真．
            var onlyDeclared = overview.Declared is not null && !overview.NextIsConfirmed;
            return new Operated(onlyDeclared ? CannotTurnOffDeclaredKey : CannotTurnOffKey, Recheck: false, Installed: null);
        }

        if (!_control.TryUninstallAutostart())
        {
            return new Operated(AutostartFailedKey, Recheck: true, Installed: null);
        }

        // 止める役が動いていなければ，終わるようには頼まない（依頼が残ると，次に起こした止める役が取り込んで，すぐ終わってしまう）．
        var quitFailed = _control.IsRunning() && !_control.TryRequestQuit();
        return new Operated(quitFailed ? QuitFailedKey : null, Recheck: true, Installed: false);
    }

    // 窓口の操作を 1 つ行う．処理中の印を立て，前の知らせを消し，UI のスレッドの外で操作して，結果を知らせる．
    // 調べ直す操作は，調べ終わるまで，処理中の印を戻さない．
    private async Task OperateAsync(Func<Operated> operation, bool? pendingPosition)
    {
        try
        {
            // 最初の await より前に，処理中の印を立てる（次の操作を受け付けないため）．
            // try の中で行う: 通知先が例外を投げても，処理中の印を，真のまま残さない．
            IsBusy = true;
            _pendingPosition = pendingPosition;
            _noticeKey = null;
            UpdateView();

            // ConfigureAwait(false) は付けない（戻ってから，値を書き換えて通知するため）．
            var done = await Task.Run(operation);
            _noticeKey = done.NoticeKey;
            UpdateView();

            if (done.Recheck)
            {
                await CheckAsync(CheckScope.Everything, afterOperation: true, installedIfUnreadable: done.Installed);
            }
        }
        finally
        {
            _pendingPosition = null;
            IsBusy = false;
            UpdateView();
        }
    }

    // 設定を変える（IsBusy でないことは，呼ぶ側が確かめる）．保存できたら，続けて読み直す．
    private async Task ChangeAsync(
        Func<LockSettings, LockSettings> edit, Action? whenSaved = null, Action? whenNotSaved = null)
    {
        try
        {
            IsBusy = true;
            UpdateView();

            if (await SaveAsync(edit))
            {
                whenSaved?.Invoke();

                // まだ全部を 1 回も調べ終えていなければ，全部を調べる（先に始めた全部の調べの結果は，この調べの番号に負けて捨てられ，
                // スイッチが押せないままになるため）．
                await CheckAsync(_hasChecked ? CheckScope.Status : CheckScope.Everything, afterOperation: true);
            }
            else
            {
                whenNotSaved?.Invoke();
            }
        }
        finally
        {
            IsBusy = false;
            UpdateView();
        }
    }

    // 保存の直前に読み直して，効き方を調べ，必要なら確かめてから保存する．保存したら true．
    private async Task<bool> SaveAsync(Func<LockSettings, LockSettings> edit)
    {
        var read = await Task.Run(_store.Read);

        // 状態のファイルを読めないときは，確定した回があるかが分からないので，保存しない（利用者が，もう一度操作する）．
        if (read.StateUnreadable)
        {
            _noticeKey = ReadFailedKey;
            return false;
        }

        // 保存のたびに，タイムゾーンを PC のものにする．設定がまだなければ，空の設定から作る．
        var zoneId = _time.LocalTimeZone.Id;
        LockSettings Changed(LockSettings? current) => edit(current ?? LockSettings.Empty(zoneId)) with { TimeZoneId = zoneId };

        // 状態のファイルがない（まだ止める役を動かしたことがない）ときは，確定した回がないものとして扱う．
        var state = read.State is LockStateRead.Loaded loaded ? loaded.State : LockState.Empty;

        // データベースを読めなかったときも，保存は試みる（できなければ知らせる）．効き方は，前に読めた設定で見る
        // （空の設定で見ると，今日の休みを消すような変更で，すぐ確定することを見落とす）．
        var before = read.DatabaseUnreadable ? _lastSettings : read.Settings;
        var effect = LockEditPreview.For(before, Changed(before), state, _time.GetUtcNow(), read.Games);
        var question = effect switch
        {
            EditEffect.ConfirmsNow => ConfirmNowKey,
            EditEffect.NotForToday => ConfirmNotTodayKey,
            EditEffect.NotForDeclared => ConfirmNotForDeclaredKey,
            _ => null,
        };
        if (question is not null && !_dialogs.Confirm(_text[question]))
        {
            return false;
        }

        var outcome = await Task.Run(() => _store.TryUpdate(Changed));
        if (outcome == SaveOutcome.Failed)
        {
            _noticeKey = SaveFailedKey;
        }

        return outcome == SaveOutcome.Saved;
    }

    // 窓口を調べて，結果を出す．調べるのは UI のスレッドの外．
    // 操作のあとの調べ（afterOperation）は，別の調べが終わっていなくても必ず行う．
    private async Task CheckAsync(CheckScope scope, bool afterOperation = false, bool? installedIfUnreadable = null)
    {
        if (!afterOperation && (IsBusy || _checksInFlight > 0))
        {
            return;
        }

        // 最初の await より前に，調べている印を立てる（続けて呼ばれたとき，飛ばせるように）．
        var turn = ++_latestCheck;
        _checksInFlight++;

        CheckResult result;
        try
        {
            result = await Task.Run(() => Check(scope));
        }
        finally
        {
            _checksInFlight--;
        }

        // 調べている間に，もっと新しい調べが始まっていたら，この結果は古いので出さない．
        if (turn == _latestCheck)
        {
            Apply(result, installedIfUnreadable);
        }
    }

    // UI のスレッドの外で呼ばれる．
    private CheckResult Check(CheckScope scope)
    {
        var read = _store.Read();
        var setup = scope == CheckScope.Everything
            ? new Setup(_control.LockExeExists(), _control.IsAutostartInstalled())
            : null;
        return new CheckResult(read, setup, _control.IsRunning());
    }

    // 調べた結果を入れて，画面に出す値を決め直す．
    private void Apply(CheckResult result, bool? installedIfUnreadable)
    {
        if (result.Setup is { } setup)
        {
            _hasChecked = true;
            _exeExists = setup.ExeExists;
            StartCommand.RaiseCanExecuteChanged();
            if (setup.Installed is { } installed)
            {
                _isInstalled = installed;
                _autostartKnown = true;
                _autostartReadFailed = false;
            }
            else
            {
                // 調べられなかったときは，前の状態のまま（登録や解除ができたあとなら，その結果）にする．
                _isInstalled = installedIfUnreadable ?? _isInstalled;
                _autostartReadFailed = true;
            }
        }

        _isRunning = result.IsRunning;
        _storeReadFailed = result.Store.DatabaseUnreadable || result.Store.StateUnreadable;
        Show(result.Store, result.IsRunning);
        UpdateView();
    }

    // 読めた設定，状態，ゲームを出す．読めなかった側から決まるものは，前の表示のままにする（空に戻さない）．
    // データベースを読めなかったときは，設定の欄と次の回．状態のファイルを読めなかったときは，回と止めたゲームが分からないので，
    // 次の回，止めているゲーム，「1 分」の回数，いまの宣言．非常口は，状態を読めないときは出す．止める役の状態は，別に調べている．
    private void Show(LockStoreRead read, bool isRunning)
    {
        var now = _time.GetUtcNow();

        // 止める役が生きているのは，動いていて，心拍が古くないとき．状態がまだなければ，台帳に行がないので，結果に効かない．
        var stopperAlive = isRunning
            && read.State is LockStateRead.Loaded loaded
            && now - loaded.State.HeartbeatUtc <= LockDefaults.HeartbeatStale;
        var overview = LockOverviewBuilder.Build(read.Settings, read.State, now, stopperAlive);
        ShowsRelease = overview.ShowsRelease;
        if (!read.StateUnreadable)
        {
            ShowStopped(overview);
            ShowDeclaredRound(overview.Declared, read.Settings ?? _lastSettings, now);
        }

        if (!read.DatabaseUnreadable)
        {
            ShowSettings(read, overview);
        }
    }

    private void ShowStopped(LockOverview overview)
    {
        MinutesUsedText = overview.MinutesUsed > 0 ? Format(MinutesUsedKey, overview.MinutesUsed) : null;
        StoppedText = overview.Stopped.Count > 0
            ? Format(StoppedGamesKey, string.Join(_text[ListSeparatorKey], overview.Stopped.Select(game => game.DisplayName)))
            : null;
    }

    // 終わりは，日付つきで出す（宣言の回は，次の日に終わることがある）．残りは，分を切り上げる（続いている間は，0:00 にしない）．
    private void ShowDeclaredRound(ConfirmedRound? round, LockSettings? settings, DateTimeOffset now)
    {
        if (round is null)
        {
            DeclaredRoundText = null;
            return;
        }

        var end = TimeZoneInfo.ConvertTime(round.EndUtc, ZoneOf(settings));
        var minutes = (long)Math.Ceiling((round.EndUtc - now).TotalMinutes);
        DeclaredRoundText = Format(
            DeclaredCurrentKey,
            $"{_format.Date(DateOnly.FromDateTime(end.DateTime))} {Clock(end)}",
            string.Create(CultureInfo.InvariantCulture, $"{minutes / 60}:{minutes % 60:00}"));
    }

    // 時刻は，設定のタイムゾーンで出す（設定がまだなければ，PC のもの）．
    private TimeZoneInfo ZoneOf(LockSettings? settings) =>
        settings is null ? _time.LocalTimeZone : TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZoneId);

    // 打ちかけの欄は上書きしない．中身が同じ一覧は入れ替えない（画面の部品を作り直さないため）．
    private void ShowSettings(LockStoreRead read, LockOverview overview)
    {
        var settings = read.Settings;
        _lastSettings = settings;
        foreach (var row in Weekdays)
        {
            row.Load(settings is not null && settings.Weekly.TryGetValue(row.Day, out var time) ? Clock(time) : string.Empty);
        }

        var aiGames = settings?.AiGames ?? [];
        ShowOverrides(settings?.Overrides ?? []);
        ShowAiGames(aiGames, read.Games);
        ShowCandidates(AiGameCandidates.From(read.Games, aiGames, settings?.DeclaredGames));
        ShowDeclaredSettings(settings, read);

        // 状態のファイルを読めないときは，次の回が確定しているかが分からないので，次の回は前の表示のまま．
        if (read.StateUnreadable)
        {
            return;
        }

        NextRoundText = NextTextOf(overview, ZoneOf(settings));
    }

    private void ShowDeclaredSettings(LockSettings? settings, LockStoreRead read)
    {
        var saved = settings?.DefaultDeparture is { } departure ? Clock(departure) : string.Empty;
        var editing = DefaultDepartureText != _savedDefaultDeparture;
        _savedDefaultDeparture = saved;
        if (!editing)
        {
            DefaultDepartureText = saved;
        }

        var current = settings ?? LockSettings.Empty(_time.LocalTimeZone.Id);
        var emulators = read.Emulators ?? [];
        ShowDeclaredGames(current, read.Games, emulators, read.EmulatorKinds);
        ShowDeclaredCandidates(DeclaredGameCandidates.From(read.Games, emulators, current, read.EmulatorKinds));

        _hasAiEmulatorGame = current.AiGames.Any(key => key.Kind == GameKind.Emulator);
        _hasDeclaredEmulator = current.DeclaredEmulators.Count > 0;
        UpdateDeclaredEmulatorNote();
    }

    private void ShowDeclaredGames(
        LockSettings settings, IReadOnlyList<Game> games, IReadOnlyList<EmulatorRegistration> emulators,
        IReadOnlyList<EmulatorKind>? kinds)
    {
        // エミュレータの名前は，候補と同じ作り方にする（何も選んでいない設定で候補を作ると，登録の全部が出る）．
        var names = DeclaredGameCandidates.From([], emulators, LockSettings.Empty(settings.TimeZoneId), kinds)
            .ToDictionary(candidate => candidate.EmulatorExe!, candidate => candidate.DisplayName, StringComparer.OrdinalIgnoreCase);
        var read = settings.DeclaredGames
            .Select(key => (
                Game: (GameKey?)key,
                Exe: (string?)null,
                Name: games.FirstOrDefault(game => Same(game.Key, key))?.DisplayName ?? key.Value))
            .Concat(settings.DeclaredEmulators.Select(exe => (
                Game: (GameKey?)null,
                Exe: (string?)exe,
                Name: names.GetValueOrDefault(PathNormalizer.Normalize(exe), exe))))
            .ToArray();
        if (DeclaredGames.Select(row => (row.Game, Exe: row.EmulatorExe, row.Name)).SequenceEqual(read))
        {
            return;
        }

        DeclaredGames.Clear();
        foreach (var (game, exe, name) in read)
        {
            DeclaredGameRow? row = null;
            row = new DeclaredGameRow(game, exe, name, new RelayCommand(async () => await RemoveDeclaredAsync(row!)));
            DeclaredGames.Add(row);
        }
    }

    private void ShowDeclaredCandidates(IReadOnlyList<DeclaredCandidate> candidates)
    {
        if (_declaredCandidates.SequenceEqual(candidates))
        {
            return;
        }

        // 一覧を替えると，選ぶ部品が選びを外すことがあるので，替える前に控えて，同じものを選び直す．
        var selected = SelectedDeclaredCandidate;
        DeclaredCandidates = candidates;
        SelectedDeclaredCandidate = selected is null
            ? null
            : candidates.FirstOrDefault(candidate => candidate.Game == selected.Game && candidate.EmulatorExe == selected.EmulatorExe);
    }

    private void UpdateDeclaredEmulatorNote() => ShowsDeclaredEmulatorNote =
        _hasAiEmulatorGame && (_hasDeclaredEmulator || SelectedDeclaredCandidate?.EmulatorExe is not null);

    private void ShowOverrides(IReadOnlyList<DateOverride> overrides)
    {
        var read = overrides
            .OrderBy(o => o.Date)
            .Select(o => (
                o.Date,
                DateText: _format.Date(o.Date),
                KindText: o.Departure is { } departure ? Clock(departure) : _text[HolidayKey]))
            .ToArray();
        if (!_overrides.Select(row => (row.Date, row.DateText, row.KindText)).SequenceEqual(read))
        {
            Overrides = [.. read.Select(o => new OverrideRow(
                o.Date, o.DateText, o.KindText, new RelayCommand(async () => await RemoveOverrideAsync(o.Date))))];
        }
    }

    private void ShowAiGames(IReadOnlyList<GameKey> aiGames, IReadOnlyList<Game> games)
    {
        var read = aiGames
            .Select(key => (Key: key, Name: games.FirstOrDefault(game => Same(game.Key, key))?.DisplayName ?? key.Value))
            .ToArray();
        if (!_aiGames.Select(row => (row.Key, row.Name)).SequenceEqual(read))
        {
            AiGames = [.. read.Select(entry => new AiGameRow(
                entry.Key, entry.Name, new RelayCommand(async () => await RemoveAiGameAsync(entry.Key))))];
        }
    }

    private void ShowCandidates(IReadOnlyList<AiGameCandidate> candidates)
    {
        if (_candidates.SequenceEqual(candidates))
        {
            return;
        }

        // 一覧を替えると，選ぶ部品が選びを外すことがあるので，替える前に控えて，同じゲームを選び直す．
        var selected = SelectedCandidate;
        Candidates = candidates;
        SelectedCandidate = selected is null ? null : candidates.FirstOrDefault(candidate => Same(candidate.Key, selected.Key));
    }

    private string NextTextOf(LockOverview overview, TimeZoneInfo zone)
    {
        if (overview.Next is not { } next)
        {
            return _text[NextNoneKey];
        }

        var date = _format.Date(next.LocalDate);
        var start = Clock(TimeZoneInfo.ConvertTime(next.StartUtc, zone));
        var end = Clock(TimeZoneInfo.ConvertTime(next.EndUtc, zone));
        if (overview.NextCutoffUtc is not { } cutoffUtc)
        {
            return Format(NextConfirmedKey, date, start, end);
        }

        // 締め切りが出発の日と違う日になるときは，日付も出す（時刻だけでは，出発の日のこととして読まれる）．
        var cutoff = TimeZoneInfo.ConvertTime(cutoffUtc, zone);
        var cutoffDate = DateOnly.FromDateTime(cutoff.DateTime);
        var cutoffText = cutoffDate == next.LocalDate ? Clock(cutoff) : $"{_format.Date(cutoffDate)} {Clock(cutoff)}";
        return Format(NextKey, date, start, end, cutoffText);
    }

    private string Format(string key, params object[] values) => string.Format(CultureInfo.InvariantCulture, _text[key], values);

    private void Tell(string key)
    {
        _noticeKey = key;
        UpdateView();
    }

    private void ClearNotice()
    {
        _noticeKey = null;
        UpdateView();
    }

    // 画面に出す値を，いまの状態から決め直す（変わったものだけ通知される）．
    // 処理中の印は，ここへ来る前に替わって先に通知される（部品を入れた入れ物が，中の部品より先に押せなくなる）．
    private void UpdateView()
    {
        IsOn = _pendingPosition ?? _isInstalled;
        CanToggle = !IsBusy && _autostartKnown && _exeExists;
        StateText = _text[_isRunning ? RunningKey : StoppedKey];
        ShowsStart = _hasChecked && _isInstalled && !_isRunning;
        ExeMissingNote = _hasChecked && !_exeExists ? _text[ExeMissingKey] : null;
        Message = _noticeKey is { } key
            ? _text[key]
            : _autostartReadFailed || _storeReadFailed ? _text[ReadFailedKey] : null;
    }

    /// <summary>調べる範囲．</summary>
    private enum CheckScope
    {
        /// <summary>全部（設定と状態，exe があるか，自動起動，動いているか）．</summary>
        Everything,

        /// <summary>設定と状態，動いているか．</summary>
        Status,
    }

    /// <summary>全部の調べだけで調べるもの．</summary>
    /// <param name="ExeExists">止める役の exe があるか．</param>
    /// <param name="Installed">自動起動が登録されているか．調べられなかったときは null．</param>
    private sealed record Setup(bool ExeExists, bool? Installed);

    /// <summary>調べた結果．</summary>
    /// <param name="Store">読んだもの．</param>
    /// <param name="Setup">全部の調べだけで調べるもの．調べなかったときは null．</param>
    /// <param name="IsRunning">止める役が動いているか．</param>
    private sealed record CheckResult(LockStoreRead Store, Setup? Setup, bool IsRunning);

    /// <summary>窓口の操作の結果．</summary>
    /// <param name="NoticeKey">知らせの文言のキー．知らせることがなければ null．</param>
    /// <param name="Recheck">操作のあとに，全部を調べ直すか．</param>
    /// <param name="Installed">自動起動の登録を変えたときの，変えたあとの状態．変えていなければ null．</param>
    private sealed record Operated(string? NoticeKey, bool Recheck, bool? Installed);
}
