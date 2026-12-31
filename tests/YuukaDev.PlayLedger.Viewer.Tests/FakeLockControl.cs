using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// テスト用の，止める役と自動起動への窓口．本物の自動起動のタスク（schtasks），exe の起動，多重起動の印，依頼のファイルには，触らない．
/// 状態と，操作の成否を，テストから入れておく．登録・解除できたら，その状態にする（起こせたら，動いている状態にする）．
/// 終わるよう頼んでも，動いている状態は変えない（本物も，依頼を置くだけで，止まるのはあとになる）．
/// 呼ばれた操作の名前（<see cref="Calls"/>）と，呼ばれたスレッドの ID（<see cref="ThreadIds"/>）を，呼ばれた順に覚える．
/// <see cref="HoldNext"/> で，ある操作の次の呼び出し 1 回を，門が開くまで待たせられる．
/// 画面の裏側は，窓口を別のスレッドで動かすので，ほかのスレッドから触っても壊れないようにしてある．
/// </summary>
public sealed class FakeLockControl : ILockControl
{
    private readonly Lock _sync = new();
    private readonly List<string> _calls = [];
    private readonly List<int> _threadIds = [];
    private readonly Dictionary<string, ManualResetEventSlim> _holds = [];

    private volatile bool _exeExists = true;
    private volatile bool _autostartInstalled;
    private volatile bool _autostartCheckFails;
    private volatile bool _running;
    private volatile bool _installSucceeds = true;
    private volatile bool _uninstallSucceeds = true;
    private volatile bool _startSucceeds = true;
    private volatile bool _quitSucceeds = true;
    private volatile bool _releaseSucceeds = true;
    private volatile bool _declareSucceeds = true;
    private volatile bool _withdrawSucceeds = true;
    private readonly List<(string RequestId, DateTimeOffset DepartureUtc)> _declarations = [];
    private readonly List<string> _withdrawals = [];

    /// <summary>止める役の exe が，画面と同じフォルダにあるか．最初は，ある．</summary>
    public bool ExeExists
    {
        get => _exeExists;
        set => _exeExists = value;
    }

    /// <summary>自動起動が登録されているか．最初は，されていない．</summary>
    public bool AutostartInstalled
    {
        get => _autostartInstalled;
        set => _autostartInstalled = value;
    }

    /// <summary>真にすると，自動起動が登録されているかは，調べられない（null）．</summary>
    public bool AutostartCheckFails
    {
        get => _autostartCheckFails;
        set => _autostartCheckFails = value;
    }

    /// <summary>止める役が動いているか．最初は，動いていない．</summary>
    public bool Running
    {
        get => _running;
        set => _running = value;
    }

    /// <summary>登録が成功するか．</summary>
    public bool InstallSucceeds
    {
        get => _installSucceeds;
        set => _installSucceeds = value;
    }

    /// <summary>解除が成功するか．</summary>
    public bool UninstallSucceeds
    {
        get => _uninstallSucceeds;
        set => _uninstallSucceeds = value;
    }

    /// <summary>起こせるか．</summary>
    public bool StartSucceeds
    {
        get => _startSucceeds;
        set => _startSucceeds = value;
    }

    /// <summary>終わるよう頼めるか．</summary>
    public bool QuitSucceeds
    {
        get => _quitSucceeds;
        set => _quitSucceeds = value;
    }

    /// <summary>非常口を起こせるか．</summary>
    public bool ReleaseSucceeds
    {
        get => _releaseSucceeds;
        set => _releaseSucceeds = value;
    }

    /// <summary>宣言を置けるか．</summary>
    public bool DeclareSucceeds
    {
        get => _declareSucceeds;
        set => _declareSucceeds = value;
    }

    /// <summary>置いた宣言を消せるか．</summary>
    public bool WithdrawSucceeds
    {
        get => _withdrawSucceeds;
        set => _withdrawSucceeds = value;
    }

    /// <summary>置いた宣言を消すよう呼ばれたときの動き（消そうとしている間に，取り込まれた，の真似に使う）．なければ null．</summary>
    public Action? OnWithdraw { get; set; }

    /// <summary>置くよう呼ばれた宣言（ID と出発の時刻）．呼ばれた順．</summary>
    public IReadOnlyList<(string RequestId, DateTimeOffset DepartureUtc)> Declarations
    {
        get
        {
            lock (_sync)
            {
                return [.. _declarations];
            }
        }
    }

    /// <summary>消すよう呼ばれた宣言の ID．呼ばれた順．</summary>
    public IReadOnlyList<string> Withdrawals
    {
        get
        {
            lock (_sync)
            {
                return [.. _withdrawals];
            }
        }
    }

    /// <summary>呼ばれた操作の名前（<c>nameof(ILockControl.…)</c> と同じ）．呼ばれた順．</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_sync)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>呼ばれたスレッドの ID．<see cref="Calls"/> と同じ順．</summary>
    public IReadOnlyList<int> ThreadIds
    {
        get
        {
            lock (_sync)
            {
                return [.. _threadIds];
            }
        }
    }

    /// <summary>ある操作が呼ばれた回数（待っている呼び出しも数える）．</summary>
    public int CountOf(string operation)
    {
        lock (_sync)
        {
            return _calls.Count(call => call == operation);
        }
    }

    /// <summary>呼ばれた操作の記録を，空にする．</summary>
    public void ClearCalls()
    {
        lock (_sync)
        {
            _calls.Clear();
            _threadIds.Clear();
        }
    }

    /// <summary>ある操作の，次の呼び出し 1 回を，この門が開くまで待たせる（呼ばれたことは，待つ前に覚える）．</summary>
    public void HoldNext(string operation, ManualResetEventSlim gate)
    {
        lock (_sync)
        {
            _holds[operation] = gate;
        }
    }

    /// <inheritdoc />
    public bool LockExeExists()
    {
        var answer = _exeExists;
        Enter(nameof(LockExeExists));
        return answer;
    }

    /// <inheritdoc />
    public bool? IsAutostartInstalled()
    {
        bool? answer = _autostartCheckFails ? null : _autostartInstalled;
        Enter(nameof(IsAutostartInstalled));
        return answer;
    }

    /// <inheritdoc />
    public bool TryInstallAutostart()
    {
        Enter(nameof(TryInstallAutostart));
        if (!_installSucceeds)
        {
            return false;
        }

        _autostartInstalled = true;
        return true;
    }

    /// <inheritdoc />
    public bool TryUninstallAutostart()
    {
        Enter(nameof(TryUninstallAutostart));
        if (!_uninstallSucceeds)
        {
            return false;
        }

        _autostartInstalled = false;
        return true;
    }

    /// <inheritdoc />
    public bool IsRunning()
    {
        var answer = _running;
        Enter(nameof(IsRunning));
        return answer;
    }

    /// <inheritdoc />
    public bool TryStart()
    {
        Enter(nameof(TryStart));
        if (!_startSucceeds)
        {
            return false;
        }

        _running = true;
        return true;
    }

    /// <inheritdoc />
    public bool TryRequestQuit()
    {
        Enter(nameof(TryRequestQuit));
        return _quitSucceeds;
    }

    /// <inheritdoc />
    public bool TryStartRelease()
    {
        Enter(nameof(TryStartRelease));
        return _releaseSucceeds;
    }

    /// <inheritdoc />
    public bool TryDeclare(string requestId, DateTimeOffset departureUtc)
    {
        lock (_sync)
        {
            _declarations.Add((requestId, departureUtc));
        }

        Enter(nameof(TryDeclare));
        return _declareSucceeds;
    }

    /// <inheritdoc />
    public bool TryWithdrawDeclare(string requestId)
    {
        lock (_sync)
        {
            _withdrawals.Add(requestId);
        }

        Enter(nameof(TryWithdrawDeclare));
        OnWithdraw?.Invoke();
        return _withdrawSucceeds;
    }

    /// <summary>呼ばれたことを覚え，門があれば開くまで待つ（上限 10 秒．開かなければ例外で知らせる）．</summary>
    private void Enter(string operation)
    {
        ManualResetEventSlim? hold;
        lock (_sync)
        {
            _calls.Add(operation);
            _threadIds.Add(Environment.CurrentManagedThreadId);
            _holds.Remove(operation, out hold);
        }

        if (hold is not null && !hold.Wait(TimeSpan.FromSeconds(10)))
        {
            throw new TimeoutException("門が，10 秒までに開きませんでした．テストで，門を開け忘れていないか確かめてください．");
        }
    }
}
