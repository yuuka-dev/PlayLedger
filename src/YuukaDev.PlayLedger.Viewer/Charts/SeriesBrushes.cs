namespace YuukaDev.PlayLedger.Viewer.Charts;

/// <summary>色の番号から，テーマの色の名前を作る．帯，積み上げ棒，色の印が，同じ決まりで引く．</summary>
internal static class SeriesBrushes
{
    /// <summary>「その他」の色の名前（テーマ）．</summary>
    private const string OtherKey = "OtherBrush";

    /// <summary>系列の色の名前（番号は 0 から）．色の数は <see cref="ViewerDefaults.SeriesCount"/>．</summary>
    private static readonly string[] Keys = [.. Enumerable.Range(1, ViewerDefaults.SeriesCount).Select(n => $"Series{n}Brush")];

    /// <summary>引きうる名前の全部（<c>Series1Brush</c>〜<c>Series7Brush</c>，<c>OtherBrush</c>）．</summary>
    public static IReadOnlyList<string> AllKeys { get; } = [.. Keys, OtherKey];

    /// <summary>
    /// 色の番号（0 から．<see cref="ViewerDefaults.SeriesCount"/> で割った余りに収める．負の値も）の色の名前．
    /// null は「その他」（<c>OtherBrush</c>）．
    /// </summary>
    /// <param name="seriesIndex">色の番号．</param>
    public static string KeyOf(int? seriesIndex) =>
        seriesIndex is { } index ? Keys[((index % Keys.Length) + Keys.Length) % Keys.Length] : OtherKey;
}
