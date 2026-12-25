using System.Globalization;
using YuukaDev.PlayLedger.Core.Detection;
using YuukaDev.PlayLedger.Core.Sessions;
using YuukaDev.PlayLedger.Core.Steam;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Core.Recording;

/// <summary>
/// 記録の 1 周期をまとめる．プロセスの一覧を取り，ゲームを判定し，セッションを書く．
/// <para>
/// 周期の途中で何が起きても（データベースのロック，取得の失敗）例外を外に出さない．
/// ログに書いて，次の周期でやり直す．
/// </para>
/// </summary>
/// <param name="processes">プロセスの一覧の取得元．</param>
/// <param name="titles">ウィンドウのタイトルの取得元．</param>
/// <param name="openDatabase">
/// 記録先のデータベースを返す関数．開けないときは例外を出してよい
/// （その周期は失敗になり，次の周期でもう一度呼ぶ）．一度返したら，以後は呼ばない．
/// </param>
/// <param name="loadSteam">Steam のライブラリを読む関数．</param>
/// <param name="time">時計．</param>
/// <param name="log">ログに 1 行書く関数．</param>
/// <param name="ownExePaths">PlayLedger 自身の exe（記録係，画面，止める役）の場所．ここにある exe は記録しない．</param>
/// <param name="suspension">
/// 全スレッドが止まっているプロセスを調べる窓口．止まっているゲームはプレイ時間に数えない．
/// null なら調べない（プロセスがあるゲームは，全部数える）．調べに失敗したら，止まっているものはないとして続け，
/// 失敗が始まったときに 1 回だけログに書く．
/// </param>
public sealed class RecordingService(
    IProcessSource processes,
    IWindowTitleSource titles,
    Func<PlayLedgerDatabase> openDatabase,
    Func<SteamLibraryIndex> loadSteam,
    TimeProvider time,
    Action<string> log,
    IReadOnlyList<string>? ownExePaths = null,
    ISuspensionProbe? suspension = null)
{
    /// <summary>見張りのスレッドと，終了処理のスレッドが同時に接続を使わないようにする．</summary>
    private readonly Lock _gate = new();

    /// <summary>データベースを開けたあとに作る部品．まだ開けていなければ null．</summary>
    private Storage? _storage;

    private ActiveGameResolver? _resolver;

    /// <summary>判定の部品に渡す調べ役（失敗をログに書く）．判定の部品は作り直されるので，失敗の覚えは，この 1 つが持つ．</summary>
    private readonly ReportingProbe? _probe = suspension is null ? null : new ReportingProbe(suspension, log);
    private long _settingsRevision = -1;
    private SteamLibraryIndex _steam = SteamLibraryIndex.Empty;
    private DateTimeOffset? _steamLoadedUtc;

    /// <summary>前回の実行が残した「開いたままのセッション」の始末が済んだか．</summary>
    private bool _recovered;

    /// <summary><see cref="Stop"/> が呼ばれた．</summary>
    private bool _stopped;

    /// <summary>
    /// 設定にある表示言語の ID（設定に入っている値のまま）．まだ一度も設定を読めていなければ null．
    /// 最初に設定を読めた周期と，設定の版が変わった周期に，読み直す．
    /// </summary>
    public string? LanguageId { get; private set; }

    /// <summary>渡された調べ役．渡されていなければ null．記録係の組み合わせを，テストで確かめるために見せる．</summary>
    public ISuspensionProbe? SuspensionProbe => suspension;

    /// <summary>設定と Steam を読み，前回の実行が残したセッションを始末する．</summary>
    public void Start() => Run(tick: false);

    /// <summary>見張りの 1 周期．成功したら true．失敗はログに書いて false を返す．</summary>
    public bool TickOnce() => Run(tick: true);

    /// <summary>
    /// 開いているセッションをすべて閉じる．見張りは続ける．
    /// スリープに入る通知を受けたときに呼ぶ（スリープ前に確認できた時刻を正確に残すため）．
    /// </summary>
    public void CloseSessions()
    {
        lock (_gate)
        {
            CloseAll();
        }
    }

    /// <summary>
    /// 記録を終える．開いているセッションをすべて閉じ，以後の周期は何もしない
    /// （終了処理のあとに遅れて来た周期が，セッションを開き直さないようにする）．
    /// </summary>
    public void Stop()
    {
        lock (_gate)
        {
            _stopped = true;
            CloseAll();
        }
    }

    private void CloseAll()
    {
        if (_storage is not { } storage || !_recovered)
        {
            // データベースをまだ開けていないか，前回の実行が残したセッションの始末がまだ済んでいない．
            // どちらの場合も，この実行が開いたセッションはないので，閉じるものがない（閉じるために開くこともしない）．
            // 前回の残りをここで「いま」で閉じると，記録係が止まっていた時間が遊んだ時間になる．
            // 残りは，次の周期か次の起動の始末が「最後に確認した時刻」で閉じる．
            return;
        }

        try
        {
            LogChanges(storage.Tracker.CloseAll(time.GetUtcNow()));
        }
        catch (Exception e)
        {
            LogError(e);
        }
    }

    private bool Run(bool tick)
    {
        lock (_gate)
        {
            if (_stopped)
            {
                return false;
            }

            try
            {
                // データベースは，開けるまで周期ごとに開き直す．
                // 開けないときに終了すると，タスクスケジューラが毎分起動しては同じ失敗を繰り返すだけで，利用者には何も見えない．
                var storage = _storage ??= OpenStorage();
                var now = time.GetUtcNow();
                var resolver = Refresh(storage.Settings, now);
                var games = resolver.ResolveWithSuspension(processes.Snapshot());

                // 調べ役がなければ，止まっているゲームは渡さない（覚えに触らない）．
                var suspended = suspension is null ? null : games.Suspended;

                if (!_recovered)
                {
                    LogChanges(storage.Tracker.Recover(games.Active, now, suspended));
                    _recovered = true;
                }

                if (tick)
                {
                    LogChanges(storage.Tracker.Tick(games.Active, now, suspended));
                }

                return true;
            }
            catch (Exception e)
            {
                // 記録係は止めない．次の周期でやり直す．
                LogError(e);
                return false;
            }
        }
    }

    private Storage OpenStorage()
    {
        var db = openDatabase();
        return new Storage(
            new SettingsRepository(db),
            new SessionTracker(new GameRepository(db), new SessionRepository(db), TrackerOptions.Default, new SuspendedGameStore(db)));
    }

    /// <summary>
    /// 設定が変わったとき，または Steam を読み直す時刻が来たときに，判定の部品を作り直す．
    /// 最初に設定を読めたときと，設定の版が変わったときは，表示言語も読み直す．
    /// </summary>
    private ActiveGameResolver Refresh(SettingsRepository settings, DateTimeOffset now)
    {
        var steamReloaded = false;
        if (_steamLoadedUtc is not { } loaded || now < loaded || now - loaded >= RecorderDefaults.SteamReloadInterval)
        {
            _steam = LoadSteam();
            _steamLoadedUtc = now;
            steamReloaded = true;
        }

        var revision = settings.GetRevision();
        if (LanguageId is null || revision != _settingsRevision)
        {
            // 言語も，ここ（見張りの周期の中）で読む．別のスレッドが同じ接続で読むと，接続を同時に使うことになるため．
            // 版の番号を先に読み，言語をあとに読む．逆だと，間に画面が言語を替えたとき，新しい版の番号だけを覚えて，新しい言語を読み損ねる．
            // _settingsRevision を書き換える前に読む．読めずに例外になっても，次の周期でもう一度読むため．
            LanguageId = settings.GetLanguage();
        }

        if (_resolver is null || steamReloaded || revision != _settingsRevision)
        {
            _resolver = new ActiveGameResolver(new ProcessClassifier(settings.LoadRecorderSettings(), _steam, ownExePaths), titles, _probe);
            _settingsRevision = revision;
        }

        return _resolver;
    }

    private SteamLibraryIndex LoadSteam()
    {
        try
        {
            return loadSteam();
        }
        catch (Exception e)
        {
            // Steam が読めなくても，Steam 抜きで動き続ける．
            LogError(e);
            return SteamLibraryIndex.Empty;
        }
    }

    private void LogChanges(IReadOnlyList<SessionChange> changes)
    {
        foreach (var change in changes)
        {
            var name = change.Game.DisplayName;
            var start = Format(change.Session.StartUtc);
            log(change.Kind switch
            {
                SessionChangeKind.Opened => $"opened {name} {start}",
                SessionChangeKind.Reopened => $"reopened {name} {start}",
                _ => $"closed {name} {start} - {Format(change.Session.EndUtc ?? change.Session.LastSeenUtc)}",
            });
        }
    }

    private void LogError(Exception e) => log($"error {e.GetType().Name}: {e.Message}");

    private static string Format(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>データベースを使う部品の組．</summary>
    private sealed record Storage(SettingsRepository Settings, SessionTracker Tracker);

    /// <summary>
    /// 調べ役の失敗を，失敗が始まったときに 1 回だけログに書く包み（毎周期は書かない）．失敗はそのまま投げ，握るのは判定の部品
    /// （<see cref="ActiveGameResolver"/>）．ログがないと，調べが失敗し続けても，止まっている時間を黙って数えてしまう．
    /// </summary>
    private sealed class ReportingProbe(ISuspensionProbe inner, Action<string> log) : ISuspensionProbe
    {
        private bool _failing;

        public IReadOnlySet<int> FullySuspended(IReadOnlyCollection<int> pids)
        {
            try
            {
                var stopped = inner.FullySuspended(pids);
                _failing = false;
                return stopped;
            }
            catch (Exception e) when (!_failing)
            {
                _failing = true;
                log($"error suspension probe: {e.GetType().Name}: {e.Message}");
                throw;
            }
        }
    }
}
