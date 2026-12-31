using System.Globalization;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Mvvm;
using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Declare;

/// <summary>
/// ナビの下の「今日は出発する」の裏側（宣言のロックの設計書 6.1，6.2）．押せるか，押せない理由，直前の結果を持つ．
/// 押すと，確認の窓を出し，宣言を置いて，止める役が受け取るのを待つ．状態と設定は <see cref="ILockStore"/>，
/// 止める役への窓口は <see cref="ILockControl"/> を通す．回を作るか，断るかを決めるのは，止める役（ここでは決めない）．
/// UI のスレッドから使う．別のスレッドで動くのは，窓口の呼び出しだけ．値の書き換えと通知は，呼んだ側の文脈で行う．
/// </summary>
public sealed class DeclareButtonViewModel : ObservableObject
{
    private const string ButtonKey = "viewer.declare.button";
    private const string ActiveKey = "viewer.declare.active";
    private const string NotRunningKey = "viewer.declare.reason.notRunning";
    private const string NoGamesKey = "viewer.declare.reason.noGames";
    private const string StateUnreadableKey = "viewer.declare.reason.stateUnreadable";
    private const string DoneKey = "viewer.declare.done";
    private const string FailedKey = "viewer.declare.failed";
    private const string UncertainKey = "viewer.declare.uncertain";
    private const string RejectedKeyHead = "viewer.declare.rejected.";

    private readonly ILockStore _store;
    private readonly ILockControl _control;
    private readonly IDeclareDialog _dialog;
    private readonly Localizer _text;
    private readonly DisplayFormat _format;
    private readonly TimeProvider _time;
    private readonly Func<TimeSpan, Task> _delay;

    private string _label;
    private bool _canDeclare;
    private string? _reason;
    private string? _message;
    private bool _isBusy;

    /// <summary>出している結果が「宣言しました」か（その回が終わったら消す）．</summary>
    private bool _messageIsDone;

    /// <summary>
    /// 置いたのに，結果が現れないまま打ち切った宣言の ID．あとで結果が現れたら，出している文を替える（<see cref="Settle"/>）．
    /// 次の宣言を置くまで持つ．なければ null．
    /// </summary>
    private string? _unansweredId;

    /// <summary>読み直しが，まだ終わっていないか．</summary>
    private bool _isRefreshing;

    /// <summary>読み直しと宣言の番号．宣言を始める前に読み始めたものは，あとから終わっても，出さない．</summary>
    private int _turn;

    /// <summary>作る．何も読まない（読むのは，<see cref="RefreshAsync"/> が呼ばれてから）．はじめは押せない．</summary>
    /// <param name="store">出発ロックの設定と状態の入口．</param>
    /// <param name="control">止める役への窓口．</param>
    /// <param name="dialog">確認の窓．</param>
    /// <param name="text">画面に出す文言．</param>
    /// <param name="format">日付の書き方．</param>
    /// <param name="time">いまの時刻と，PC のタイムゾーン．</param>
    /// <param name="delay">結果を待つ間の待ち方．省けば <see cref="Task.Delay(TimeSpan)"/>．</param>
    public DeclareButtonViewModel(
        ILockStore store, ILockControl control, IDeclareDialog dialog, Localizer text, DisplayFormat format,
        TimeProvider time, Func<TimeSpan, Task>? delay = null)
    {
        _store = store;
        _control = control;
        _dialog = dialog;
        _text = text;
        _format = format;
        _time = time;
        _delay = delay ?? Task.Delay;
        _label = text[ButtonKey];

        // コマンドの処理は戻り値のない Action なので，async の例外は握りつぶさずに UI の文脈へ流す（ほかの節のコマンドと同じ）．
        DeclareCommand = new RelayCommand(async () => await DeclareAsync(), () => CanDeclare && !IsBusy);
    }

    /// <summary>ボタンの文字．「今日は出発する」か，宣言の回の間は「… まで，選んだゲームを始められません」．</summary>
    public string Label
    {
        get => _label;
        private set => Set(ref _label, value);
    }

    /// <summary>宣言できる状態か．</summary>
    public bool CanDeclare
    {
        get => _canDeclare;
        private set
        {
            if (Set(ref _canDeclare, value))
            {
                DeclareCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>押せない理由．押せるとき，宣言の回の間，まだ読んでいない間は null．</summary>
    public string? Reason
    {
        get => _reason;
        private set => Set(ref _reason, value);
    }

    /// <summary>
    /// 直前の宣言の結果．なければ null．次に押すまで残る（「宣言しました」は，その回が終わったら消える）．
    /// 打ち切った宣言の結果が，あとから現れたら，その結果の文に替わる．
    /// </summary>
    public string? Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    /// <summary>宣言している間（確認の窓を出している間と，結果を待つ間）は真．その間は，次の操作を受け付けない．</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (Set(ref _isBusy, value))
            {
                DeclareCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>ボタンを押したとき．<see cref="DeclareAsync"/> を呼ぶ．</summary>
    public RelayCommand DeclareCommand { get; }

    /// <summary>読み直して，ボタンの表示を決める．前の番の読み直しか，宣言が終わっていなければ，この番は飛ばす．</summary>
    public async Task RefreshAsync()
    {
        if (IsBusy || _isRefreshing)
        {
            return;
        }

        // 最初の await より前に，読んでいる印を立てる（続けて呼ばれたとき，飛ばせるように）．
        _isRefreshing = true;
        var turn = ++_turn;
        try
        {
            var read = await Task.Run(Read);
            if (turn == _turn)
            {
                Apply(read);
            }
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    /// <summary>
    /// 宣言する．いまの状態で宣言できることを確かめてから，確認の窓を出す．時刻が返ったら宣言を置いて，
    /// 止める役の結果を <see cref="LockDefaults.RequestTimeout"/> まで待つ．現れなければ，置いた宣言を消して，もう 1 回だけ見る．
    /// それでも現れなければ失敗の文（消せなかったときは，届いたか分からないという文）を出すが，止める役が先に読んでいて，
    /// あとから結果が現れることがあるので，次からの読み直しで，その結果の文に替える（宣言は取り消せないので，失敗のままにしない）．
    /// </summary>
    public async Task DeclareAsync()
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            // 最初の await より前に，処理中の印を立てる（次の操作を受け付けないため）．
            IsBusy = true;
            _turn++;
            Tell(null);

            var read = await Task.Run(Read);
            Apply(read);
            if (!CanDeclare || read.Store.Settings is not { } settings)
            {
                return;
            }

            var request = RequestOf(settings, read.Store);
            if (_dialog.Ask(request) is { } departure)
            {
                await PlaceAsync(request.Preview(departure));
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    // 宣言を置いて，結果を待ち，読み直して出す．
    private async Task PlaceAsync(DeclarePreview preview)
    {
        var id = Guid.NewGuid().ToString("N");
        DeclareOutcome? outcome = null;
        var placed = await Task.Run(() => _control.TryDeclare(id, preview.DepartureUtc.ToUniversalTime()));
        var withdrawn = true;
        if (placed)
        {
            // 置き場は 1 つなので，新しい依頼を置いたら，前に打ち切った依頼は，もう追わない．
            _unansweredId = null;
            outcome = await WaitForAnswerAsync(id);
            if (outcome is null)
            {
                // あとから取り込まれないように消す．消す前に取り込まれていたら，その結果を出す．
                withdrawn = await Task.Run(() => _control.TryWithdrawDeclare(id));
                outcome = await Task.Run(() => AnswerFor(id));
            }
        }

        var read = await Task.Run(Read);
        Apply(read);
        switch (outcome)
        {
            case DeclareOutcome.Accepted:
                // 終わりは，止める役が作った回のもの（受け取った時点の設定のロックの長さになる）．
                TellDone(DeclaredOf(read.Store)?.EndUtc ?? preview.EndUtc, read.Store.Settings);
                break;
            case { } rejected:
                TellRejected(rejected);
                break;
            default:
                // 消せなかった宣言は，残っていて，あとから取り込まれることがあるので，「できませんでした」とは言い切らない．
                Tell(_text[withdrawn ? FailedKey : UncertainKey]);
                if (placed)
                {
                    _unansweredId = id;
                    Settle(read.Store);      // 上で読むまでの間に，結果が現れていることがある
                }

                break;
        }
    }

    // 打ち切った宣言の結果が現れていたら，出している文を替える（1 回だけ）．受け取られていて，回がもう終わっていれば，消す．
    private void Settle(LockStoreRead store)
    {
        if (_unansweredId is not { } id
            || store.State is not LockStateRead.Loaded { State.LastDeclare: { } result }
            || result.RequestId != id)
        {
            return;
        }

        _unansweredId = null;
        if (result.Outcome != DeclareOutcome.Accepted)
        {
            TellRejected(result.Outcome);
        }
        else if (DeclaredOf(store) is { } round)
        {
            TellDone(round.EndUtc, store.Settings);
        }
        else
        {
            Tell(null);
        }
    }

    private async Task<DeclareOutcome?> WaitForAnswerAsync(string id)
    {
        var polls = (int)(LockDefaults.RequestTimeout / LockDefaults.RequestPollInterval);
        for (var poll = 0; poll < polls; poll++)
        {
            await _delay(LockDefaults.RequestPollInterval);
            if (await Task.Run(() => AnswerFor(id)) is { } outcome)
            {
                return outcome;
            }
        }

        return null;
    }

    // UI のスレッドの外で呼ばれる．置いた宣言の結果．まだ現れていなければ null．
    private DeclareOutcome? AnswerFor(string id) =>
        _store.Read().State is LockStateRead.Loaded { State.LastDeclare: { } result } && result.RequestId == id
            ? result.Outcome
            : null;

    // UI のスレッドの外で呼ばれる．
    private Snapshot Read() => new(_store.Read(), _control.IsRunning());

    // 読んだものから，ボタンの表示を決める．条件は，上から順に見る．
    private void Apply(Snapshot read)
    {
        var store = read.Store;
        var declared = DeclaredOf(store);
        if (store.StateUnreadable)
        {
            Show(_text[ButtonKey], canDeclare: false, _text[StateUnreadableKey]);
            return;
        }

        Settle(store);
        if (declared is not null)
        {
            Show(Format(ActiveKey, Until(declared.EndUtc, ZoneOf(store.Settings))), canDeclare: false, reason: null);
            return;
        }

        // 回が終わったら，「宣言しました（… まで）」は消す．
        if (_messageIsDone)
        {
            Tell(null);
        }

        // データベースを読めないときは，選んであるかが分からないので，「選んでいない」とは言わない．
        var reason = !read.IsRunning ? _text[NotRunningKey]
            : store.DatabaseUnreadable ? _text[StateUnreadableKey]
            : store.Settings is not { } settings || settings.DeclaredGames.Count + settings.DeclaredEmulators.Count == 0 ? _text[NoGamesKey]
            : null;
        Show(_text[ButtonKey], canDeclare: reason is null, reason);
    }

    private void Show(string label, bool canDeclare, string? reason)
    {
        Label = label;
        Reason = reason;
        CanDeclare = canDeclare;
    }

    private void Tell(string? message, bool isDone = false)
    {
        _messageIsDone = isDone;
        Message = message;
    }

    private void TellDone(DateTimeOffset endUtc, LockSettings? settings) =>
        Tell(Format(DoneKey, Until(endUtc, ZoneOf(settings))), isDone: true);

    private void TellRejected(DeclareOutcome outcome) => Tell(_text[$"{RejectedKeyHead}{outcome}"]);

    private DeclareDialogRequest RequestOf(LockSettings settings, LockStoreRead store)
    {
        var zone = ZoneOf(settings);
        return new DeclareDialogRequest(
            settings.DefaultDeparture,
            DeclaredGameCandidates.SelectedNames(store.Games, store.Emulators ?? [], settings, store.EmulatorKinds),
            departure =>
            {
                // 窓は，終わりの時計の値をそのまま出すので，設定のタイムゾーンの時差にして渡す（瞬間は同じ）．
                var preview = DeclarePreviews.For(settings, departure, _time.GetUtcNow());
                return preview with { EndUtc = TimeZoneInfo.ConvertTime(preview.EndUtc, zone) };
            });
    }

    private ConfirmedRound? DeclaredOf(LockStoreRead store) =>
        store.State is LockStateRead.Loaded loaded ? LockConfirmation.UnfinishedDeclared(loaded.State, _time.GetUtcNow()) : null;

    // 時刻は，設定のタイムゾーンで出す（設定がまだなければ，PC のもの）．
    private TimeZoneInfo ZoneOf(LockSettings? settings) =>
        settings is null ? _time.LocalTimeZone : TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZoneId);

    // 今日のうちに終わるなら時刻だけ．違う日なら，日付も出す（時刻だけでは，今日のこととして読まれる）．
    private string Until(DateTimeOffset endUtc, TimeZoneInfo zone)
    {
        var end = TimeZoneInfo.ConvertTime(endUtc, zone);
        var date = DateOnly.FromDateTime(end.DateTime);
        var clock = end.ToString("HH:mm", CultureInfo.InvariantCulture);
        return date == DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_time.GetUtcNow(), zone).DateTime)
            ? clock
            : $"{_format.Date(date)} {clock}";
    }

    private string Format(string key, params object[] values) => string.Format(CultureInfo.InvariantCulture, _text[key], values);

    /// <summary>読んだもの．</summary>
    /// <param name="Store">設定と状態とゲーム．</param>
    /// <param name="IsRunning">止める役が動いているか．</param>
    private sealed record Snapshot(LockStoreRead Store, bool IsRunning);
}
