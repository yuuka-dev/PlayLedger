using System.Globalization;
using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Platform.Windows.DepartureLock;

/// <summary>
/// 前面が排他の全画面かを，Windows の「利用者の状態」で調べる．
/// 返ってきた値は，変わったときだけ，ログに 1 行書く（どのゲームで，どの値になるかを，あとから確かめるため．毎周期は書かない）．
/// 1 つのスレッドから，順に呼ぶ（止める役の周期）．
/// </summary>
public sealed class FullscreenProbe : IFullscreenProbe
{
    private readonly Func<(int Result, int State)> _query;
    private readonly Action<string>? _log;
    private (int Result, int State)? _last;

    /// <param name="log">ログに 1 行書く関数．渡さなければ，書かない．</param>
    public FullscreenProbe(Action<string>? log = null)
        : this(Query, log)
    {
    }

    /// <summary>テスト用: Windows に問い合わせる代わりの関数を渡す．</summary>
    internal FullscreenProbe(Func<(int Result, int State)> query, Action<string>? log)
    {
        _query = query;
        _log = log;
    }

    /// <inheritdoc />
    public bool IsExclusiveFullscreen()
    {
        var answer = _query();
        if (_last != answer)
        {
            _last = answer;
            _log?.Invoke(string.Create(
                CultureInfo.InvariantCulture, $"fullscreen probe: hresult=0x{answer.Result:X8} state={answer.State}"));
        }

        // 調べられなければ（HRESULT が失敗），全画面とは言わない．
        return answer.Result >= 0 && answer.State == NativeMethods.QunsRunningD3dFullScreen;
    }

    private static (int Result, int State) Query()
    {
        var result = NativeMethods.SHQueryUserNotificationState(out var state);
        return (result, state);
    }
}
