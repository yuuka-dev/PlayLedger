namespace YuukaDev.PlayLedger.Viewer.Charts;

/// <summary>時間の軸の目盛り（間隔と，線の数）を選ぶ．</summary>
internal static class DurationAxis
{
    /// <summary>線の数の上限．</summary>
    private const int MaxLines = 5;

    /// <summary>目盛りの間隔の候補．細かい順．</summary>
    private static readonly TimeSpan[] Steps =
    [
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(3), TimeSpan.FromHours(4),
        TimeSpan.FromHours(6), TimeSpan.FromHours(8), TimeSpan.FromHours(12), TimeSpan.FromHours(24),
        TimeSpan.FromHours(48), TimeSpan.FromHours(100), TimeSpan.FromHours(200), TimeSpan.FromHours(500),
        TimeSpan.FromHours(1_000), TimeSpan.FromHours(2_000), TimeSpan.FromHours(5_000), TimeSpan.FromHours(10_000),
        TimeSpan.FromHours(20_000), TimeSpan.FromHours(50_000), TimeSpan.FromHours(100_000),
    ];

    /// <summary>
    /// いちばん高い棒 <paramref name="max"/> が収まる目盛り．図のいちばん上は，Step × Lines．
    /// 線が 5 本以下になる，いちばん細かい間隔を選ぶ．0 以下なら（1 分，1）．
    /// いちばん粗い間隔でも 5 本に収まらないほど大きい値は，いちばん粗い間隔のまま，線を増やす．
    /// </summary>
    /// <param name="max">いちばん高い棒の長さ．</param>
    public static (TimeSpan Step, int Lines) For(TimeSpan max)
    {
        if (max <= TimeSpan.Zero)
        {
            return (Steps[0], 1);
        }

        foreach (var step in Steps)
        {
            var lines = LinesFor(max, step);
            if (lines <= MaxLines)
            {
                return (step, (int)lines);
            }
        }

        return (Steps[^1], (int)LinesFor(max, Steps[^1]));
    }

    /// <summary><paramref name="max"/> を収めるのに要る線の数（<paramref name="max"/> ÷ <paramref name="step"/> の切り上げ）．</summary>
    private static long LinesFor(TimeSpan max, TimeSpan step) =>
        (max.Ticks / step.Ticks) + (max.Ticks % step.Ticks == 0 ? 0 : 1);
}
