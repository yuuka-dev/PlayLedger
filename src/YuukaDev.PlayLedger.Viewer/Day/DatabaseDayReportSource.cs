using YuukaDev.PlayLedger.Core.Reports;

namespace YuukaDev.PlayLedger.Viewer.Day;

/// <summary>
/// 呼ばれるたびに，データベースを読み取り専用で開いて，読んで，閉じる．
/// 開いて閉じる所と，読めなかったときの扱い（結果で返す．ログは，同じ内容の失敗が続く間は最初の 1 回だけ，読めるようになったら 1 回）は，
/// <see cref="DatabaseReportLoader"/> が受け持つ．
/// </summary>
/// <param name="databasePath">データベースの場所．</param>
/// <param name="zone">日の区切りに使うタイムゾーン．</param>
/// <param name="stalledAfter">開いたままのセッションの最後の確認が，これより古ければ，確認が途切れているものとして扱う．</param>
/// <param name="log">ログに 1 行書く関数．</param>
public sealed class DatabaseDayReportSource(string databasePath, TimeZoneInfo zone, TimeSpan stalledAfter, Action<string> log) : IDayReportSource
{
    private readonly DatabaseReportLoader _loader = new(databasePath, "day", log);

    /// <inheritdoc />
    public DayLoadResult Load(DateOnly date, DateTimeOffset nowUtc) =>
        _loader.Read(db => DayReportReader.Read(db, date, zone, nowUtc, stalledAfter)) switch
        {
            (DatabaseReadStatus.Loaded, { } report) => new DayLoadResult.Loaded(report),
            (DatabaseReadStatus.NoDatabase, _) => new DayLoadResult.NoDatabase(),
            (DatabaseReadStatus.VersionMismatch, _) => new DayLoadResult.VersionMismatch(),
            _ => new DayLoadResult.Failed(),
        };
}
