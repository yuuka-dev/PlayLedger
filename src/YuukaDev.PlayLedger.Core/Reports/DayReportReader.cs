using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>データベースから 1 日ぶんを読んで，集計する．</summary>
public static class DayReportReader
{
    /// <summary>その日に重なるセッションとゲームを，1 つの読み取りのトランザクションで読んで集計する．</summary>
    /// <param name="db">読み取り専用で開いたデータベース．</param>
    /// <param name="date">集計する日．<paramref name="zone"/> で見た日付．</param>
    /// <param name="zone">日の区切りに使うタイムゾーン．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    /// <param name="stalledAfter">開いたままのセッションの最後の確認が，これより古ければ，確認が途切れているものとして扱う．</param>
    public static DayReport Read(PlayLedgerDatabase db, DateOnly date, TimeZoneInfo zone, DateTimeOffset nowUtc, TimeSpan stalledAfter)
    {
        var range = DayRange.For(date, zone);

        // セッションとゲームを同じ時点の内容で読むため，1 つのトランザクションにまとめる．
        // 読むだけなので，確定（Commit）せず，破棄で終える．
        using var transaction = db.Connection.BeginTransaction(deferred: true);
        var sessions = new SessionRepository(db).GetOverlapping(range.StartUtc, range.EndUtc);
        var games = new GameRepository(db).GetAll();

        return DayReportBuilder.Build(range, sessions, games, nowUtc, stalledAfter);
    }
}
