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
/// <param name="db">記録先のデータベース．</param>
/// <param name="loadSteam">Steam のライブラリを読む関数．</param>
/// <param name="time">時計．</param>
/// <param name="log">ログに 1 行書く関数．</param>
/// <param name="ownExePaths">PlayLedger 自身の exe（記録係，画面）の場所．ここにある exe は記録しない．</param>
public sealed class RecordingService(
    IProcessSource processes,
    IWindowTitleSource titles,
    PlayLedgerDatabase db,
    Func<SteamLibraryIndex> loadSteam,
    TimeProvider time,
    Action<string> log,
    IReadOnlyList<string>? ownExePaths = null)
{
    /// <summary>見張りのスレッドと，終了処理のスレッドが同時に接続を使わないようにする．</summary>
    private readonly Lock _gate = new();

    private readonly SettingsRepository _settings = new(db);
    private readonly SessionTracker _tracker = new(new GameRepository(db), new SessionRepository(db), TrackerOptions.Default);

    private ActiveGameResolver? _resolver;
    private long _settingsRevision = -1;
    private SteamLibraryIndex _steam = SteamLibraryIndex.Empty;
    private DateTimeOffset? _steamLoadedUtc;

    /// <summary>前回の実行が残した「開いたままのセッション」の始末が済んだか．</summary>
    private bool _recovered;

    /// <summary><see cref="Stop"/> が呼ばれた．</summary>
    private bool _stopped;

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
        try
        {
            LogChanges(_tracker.CloseAll(time.GetUtcNow()));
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
                var now = time.GetUtcNow();
                var resolver = Refresh(now);
                var active = resolver.Resolve(processes.Snapshot());

                if (!_recovered)
                {
                    LogChanges(_tracker.Recover(active, now));
                    _recovered = true;
                }

                if (tick)
                {
                    LogChanges(_tracker.Tick(active, now));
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

    /// <summary>設定が変わったとき，または Steam を読み直す時刻が来たときに，判定の部品を作り直す．</summary>
    private ActiveGameResolver Refresh(DateTimeOffset now)
    {
        var steamReloaded = false;
        if (_steamLoadedUtc is not { } loaded || now < loaded || now - loaded >= RecorderDefaults.SteamReloadInterval)
        {
            _steam = LoadSteam();
            _steamLoadedUtc = now;
            steamReloaded = true;
        }

        var revision = _settings.GetRevision();
        if (_resolver is null || steamReloaded || revision != _settingsRevision)
        {
            _resolver = new ActiveGameResolver(new ProcessClassifier(_settings.LoadRecorderSettings(), _steam, ownExePaths), titles);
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
}
