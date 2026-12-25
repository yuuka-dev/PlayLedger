using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// テスト用の，記録係と自動起動への窓口．本物の自動起動のタスク（schtasks），記録係のプロセス，多重起動の印には，触らない．
/// 状態（<see cref="ExeExists"/>，<see cref="BuildOutput"/>，<see cref="AutostartInstalled"/>，<see cref="RecorderRunning"/>）と，
/// 操作の成否（<see cref="InstallSucceeds"/>，<see cref="UninstallSucceeds"/>，<see cref="StartSucceeds"/>），
/// 自動起動が登録されているかを調べられるか（<see cref="AutostartCheckFails"/>）を，テストから入れておく．
/// 登録できたら，登録されている状態にする（解除できたら，されていない状態にする．記録係を起こせたら，動いている状態にする）．
/// 呼ばれた操作の名前（<see cref="Calls"/>）と，呼ばれたスレッドの ID（<see cref="ThreadIds"/>）を，呼ばれた順に覚える．
/// <see cref="HoldNext"/> で，ある操作の次の呼び出し 1 回を，門が開くまで待たせられる．
/// <see cref="ThrowNext"/> で，ある操作の次の呼び出し 1 回に，例外を投げさせられる．
/// 状態を答える操作は，答えを，呼ばれたことを覚える前に決める（本物は，調べた時点の状態を答える．待っている間にテストが状態を替えても，答えは変わらない）．
/// 状態を替える操作は，待ったあとに替える（本物は，終わったときに替わる）．
/// 画面の裏側は，窓口を別のスレッドで動かすので，ほかのスレッドから触っても壊れないようにしてある．
/// </summary>
public sealed class FakeRecorderControl : IRecorderControl
{
    private readonly Lock _sync = new();
    private readonly List<string> _calls = [];
    private readonly List<int> _threadIds = [];
    private readonly Dictionary<string, ManualResetEventSlim> _holds = [];
    private readonly Dictionary<string, Exception> _failures = [];

    private volatile bool _exeExists = true;
    private volatile bool _buildOutput;
    private volatile bool _autostartInstalled;
    private volatile bool _autostartCheckFails;
    private volatile bool _recorderRunning;
    private volatile bool _installSucceeds = true;
    private volatile bool _uninstallSucceeds = true;
    private volatile bool _startSucceeds = true;

    /// <summary>記録係の exe が，画面と同じフォルダにあるか．最初は，ある．</summary>
    public bool ExeExists
    {
        get => _exeExists;
        set => _exeExists = value;
    }

    /// <summary>その exe が，ビルドの出力先にあるか．最初は，ない．</summary>
    public bool BuildOutput
    {
        get => _buildOutput;
        set => _buildOutput = value;
    }

    /// <summary>自動起動が登録されているか．最初は，されていない．登録・解除できたときに替わる．</summary>
    public bool AutostartInstalled
    {
        get => _autostartInstalled;
        set => _autostartInstalled = value;
    }

    /// <summary>
    /// 自動起動が登録されているかを，調べられないか（Windows のプログラム（schtasks）を起こせない，時間内に終わらない，の真似）．最初は，調べられる．
    /// 真にすると，登録されているかを調べる操作は，状態を答えず，調べられなかったこと（null）を答える．登録・解除の操作は，この影響を受けない．
    /// </summary>
    public bool AutostartCheckFails
    {
        get => _autostartCheckFails;
        set => _autostartCheckFails = value;
    }

    /// <summary>記録係が動いているか．最初は，動いていない．記録係を起こせたときに，動いている状態になる．</summary>
    public bool RecorderRunning
    {
        get => _recorderRunning;
        set => _recorderRunning = value;
    }

    /// <summary>登録が成功するか．最初は，成功する．偽にすると，登録の操作は false を返し，状態を替えない．</summary>
    public bool InstallSucceeds
    {
        get => _installSucceeds;
        set => _installSucceeds = value;
    }

    /// <summary>解除が成功するか．最初は，成功する．偽にすると，解除の操作は false を返し，状態を替えない．</summary>
    public bool UninstallSucceeds
    {
        get => _uninstallSucceeds;
        set => _uninstallSucceeds = value;
    }

    /// <summary>記録係を起こせるか．最初は，起こせる．偽にすると，起こす操作は false を返し，状態を替えない．</summary>
    public bool StartSucceeds
    {
        get => _startSucceeds;
        set => _startSucceeds = value;
    }

    /// <summary>
    /// <see cref="HoldNext"/> の門が開くのを待つ上限．既定は 10 秒．上限までに開かなければ，<see cref="TimeoutException"/> を投げる
    /// （門を開け忘れたテストが，黙って進んで，遅いだけのテストにならないように）．
    /// </summary>
    public TimeSpan GateLimit { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>呼ばれた操作の名前（<c>nameof(IRecorderControl.…)</c> と同じ）．呼ばれた順．</summary>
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
    /// <param name="operation">操作の名前（<c>nameof(IRecorderControl.…)</c>）．</param>
    public int CountOf(string operation)
    {
        lock (_sync)
        {
            return _calls.Count(call => call == operation);
        }
    }

    /// <summary>呼ばれた操作の記録を，空にする（あとの確かめを，前の準備の呼び出しと分けるため）．</summary>
    public void ClearCalls()
    {
        lock (_sync)
        {
            _calls.Clear();
            _threadIds.Clear();
        }
    }

    /// <summary>ある操作の，次の呼び出し 1 回を，この門が開くまで待たせる（呼ばれたことは，待つ前に覚える）．</summary>
    /// <param name="operation">操作の名前（<c>nameof(IRecorderControl.…)</c>）．</param>
    /// <param name="gate">待たせる門．</param>
    public void HoldNext(string operation, ManualResetEventSlim gate)
    {
        lock (_sync)
        {
            _holds[operation] = gate;
        }
    }

    /// <summary>ある操作の，次の呼び出し 1 回に，例外を投げさせる（状態は替えない）．</summary>
    /// <param name="operation">操作の名前（<c>nameof(IRecorderControl.…)</c>）．</param>
    /// <param name="exception">投げる例外．</param>
    public void ThrowNext(string operation, Exception exception)
    {
        lock (_sync)
        {
            _failures[operation] = exception;
        }
    }

    // 状態を答える操作は，答えを，呼ばれたことを覚える前に決める（呼ばれたことが見えたとき，答えはもう決まっている．
    // 呼ばれたことを待ってから状態を替えるテストが，答えを決める前に替えてしまわないように）．

    /// <inheritdoc />
    public bool RecorderExeExists()
    {
        var answer = _exeExists;
        Pass(Enter(nameof(RecorderExeExists)));
        return answer;
    }

    /// <inheritdoc />
    public bool IsBuildOutput()
    {
        var answer = _buildOutput;
        Pass(Enter(nameof(IsBuildOutput)));
        return answer;
    }

    /// <inheritdoc />
    public bool? IsAutostartInstalled()
    {
        bool? answer = _autostartCheckFails ? null : _autostartInstalled;
        Pass(Enter(nameof(IsAutostartInstalled)));
        return answer;
    }

    /// <inheritdoc />
    public bool IsRecorderRunning()
    {
        var answer = _recorderRunning;
        Pass(Enter(nameof(IsRecorderRunning)));
        return answer;
    }

    /// <inheritdoc />
    public bool TryInstallAutostart()
    {
        Pass(Enter(nameof(TryInstallAutostart)));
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
        Pass(Enter(nameof(TryUninstallAutostart)));
        if (!_uninstallSucceeds)
        {
            return false;
        }

        _autostartInstalled = false;
        return true;
    }

    /// <inheritdoc />
    public bool TryStartRecorder()
    {
        Pass(Enter(nameof(TryStartRecorder)));
        if (!_startSucceeds)
        {
            return false;
        }

        _recorderRunning = true;
        return true;
    }

    /// <summary>呼ばれたことと，呼ばれたスレッドを覚え，この呼び出しで待つ門と投げる例外を受け取る（どちらも，1 回使ったら，なくなる）．</summary>
    private (ManualResetEventSlim? Hold, Exception? Failure) Enter(string operation)
    {
        lock (_sync)
        {
            _calls.Add(operation);
            _threadIds.Add(Environment.CurrentManagedThreadId);
            _holds.Remove(operation, out var hold);
            _failures.Remove(operation, out var failure);
            return (hold, failure);
        }
    }

    /// <summary>門があれば，開くまで待つ．上限までに開かなければ，黙って進まずに，例外で知らせる．例外が決めてあれば，投げる．</summary>
    private void Pass((ManualResetEventSlim? Hold, Exception? Failure) entry)
    {
        if (entry.Hold is { } hold && !hold.Wait(GateLimit))
        {
            throw new TimeoutException($"門が，上限の {GateLimit.TotalSeconds:0.##} 秒までに開きませんでした．テストで，門を開け忘れていないか確かめてください．");
        }

        if (entry.Failure is { } failure)
        {
            throw failure;
        }
    }
}
