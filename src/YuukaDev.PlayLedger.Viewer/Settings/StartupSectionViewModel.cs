using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Mvvm;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 「起動」の節の裏側．自動起動（Windows にサインインしたときに，記録係を起こす）を，スイッチで入れる・切る．記録係が動いているかを見せ，止まっていれば起こす（設計書 5.5）．
/// 自動起動と記録係には，窓口（<see cref="IRecorderControl"/>）を通して触る．記録の設定は使わない．
/// そのため，記録の設定を読む・保存する流れの土台（<see cref="RecorderSettingsSectionViewModel"/>）は使わず，この節の流れ（調べる，入れる・切る，起こす）を，ここに書く．
/// <list type="bullet">
/// <item><description>調べる: 節を選んだとき（<see cref="RefreshAsync"/>）と，ウィンドウが前に出たとき（<see cref="ActivatedAsync"/>）は，全部を調べて，全部を入れ替える
/// （exe があるか，ビルドの出力先か，自動起動が登録されているか，記録係が動いているか）．
/// 5 秒ごと（<see cref="TickAsync"/>）は，記録係が動いているかだけを調べる（自動起動は，Windows のプログラムを起こして調べるので，5 秒ごとには見ない）．
/// 前の番の調べか，操作が終わっていなければ，その番は飛ばす．</description></item>
/// <item><description>調べられなかったとき: 自動起動が登録されているかは，Windows のプログラム（schtasks）を起こして調べるので，起こせない，時間内に終わらない，などで，調べられないことがある
/// （窓口が null を答える）．そのときは，画面を落とさず，スイッチの向きを，前に調べられたときのままにして，読めなかった知らせを出す
/// （1 回も調べられていなければ，スイッチは切れていて，押せない）．exe があるか，記録係が動いているかは，調べられた分を，そのまま出す．
/// 次に調べられたら，読めなかった知らせは消える．</description></item>
/// <item><description>操作: 処理中の印を立て，UI のスレッドの外で行う．スイッチは，押したあとの向きで出し，終わったら，登録されているかを調べ直して，その結果の向きで出す．
/// 調べ直せなかったときは，操作ができていれば，押したあとの向き，できなかったなら，前の向きで出す．
/// 操作のあとの調べ直しは，飛ばさない．調べに番号を付け，いちばん新しく始めた調べより古い番号の結果は，出さない
/// （操作の前に始めた調べの結果が，操作のあとの結果を，上書きしないため．土台と同じ考え方）．</description></item>
/// <item><description>知らせ: 2 種類ある．操作の失敗の知らせ（登録できない，解除できない，起こせない）は，調べでは消えない．消えるのは，次の操作を始めたとき．
/// 読めなかった知らせ（自動起動を調べられなかった）は，次に調べられたとき消える．両方あるときは，操作の失敗の知らせを出す．</description></item>
/// </list>
/// UI のスレッドから使う．別のスレッドで動くのは，窓口の呼び出しだけ（画面を止めないため）．
/// 値の書き換えと通知は，窓口の呼び出しの前も後も，呼んだ側の文脈（UI のスレッド）で行う．
/// 窓口が想定していない例外を投げたら，握りつぶさず，そのまま外へ出す（処理中の印と，調べている印は，戻す）．
/// 知らせ（<see cref="Message"/>）は，設定の画面の枠が，節の上に出す（<see cref="ISectionMessage"/>）．
/// </summary>
public sealed class StartupSectionViewModel : ObservableObject, IRefreshable, ISectionMessage
{
    /// <summary>自動起動を登録できなかったときの知らせの，文言のキー．</summary>
    private const string InstallFailedKey = "viewer.settings.startup.install_failed";

    /// <summary>自動起動を解除できなかったときの知らせの，文言のキー．</summary>
    private const string UninstallFailedKey = "viewer.settings.startup.uninstall_failed";

    /// <summary>記録係を起こせなかったときの知らせの，文言のキー．</summary>
    private const string StartFailedKey = "viewer.settings.startup.start_failed";

    /// <summary>記録係の exe が，画面と同じフォルダにないときの文の，文言のキー．</summary>
    private const string RecorderMissingKey = "viewer.settings.startup.recorder_missing";

    /// <summary>記録係が動いているときの状態の，文言のキー．</summary>
    private const string RecorderRunningKey = "viewer.settings.startup.recorder_running";

    /// <summary>記録係が止まっているときの状態の，文言のキー．</summary>
    private const string RecorderStoppedKey = "viewer.settings.startup.recorder_stopped";

    /// <summary>ビルドの出力先にある exe を登録しているときの注意の，文言のキー（いまある文言）．</summary>
    private const string BuildOutputWarningKey = "autostart.warning.build_output";

    /// <summary>自動起動が登録されているかを調べられなかったときの知らせの，文言のキー（いまある文言．設定を読めなかったときと同じ）．</summary>
    private const string ReadFailedKey = "viewer.settings.read_failed";

    private readonly IRecorderControl _control;
    private readonly Localizer _text;

    /// <summary>全部の調べ（節を選んだとき，ウィンドウが前に出たとき）を，1 回でも終えたか．自動起動を調べられなかったときも，終えたものとして数える（ほかは，調べられている）．</summary>
    private bool _hasChecked;

    /// <summary>自動起動が登録されているかを，1 回でも調べられたか．まだ 1 回も調べられていない間は，スイッチは切れていて，押せない．</summary>
    private bool _autostartKnown;

    /// <summary>最後に調べたとき，記録係の exe が，画面と同じフォルダにあったか．</summary>
    private bool _exeExists;

    /// <summary>最後に調べたとき，その exe が，ビルドの出力先にあったか．</summary>
    private bool _isBuildOutput;

    /// <summary>
    /// 自動起動が登録されているか（スイッチが出す向きではなく，調べた状態）．最後に調べられたときの状態．調べられなかったときは，前のまま．
    /// 登録・解除ができて，調べ直せなかったときだけは，操作の結果（登録できたなら登録されている，解除できたなら登録されていない）にする．
    /// </summary>
    private bool _isInstalled;

    /// <summary>最後の自動起動の調べが，調べられなかったか．次に調べられたとき，下ろす．</summary>
    private bool _autostartReadFailed;

    /// <summary>スイッチを押している間（処理中）に，スイッチが出す向き（押したあとの向き）．処理中でなければ null（調べた状態を出す）．</summary>
    private bool? _pendingPosition;

    /// <summary>操作の失敗の知らせの，文言のキー．なければ null．次の操作を始めたとき，下ろす（調べでは下ろさない）．</summary>
    private string? _noticeKey;

    /// <summary>いま動いている調べの数（結果を待っているもの）．</summary>
    private int _checksInFlight;

    /// <summary>いちばん新しく始めた調べの番号．これより古い番号の調べの結果は，出さない．</summary>
    private int _latestCheck;

    private bool _isBusy;
    private bool _isAutostartOn;
    private bool _canToggleAutostart;
    private string? _autostartWarning;
    private string? _recorderMissingNote;
    private bool _isRecorderRunning;
    private string _recorderStateText;
    private bool _showsStartRecorder;
    private bool _canStartRecorder;
    private string? _message;

    /// <summary>作る．何も調べず，何も起こさない（調べるのは，読み直しの知らせが来てから）．</summary>
    /// <param name="control">記録係と自動起動への窓口．</param>
    /// <param name="text">画面に出す文言（状態，注意，知らせ）．</param>
    public StartupSectionViewModel(IRecorderControl control, Localizer text)
    {
        _control = control;
        _text = text;

        // 調べるまでは，記録係は止まっているものとして出す（スイッチは切れていて押せない．「記録を始める」は出さない）．
        _recorderStateText = text[RecorderStoppedKey];

        // コマンドの処理は戻り値のない Action なので，async の例外は握りつぶさずに UI の文脈へ流す
        // （画面全体の，未処理の例外の扱いに任せる．DisplaySectionViewModel のコマンドと同じ書き方）．
        ToggleAutostartCommand = new RelayCommand(async () => await ToggleAutostartAsync());
        StartRecorderCommand = new RelayCommand(async () => await StartRecorderAsync());
    }

    /// <summary>
    /// スイッチを押したあとの処理（登録・解除，記録係を起こす）をしている間は真．その間，この節の部品は押せず，次の操作は受け付けない．
    /// 画面は，これで，部品を入れた入れ物ごと押せなくする．変わったら通知する．
    /// </summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set => Set(ref _isBusy, value);
    }

    /// <summary>
    /// スイッチの向き（入っているか）．変わったら通知する．調べた状態を出す．ただし，登録・解除をしている間は，押したあとの向きを出す
    /// （終わって，調べ直したら，その結果の向きになる．登録できなければ，元に戻る）．
    /// まだ調べられていない間（1 回も調べていない，調べられなかった）は，切れている．調べられなかったときは，前に調べられたときのまま．
    /// </summary>
    public bool IsAutostartOn
    {
        get => _isAutostartOn;
        private set => Set(ref _isAutostartOn, value);
    }

    /// <summary>
    /// スイッチを押せるか．変わったら通知する．処理中でなく，自動起動が登録されているかを 1 回は調べられていて，（exe がある，または，いま登録されている）とき真．
    /// exe がなくても，登録されているものを切ることはできる．
    /// </summary>
    public bool CanToggleAutostart
    {
        get => _canToggleAutostart;
        private set => Set(ref _canToggleAutostart, value);
    }

    /// <summary>登録されていて，exe がビルドの出力先にあるときの注意．なければ null．変わったら通知する．</summary>
    public string? AutostartWarning
    {
        get => _autostartWarning;
        private set => Set(ref _autostartWarning, value);
    }

    /// <summary>記録係の exe が，画面と同じフォルダにないときの文．あるとき，まだ調べていないときは null．変わったら通知する．</summary>
    public string? RecorderMissingNote
    {
        get => _recorderMissingNote;
        private set => Set(ref _recorderMissingNote, value);
    }

    /// <summary>記録係が動いているか．変わったら通知する．まだ調べていない間は，偽．</summary>
    public bool IsRecorderRunning
    {
        get => _isRecorderRunning;
        private set => Set(ref _isRecorderRunning, value);
    }

    /// <summary>記録係の状態の文（動いている，止まっている）．変わったら通知する．</summary>
    public string RecorderStateText
    {
        get => _recorderStateText;
        private set => Set(ref _recorderStateText, value);
    }

    /// <summary>
    /// 「記録を始める」を出すか．変わったら通知する．
    /// 記録係が止まっていて，exe があるとき真（まだ調べ終わっていない間は偽）．処理中かは見ない（処理中に消すと，行の高さが変わるため）．
    /// </summary>
    public bool ShowsStartRecorder
    {
        get => _showsStartRecorder;
        private set => Set(ref _showsStartRecorder, value);
    }

    /// <summary>
    /// 「記録を始める」を押せるか．変わったら通知する．
    /// 出していて（<see cref="ShowsStartRecorder"/>），処理中でないとき真．
    /// </summary>
    public bool CanStartRecorder
    {
        get => _canStartRecorder;
        private set => Set(ref _canStartRecorder, value);
    }

    /// <summary>
    /// 節の上に出す知らせ．なければ null．変わったら通知する．2 種類ある．両方あるときは，操作の失敗の知らせを出す．
    /// 操作の失敗の知らせ（登録できなかった，解除できなかった，起こせなかった）: 調べ（読み直し，5 秒ごと）では消えない．次の操作を始めたとき消える（また失敗すれば，また出る）．
    /// 読めなかった知らせ（自動起動が登録されているかを，調べられなかった）: 次に調べられたとき消える．
    /// </summary>
    public string? Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    /// <summary>スイッチを押したとき．<see cref="ToggleAutostartAsync"/> を呼ぶ．</summary>
    public RelayCommand ToggleAutostartCommand { get; }

    /// <summary>「記録を始める」を押したとき．<see cref="StartRecorderAsync"/> を呼ぶ．</summary>
    public RelayCommand StartRecorderCommand { get; }

    /// <summary>
    /// スイッチを押す．切れていれば自動起動を登録し，入っていれば解除する．押せないとき（<see cref="CanToggleAutostart"/> が偽）は，何もしない．
    /// 処理中にして，スイッチを押したあとの向きで出し，UI のスレッドの外で登録（解除）してから，登録されているかを調べ直して，その結果の向きで出す．
    /// できなかったときは，<see cref="Message"/> に知らせを入れる（調べ直した結果が，元の向きなら，スイッチは元に戻る）．できたときは，前の知らせを消したまま．
    /// </summary>
    public Task ToggleAutostartAsync()
    {
        if (!CanToggleAutostart)
        {
            return Task.CompletedTask;
        }

        // 押せるのは処理中でないときだけなので，スイッチの向きは，調べた状態と同じ．その逆へ．
        var turnOn = !_isInstalled;
        return OperateAsync(
            turnOn ? _control.TryInstallAutostart : _control.TryUninstallAutostart,
            failedKey: turnOn ? InstallFailedKey : UninstallFailedKey,
            pendingPosition: turnOn,
            recheck: true);
    }

    /// <summary>
    /// 「記録を始める」を押す．UI のスレッドの外で，記録係を起こす．押せないとき（<see cref="CanStartRecorder"/> が偽）は，何もしない．
    /// 起こせなかったときは，<see cref="Message"/> に知らせを入れる．起こせたときは，知らせを消したまま．
    /// 動いているかは，起こした直後には調べ直さない（次の 5 秒ごとの調べで替わる）．
    /// </summary>
    public Task StartRecorderAsync()
    {
        if (!CanStartRecorder)
        {
            return Task.CompletedTask;
        }

        return OperateAsync(_control.TryStartRecorder, StartFailedKey, pendingPosition: null, recheck: false);
    }

    /// <summary>節を選んだとき．全部を調べて，全部を入れ替える．前の番の調べか，操作が終わっていなければ，この番は飛ばす．</summary>
    public Task RefreshAsync() => CheckAsync(CheckScope.Everything, afterOperation: false);

    /// <summary>5 秒ごと．記録係が動いているかだけを調べる（自動起動は見ない）．前の番の調べか，操作が終わっていなければ，この番は飛ばす．</summary>
    public Task TickAsync() => CheckAsync(CheckScope.RecorderOnly, afterOperation: false);

    /// <summary>ウィンドウが前に出たとき．<see cref="RefreshAsync"/> と同じ．</summary>
    public Task ActivatedAsync() => CheckAsync(CheckScope.Everything, afterOperation: false);

    /// <summary>
    /// 操作を 1 つ行う．処理中の印を立て，前の操作の失敗の知らせを消し，UI のスレッドの外で操作して，できなければ知らせる．
    /// <paramref name="recheck"/> なら，続けて，自動起動が登録されているかを調べ直す．調べ直しが終わるまで，処理中の印は戻さない．
    /// </summary>
    /// <param name="operation">窓口の操作．できたら true．UI のスレッドの外で呼ばれる．</param>
    /// <param name="failedKey">できなかったときの知らせの，文言のキー．</param>
    /// <param name="pendingPosition">操作をしている間に，スイッチが出す向き．スイッチを動かさない操作は null．</param>
    /// <param name="recheck">操作のあとに，自動起動が登録されているかを調べ直すか．</param>
    private async Task OperateAsync(Func<bool> operation, string failedKey, bool? pendingPosition, bool recheck)
    {
        try
        {
            // 最初の await より前に，処理中の印を立てる（操作が終わる前の，次の操作を受け付けないため）．
            // 次の操作を始めたので，前の操作の失敗の知らせは消す（また失敗すれば，また出る）．
            // try の中で行う: 通知先（画面の結び付けなど）が，この通知で例外を投げても，処理中の印を，真のまま残さない．
            IsBusy = true;
            _pendingPosition = pendingPosition;
            _noticeKey = null;
            UpdateView();

            // 操作は，UI のスレッドの外で行う．Windows のプログラム（schtasks）が終わるのを待つので，画面を止めない．
            // ConfigureAwait(false) は付けない（戻ってから，値を書き換えて通知するため）．
            var succeeded = await Task.Run(operation);
            if (!succeeded)
            {
                _noticeKey = failedKey;
                UpdateView();
            }

            if (recheck)
            {
                // 操作のあとの調べ直しは，飛ばさない（操作の結果を，必ず出す）．
                // 調べ直せなかったときは，操作ができていれば，押したあとの向きになっているものとして出す．できなかったなら，前の向きのまま．
                await CheckAsync(CheckScope.AutostartOnly, afterOperation: true, installedIfUnreadable: succeeded ? pendingPosition : null);
            }
        }
        finally
        {
            _pendingPosition = null;
            IsBusy = false;
            UpdateView();
        }
    }

    /// <summary>
    /// 窓口を調べて，結果を出す．調べるのは UI のスレッドの外．
    /// 自動起動が登録されているかを調べられなかったとき（窓口が null を答えたとき）は，落とさず，読めなかった知らせを出す．
    /// </summary>
    /// <param name="scope">調べる範囲．</param>
    /// <param name="afterOperation">操作のあとの調べ直しか．操作のあとの調べ直しは，別の調べが終わっていなくても，必ず調べる．</param>
    /// <param name="installedIfUnreadable">
    /// 自動起動が登録されているかを調べられなかったとき，登録されているものとして出す値（操作ができたときの，操作の結果）．
    /// null なら，前に調べられたままにする．
    /// </param>
    private async Task CheckAsync(CheckScope scope, bool afterOperation, bool? installedIfUnreadable = null)
    {
        // 前の番の調べか，操作が終わっていなければ，その番は飛ばす（調べを重ねない）．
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
            // 調べるのは，UI のスレッドの外で行う．自動起動は，Windows のプログラムを起こして調べるため．
            // ConfigureAwait(false) は付けない（戻ってから，値を書き換えて通知するため）．
            result = await Task.Run(() => Check(scope));
        }
        finally
        {
            _checksInFlight--;
        }

        // 調べている間に，もっと新しい調べ（操作のあとの調べ直し）が始まっていたら，この結果は古いので出さない．
        if (turn != _latestCheck)
        {
            return;
        }

        Apply(scope, result, installedIfUnreadable);
    }

    /// <summary>窓口を調べる．UI のスレッドの外で呼ばれる．調べる順は，exe があるか，ビルドの出力先か，登録されているか，動いているか．</summary>
    private CheckResult Check(CheckScope scope) => scope switch
    {
        CheckScope.Everything => new CheckResult(
            _control.RecorderExeExists(), _control.IsBuildOutput(), ReadingOf(_control.IsAutostartInstalled()), _control.IsRecorderRunning()),
        CheckScope.RecorderOnly => new CheckResult(null, null, AutostartReading.NotChecked, _control.IsRecorderRunning()),
        CheckScope.AutostartOnly => new CheckResult(null, null, ReadingOf(_control.IsAutostartInstalled()), null),
        _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, "知らない調べの範囲です．"),
    };

    /// <summary>窓口が答えた，自動起動が登録されているか（調べられなかったときは null）を，調べの結果の形にする．</summary>
    private static AutostartReading ReadingOf(bool? installed) => installed switch
    {
        true => AutostartReading.Installed,
        false => AutostartReading.NotInstalled,
        null => AutostartReading.Unreadable,
    };

    /// <summary>
    /// 調べた結果を入れて，画面に出す値を決め直す．調べなかったもの（null，<see cref="AutostartReading.NotChecked"/>）は，前のまま．
    /// 自動起動を調べられなかったとき（<see cref="AutostartReading.Unreadable"/>）は，前のまま（<paramref name="installedIfUnreadable"/> があれば，それ）にして，読めなかった知らせを立てる．
    /// 調べられたら，読めなかった知らせを下ろす．
    /// </summary>
    private void Apply(CheckScope scope, CheckResult result, bool? installedIfUnreadable)
    {
        if (scope == CheckScope.Everything)
        {
            _hasChecked = true;
        }

        _exeExists = result.ExeExists ?? _exeExists;
        _isBuildOutput = result.IsBuildOutput ?? _isBuildOutput;
        IsRecorderRunning = result.IsRunning ?? IsRecorderRunning;

        switch (result.Autostart)
        {
            case AutostartReading.Installed or AutostartReading.NotInstalled:
                _isInstalled = result.Autostart == AutostartReading.Installed;
                _autostartKnown = true;
                _autostartReadFailed = false;
                break;

            case AutostartReading.Unreadable:
                _isInstalled = installedIfUnreadable ?? _isInstalled;
                _autostartReadFailed = true;
                break;
        }

        UpdateView();
    }

    /// <summary>
    /// 画面に出す値を，いまの状態から決め直す．変わったものだけ通知する．
    /// 処理中の印（<see cref="IsBusy"/>）は，ここへ来る前に替わっていて，先に通知される
    /// （部品を入れた入れ物が，中の部品より先に押せなくなる．先に押せなくなったときに，フォーカスを持つ部品を覚えるため）．
    /// </summary>
    private void UpdateView()
    {
        IsAutostartOn = _pendingPosition ?? _isInstalled;
        CanToggleAutostart = !IsBusy && _autostartKnown && (_exeExists || _isInstalled);
        AutostartWarning = _isInstalled && _isBuildOutput ? _text[BuildOutputWarningKey] : null;
        RecorderMissingNote = _hasChecked && !_exeExists ? _text[RecorderMissingKey] : null;
        RecorderStateText = _text[IsRecorderRunning ? RecorderRunningKey : RecorderStoppedKey];
        ShowsStartRecorder = _hasChecked && _exeExists && !IsRecorderRunning;
        CanStartRecorder = !IsBusy && ShowsStartRecorder;

        // 操作の失敗の知らせが先（読めなかった知らせと両方あるとき）．
        Message = _noticeKey is { } key
            ? _text[key]
            : _autostartReadFailed ? _text[ReadFailedKey] : null;
    }

    /// <summary>調べる範囲．</summary>
    private enum CheckScope
    {
        /// <summary>全部（exe があるか，ビルドの出力先か，登録されているか，動いているか）．</summary>
        Everything,

        /// <summary>記録係が動いているかだけ．</summary>
        RecorderOnly,

        /// <summary>自動起動が登録されているかだけ．</summary>
        AutostartOnly,
    }

    /// <summary>自動起動が登録されているかの，調べの結果．</summary>
    private enum AutostartReading
    {
        /// <summary>調べなかった（調べる範囲に入っていない）．</summary>
        NotChecked,

        /// <summary>調べようとしたが，調べられなかった（窓口が null を答えた）．</summary>
        Unreadable,

        /// <summary>登録されていない．</summary>
        NotInstalled,

        /// <summary>登録されている．</summary>
        Installed,
    }

    /// <summary>調べた結果．調べなかったものは null（自動起動は <see cref="AutostartReading.NotChecked"/>）．</summary>
    /// <param name="ExeExists">記録係の exe が，画面と同じフォルダにあるか．</param>
    /// <param name="IsBuildOutput">その exe が，ビルドの出力先にあるか．</param>
    /// <param name="Autostart">自動起動が登録されているか．</param>
    /// <param name="IsRunning">記録係が動いているか．</param>
    private sealed record CheckResult(bool? ExeExists, bool? IsBuildOutput, AutostartReading Autostart, bool? IsRunning);
}
