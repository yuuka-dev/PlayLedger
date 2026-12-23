using System.IO;
using Microsoft.Data.Sqlite;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Viewer.Day;

/// <summary>呼ばれるたびに，データベースを読み取り専用で開いて，読んで，閉じる．</summary>
/// <param name="databasePath">データベースの場所．</param>
/// <param name="zone">日の区切りに使うタイムゾーン．</param>
/// <param name="stalledAfter">開いたままのセッションの最後の確認が，これより古ければ，確認が途切れているものとして扱う．</param>
/// <param name="log">ログに 1 行書く関数．</param>
public sealed class DatabaseDayReportSource(string databasePath, TimeZoneInfo zone, TimeSpan stalledAfter, Action<string> log) : IDayReportSource
{
    /// <inheritdoc />
    public DayLoadResult Load(DateOnly date, DateTimeOffset nowUtc)
    {
        try
        {
            // 握り続けない．記録係の入れ替えや，ファイルの差し替えを邪魔しないため，読むたびに開いて閉じる．
            using var db = PlayLedgerDatabase.OpenReadOnly(databasePath);
            return db is null
                ? new DayLoadResult.NoDatabase()
                : new DayLoadResult.Loaded(DayReportReader.Read(db, date, zone, nowUtc, stalledAfter));
        }
        catch (DatabaseVersionMismatchException e)
        {
            log($"error day: {e.Message}");
            return new DayLoadResult.VersionMismatch();
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            log($"error day: {e.Message}");
            return new DayLoadResult.Failed(e.Message);
        }
    }
}
