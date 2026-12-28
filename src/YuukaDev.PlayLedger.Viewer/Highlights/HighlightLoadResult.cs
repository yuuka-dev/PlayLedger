using YuukaDev.PlayLedger.Core.Reports;

namespace YuukaDev.PlayLedger.Viewer.Highlights;

/// <summary>年間ハイライトを読んだ結果（<see cref="Day.DayLoadResult"/> と同じ 4 つ）．読めなかったことも，例外ではなく結果として返す．</summary>
public abstract record HighlightLoadResult
{
    /// <summary>結果の種類．</summary>
    public abstract LoadKind Kind { get; }

    /// <summary>読めた．</summary>
    /// <param name="Report">年間ハイライトの集計．</param>
    public sealed record Loaded(HighlightReport Report) : HighlightLoadResult
    {
        /// <inheritdoc />
        public override LoadKind Kind => LoadKind.Loaded;
    }

    /// <summary>データベースがまだない（記録係が動いていない，または，まだ何も記録していない）．</summary>
    public sealed record NoDatabase : HighlightLoadResult
    {
        /// <inheritdoc />
        public override LoadKind Kind => LoadKind.NoDatabase;
    }

    /// <summary>データベースのスキーマの版が，この画面の扱える版と違う．</summary>
    public sealed record VersionMismatch : HighlightLoadResult
    {
        /// <inheritdoc />
        public override LoadKind Kind => LoadKind.VersionMismatch;
    }

    /// <summary>読めなかった（壊れている，ほかが使っている，データの値が範囲外，など）．理由は，画面には出さず，ログに書く．</summary>
    public sealed record Failed : HighlightLoadResult
    {
        /// <inheritdoc />
        public override LoadKind Kind => LoadKind.Failed;
    }
}
