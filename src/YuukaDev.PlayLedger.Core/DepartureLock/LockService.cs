using System.Collections.Concurrent;
using YuukaDev.PlayLedger.Core.Detection;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Recording;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Core.Steam;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>止める役が使うファイルと，相手にしない exe．</summary>
/// <param name="StatePath">状態のファイル．</param>
/// <param name="RequestPath">依頼のファイル．</param>
/// <param name="OwnExePaths">PlayLedger 自身の exe（止める役，記録係，画面）の場所．監視フォルダの下にあっても，相手にしない．</param>
/// <param name="DeclarePath">宣言のファイル．</param>
public sealed record LockServiceOptions(
    string StatePath, string RequestPath, IReadOnlyList<string> OwnExePaths, string DeclarePath);

/// <summary>1 周期ぶんの結果．</summary>
/// <param name="Notices">出す知らせ（同じ周期の中で繰り返した分も合わせる）．</param>
/// <param name="View">いまの様子．</param>
/// <param name="NextInterval">次の周期まで待つ時間．</param>
/// <param name="Exit">止める役を終わらせるか．</param>
/// <param name="TimeZoneId">時刻を出すときに使う，設定のタイムゾーン．設定をまだ読めていなければ null．</param>
public sealed record TickResult(
    IReadOnlyList<LockNotice> Notices, LockView View, TimeSpan NextInterval, bool Exit, string? TimeZoneId);

/// <summary>
/// 止める役の 1 周期ぶんの実行: 読む → 決める → 台帳を書く → 行う．判断は <see cref="LockEngine"/> などにあって，ここはつなぐだけ．
/// <para>
/// 周期の途中で何が起きても，例外を外に出さない．ログに書いて，次の周期でやり直す．
/// どのメソッドも，どのスレッドから呼んでもよい．周期は 1 つの錠で守り，窓の操作（<c>Request…</c>）はその錠を待たない．
/// </para>
/// </summary>
/// <param name="processes">プロセスの一覧の取得元（同時には呼ばない）．</param>
/// <param name="titles">ウィンドウのタイトルの取得元．</param>
/// <param name="controller">プロセスを止める・戻す・終了させる窓口．</param>
/// <param name="probe">全スレッドが止まっているかの調べ．</param>
/// <param name="fullscreen">前面が排他の全画面かの調べ．</param>
/// <param name="marks">アンチチートの印の調べ．</param>
/// <param name="openDatabase">データベースを読み取り専用で開く関数．開けなければ null（例外でもよい）．</param>
/// <param name="loadSteam">Steam のライブラリを読む関数．</param>
/// <param name="options">状態と依頼と宣言のファイルと，相手にしない exe．</param>
/// <param name="time">時計．</param>
/// <param name="log">ログに 1 行書く関数．</param>
/// <param name="sleep">非常口で印の調べを待つときの眠り方（テストで差し替える）．省けば <see cref="Thread.Sleep(TimeSpan)"/>．</param>
public sealed class LockService(
    IProcessSource processes,
    IWindowTitleSource titles,
    IProcessController controller,
    ISuspensionProbe probe,
    IFullscreenProbe fullscreen,
    IAntiCheatMarkSource marks,
    Func<PlayLedgerDatabase?> openDatabase,
    Func<SteamLibraryIndex> loadSteam,
    LockServiceOptions options,
    TimeProvider time,
    Action<string> log,
    Action<TimeSpan>? sleep = null)
{
    /// <summary>まだ何も決めていないときの様子．</summary>
    private static readonly LockView NothingToShow = new(DialogMode.None, [], null, 0, false, null, FullscreenWait.None);

    private readonly Lock _gate = new();
    private readonly LockStateFile _stateFile = new(options.StatePath);
    private readonly LockRequestFile _requestFile = new(options.RequestPath);
    private readonly LockRequestFile _declareFile = new(options.DeclarePath);
    private readonly Action<TimeSpan> _sleep = sleep ?? Thread.Sleep;

    // 続く失敗（周期ごとに同じ理由）は，理由が変わったときだけログに書く．
    private readonly FailureNote _saveFailure = new(log, "recovered: the state is saved again");
    private readonly FailureNote _cycleFailure = new(log, "recovered: the cycle works again");
    private readonly FailureNote _databaseFailure = new(log, "recovered: the database is read again");

    /// <summary>窓の操作で届いた命令．周期の錠を取らずに入れる（周期に時間がかかっても，窓を固めないため）．</summary>
    private readonly ConcurrentQueue<LockCommand> _requested = new();

    /// <summary>取り出して，まだ決定に渡していない窓の命令．</summary>
    private readonly List<LockCommand> _windowCommands = [];

    private LockState _state = LockState.Empty;

    /// <summary>ファイルにあるはずの状態（最後に読んだか，書けたもの）．<see cref="_state"/> と違えば，まだ書けていない．</summary>
    private LockState? _saved;

    private bool _loaded;

    // ここから _resolver まで: データベースと Steam から読んだもの．読めないときは，前に読めたものを使い続ける．
    private long? _refreshedAt;
    private long? _revision;
    private LockSettingsRead? _lockSettings;
    private RecorderSettings _recorderSettings = RecorderSettings.Default;
    private long _gamesReadAt;
    private long? _steamLoadedAt;
    private SteamLibraryIndex _steam = SteamLibraryIndex.Empty;

    /// <summary>対象の決め方．記録の設定か Steam の索引を読み直したら，作り直す．</summary>
    private LockTargetResolver? _resolver;

    private DateTimeOffset? _threadsCheckedUtc;
    private long? _sessionEndedAt;

    /// <summary>非常口が，固まった役の代わりに戻している．この間は，止めない．</summary>
    private bool _takingOver;

    private LockView _view = NothingToShow;
    private bool _exit;

    /// <summary>設定にある表示言語の ID（設定に入っている値のまま）．まだ一度も設定を読めていなければ null．</summary>
    public string? LanguageId { get; private set; }

    /// <summary>1 周期を回す．</summary>
    public TickResult Tick()
    {
        lock (_gate)
        {
            return Run(notices =>
            {
                LoadState();
                Refresh();
                return Cycle([], notices);
            });
        }
    }

    /// <summary>「1 分以内にセーブして終了する」が押された．次の <see cref="Tick"/> で効く．周期を待たずに戻る．</summary>
    public void RequestMinute() => _requested.Enqueue(new LockCommand.Minute());

    /// <summary>「再開する」が押された．次の <see cref="Tick"/> で効く．周期を待たずに戻る．</summary>
    public void RequestResume(GameKey group) => _requested.Enqueue(new LockCommand.ResumeGame(group));

    /// <summary>
    /// PC の終了・サインアウトの合図．その場で，止めた分を全部戻す（台帳を読めなかったときは，止まっている「止める」ゲームも戻す）．
    /// そのあと 60 秒は，止めない．
    /// </summary>
    public TickResult SessionEnding()
    {
        lock (_gate)
        {
            // 取り消されたときに，戻したゲームをすぐ止め直さないように，しばらく止めない．
            _sessionEndedAt = time.GetTimestamp();
            return Run(notices =>
            {
                // PC が終わる途中なので，戻すことだけを急ぐ（データベースも，依頼も読まない．一覧も，ふつうは取らない）．
                LoadState();
                var now = time.GetUtcNow();
                IReadOnlySet<ProcessIdentity>? alive = null;
                IReadOnlyList<LockTarget>? targets = null;
                if (_state.LedgerUnreadable)
                {
                    // 前の実行が止めたゲームは，台帳にないので，一覧から探す（非常口と同じ．印の調べが済むのは，待たない）．
                    try
                    {
                        (alive, targets) = ListProcesses(now);
                    }
                    catch (Exception e)
                    {
                        log($"error could not list the processes; resuming what the ledger has: {e.GetType().Name}: {e.Message}");
                    }
                }

                IReadOnlySet<ProcessIdentity>? suspended = null;
                try
                {
                    suspended = CheckThreads(now, alive, targets);
                }
                catch (Exception e)
                {
                    // 合図は 1 回きりなので，調べられなくても，台帳の回数の分は戻す．
                    log($"error could not check the threads; resuming what the ledger has: {e.GetType().Name}: {e.Message}");
                }

                Act(new LockInput(now, alive, targets, suspended, false, true, [new LockCommand.SessionEnding()]), notices);
                Beat(now);
                return LockCadence.For(_state, now, _threadsCheckedUtc).Interval;
            });
        }
    }

    /// <summary>
    /// 非常口が，自分で戻すとき: 外す命令を入れた 1 周期を，その場で回す．
    /// 同じ ID をもう取り込んでいれば，外す命令は効かない（戻しかけの台帳は，いつもの突き合わせで戻し切る）．
    /// </summary>
    public TickResult ReleaseNow(string requestId) => RunNow([new LockCommand.Release(requestId)]);

    /// <summary>
    /// 非常口が，固まった止める役の代わりに，自分で戻す（呼ぶ側は，その役を終わらせて，多重起動の印を持っておく）．
    /// 曜日の回を外す命令と，全部戻す命令（宣言の回の相手も戻す．宣言の回は残る）を入れた周期を回し，
    /// 戻し切れずに台帳に行が残れば，少しおきに回し直す．この間は，新しく止めない．
    /// </summary>
    /// <param name="requestId">依頼の ID（応えがなかった依頼と同じもの）．</param>
    /// <returns>
    /// 命令を取り込んで，台帳が空になり，台帳を読めなかった印もなく，状態に書けたら true．
    /// 書けなければ false（起こし直された止める役が，古い状態で止め直すため）．
    /// </returns>
    public bool TakeOver(string requestId)
    {
        lock (_gate)
        {
            _takingOver = true;
            try
            {
                // 全部戻す命令は，ID を分ける: 固まった役が，外す依頼を取り込んだあとでも効くように
                // （同じ ID は二度取り込まないので，宣言の回の相手が，止まったままになる）．
                LockCommand[] commands = [new LockCommand.Release(requestId), new LockCommand.ResumeAll($"{requestId}/all")];

                // 全部戻す道なので，台帳が空になるまで回す（持ち主のいない行だけを見ると，宣言の回が持つ行の戻し損ねを見落とす）．
                bool Done() => IsAllResumed(requestId) && _state.Ledger.Count == 0;

                RunNow(commands);
                for (var retry = 0; retry < LockDefaults.TakeOverRetries && !Done(); retry++)
                {
                    _sleep(LockDefaults.TakeOverRetryInterval);
                    Run(notices =>
                    {
                        Refresh();
                        return Cycle(commands, notices);
                    });
                }

                return Done() && ReferenceEquals(_state, _saved);
            }
            finally
            {
                _takingOver = false;
            }
        }
    }

    // 戻し終えたか: 依頼を取り込んで，持ち主のいない行がなく（宣言の回が持つ行は，止めたままでよい），台帳を読めている．
    private bool IsAllResumed(string requestId) =>
        _state.HandledRequests.Contains(requestId)
        && LockHolds.FreeRows(_state, time.GetUtcNow()).Count == 0
        && !_state.LedgerUnreadable;

    /// <summary>命令を入れた 1 周期を，その場で回す．台帳を読めなかったときは，先に，印の調べが済むのを待つ．</summary>
    private TickResult RunNow(IReadOnlyList<LockCommand> commands)
    {
        lock (_gate)
        {
            return Run(notices =>
            {
                LoadState();
                Refresh();
                if (_state.LedgerUnreadable)
                {
                    WaitForMarks();
                }

                return Cycle(commands, notices);
            });
        }
    }

    /// <summary>周期の本体を行う．本体は，次の周期まで待つ時間を返す．例外は，外へ出さずにログに残し，次の周期でやり直す．</summary>
    private TickResult Run(Func<List<LockNotice>, TimeSpan> body)
    {
        var notices = new List<LockNotice>();
        try
        {
            var interval = body(notices);
            _cycleFailure.Succeeded();
            return new TickResult(notices, _view, interval, _exit, _state.LastGoodSettings?.TimeZoneId);
        }
        catch (Exception e)
        {
            // 止める役は，落とさない．途中で終わらせることもしない（戻し切っていないかもしれない）．
            // 同じ理由かは型と文で見分け，書くときは呼び出しの跡も残す．
            _cycleFailure.Failed($"{e.GetType().FullName}: {e.Message}", $"error {e}");
            return new TickResult(notices, _view, LockDefaults.IdleInterval, false, _state.LastGoodSettings?.TimeZoneId);
        }
    }

    /// <summary>読んだあとの 1 周期: 回を確定し，宣言と依頼と窓の命令を合わせて，決めて，行う．返すのは，次の周期まで待つ時間．</summary>
    private TimeSpan Cycle(IReadOnlyList<LockCommand> extra, List<LockNotice> notices)
    {
        var now = time.GetUtcNow();

        // 宣言がある周期は，間隔を待たずにデータベースを読み直す（選んだゲームを足した直後の宣言に，新しい一覧を使う）．
        var declaration = ReadDeclaration(now);
        if (declaration is not null)
        {
            Refresh(reload: true);
        }

        // 出発ロックの設定を一度も読めていなければ，回を決めない（触らないゲームの写しには，あとから足せないので）．
        if (_state.LastGoodSettings is { } settings)
        {
            _state = LockConfirmation.Apply(_state, settings, _state.LastGoodUntouched, now);
        }

        var request = ReadRequest(now);
        List<LockCommand> commands = [];
        if (declaration is not null)
        {
            commands.Add(declaration);
        }

        if (request is not null && CommandOf(request) is { } command)
        {
            commands.Add(command);
        }

        while (_requested.TryDequeue(out var requested))
        {
            _windowCommands.Add(requested);
        }

        commands.AddRange(_windowCommands);
        commands.AddRange(extra);

        // 最初の周期と，命令のある周期は，間隔の決まりによらず，一覧もスレッドも調べる．
        var cadence = LockCadence.For(_state, now, _threadsCheckedUtc <= now ? _threadsCheckedUtc : null);
        var everything = _threadsCheckedUtc is null || commands.Count > 0;

        IReadOnlySet<ProcessIdentity>? alive = null;
        IReadOnlyList<LockTarget>? targets = null;
        if (cadence.ListProcesses || everything)
        {
            (alive, targets) = ListProcesses(now, declaring: declaration is not null);
        }

        var suspended = cadence.CheckThreads || everything ? CheckThreads(now, alive, targets) : null;

        var fullscreenNow = IsExclusiveFullscreen(now, declaring: declaration is not null);
        Act(new LockInput(now, alive, targets, suspended, fullscreenNow, SuspendPaused(), commands), notices);
        _windowCommands.Clear();
        Beat(now);

        // 依頼と宣言は，行ったあと，状態に書けたときだけ消す（書けなければ，取り込んだことがメモリにしかないので残す）．
        // 途中で例外になった依頼も残るので，次の周期にもう一度読む（同じ ID は，二度は効かない）．
        if (request is not null && ReferenceEquals(_state, _saved))
        {
            Remove(_requestFile, request.Id);
        }

        if (declaration is not null && ReferenceEquals(_state, _saved))
        {
            Remove(_declareFile, declaration.RequestId);
        }

        // 間隔は，決めたあとの回で決め直す（宣言の回は，この周期にできる）．
        return LockCadence.For(_state, now, _threadsCheckedUtc).Interval;
    }

    /// <summary>
    /// 最初の周期だけ，状態のファイルを読む．ないときは空．読めないときは，空として始めて，台帳を読めなかった印を立てて保存する
    /// （非常口が，止まっているゲームを戻せるように）．
    /// </summary>
    private void LoadState()
    {
        if (_loaded)
        {
            return;
        }

        var read = _stateFile.Load();
        _loaded = true;
        switch (read)
        {
            case LockStateRead.Loaded loaded:
                _state = _saved = loaded.State;
                break;
            case LockStateRead.Broken broken:
                log($"error could not read the state; starting empty: {broken.Reason}");
                _state = LockState.Empty with { LedgerUnreadable = true };
                Save(time.GetUtcNow());
                break;
        }
    }

    /// <summary>
    /// 5 秒ごと（と最初）に，Steam の索引（10 分ごと）とデータベースを読む．
    /// <paramref name="reload"/> なら，間隔を待たずに読んで，games 表も読み直す．
    /// </summary>
    private void Refresh(bool reload = false)
    {
        if (!reload && _refreshedAt is { } refreshedAt
            && time.GetElapsedTime(refreshedAt) < LockDefaults.SettingsRefreshInterval)
        {
            return;
        }

        _refreshedAt = time.GetTimestamp();
        RefreshSteam();
        try
        {
            if (ReadDatabase(reload))
            {
                _databaseFailure.Succeeded();
            }
        }
        catch (Exception e)
        {
            var reason = $"{e.GetType().Name}: {e.Message}";
            _databaseFailure.Failed(reason, $"error could not read the database: {reason}");
        }
    }

    private void RefreshSteam()
    {
        if (_steamLoadedAt is { } loadedAt && time.GetElapsedTime(loadedAt) < RecorderDefaults.SteamReloadInterval)
        {
            return;
        }

        _steamLoadedAt = time.GetTimestamp();
        try
        {
            var loaded = loadSteam();

            // 読めなかったときは，例外ではなく空の索引が返る．前に読めたものがあれば，それを使い続ける
            // （空にすると，次に読むまでの間，Steam のゲームを止めも終了させもしなくなる）．
            if (loaded.LibraryPaths.Count == 0 && _steam.LibraryPaths.Count > 0)
            {
                log("error the Steam library is empty now; keeping the last one");
                return;
            }

            _steam = loaded;
            _resolver = null;
        }
        catch (Exception e)
        {
            // Steam を読めなくても，前に読めた索引で動き続ける．
            log($"error could not read the Steam library: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// データベースを読み取り専用で開いて，版の番号を読む．版が変わったら，出発ロックの設定と記録の設定と表示言語を読み直す．
    /// games 表は，版が変わったときと，1 分ごとと，<paramref name="reload"/> のときに読む．データベースがまだなければ false．
    /// </summary>
    private bool ReadDatabase(bool reload)
    {
        using var db = openDatabase();
        if (db is null)
        {
            return false;
        }

        var settings = new SettingsRepository(db);
        var revision = settings.GetRevision();
        var changed = revision != _revision;
        if (!reload && !changed && time.GetElapsedTime(_gamesReadAt) < LockDefaults.GamesReloadInterval)
        {
            return true;
        }

        var games = new GameRepository(db).GetAll();
        if (changed)
        {
            _lockSettings = settings.LoadLockSettings();
            _recorderSettings = settings.LoadRecorderSettings();
            LanguageId = settings.GetLanguage();
            _resolver = null;

            // 版の番号を覚えるのは，全部読めてから（途中で失敗したら，次の機会にもう一度読む）．
            _revision = revision;
            if (_lockSettings is LockSettingsRead.Broken broken)
            {
                log($"error could not read the lock settings; using the last good ones: {broken.Reason}");
            }
        }

        _gamesReadAt = time.GetTimestamp();
        if (_lockSettings is LockSettingsRead.Loaded loaded)
        {
            KeepGood(loaded.Settings, games);
        }

        return true;
    }

    /// <summary>出発ロックの設定と games 表の両方が読めたら，状態の写しを組で置き換える．中身が同じなら，そのまま（書き直さない）．</summary>
    private void KeepGood(LockSettings settings, IReadOnlyList<Game> games)
    {
        var untouched = UntouchedSet.Build(settings.AiGames, games);
        var declared = DeclaredSet.Build(settings.DeclaredGames, settings.DeclaredEmulators, games);
        if (_state.LastGoodSettings is { } kept
            && LockSettingsJson.Serialize(kept) == LockSettingsJson.Serialize(settings)
            && _state.LastGoodUntouched.AiKeys.SequenceEqual(untouched.AiKeys)
            && _state.LastGoodUntouched.IgnoredKeys.SequenceEqual(untouched.IgnoredKeys)
            && _state.LastGoodDeclared.Games.SequenceEqual(declared.Games)
            && _state.LastGoodDeclared.EmulatorExes.SequenceEqual(declared.EmulatorExes))
        {
            return;
        }

        _state = _state with { LastGoodSettings = settings, LastGoodUntouched = untouched, LastGoodDeclared = declared };
    }

    /// <summary>
    /// 依頼を読む．作られてから 60 秒を超えたものは，取り込まずに消す
    /// （止める役が動いていない間に置かれた「終わる」の依頼が残っていて，起こした直後に終わらないように）．
    /// 宣言は，宣言のファイルからだけ受け取るので，ここにあれば消す．
    /// </summary>
    private LockRequest? ReadRequest(DateTimeOffset now)
    {
        if (_requestFile.TryRead() is not { } request)
        {
            return null;
        }

        if (request.Kind != LockRequestKind.Declare && now - request.CreatedUtc <= LockDefaults.RequestMaxAge)
        {
            return request;
        }

        log($"discarded an old or misplaced request {request.Kind} {request.Id}");
        _requestFile.TryDelete();
        return null;
    }

    /// <summary>
    /// 宣言を読んで，命令にする．宣言でないもの，出発の時刻がないもの，置いた時刻が先のもの，置いてから 60 秒を超えたものは，
    /// 取り込まずに消す（古い宣言が，あとから，取り消せない回にならないように）．
    /// </summary>
    private LockCommand.Declare? ReadDeclaration(DateTimeOffset now)
    {
        if (_declareFile.TryRead() is not { } request)
        {
            return null;
        }

        if (request is { Kind: LockRequestKind.Declare, DepartureUtc: { } departure }
            && request.CreatedUtc <= now
            && now - request.CreatedUtc <= LockDefaults.RequestMaxAge)
        {
            return new LockCommand.Declare(request.Id, departure);
        }

        log($"discarded a declaration {request.Kind} {request.Id}");
        _declareFile.TryDelete();
        return null;
    }

    /// <summary>依頼のファイルの依頼を，命令にする．命令にしない種類は null．</summary>
    private static LockCommand? CommandOf(LockRequest request) => request.Kind switch
    {
        LockRequestKind.Release => new LockCommand.Release(request.Id),
        LockRequestKind.Quit => new LockCommand.Quit(request.Id),
        _ => null,
    };

    /// <summary>取り込んだ依頼を消す．読んだあとに別の依頼が置かれていたら，残す（次の周期に読む）．</summary>
    private static void Remove(LockRequestFile file, string id)
    {
        if (file.TryRead()?.Id == id)
        {
            file.TryDelete();
        }
    }

    /// <summary>
    /// プロセスの一覧を取って，ゲームのプロセスの扱いを決める．触らないゲームとエミュレータの判断は，曜日の回のもので，
    /// 回の最中に決めたエミュレータの判断は，その回に足す．選んだゲームの扱いは，終わっていない宣言の回があるとき，
    /// 宣言を取り込む周期（<paramref name="declaring"/>），台帳を読めなかった間（宣言の回を失っていても，
    /// 選んだゲームを戻せるように）に決める．
    /// </summary>
    private (IReadOnlySet<ProcessIdentity> Alive, IReadOnlyList<LockTarget> Targets) ListProcesses(
        DateTimeOffset now, bool declaring = false)
    {
        var snapshot = processes.Snapshot();
        var weekly = LockConfirmation.CurrentWeekly(_state, now);
        var active = weekly?.StartUtc <= now ? weekly : null;
        var untouched = weekly is null
            ? _state.LastGoodUntouched
            : LockConfirmation.EffectiveUntouched(weekly, _state.LastGoodUntouched);

        // 宣言の回の相手は，受け取ったときの写しと，いまの一覧の，どちらかにあるもの．
        var declared = LockConfirmation.UnfinishedDeclared(_state, now)?.Declared.Union(_state.LastGoodDeclared)
            ?? (declaring || _state.LedgerUnreadable ? _state.LastGoodDeclared : null);
        _resolver ??= new LockTargetResolver(
            new ProcessClassifier(_recorderSettings, _steam, options.OwnExePaths), titles, marks);

        var resolved = _resolver.Resolve(
            snapshot, untouched, weekly?.EmulatorDecisions ?? [], decideEmulators: active is not null, declared);
        if (active is not null && resolved.NewDecisions.Count > 0)
        {
            var decided = active with { EmulatorDecisions = [.. active.EmulatorDecisions, .. resolved.NewDecisions] };
            _state = _state with { Rounds = [.. _state.Rounds.Select(round => ReferenceEquals(round, active) ? decided : round)] };
        }

        var alive = snapshot.Select(process => new ProcessIdentity(process.Pid, process.StartUtc)).ToHashSet();
        return (alive, resolved.Targets);
    }

    /// <summary>
    /// 台帳と確かめの予定のプロセスの，全スレッドが止まっているかを調べる．台帳を読めなかった間は，「止める」と，
    /// 印の調べが済んでいないか失敗したプロセス（非常口で戻すかもしれないもの，台帳を読めなかった印を下ろせない理由になるもの．
    /// 曜日の回の扱いか，選んだゲームの扱いの，どちらかが当たるもの）も調べる．
    /// </summary>
    private IReadOnlySet<ProcessIdentity> CheckThreads(
        DateTimeOffset now, IReadOnlySet<ProcessIdentity>? alive, IReadOnlyList<LockTarget>? targets)
    {
        var watched = _state.Ledger.Select(entry => entry.Process)
            .Concat(_state.ResumeChecks.Select(check => check.Process))
            .ToHashSet();
        if (_state.LedgerUnreadable && targets is not null)
        {
            static bool MayResume(TargetVerdict? verdict) =>
                verdict is TargetVerdict.Stop or TargetVerdict.MarkPending or TargetVerdict.MarkFailed;
            watched.UnionWith(targets
                .Where(target => MayResume(target.Verdict) || MayResume(target.DeclaredVerdict))
                .Select(target => target.Identity));
        }

        var stopped = probe.FullySuspended([.. watched.Select(process => process.Pid)]);
        _threadsCheckedUtc = now;

        // 調べは PID で行うので，一覧にないもの（もう終わった，PID が使い回された）は除く．
        return watched
            .Where(process => stopped.Contains(process.Pid) && (alive is null || alive.Contains(process)))
            .ToHashSet();
    }

    /// <summary>
    /// 始まりの 31 分前から終わりまでの回があるときと，宣言を取り込む周期（<paramref name="declaring"/>．回はまだなくても，
    /// この周期に止める）に，前面が排他の全画面かを調べる．
    /// </summary>
    private bool IsExclusiveFullscreen(DateTimeOffset now, bool declaring) =>
        (declaring
            || (LockConfirmation.Current(_state, now) is { } round && now >= round.StartUtc - LockDefaults.NearWatchLead))
        && fullscreen.IsExclusiveFullscreen();

    private bool SuspendPaused() =>
        _takingOver || (_sessionEndedAt is { } endedAt && time.GetElapsedTime(endedAt) < LockDefaults.SessionEndingHold);

    /// <summary>決めて，台帳を書いてから行い，結果を反映する．反映で出た操作（止められなかった組を戻す）がなくなるまで繰り返す．</summary>
    private void Act(LockInput input, List<LockNotice> notices)
    {
        var ledgerWasUnreadable = _state.LedgerUnreadable;
        var decision = LockEngine.Decide(_state, input);
        _state = decision.State;

        // 記録の設定を起きてから一度も読めていなければ，監視フォルダのゲームを見分けられず，止まったままでも分からないので，
        // 台帳を読めなかった印は下ろさない．
        if (ledgerWasUnreadable && !_state.LedgerUnreadable && _revision is null)
        {
            log("error the recorder settings have never been read; keeping the unreadable-ledger mark");
            _state = _state with { LedgerUnreadable = true };
        }

        _view = decision.View;
        _exit |= decision.Exit;
        notices.AddRange(decision.Notices);

        var operations = decision.Operations;
        for (var pass = 0; operations.Count > 0 && pass < LockDefaults.MaxOperationRounds; pass++)
        {
            var ledgerWritten = Save(input.NowUtc);
            var results = Perform(operations, ledgerWritten);
            var applied = LockEngine.Apply(_state, results, input.NowUtc, previous: _view);
            _state = applied.State;
            _view = applied.View;
            notices.AddRange(applied.Notices);
            operations = applied.Operations;
        }

        if (operations.Count > 0)
        {
            log($"error operations did not settle; {operations.Count} left for a later tick");
        }
    }

    /// <summary>
    /// 操作を行う．台帳を書けなかったまとまりでは，止める操作だけを見送り，結果にも入れない
    /// （次の周期にやり直す．「できなかった」と返すと，その組は，この回は触らないことになる）．
    /// </summary>
    private List<OperationResult> Perform(IReadOnlyList<LockOperation> operations, bool ledgerWritten)
    {
        var results = new List<OperationResult>(operations.Count);
        foreach (var operation in operations)
        {
            if (operation is LockOperation.Suspend && !ledgerWritten)
            {
                continue;
            }

            var outcome = operation switch
            {
                LockOperation.Suspend => controller.Suspend(operation.Process),
                LockOperation.Resume resume => controller.Resume(operation.Process, resume.Count),
                LockOperation.Terminate => controller.Terminate(operation.Process),
                _ => throw new InvalidOperationException($"unknown operation: {operation}"),
            };
            log($"{operation.GetType().Name.ToLowerInvariant()} {operation.DisplayName} pid={operation.Process.Pid}: {outcome}");
            results.Add(new OperationResult(operation, outcome));
        }

        return results;
    }

    /// <summary>心拍が古くなっていれば新しくして，状態が変わっていれば書く．</summary>
    private void Beat(DateTimeOffset now)
    {
        if ((now - _state.HeartbeatUtc).Duration() >= LockDefaults.HeartbeatInterval)
        {
            _state = _state with { HeartbeatUtc = now };
        }

        Save(now);
    }

    /// <summary>
    /// 状態が，ファイルにあるものと違えば書く（心拍も新しくする）．書けなければ false（違うままなので，次の機会にまた書く）．
    /// </summary>
    private bool Save(DateTimeOffset now)
    {
        if (ReferenceEquals(_state, _saved))
        {
            return true;
        }

        var next = _state with { HeartbeatUtc = now };
        if (!_stateFile.TrySave(next))
        {
            _saveFailure.Failed(_stateFile.LastError ?? string.Empty, $"error could not save the state: {_stateFile.LastError}");
            return false;
        }

        _saveFailure.Succeeded();
        _state = _saved = next;
        return true;
    }

    /// <summary>
    /// 台帳を読めなかったときは，止まっている「止める」ゲームを戻すので，印の調べが済むまで（止まっていて，
    /// 調べが済んでいないプロセスがなくなるまで），少しずつ待つ．上限に達したら，そのまま進む．
    /// </summary>
    private void WaitForMarks()
    {
        var attempts = (int)(LockDefaults.ReleaseMarkWait / LockDefaults.ReleaseMarkPollInterval);
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            var (_, targets) = ListProcesses(time.GetUtcNow());
            var pending = targets
                .Where(target => target.Verdict == TargetVerdict.MarkPending
                    || target.DeclaredVerdict == TargetVerdict.MarkPending)
                .Select(target => target.Process.Pid)
                .ToList();
            if (pending.Count == 0 || probe.FullySuspended(pending).Count == 0)
            {
                return;
            }

            _sleep(LockDefaults.ReleaseMarkPollInterval);
        }
    }

    /// <summary>続く失敗を，理由が変わったときだけログに書き，直ったら 1 行書く（周期ごとに同じ行を並べないため）．</summary>
    private sealed class FailureNote(Action<string> log, string recovered)
    {
        private string? _reason;

        public void Failed(string reason, string line)
        {
            if (reason != _reason)
            {
                _reason = reason;
                log(line);
            }
        }

        public void Succeeded()
        {
            if (_reason is not null)
            {
                _reason = null;
                log(recovered);
            }
        }
    }
}
