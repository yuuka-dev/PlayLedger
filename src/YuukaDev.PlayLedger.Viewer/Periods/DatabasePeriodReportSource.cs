using YuukaDev.PlayLedger.Core.Reports;

namespace YuukaDev.PlayLedger.Viewer.Periods;

/// <summary>
/// 週・月の画面の読み元．呼ばれるたびに，データベースを読み取り専用で開いて，読んで，閉じる．
/// 開いて閉じる所と，読めなかったときの扱いは，日の画面の読み元と同じ部品（<see cref="DatabaseReportLoader"/>）．
/// </summary>
/// <param name="databasePath">データベースの場所．</param>
/// <param name="zone">日の区切りと「今日」に使うタイムゾーン．</param>
/// <param name="stalledAfter">開いたままのセッションの最後の確認が，これより古ければ，確認が途切れているものとして扱う．</param>
/// <param name="seriesCount">色を持つゲームの数の上限．</param>
/// <param name="log">ログに 1 行書く関数．</param>
public sealed class DatabasePeriodReportSource(
    string databasePath, TimeZoneInfo zone, TimeSpan stalledAfter, int seriesCount, Action<string> log) : IPeriodReportSource
{
    private readonly DatabaseReportLoader _loader = new(databasePath, "period", log);

    /// <inheritdoc />
    public PeriodLoadResult Load(Period period, DateTimeOffset nowUtc) =>
        _loader.Read(db => PeriodReportReader.Read(db, period, zone, nowUtc, stalledAfter, seriesCount)) switch
        {
            (DatabaseReadStatus.Loaded, { } report) => new PeriodLoadResult.Loaded(report),
            (DatabaseReadStatus.NoDatabase, _) => new PeriodLoadResult.NoDatabase(),
            (DatabaseReadStatus.VersionMismatch, _) => new PeriodLoadResult.VersionMismatch(),
            _ => new PeriodLoadResult.Failed(),
        };
}
