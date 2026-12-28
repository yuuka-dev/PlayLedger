namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>いちばん長い連続を探す．</summary>
internal static class Streaks
{
    /// <summary>真が続く，いちばん長い並びの長さと，始まりの位置．同じ長さなら，先のもの．真が 1 つもなければ（0，0）．</summary>
    internal static (int Length, int Start) Longest(IReadOnlyList<bool> played)
    {
        var best = (Length: 0, Start: 0);
        var length = 0;
        for (var i = 0; i < played.Count; i++)
        {
            length = played[i] ? length + 1 : 0;

            // 長いときだけ入れ替えるので，同じ長さなら先のものが残る．
            if (length > best.Length)
            {
                best = (length, i - length + 1);
            }
        }

        return best;
    }
}
