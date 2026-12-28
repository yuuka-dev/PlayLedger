using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>データベースから，年（か通算）ぶんを読んで，集計する．</summary>
public static class HighlightReportReader
{
    /// <summary>受け付けるいちばん後の年．9999 年は，12 月 31 日の次の日が作れない．</summary>
    private const int MaxYear = 9998;

    /// <summary>範囲を決めて，重なるセッション，ゲーム，ゲームごとの最初の始まりを，1 つの読み取りのトランザクションで読んで，集計する．</summary>
    /// <param name="db">読み取り専用で開いたデータベース．</param>
    /// <param name="year">集計する年（1〜9998）．通算は null．</param>
    /// <param name="zone">日の区切りと「今日」に使うタイムゾーン．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    /// <param name="stalledAfter">開いたままのセッションの最後の確認が，これより古ければ，確認が途切れているものとして扱う．</param>
    /// <param name="seriesCount">色を持つゲームの数の上限．</param>
    /// <exception cref="ArgumentOutOfRangeException">年が，1〜9998 の外．</exception>
    public static HighlightReport Read(
        PlayLedgerDatabase db, int? year, TimeZoneInfo zone, DateTimeOffset nowUtc, TimeSpan stalledAfter, int seriesCount)
    {
        if (year is < 1 or > MaxYear)
        {
            throw new ArgumentOutOfRangeException(nameof(year), year, $"年は 1〜{MaxYear}．");
        }

        var today = DayRange.DateOf(nowUtc, zone);

        // 全部の読み取りを同じ時点の内容にするため，1 つのトランザクションにまとめる．
        // 読むだけなので，確定（Commit）せず，破棄で終える．
        using var transaction = db.Connection.BeginTransaction(deferred: true);
        var sessionRepository = new SessionRepository(db);
        DateOnly? firstRecordedDay = sessionRepository.GetEarliestStart() is { } start ? DayRange.DateOf(start, zone) : null;

        // 年の集計は，その年の全部の日（今日より先を数えないのは，集計の部品）．
        // 通算は，記録のいちばん古い日から今日まで．記録がないか，いちばん古い日が今日より先なら，今日だけ．
        var (first, last) = year is { } value
            ? (new DateOnly(value, 1, 1), new DateOnly(value, 12, 31))
            : (firstRecordedDay is { } day && day < today ? day : today, today);
        DayRange[] days =
        [
            .. Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).Select(offset => DayRange.For(first.AddDays(offset), zone)),
        ];

        var sessions = sessionRepository.GetOverlapping(days[0].StartUtc, days[^1].EndUtc);
        var games = new GameRepository(db).GetAll();

        // ゲームごとの最初の始まりは，新しいゲームの判定にだけ使うので，年の集計のときだけ読む．
        var firstStartByGame = year is null
            ? new Dictionary<long, DateTimeOffset>()
            : sessionRepository.GetFirstStartsByGame();

        return HighlightReportBuilder.Build(
            year, days, today, firstRecordedDay, sessions, games, firstStartByGame, nowUtc, stalledAfter, seriesCount);
    }
}
