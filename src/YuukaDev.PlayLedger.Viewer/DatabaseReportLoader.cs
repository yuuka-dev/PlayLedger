using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Viewer;

/// <summary><see cref="DatabaseReportLoader.Read{T}"/> の結果の種類．</summary>
internal enum DatabaseReadStatus
{
    /// <summary>読めた．</summary>
    Loaded,

    /// <summary>データベースがまだない．</summary>
    NoDatabase,

    /// <summary>データベースのスキーマの版が，この画面の扱える版と違う．</summary>
    VersionMismatch,

    /// <summary>読めなかった．</summary>
    Failed,
}

/// <summary>
/// 呼ばれるたびに，データベースを読み取り専用で開いて，読んで，閉じる．読めなかったことは，例外ではなく，結果で返す．
/// ログには，同じ内容の失敗が続く間は最初の 1 回だけ書き，読めるようになったら，そのことを 1 回書く．
/// （画面は何度も読み直すので，失敗のたびに書くと，ログが増え続ける．）
/// </summary>
/// <param name="databasePath">データベースの場所．</param>
/// <param name="logName">ログの行の頭に付ける名前（<c>error {logName}: …</c>，<c>{logName}: readable again</c>）．</param>
/// <param name="log">ログに 1 行書く関数．</param>
internal sealed class DatabaseReportLoader(string databasePath, string logName, Action<string> log)
{
    private readonly Lock _gate = new();

    /// <summary>続いている失敗のうち，最後にログへ書いた行．失敗が続いていないとき（まだ失敗していない，読めるようになったあと）は null．</summary>
    private string? _lastFailureLine;

    /// <summary>データベースを開いて，<paramref name="read"/> で読んで，閉じる．</summary>
    /// <param name="read">開いたデータベースから読む関数．ここで起きた例外も，<see cref="ReadFailure.Is"/> に当たれば，結果にする．</param>
    /// <returns>読めたら Loaded と，その値．読めなければ，値は null．</returns>
    public (DatabaseReadStatus Status, T? Value) Read<T>(Func<PlayLedgerDatabase, T> read) where T : class
    {
        (DatabaseReadStatus Status, T? Value) result;
        try
        {
            // 握り続けない．記録係の入れ替えや，ファイルの差し替えを邪魔しないため，読むたびに開いて閉じる．
            using var db = PlayLedgerDatabase.OpenReadOnly(databasePath);
            result = db is null
                ? (DatabaseReadStatus.NoDatabase, null)
                : (DatabaseReadStatus.Loaded, read(db));
        }
        catch (DatabaseVersionMismatchException e)
        {
            LogFailure(e);
            return (DatabaseReadStatus.VersionMismatch, null);
        }
        catch (Exception e) when (ReadFailure.Is(e))
        {
            // ファイルの問題だけでなく，データの中の値が範囲外のときの例外も，読めなかったこととして返す（画面を終わらせない）．
            LogFailure(e);
            return (DatabaseReadStatus.Failed, null);
        }

        // データベースがまだない（NoDatabase）のは失敗ではないが，読めたわけでもないので，失敗の続きかどうかの印は変えない．
        if (result.Status == DatabaseReadStatus.Loaded)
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
        var line = $"error {logName}: {ReadFailure.Describe(exception)}";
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

        log($"{logName}: readable again");
    }
}
