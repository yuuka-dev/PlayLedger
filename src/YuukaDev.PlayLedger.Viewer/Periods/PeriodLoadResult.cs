using YuukaDev.PlayLedger.Core.Reports;

namespace YuukaDev.PlayLedger.Viewer.Periods;

/// <summary>期間を読んだ結果（<see cref="Day.DayLoadResult"/> と同じ 4 つ）．読めなかったことも，例外ではなく結果として返す．</summary>
public abstract record PeriodLoadResult
{
    /// <summary>読めた．</summary>
    /// <param name="Report">期間の集計．</param>
    public sealed record Loaded(PeriodReport Report) : PeriodLoadResult;

    /// <summary>データベースがまだない（記録係が動いていない，または，まだ何も記録していない）．</summary>
    public sealed record NoDatabase : PeriodLoadResult;

    /// <summary>データベースのスキーマの版が，この画面の扱える版と違う．</summary>
    public sealed record VersionMismatch : PeriodLoadResult;

    /// <summary>読めなかった（壊れている，ほかが使っている，データの値が範囲外，など）．理由は，画面には出さず，ログに書く．</summary>
    public sealed record Failed : PeriodLoadResult;
}
