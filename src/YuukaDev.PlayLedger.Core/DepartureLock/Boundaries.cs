namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>プロセスへの操作の結果．</summary>
public enum OperationOutcome
{
    /// <summary>できた．</summary>
    Done,

    /// <summary>もうない（PID がない，作成時刻が違う，終わっている）．</summary>
    Gone,

    /// <summary>開けない・拒まれた．</summary>
    Failed,
}

/// <summary>プロセスを止める・戻す・終了させる窓口（Windows 側が実装する）．</summary>
public interface IProcessController
{
    /// <summary>プロセスを一時停止する．</summary>
    OperationOutcome Suspend(ProcessIdentity process);

    /// <summary>一時停止を <paramref name="count"/> 回分戻す．</summary>
    OperationOutcome Resume(ProcessIdentity process, int count);

    /// <summary>プロセスを終了させる．</summary>
    OperationOutcome Terminate(ProcessIdentity process);
}

/// <summary>前面の全画面を調べる窓口．</summary>
public interface IFullscreenProbe
{
    /// <summary>前面が排他の全画面か．</summary>
    bool IsExclusiveFullscreen();
}

/// <summary>アンチチートの印の調べの結果．</summary>
public enum MarkState
{
    /// <summary>調べが，まだ済んでいない．</summary>
    Unknown,

    /// <summary>印はない．</summary>
    Clean,

    /// <summary>印がある．</summary>
    Marked,

    /// <summary>調べられなかった（根がない・読めないフォルダがある・時間切れ）．</summary>
    Failed,
}

/// <summary>根のフォルダに，アンチチートの印があるかを調べる窓口．</summary>
public interface IAntiCheatMarkSource
{
    /// <summary>根のフォルダの調べの結果を，待たずに返す．まだなら Unknown を返し，裏で調べ始める．</summary>
    MarkState Check(string rootPath);
}
