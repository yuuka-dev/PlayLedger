using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>データベースから期間ぶんを読んで，集計する．</summary>
public static class PeriodReportReader
{
    /// <summary>期間に重なるセッション，ゲーム，いちばん早い始まりを，1 つの読み取りのトランザクションで読んで，集計する．</summary>
    /// <param name="db">読み取り専用で開いたデータベース．</param>
    /// <param name="period">集計する期間．</param>
    /// <param name="zone">日の区切りと「今日」に使うタイムゾーン．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    /// <param name="stalledAfter">開いたままのセッションの最後の確認が，これより古ければ，確認が途切れているものとして扱う．</param>
    /// <param name="seriesCount">色を持つゲームの数の上限．</param>
    public static PeriodReport Read(
        PlayLedgerDatabase db, Period period, TimeZoneInfo zone, DateTimeOffset nowUtc, TimeSpan stalledAfter, int seriesCount)
    {
        DayRange[] days = [.. period.Dates().Select(date => DayRange.For(date, zone))];

        // 3 つの読み取りを同じ時点の内容にするため，1 つのトランザクションにまとめる．
        // 読むだけなので，確定（Commit）せず，破棄で終える．
        using var transaction = db.Connection.BeginTransaction(deferred: true);
        var sessionRepository = new SessionRepository(db);
        var sessions = sessionRepository.GetOverlapping(days[0].StartUtc, days[^1].EndUtc);
        var games = new GameRepository(db).GetAll();
        var earliestStart = sessionRepository.GetEarliestStart();

        DateOnly? firstRecordedDay = earliestStart is { } start ? DayRange.DateOf(start, zone) : null;
        var today = DayRange.DateOf(nowUtc, zone);

        return PeriodReportBuilder.Build(period, days, today, firstRecordedDay, sessions, games, nowUtc, stalledAfter, seriesCount);
    }
}
