namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>年間ハイライトの，色の番号の割り当て．</summary>
internal static class HighlightColors
{
    /// <summary>
    /// どこかの棒の上位に入ったゲームに，色の番号を振る．
    /// 候補が上限より多ければ，順位の高いほうから上限の数だけが色を持つ．番号は，最初に上位に入った順．
    /// </summary>
    /// <param name="topsByBucket">月（通算は年）ごとの，上位のゲームの位置（順位の順の並びの中の位置）．その月の 1 位が先．</param>
    /// <param name="gameCount">ゲームの数．</param>
    /// <param name="seriesCount">色を持つゲームの数の上限．</param>
    /// <returns>ゲームの位置ごとの，色の番号（0 から）．色を持たないゲームは null．</returns>
    internal static int?[] Assign(IReadOnlyList<IReadOnlyList<int>> topsByBucket, int gameCount, int seriesCount)
    {
        // Distinct は，最初に現れた順を保つ（早い棒が先．同じ棒なら，上のほうが先）．
        var appeared = topsByBucket.SelectMany(tops => tops).Distinct().ToArray();

        // 位置が小さいほど順位が高い．
        var colored = appeared.Order().Take(seriesCount).ToHashSet();

        var result = new int?[gameCount];
        var next = 0;
        foreach (var index in appeared.Where(colored.Contains))
        {
            result[index] = next++;
        }

        return result;
    }
}
