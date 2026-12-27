using YuukaDev.PlayLedger.Core.Reports;

namespace YuukaDev.PlayLedger.Viewer.Periods;

/// <summary>週・月の画面が使う，期間の集計の読み元．</summary>
public interface IPeriodReportSource
{
    /// <summary>期間の集計を読む．UI のスレッドの外から呼ばれる．読めなかったときは，例外ではなく結果として返す．</summary>
    /// <param name="period">集計する期間．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    PeriodLoadResult Load(Period period, DateTimeOffset nowUtc);
}
