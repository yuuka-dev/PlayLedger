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

    /// <summary>読めなかった（壊れている，ほかが使っている，データの値が範囲外，など）．理由は，画面には出さず，ログに書く．</summary>
    public sealed record Failed : DayLoadResult;
}
