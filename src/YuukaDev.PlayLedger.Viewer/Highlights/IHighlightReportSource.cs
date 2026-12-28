namespace YuukaDev.PlayLedger.Viewer.Highlights;

/// <summary>年間ハイライトの画面が使う，集計の読み元．</summary>
public interface IHighlightReportSource
{
    /// <summary>年（通算は null）の集計を読む．UI のスレッドの外から呼ばれる．読めなかったときは，例外ではなく結果として返す．</summary>
    /// <param name="year">集計する年．通算は null．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    HighlightLoadResult Load(int? year, DateTimeOffset nowUtc);
}
