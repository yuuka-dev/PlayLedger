using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Viewer.Day;

/// <summary>
/// 呼ばれるたびに，データベースを読み取り専用で開いて，読んで，閉じる．
/// 読めなかったときはログに書くが，5 秒ごとに読み直すので，同じ内容の失敗が続く間は最初の 1 回だけ書く（内容が変わったら，また書く）．
/// 読めるようになったら，そのことを 1 回書く．
/// </summary>
/// <param name="databasePath">データベースの場所．</param>
/// <param name="zone">日の区切りに使うタイムゾーン．</param>
/// <param name="stalledAfter">開いたままのセッションの最後の確認が，これより古ければ，確認が途切れているものとして扱う．</param>
/// <param name="log">ログに 1 行書く関数．</param>
public sealed class DatabaseDayReportSource(string databasePath, TimeZoneInfo zone, TimeSpan stalledAfter, Action<string> log) : IDayReportSource
{
    /// <summary>読めるようになったときに書く 1 行．</summary>
    private const string ReadableAgainLine = "day: readable again";

    private readonly Lock _gate = new();

    /// <summary>続いている失敗のうち，最後にログへ書いた行．失敗が続いていないとき（まだ失敗していない，読めるようになったあと）は null．</summary>
    private string? _lastFailureLine;

    /// <inheritdoc />
    public DayLoadResult Load(DateOnly date, DateTimeOffset nowUtc)
    {
        DayLoadResult result;
        try
        {
            // 握り続けない．記録係の入れ替えや，ファイルの差し替えを邪魔しないため，読むたびに開いて閉じる．
            using var db = PlayLedgerDatabase.OpenReadOnly(databasePath);
            result = db is null
                ? new DayLoadResult.NoDatabase()
                : new DayLoadResult.Loaded(DayReportReader.Read(db, date, zone, nowUtc, stalledAfter));
        }
        catch (DatabaseVersionMismatchException e)
        {
            LogFailure(e);
            return new DayLoadResult.VersionMismatch();
        }
        catch (Exception e) when (ReadFailure.Is(e))
        {
            // ファイルの問題だけでなく，データの中の値が範囲外のときの例外も，読めなかったこととして返す（画面を終わらせない）．
            LogFailure(e);
            return new DayLoadResult.Failed();
        }

        // データベースがまだない（NoDatabase）のは失敗ではないが，読めたわけでもないので，失敗の続きかどうかの印は変えない．
        if (result is DayLoadResult.Loaded)
        {
            LogReadableAgain();
        }

        return result;
    }

    /// <summary>
    /// 読めなかったことを，例外の型と内容で，ログに書く．直前に書いたものと同じ内容なら，書かない（失敗が続いている間，ログが増え続けないように）．
    /// </summary>
    /// <param name="exception">読めなかった原因の例外．</param>
    private void LogFailure(Exception exception)
    {
        var line = $"error day: {ReadFailure.Describe(exception)}";
        lock (_gate)
        {
            if (_lastFailureLine == line)
            {
                return;
            }

            _lastFailureLine = line;
        }

        log(line);
    }

    /// <summary>読めたとき．直前まで失敗が続いていたなら，読めるようになったことを 1 回書く．</summary>
    private void LogReadableAgain()
    {
        lock (_gate)
        {
            if (_lastFailureLine is null)
            {
                return;
            }

            _lastFailureLine = null;
        }

        log(ReadableAgainLine);
    }
}
