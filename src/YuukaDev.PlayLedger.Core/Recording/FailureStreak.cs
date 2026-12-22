namespace YuukaDev.PlayLedger.Core.Recording;

/// <summary>
/// 見張りの周期が続けて失敗しているかを数える．
/// 1 回や 2 回の失敗（データベースのロックなど）では騒がず，続いたときだけ利用者に知らせるために使う．
/// </summary>
public sealed class FailureStreak
{
    private readonly int _threshold;

    /// <summary>続けて失敗した回数．しきい値に達したら，それ以上は数えない．</summary>
    private int _failures;

    /// <summary>数え始める．</summary>
    /// <param name="threshold">続けて何回失敗したら「記録できていない」とみなすか（1 以上）．</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="threshold"/> が 1 未満．</exception>
    public FailureStreak(int threshold)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(threshold, 1);
        _threshold = threshold;
    }

    /// <summary>失敗が続いていて，記録できていない．</summary>
    public bool IsFailing { get; private set; }

    /// <summary>1 周期の結果を入れる．「記録できていない」かどうかが変わったら true を返す．</summary>
    public bool Record(bool succeeded)
    {
        _failures = succeeded ? 0 : Math.Min(_failures + 1, _threshold);
        var failing = _failures >= _threshold;
        if (failing == IsFailing)
        {
            return false;
        }

        IsFailing = failing;
        return true;
    }
}
