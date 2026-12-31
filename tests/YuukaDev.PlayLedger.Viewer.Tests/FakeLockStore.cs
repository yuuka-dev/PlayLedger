using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// テスト用の，出発ロックの節の読み書きの入口．設定，状態，ゲームの一覧をメモリの中に持つ．本物のデータベースや状態のファイルには，触らない．
/// <see cref="Read"/> は，読むたびに別の実体を返す（本物が，読むたびに作り直すのと同じ）．
/// <see cref="TryUpdate"/> は，いまの設定に変更を当てて保存する．本物と同じに，正しくない設定は保存せずに例外にする．
/// 呼ばれた回数（<see cref="Reads"/>，<see cref="Updates"/>）を覚える．
/// 画面の裏側は，読み書きを別のスレッドで動かすので，ほかのスレッドから触っても壊れないようにしてある．
/// </summary>
public sealed class FakeLockStore : ILockStore
{
    private readonly Lock _sync = new();

    private LockSettings? _settings;
    private LockStateRead _state = new LockStateRead.Missing();
    private IReadOnlyList<Game> _games = [];
    private IReadOnlyList<EmulatorRegistration> _emulators = [];
    private IReadOnlyList<EmulatorKind> _emulatorKinds = [];
    private bool _databaseUnreadable;
    private bool _failNextUpdate;
    private int _reads;
    private int _updates;

    /// <summary>いまの設定．null は，まだ保存していない．テストから入れ替えると，別の入口で変わったことの真似になる．</summary>
    public LockSettings? Settings
    {
        get
        {
            lock (_sync)
            {
                return _settings;
            }
        }

        set
        {
            lock (_sync)
            {
                _settings = value;
            }
        }
    }

    /// <summary>状態のファイルを読んだ結果．最初は「ない」．</summary>
    public LockStateRead State
    {
        get
        {
            lock (_sync)
            {
                return _state;
            }
        }

        set
        {
            lock (_sync)
            {
                _state = value;
            }
        }
    }

    /// <summary>games 表のゲーム．</summary>
    public IReadOnlyList<Game> Games
    {
        get
        {
            lock (_sync)
            {
                return _games;
            }
        }

        set
        {
            lock (_sync)
            {
                _games = value;
            }
        }
    }

    /// <summary>記録の設定の，登録したエミュレータ．</summary>
    public IReadOnlyList<EmulatorRegistration> Emulators
    {
        get
        {
            lock (_sync)
            {
                return _emulators;
            }
        }

        set
        {
            lock (_sync)
            {
                _emulators = value;
            }
        }
    }

    /// <summary>記録の設定の，足したエミュレータの種類．</summary>
    public IReadOnlyList<EmulatorKind> EmulatorKinds
    {
        get
        {
            lock (_sync)
            {
                return _emulatorKinds;
            }
        }

        set
        {
            lock (_sync)
            {
                _emulatorKinds = value;
            }
        }
    }

    /// <summary>
    /// 真の間，<see cref="Read"/> は，データベースを読めなかった読み（設定は null，ゲームは空，状態はそのまま）を返す．
    /// <see cref="TryUpdate"/> は，いつもどおり，いまの設定に当てる（書くときには読めるようになっていた，の真似）．
    /// </summary>
    public bool DatabaseUnreadable
    {
        get
        {
            lock (_sync)
            {
                return _databaseUnreadable;
            }
        }

        set
        {
            lock (_sync)
            {
                _databaseUnreadable = value;
            }
        }
    }

    /// <summary>真にすると，次の <see cref="TryUpdate"/> 1 回だけが <see cref="SaveOutcome.Failed"/> になる（設定は変えない）．</summary>
    public bool FailNextUpdate
    {
        get
        {
            lock (_sync)
            {
                return _failNextUpdate;
            }
        }

        set
        {
            lock (_sync)
            {
                _failNextUpdate = value;
            }
        }
    }

    /// <summary><see cref="Read"/> が呼ばれた回数．</summary>
    public int Reads
    {
        get
        {
            lock (_sync)
            {
                return _reads;
            }
        }
    }

    /// <summary><see cref="TryUpdate"/> が呼ばれた回数（失敗にした呼び出しも数える）．</summary>
    public int Updates
    {
        get
        {
            lock (_sync)
            {
                return _updates;
            }
        }
    }

    /// <inheritdoc />
    public LockStoreRead Read()
    {
        lock (_sync)
        {
            _reads++;
            return _databaseUnreadable
                ? new LockStoreRead(null, _state, [], DatabaseUnreadable: true)
                : new LockStoreRead(
                    Copy(_settings), _state, [.. _games], Emulators: [.. _emulators], EmulatorKinds: [.. _emulatorKinds]);
        }
    }

    /// <inheritdoc />
    public SaveOutcome TryUpdate(Func<LockSettings?, LockSettings?> edit)
    {
        lock (_sync)
        {
            _updates++;
            if (_failNextUpdate)
            {
                _failNextUpdate = false;
                return SaveOutcome.Failed;
            }

            if (edit(Copy(_settings)) is not { } changed)
            {
                return SaveOutcome.NotSaved;
            }

            if (LockSettingsJson.Validate(changed) is { Count: > 0 } problems)
            {
                throw new ArgumentException($"出発ロックの設定が正しくありません: {string.Join(" / ", problems)}", nameof(edit));
            }

            _settings = changed;
            return SaveOutcome.Saved;
        }
    }

    /// <summary>設定の写し．中身は同じで，一覧は別の実体．</summary>
    private static LockSettings? Copy(LockSettings? source) => source is null
        ? null
        : source with
        {
            Weekly = new Dictionary<DayOfWeek, TimeOnly>(source.Weekly),
            Overrides = [.. source.Overrides],
            AiGames = [.. source.AiGames],
            DeclaredGames = [.. source.DeclaredGames],
            DeclaredEmulators = [.. source.DeclaredEmulators],
        };
}
