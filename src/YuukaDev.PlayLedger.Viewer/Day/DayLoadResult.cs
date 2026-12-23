using YuukaDev.PlayLedger.Core.Reports;

namespace YuukaDev.PlayLedger.Viewer.Day;

/// <summary>1 日ぶんを読んだ結果．読めなかったことも，例外ではなく結果として返す．</summary>
public abstract record DayLoadResult
{
    /// <summary>読めた．</summary>
    /// <param name="Report">その日の集計．</param>
    public sealed record Loaded(DayReport Report) : DayLoadResult;

    /// <summary>データベースがまだない（記録係が動いていない，または，まだ何も記録していない）．</summary>
    public sealed record NoDatabase : DayLoadResult;

    /// <summary>データベースのスキーマの版が，この画面の扱える版と違う．</summary>
    public sealed record VersionMismatch : DayLoadResult;

    /// <summary>読めなかった（壊れている，ほかが使っている，など）．</summary>
    /// <param name="Detail">読めなかった理由．</param>
    public sealed record Failed(string Detail) : DayLoadResult;
}
